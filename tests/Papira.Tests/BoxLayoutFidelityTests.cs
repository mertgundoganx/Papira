using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// How boxes are sized and placed where templates lean on what a browser does by itself: <c>rem</c>, items
/// stretched down a row or a grid of a least height, automatic margins, tables as items, the <c>align</c>
/// attribute of older markup, a fieldset's legend and the browser's own style sheet. Every page here was
/// printed by Chrome from the same markup; the numbers are Chrome's, in points, and Papira's agree with them.
/// </summary>
public partial class BoxLayoutFidelityTests
{
    /// <summary>The page the markup is printed on, as the templates the numbers come from print theirs.</summary>
    private const string Page = "<!DOCTYPE html><html><head><style>@page { size: A4; margin: 15mm } body { font-family: Lato; font-size: 14px; margin: 0 }";

    private static PdfInspector Print(string style, string body) => PrintedPages.Print($"{Page}\n{style}</style></head><body>{body}</body></html>");

    private static float X(PdfInspector pdf, string text) => Place(pdf, 0, text).X;

    /// <summary>How far below the baseline of one line of text the baseline of another runs.</summary>
    private static float Below(PdfInspector pdf, string upper, string lower) => Place(pdf, 0, upper).Y - Place(pdf, 0, lower).Y;

    /// <summary>The sizes text is set in on the first page.</summary>
    private static List<float> Sizes(PdfInspector pdf) =>
        [.. SizeRegex().Matches(pdf.PageContents()[0]).Select(match => float.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture))];

    private static bool Uses(PdfInspector pdf, string face) => Regex.IsMatch(pdf.Raw, $@"/BaseFont/(?:[A-Z]{{6}}\+)?{face}\b");

    // ---- rem ----

    [Fact]
    public void A_rem_is_a_share_of_the_root_size_and_not_of_the_element_own()
    {
        var pdf = Print(".a { font-size: 2rem } .b { padding-left: 1rem }", "<div class='a'>Two rem</div><div class='b'>Indented one rem</div>");

        // The body's 14 pixels are not what a rem is: the root's 16 are, so 2rem is 32 pixels and 1rem 12 points.
        Assert.Contains(24f, Sizes(pdf));
        Assert.Equal(54.75, X(pdf, "Indented"), 0.3);
    }

    [Fact]
    public void A_rem_follows_the_root_wherever_it_is_used_but_not_in_a_media_query()
    {
        var pdf = Print(
            "@page { @top-left { content: 'Header rem'; font-size: 1rem; font-family: Lato } }" +
            "html { font-size: 1.25rem } .a { font-size: 2rem } .b { padding-left: 2rem; font-size: 10px } .c { margin-left: calc(1rem + 10px) }" +
            "@media (min-width: 40rem) { .d { padding-left: 3rem } }",
            "<div class='a'>Two rem</div><div class='b'>Indented two rem</div><div class='c'>Calc rem</div><div class='d'>Media rem</div>");

        // The root is 1.25 times the 16 pixels it starts from: 20 pixels, which the page's margin boxes,
        // the body's elements and a sum all take a rem to be. A media query measures a rem by the 16 pixels a
        // browser starts from, so 40rem is 640 pixels, which the page is wider than.
        Assert.Contains(15f, Sizes(pdf));
        Assert.Contains(30f, Sizes(pdf));
        Assert.Equal(72.75, X(pdf, "Indented"), 0.3);
        Assert.Equal(65.25, X(pdf, "Calc"), 0.3);
        Assert.Equal(87.75, X(pdf, "Media"), 0.3);
    }

    [Fact]
    public void A_rem_in_a_fragment_is_the_size_the_markup_starts_from()
    {
        var pdf = TestDocuments.Inspect(TestDocuments.Generate(c => c.Html(
            "<div style='font-size:9px'><div style='padding-left:2rem'>Fragment</div></div>", options => options.FontSize(10))));

        Assert.Equal(40 + 20, pdf.TextRuns().Single(run => run.Text.Contains("Fragment", StringComparison.Ordinal)).X, 0.3);
    }

    // ---- stretched items ----

    [Fact]
    public void A_grid_or_a_row_of_a_least_height_stretches_its_items_down_to_it()
    {
        var pdf = Print(
            ".g { display: grid; grid-template-columns: 100px 1fr; min-height: 200px; margin-bottom: 10px }" +
            ".f { display: flex; min-height: 200px } aside { background: #1e293b; color: #fff }",
            "<div class='g'><aside>grid sidebar</aside><main>main</main></div>" +
            "<div class='f'><aside style='width:100px'>flex sidebar</aside><main>main</main></div>");

        var sidebars = Boxes(pdf, 0).Where(box => box.Colour == "0.118 0.161 0.231").ToList();
        Assert.Equal(2, sidebars.Count);
        Assert.All(sidebars, sidebar => Assert.Equal(150, sidebar.Height, 0.3));
    }

    [Fact]
    public void Items_are_stretched_to_the_height_inside_the_padding_and_columns_grow_into_a_stretched_item()
    {
        var pdf = Print(
            ".f { display: flex; height: 80px; padding: 5px; margin-bottom: 6px }" +
            ".n { display: grid; grid-template-columns: 1fr 1fr; min-height: 120px }" +
            ".n > div { display: flex; flex-direction: column } .n > div > div { flex: 1; background: #fde }" +
            "aside { background: #1e293b; color: #fff }",
            "<div class='f'><aside style='width:100px'>flex height</aside><main>main</main></div>" +
            "<div class='n'><div><div>nested a</div></div><div><div style='flex:none'>nested b</div></div></div>");

        // The row is 80 pixels inside its padding; the column in the grid is stretched to the grid's 120
        // pixels, and its item that grows fills them; the one that does not grow stays as tall as its line.
        Assert.Equal(60, Box(pdf, 0, "0.118 0.161 0.231").Height, 0.3);
        var grown = Boxes(pdf, 0).Where(box => box.Colour == "1 0.867 0.933").Select(box => box.Height).Order().ToList();
        Assert.Equal(2, grown.Count);
        Assert.Equal(12.75, grown[0], 0.3);
        Assert.Equal(90, grown[1], 0.3);
    }

    [Fact]
    public void A_column_stretched_by_its_row_places_its_items_as_justify_content_says()
    {
        var pdf = Print(
            ".row { display: flex; border: 1px solid #000 }" +
            ".big { font-size: 60px; line-height: 1; padding: 6px; border-right: 1px solid #000 }" +
            ".txt { display: flex; flex-direction: column; justify-content: center; padding: 0 8px }",
            "<p style='margin:0'>Ref</p><div class='row'><div class='big'>P</div><div class='txt'>Centered title<small>sub line</small></div></div>");

        Assert.Equal(29.25, Below(pdf, "Ref", "Centered"), 0.5);
        Assert.Equal(86.27, X(pdf, "Centered"), 0.3);
    }

    [Fact]
    public void Cards_of_one_row_end_level_with_one_another()
    {
        var pdf = Print(
            ".row { display: flex; gap: 10px; margin-bottom: 10px }" +
            ".card { flex: 1; display: flex; flex-direction: column; border: 1px solid #999; padding: 8px }" +
            ".card .foot { margin-top: auto } .g { display: grid; grid-template-columns: 1fr 1fr; gap: 10px }" +
            ".g .card { justify-content: space-between }",
            "<div class='row'><div class='card'><p style='margin:0'>Short</p><div class='foot'>FootA</div></div>" +
            "<div class='card'><p style='margin:0'>Long text that wraps over several lines because it is long enough to wrap in this card yes</p><div class='foot'>FootB</div></div></div>" +
            "<div class='g'><div class='card'><div>Top1</div><div>Bottom1</div></div><div class='card'><div>Top2<br>more<br>more<br>more</div><div>Bottom2</div></div></div>");

        // The short card's footer is pushed down by its automatic margin, the short grid card's last line by
        // space-between: both to the foot of the taller card beside it, 25.5 and 51 points below its first line.
        Assert.Equal(25.5, Below(pdf, "Short", "FootA"), 0.3);
        Assert.Equal(Place(pdf, 0, "FootB").Y, Place(pdf, 0, "FootA").Y, 0.3);
        Assert.Equal(51, Below(pdf, "Top1", "Bottom1"), 0.3);
        Assert.Equal(Place(pdf, 0, "Bottom2").Y, Place(pdf, 0, "Bottom1").Y, 0.3);
    }

    // ---- automatic margins ----

    [Fact]
    public void A_table_with_only_a_left_automatic_margin_stands_at_the_right()
    {
        var pdf = Print(
            ".t { width: 200px; margin-left: auto; border: 1px solid #000 } .c { width: 200px; margin: 0 auto; border: 1px solid #000 }" +
            ".r { margin-left: auto; margin-right: 20px; border: 1px solid #000 }",
            "<table class='t'><tr><td>Right</td><td>table</td></tr></table>" +
            "<table class='c'><tr><td>Centered</td><td>table</td></tr></table>" +
            "<table class='r'><tr><td>RightMargin</td><td>table</td></tr></table>");

        Assert.Equal(406.5, X(pdf, "Right"), 0.5);
        Assert.Equal(226.12, X(pdf, "Centered"), 0.5);
        Assert.Equal(453.22, X(pdf, "RightMargin"), 0.5);
    }

    [Fact]
    public void A_block_with_a_width_is_pushed_right_or_centred_by_its_automatic_margins()
    {
        var pdf = Print(
            "div { background: #eee } .d1 { width: 150px; margin-left: auto } .d2 { width: 150px; margin-right: auto }" +
            ".d3 { max-width: 150px; margin: 0 auto; padding: 0 10px } .d4 { max-width: 50%; margin-left: auto }" +
            ".d5 { width: 50%; margin: 0 auto } .d6 { margin-left: auto }",
            "<div class='d1'>DivRight</div><div class='d2'>DivLeft</div><div class='d3'>DivMaxCenter</div>" +
            "<div class='d4'>DivMaxPercent</div><div class='d5'>DivHalf</div><div class='d6'>DivNoWidth</div>");

        Assert.Equal(441, X(pdf, "DivRight"), 0.3);
        Assert.Equal(42.75, X(pdf, "DivLeft"), 0.3);
        Assert.Equal(241.87, X(pdf, "DivMaxCenter"), 0.5);
        Assert.Equal(298.12, X(pdf, "DivMaxPercent"), 0.5);
        Assert.Equal(42.75, X(pdf, "DivNoWidth"), 0.3);

        // A box only as wide as a share of its line, or as its largest width, is drawn that wide: 127.5 and
        // 255 points, centred, and at the right.
        var widths = Boxes(pdf, 0).Where(box => box.Colour == "0.933 0.933 0.933").Select(box => (box.X, box.Width)).ToList();
        Assert.Contains(widths, box => Math.Abs(box.X - 234.75) < 0.5 && Math.Abs(box.Width - 127.5) < 0.5);
        Assert.Contains(widths, box => Math.Abs(box.X - 298.5) < 0.5 && Math.Abs(box.Width - 255) < 0.5);
        Assert.Contains(widths, box => Math.Abs(box.X - 170.25) < 0.5 && Math.Abs(box.Width - 255.5) < 0.5);
    }

    // ---- tables as items ----

    [Fact]
    public void A_table_as_an_item_fills_the_room_its_flexible_box_or_grid_gives_it()
    {
        var pdf = Print(
            ".row { display: flex; gap: 12px; margin-bottom: 10px } table { border: 1px solid #000 } td.a { text-align: right }" +
            ".col { display: flex; flex-direction: column; margin-bottom: 10px } .g { display: grid; grid-template-columns: 1fr 1fr; gap: 12px }",
            "<div class='row'><table><tr><td>NoGrow</td><td class='a'>1.00</td></tr></table><table style='flex:1'><tr><td>Grow</td><td class='a'>2.00</td></tr></table></div>" +
            "<div class='row'><table style='flex:2'><tr><td>Two</td><td class='a'>5.00</td></tr></table><table style='flex:1'><tr><td>One</td><td class='a'>6.00</td></tr></table></div>" +
            "<div class='col'><table><tr><td>Column</td><td class='a'>7.00</td></tr></table></div>" +
            "<div class='row' style='justify-content:space-between'><table><tr><td>Left</td></tr></table><table><tr><td>Right</td><td class='a'>8.00</td></tr></table></div>" +
            "<div class='g'><table><tr><td>GridA</td><td class='a'>9.00</td></tr></table><table style='justify-self:start'><tr><td>GridB</td><td class='a'>10.00</td></tr></table></div>");

        // A table that grows, or is stretched across a column or a grid area, shares the room among its
        // columns; one that does neither stays as wide as its columns need.
        Assert.Equal(87.81, X(pdf, "1.00"), 0.5);
        Assert.Equal(123.56, Runs(pdf, 0).Single(run => run.Text.Trim() == "Grow").X, 0.5);
        Assert.Equal(529.75, X(pdf, "2.00"), 0.5);
        Assert.Equal(352.99, X(pdf, "5.00"), 0.5);
        Assert.Equal(529.75, X(pdf, "6.00"), 0.5);
        Assert.Equal(529.75, X(pdf, "7.00"), 0.5);
        Assert.Equal(502.71, X(pdf, "Right"), 0.5);
        Assert.Equal(269.87, X(pdf, "9.00"), 0.5);
        Assert.Equal(305.62, X(pdf, "GridB"), 0.5);
    }

    // ---- the align attribute and <center> ----

    [Fact]
    public void The_align_attribute_of_a_cell_or_a_div_places_the_blocks_inside_but_not_the_text_of_a_table_inside()
    {
        var pdf = Print(
            "",
            "<table width='100%'><tr><td align='center'><table width='300'><tr><td>AttrInner left text</td></tr></table><p>AttrPara</p></td></tr></table>" +
            "<table width='100%'><tr><td style='text-align:center'><table width='300'><tr><td>CssInner text</td></tr></table></td></tr></table>" +
            "<div align='center'><table width='300'><tr><td>DivAttr text</td></tr></table></div>");

        Assert.Equal(187.87, X(pdf, "AttrInner"), 0.5);
        Assert.Equal(279.12, X(pdf, "AttrPara"), 0.5);
        Assert.Equal(127.21, X(pdf, "CssInner"), 0.5);
        Assert.Equal(187.87, X(pdf, "DivAttr"), 0.5);
    }

    [Fact]
    public void Center_and_align_right_place_blocks_while_a_header_cell_follows_its_row()
    {
        var pdf = Print(
            ".w { width: 120px; background: #eee } .m { max-width: 120px; background: #ddd }",
            "<div align='right'><div class='w'>RightBlock</div><p>RightPara</p></div>" +
            "<center><div class='w'>CenterBlock</div><div class='m'>CenterMax</div></center>" +
            "<table width='100%' border='0'><tr style='text-align:left'><th>ThLeftRow</th><td>cellx</td></tr><tr><th>ThDefault</th><td>celly</td></tr></table>" +
            "<table width='100%'><tr><td align='center'><div class='w' style='margin-left:0'>MarginZero</div><div style='width:120px;margin-left:auto'>AutoRight</div></td></tr></table>" +
            "<div align='center'><div style='text-align:left'><div class='w'>InnerLeft</div></div></div>" +
            "<div style='text-align:-webkit-center'><div class='w'>CssWebkit</div></div>");

        Assert.Equal(504, X(pdf, "RightBlock"), 0.5);
        Assert.Equal(509.14, X(pdf, "RightPara"), 0.5);
        Assert.Equal(269.77, X(pdf, "CenterBlock"), 0.5);
        Assert.Equal(272.47, X(pdf, "CenterMax"), 0.5);
        Assert.Equal(45, X(pdf, "ThLeftRow"), 0.5);
        Assert.Equal(198.26, X(pdf, "ThDefault"), 0.5);
        Assert.Equal(271.41, X(pdf, "MarginZero"), 0.5);
        Assert.Equal(483.05, X(pdf, "AutoRight"), 0.5);
        Assert.Equal(42.75, X(pdf, "InnerLeft"), 0.5);
        Assert.Equal(273.66, X(pdf, "CssWebkit"), 0.5);
    }

    // ---- fieldset ----

    [Fact]
    public void A_legend_sits_on_the_top_border_of_its_fieldset()
    {
        var pdf = Print(
            "fieldset { border: 1px solid #000; padding: 4px 8px 8px; width: 300px } legend { font-weight: bold; padding: 0 4px }",
            "<p style='margin:0'>Ref</p><fieldset><legend>Supplier</legend>Westbrook Metals plc<br>Canal Road</fieldset><p style='margin:0'>After</p>");

        // The legend starts where the content does, inside the border and padding, and the content starts
        // below it: the box comes down only to the legend's middle, and its border is left out behind it.
        Assert.Equal(54, X(pdf, "Supplier"), 0.3);
        Assert.Equal(51, X(pdf, "Westbrook"), 0.3);
        Assert.Equal(28.5, Below(pdf, "Ref", "Westbrook"), 0.5);
        Assert.Equal(32.25, Below(pdf, "Westbrook", "After"), 0.5);
        Assert.Contains(" W* n", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_fieldset_has_the_margins_padding_and_border_a_browser_gives_it()
    {
        var pdf = PrintedPages.Print(
            "<!DOCTYPE html><html><head><style>@page { size: A4; margin: 15mm } body { font-family: Lato; margin: 0 }</style></head><body>" +
            "<fieldset><legend>Default</legend>Body text</fieldset></body></html>");

        Assert.Equal(56.25, X(pdf, "Default"), 0.3);
        Assert.Equal(54.75, X(pdf, "Body text"), 0.3);
    }

    // ---- the browser's own style sheet ----

    [Fact]
    public void A_definition_list_and_a_link_look_as_they_do_in_chrome()
    {
        var pdf = Print("", "<dl><dt>Term</dt><dd>Definition</dd></dl><p><a href='https://example.com'>A link</a> <a name='x'>Anchor</a></p>");

        // The term is not bold, the definition is indented 40 pixels, and a link is #0000EE; an anchor that
        // leads nowhere is not a link and is not coloured.
        Assert.False(Uses(pdf, "Lato-Bold"));
        Assert.Equal(72.75, X(pdf, "Definition"), 0.3);
        Assert.Single(Boxes(pdf, 0), box => box.Colour == "0 0 0.933");
    }

    [Fact]
    public void A_style_sheet_margin_on_a_definition_or_a_nested_list_wins_over_the_browser()
    {
        var pdf = Print(
            ".meta { display: grid; grid-template-columns: max-content 1fr max-content 1fr; gap: 3pt 10pt; width: 500px; margin: 0 }" +
            "dt { font-weight: bold } dd { margin: 0 } ol ol { margin-top: 10px; list-style: lower-alpha }",
            "<dl class='meta'><dt>Date</dt><dd>Thursday 10 December</dd><dt>Time</dt><dd>14:00</dd>" +
            "<dt>Present</dt><dd>L. Hoffmann, M. Bianchi, A. Novak, P. Sharma, J. Kim</dd><dt>Apologies</dt><dd>R. Garcia</dd></dl>" +
            "<ol><li>Item<ol><li>Sub item</li></ol></li><li>Next</li></ol>" +
            "<ul><li>One<ul style='margin-top:20px'><li>Nested</li></ul></li><li>Two<ul><li>Plain</li></ul></li></ul>");

        // "margin: 0" takes the definitions' indent away, so the columns sized by their content are as wide
        // as the terms; a nested list keeps a margin a style sheet gives it, and has none otherwise.
        Assert.Equal(88.51, X(pdf, "Thursday"), 0.5);
        Assert.Equal(286.28, X(pdf, "R. Garcia"), 0.5);
        Assert.Equal(15.75, Below(pdf, "Thursday", "L. Hoffmann"), 0.3);
        Assert.Equal(20.25, Below(pdf, "Item", "Sub item"), 0.3);
        Assert.Equal(27.75, Below(pdf, "One", "Nested"), 0.3);
        Assert.Equal(12.75, Below(pdf, "Two", "Plain"), 0.3);
    }

    [Fact]
    public void Abbreviations_definitions_marks_and_rules_have_chrome_defaults()
    {
        var pdf = Print(
            "p { color: #ff0000 }",
            "<p><dfn>Dfn</dfn> <mark>Mark</mark> <nobr>no break</nobr></p><hr style='width:50%'>");

        // A definition is italic and a mark is black on yellow, whatever the colour around it; a rule with a
        // width is centred by its automatic margins.
        Assert.True(Uses(pdf, "Lato-Italic"));
        Assert.Contains("0 0 0 rg", pdf.PageContents()[0], StringComparison.Ordinal);
        var rule = Boxes(pdf, 0).Single(box => box.Height < 1);
        Assert.Equal(298.1, rule.X + (rule.Width / 2), 0.5);
        Assert.Equal(255.4, rule.Width, 0.5);

        // An abbreviation with a title is underlined with dots, as a dotted underline is.
        var abbr = Print("", "<p><abbr title='t'>Abbr</abbr> <abbr>Plain</abbr></p>");
        var dotted = Print("", "<p><span style='text-decoration: underline dotted'>Abbr</span> <span>Plain</span></p>");
        Assert.Equal(dotted.PageContents()[0], abbr.PageContents()[0]);
    }

    [GeneratedRegex(@"/\w+ (?<size>[\d.]+) Tf")]
    private static partial Regex SizeRegex();
}
