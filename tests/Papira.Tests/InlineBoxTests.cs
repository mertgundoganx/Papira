using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// The boxes of inline elements — the background, border, padding and margin of a span, a link, a mark —
/// and the boxes that stand in a line as a word does: inline-blocks and pictures. Every page is an A4 page
/// with 15 mm margins, printed in Lato, and the numbers checked are the ones Chrome prints the same markup
/// at. Chrome snaps the rectangles it fills to its pixels, three quarters of a point, so a rectangle is
/// allowed half a point; a word is allowed a third.
/// </summary>
public sealed partial class InlineBoxTests
{
    private const float PageHeight = 841.89f;
    private const float Word = 0.3f;
    private const float Pixel = 0.5f;

    private static PdfInspector Page(string css, string body, bool tagged = false)
    {
        var document = Document(
            "<!DOCTYPE html><html><head><style>@page{size:A4;margin:15mm} body{font-family:Lato;font-size:16px;margin:0} " +
            css + "</style></head><body>" + body + "</body></html>");
        return Inspect((tagged ? document.WithSettings(new DocumentSettings { Tagged = true }) : document).GeneratePdf());
    }

    /// <summary>Where a word starts, from the left of the page, and where its baseline is, from the top.</summary>
    private static (float X, float Y) At(PdfInspector pdf, string text)
    {
        var (x, y) = Place(pdf, 0, text);
        return (x, PageHeight - y);
    }

    /// <summary>The rectangles filled in a colour, measured from the top left of the page as Chrome's are.</summary>
    private static List<(float X, float Top, float Width, float Height)> Filled(PdfInspector pdf, float red, float green, float blue) =>
        [.. Boxes(pdf, 0)
            .Where(box => Same(box.Colour, red, green, blue))
            .Select(box => (box.X, PageHeight - box.Y - box.Height, box.Width, box.Height))];

    private static bool Same(string colour, float red, float green, float blue)
    {
        var parts = colour.Split(' ').Select(part => float.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        return Math.Abs(parts[0] - red) < 0.01f && Math.Abs(parts[1] - green) < 0.01f && Math.Abs(parts[2] - blue) < 0.01f;
    }

    private static void Near(float expected, float actual, float tolerance) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Expected {expected} within {tolerance}, got {actual}.");

    // ---- the box of an inline element ----

    [Fact]
    public void The_padding_and_margin_of_a_span_push_the_words_after_it_along()
    {
        var pdf = Page(".b{background:#ffcc00;padding:2px 6px;margin-right:8px;font-size:11px}",
            "<p>Status <span class='b'>PAID</span>Next word</p>");

        Near(82.95f, At(pdf, "PAID").X, Word);
        Near(112.16f, At(pdf, "Next").X, Word);
    }

    [Fact]
    public void A_background_covers_the_font_of_its_span_and_its_padding_without_making_the_line_taller()
    {
        var pdf = Page(".b{background:#ffcc00;padding:2px 6px;margin:0 4px}",
            "<p>Before</p><p>Right <span class='b'>BADGE</span> line</p><p>After</p>");

        var (x, top, width, height) = Assert.Single(Filled(pdf, 1, 0.8f, 0));
        Near(17.25f, height, Pixel);
        Near(49.5f, width, Pixel);
        Near(At(pdf, "BADGE").X - 4.5f, x, Pixel);
        // The font reaches 12 points above the baseline, as Chrome rounds it, and the padding 1.5 beyond.
        Near(At(pdf, "BADGE").Y - 12.0f - 1.5f, top, Pixel);

        // The lines are as far apart as they would be without the box.
        Near(At(pdf, "Right").Y - At(pdf, "Before").Y, At(pdf, "After").Y - At(pdf, "Right").Y, 0.01f);
    }

    [Fact]
    public void A_centred_line_is_centred_with_its_boxes_in_it()
    {
        var pdf = Page("body{width:400px} .b{background:#ffcc00;padding:2px 6px;margin:0 4px}",
            "<p style='text-align:center'>Centred <span class='b'>BADGE</span> line</p>");

        Near(131.34f, At(pdf, "Centred").X, Word);
        Near(184.24f, At(pdf, "BADGE").X, Word);
        Near(180.0f, Assert.Single(Filled(pdf, 1, 0.8f, 0)).X, Pixel);
    }

    [Fact]
    public void A_line_set_right_ends_at_the_margin_of_its_last_box()
    {
        var pdf = Page("body{width:400px} .b{background:#ffcc00;padding:2px 6px;margin:0 4px}",
            "<p style='text-align:right'>Right <span class='b'>BADGE</span> line</p>");

        Near(234.79f, At(pdf, "Right").X, Word);
        Near(272.84f, At(pdf, "BADGE").X, Word);
        Near(268.5f, Assert.Single(Filled(pdf, 1, 0.8f, 0)).X, Pixel);
    }

    [Fact]
    public void A_justified_line_stretches_the_spaces_inside_a_box_and_the_box_with_them()
    {
        var pdf = Page("body{width:400px} .b{background:#ffcc00;padding:2px 6px;margin:0 4px}",
            "<p style='text-align:justify'>Justified text with <span class='b'>a badge in it</span> and more words so that the line wraps and gets justified across.</p>");

        var (x, _, width, _) = Assert.Single(Filled(pdf, 1, 0.8f, 0));
        Near(149.25f, x, Pixel);
        Near(79.5f, width, Pixel);
        Near(153.81f, At(pdf, "a").X, Word);
    }

    [Fact]
    public void A_box_that_may_not_wrap_moves_to_the_next_line_whole()
    {
        var pdf = Page("body{width:400px} .b{background:#ffcc00;padding:2px 6px;margin:0 4px;white-space:nowrap}",
            "<p>Some text that will wrap near the end <span class='b'>NO WRAP BADGE</span> after.</p>");

        Assert.True(At(pdf, "NO WRAP BADGE").Y > At(pdf, "Some text").Y);
        Near(50.25f, At(pdf, "NO WRAP BADGE").X, Word);
        Near(161.11f, At(pdf, "after.").X, Word);

        var (x, _, width, _) = Assert.Single(Filled(pdf, 1, 0.8f, 0));
        Near(45.75f, x, Pixel);
        Near(109.5f, width, Pixel);
    }

    [Fact]
    public void A_link_with_padding_paints_its_background_around_the_link()
    {
        var pdf = Page("body{width:400px} a{padding:0 6px;background:#eef}",
            "<p>A <a href='https://example.com'>link with padding</a> here.</p>");

        Near(58.05f, At(pdf, "link with padding").X, Word);
        var (x, _, width, height) = Assert.Single(Filled(pdf, 0.933f, 0.933f, 1));
        Near(53.25f, x, Pixel);
        Near(99.0f, width, Pixel);
        Near(14.25f, height, Pixel);
        Assert.Contains("/URI", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Nested_boxes_are_painted_outer_first_and_each_takes_its_own_room()
    {
        var pdf = Page(".o{background:#0055aa;border:2px solid #0055aa;padding:0 5px;color:#fff} .i{background:#ccffcc;padding:0 3px;color:#000}",
            "<p>Outer <span class='o'>a <span class='i'>inner</span> b</span> after</p>");

        Near(82.01f, At(pdf, "a").X, Word);
        Near(93.30f, At(pdf, "inner").X, Word);
        Near(125.60f, At(pdf, "b").X, Word);
        Near(140.65f, At(pdf, "after").X, Word);

        var boxes = Boxes(pdf, 0);
        var outer = boxes.FindIndex(box => Same(box.Colour, 0, 0.333f, 0.667f));
        var inner = boxes.FindIndex(box => Same(box.Colour, 0.8f, 1, 0.8f));
        Assert.True(outer >= 0 && inner > outer, "The outer box is to be painted before the inner one.");
        Near(90.75f, boxes[inner].X, Pixel);
        Near(31.5f, boxes[inner].Width, Pixel);
    }

    [Fact]
    public void An_empty_span_with_padding_and_a_border_is_drawn_and_takes_room()
    {
        var pdf = Page(".e{padding:0 10px;border:1px solid red}", "<p>Empty <span class='e'></span> after</p>");

        // The space after the empty box runs together with the one before it, as it does in a browser.
        Near(95.80f, At(pdf, "after").X, Word);
        Assert.Contains("re f*", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_horizontal_margin_takes_room_and_paints_nothing()
    {
        var pdf = Page(".m{margin:0 20px}", "<p>Margin <span class='m'>mid</span> after</p>");

        Near(97.80f, At(pdf, "mid").X, Word);
        Near(135.35f, At(pdf, "after").X, Word);
    }

    [Fact]
    public void A_box_broken_over_lines_has_its_start_edge_on_the_first_line_alone()
    {
        var pdf = Page("body{width:300px} .h{background:#ffcc00;padding:2px 10px;border:2px solid #c00;border-radius:6px}",
            "<p>Lead text <span class='h'>this highlighted passage runs over several lines of the paragraph to show slicing</span> tail.</p>");

        Near(103.45f, At(pdf, "this highlighted").X, Word);
        Near(42.75f, At(pdf, "over several").X, Word);
        Near(42.75f, At(pdf, "show slicing").X, Word);
        Near(118.14f, At(pdf, "tail.").X, Word);

        // Each piece is a window onto the whole box, clipped to the piece.
        Assert.True(Regex.Count(pdf.PageContents()[0], @"\bW n\b") >= 3);
    }

    [Fact]
    public void A_box_that_clones_its_decoration_has_its_edges_on_every_line()
    {
        var pdf = Page("body{width:300px} .c{background:#cde;padding:2px 10px;border:2px solid #00c;border-radius:6px;box-decoration-break:clone}",
            "<p>Lead text <span class='c'>this cloned passage runs over several lines of the paragraph to show cloning</span> tail.</p>");

        Near(103.45f, At(pdf, "this cloned").X, Word);
        Near(51.75f, At(pdf, "several lines").X, Word);
        Near(51.75f, At(pdf, "cloning").X, Word);
        Near(101.71f, At(pdf, "tail.").X, Word);
    }

    [Fact]
    public void Generated_content_with_a_box_is_drawn_in_its_box()
    {
        var pdf = Page(".q::before{content:'NEW';background:#c00;color:#fff;padding:1px 5px;margin-right:6px;font-size:12px}",
            "<p class='q'>Generated content</p>");

        var (x, _, _, _) = Assert.Single(Filled(pdf, 0.8f, 0, 0));
        Near(42.75f, x, Pixel);
        Assert.True(At(pdf, "Generated").X > At(pdf, "NEW").X + 25);
    }

    [Fact]
    public void Boxes_in_a_table_cell_and_in_a_flex_item_are_drawn()
    {
        var pdf = Page(".b{background:#ffcc00;padding:2px 6px;margin-right:4px} td{border:1px solid #ccc;padding:4px}",
            "<table><tr><td>Cell <span class='b'>A</span> x</td></tr></table>" +
            "<div style='display:flex;gap:10px'><div>Flex <span class='b'>C</span> y</div></div>");

        Assert.Equal(2, Filled(pdf, 1, 0.8f, 0).Count);
    }

    [Fact]
    public void A_box_that_runs_right_to_left_keeps_its_left_edge_on_the_left()
    {
        // The start of a right to left box is its right side; in a line laid out left to right its start
        // still lands on the left, and the room each side takes is the room of the side it lands on, so the
        // line comes out as it does for a box that runs left to right.
        const string css = ".b{background:#ffcc00;padding:2px 6px;margin-left:3px;margin-right:9px;border-left:4px solid #c00;border-right:2px solid #00c}";
        var rightToLeft = Page(css, "<p>English <span class='b' style='direction:rtl'>word</span> end</p>");
        var leftToRight = Page(css, "<p>English <span class='b'>word</span> end</p>");

        Near(At(leftToRight, "word").X, At(rightToLeft, "word").X, 0.01f);
        Near(At(leftToRight, "end").X, At(rightToLeft, "end").X, 0.01f);
        Near(Assert.Single(Filled(leftToRight, 1, 0.8f, 0)).X, Assert.Single(Filled(rightToLeft, 1, 0.8f, 0)).X, 0.01f);
    }

    [Fact]
    public void A_box_drawn_see_through_is_drawn_in_a_layer_of_its_own()
    {
        var pdf = Page("", "<p>Fade <span style='opacity:0.5;background:#00f;color:#fff;padding:0 4px'>half</span> done</p>");

        Assert.Contains("/ca 0.5", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/Fm1 Do", pdf.PageContents()[0], StringComparison.Ordinal);
        Near(99.55f, At(pdf, "done").X, Word);
    }

    [Fact]
    public void Padding_inserts_no_spaces_into_the_text_a_reader_takes_out()
    {
        var pdf = Page(".p{padding:0 10px;background:#ff0;border:1px solid #000;margin:0 5px}",
            "<p>ab<span class='p'>cd</span>ef</p>");

        Assert.Contains("abcdef", pdf.ExtractText().Replace("\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void The_box_of_a_span_is_an_artifact_of_a_tagged_document()
    {
        var pdf = Page(".b{background:#ffcc00;padding:2px 6px}", "<p>Status <span class='b'>PAID</span> now</p>", tagged: true);

        var page = pdf.PageContents()[0];
        var fill = page.IndexOf(" re f", StringComparison.Ordinal);
        Assert.True(fill > 0);
        var opened = page.LastIndexOf("/Artifact BMC", fill, StringComparison.Ordinal);
        var paragraph = page.LastIndexOf("/P <<", fill, StringComparison.Ordinal);
        Assert.True(opened > paragraph, "The background is to be painted inside an artifact, not inside the paragraph.");
        Assert.Contains("Status", pdf.ExtractText(), StringComparison.Ordinal);
    }

    // ---- boxes that stand in a line as a word does ----

    [Fact]
    public void A_line_holding_an_inline_block_is_set_right_as_its_text_align_says()
    {
        var pdf = Page(".badge{display:inline-block;padding:3px 6px;background:#198754;color:#fff;font-size:10px} body{font-size:14px}",
            "<div style='text-align:right'>r1 <span class='badge'>AAA</span></div>" +
            "<div style='text-align:center'>c1 <span class='badge'>BBB</span></div>");

        Near(516.66f, At(pdf, "r1").X, Word);
        Near(533.77f, At(pdf, "AAA").X, Word);
        Near(279.45f, At(pdf, "c1").X, Word);
        Near(297.74f, At(pdf, "BBB").X, Word);

        var badges = Filled(pdf, 0.098f, 0.529f, 0.329f);
        Assert.Equal(2, badges.Count);
        Near(529.5f, badges[0].X, Pixel);
        Near(13.5f, badges[0].Height, Pixel);
    }

    [Fact]
    public void A_centred_picture_is_centred_and_a_line_break_after_it_starts_a_line()
    {
        var pdf = Page("body{font-size:14px}",
            "<div style='text-align:center'><img src=\"data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='100' height='30'><rect width='100' height='30' fill='red'/></svg>\" alt=''><br>Logo caption</div>" +
            "<p style='text-align:right'>Signed <img src=\"data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='60' height='20'><rect width='60' height='20' fill='green'/></svg>\"></p>");

        Near(268.48f, At(pdf, "Logo caption").X, Word);
        Near(474.89f, At(pdf, "Signed").X, Word);
    }

    [Fact]
    public void Text_wraps_after_an_inline_block_as_it_does_after_a_word()
    {
        var pdf = Page("body{font-size:14px;width:300px} .b{display:inline-block;background:#ddd;padding:0 4px}",
            "<p><span class='b'>NEW</span> Our autumn collection has arrived with forty new styles in store and online today.</p>" +
            "<p>Prefix text before the box <span class='b'>tag</span> and then more words that will wrap onto another line.</p>");

        Near(45.75f, At(pdf, "NEW").X, Word);
        Near(42.75f, At(pdf, "forty new styles").X, Word);
        Near(165.93f, At(pdf, "tag").X, Word);
        Near(42.75f, At(pdf, "words that will wrap").X, Word);

        var boxes = Filled(pdf, 0.867f, 0.867f, 0.867f);
        Assert.Equal(2, boxes.Count);
        Near(30.75f, boxes[0].Width, Pixel);
        Near(162.75f, boxes[1].X, Pixel);
    }

    [Fact]
    public void A_line_break_after_inline_blocks_starts_a_new_line()
    {
        var pdf = Page("body{font-size:14px} .check{display:inline-block;width:9px;height:9px;border:1px solid #000;margin-right:3px}",
            "<div><span class='check'></span>First option <span class='check'></span>Second<br><span class='check'></span>After break</div>");

        Near(53.25f, At(pdf, "First option").X, Word);
        Near(119.72f, At(pdf, "Second").X, Word);
        Near(53.25f, At(pdf, "After break").X, Word);
        Near(12.75f, At(pdf, "After break").Y - At(pdf, "First option").Y, Word);
    }

    [Fact]
    public void A_negative_text_indent_hangs_an_inline_block_in_the_margin()
    {
        var pdf = Page("body{font-size:14px;width:300px} ol{list-style:none;padding:0;margin:0;counter-reset:pub} " +
            "li{counter-increment:pub;padding-left:26pt;text-indent:-26pt} " +
            "li::before{content:'[' counter(pub) '] ';display:inline-block;width:26pt;text-indent:0;font-weight:bold}",
            "<ol><li>First reference that is long enough to wrap onto a second line here.</li></ol>");

        Near(42.75f, At(pdf, "[1]").X, Word);
        Near(68.74f, At(pdf, "First reference").X, Word);
        Near(68.74f, At(pdf, "onto a second line here.").X, Word);
    }

    [Fact]
    public void An_inline_block_lines_up_on_its_last_line()
    {
        var pdf = Page("body{width:200px} .ib{display:inline-block;background:#ddd;padding:2px 4px}",
            "<div>Two <span class='ib'>line<br>box</span> tail</div>");

        Near(At(pdf, "box").Y, At(pdf, "Two").Y, 0.01f);
        Near(14.25f, At(pdf, "box").Y - At(pdf, "line").Y, Word);
        Near(71.02f, At(pdf, "box").X, Word);
    }

    [Fact]
    public void Inline_blocks_are_lined_up_with_vertical_align()
    {
        var pdf = Page("body{width:200px} .ib{display:inline-block;background:#ddd;padding:2px 4px}",
            "<div>Text <span class='ib' style='vertical-align:middle'>mid</span> and <span class='ib' style='vertical-align:top;font-size:30px'>top</span> end</div>");

        // Chrome puts the middle box 1.5 pt lower than the text, and the top of the big box at the top of the line.
        Near(1.5f, At(pdf, "mid").Y - At(pdf, "Text").Y, 0.4f);
        Near(70.98f, At(pdf, "mid").X, Word);
        Near(121.99f, At(pdf, "top").X, Word);
        var boxes = Filled(pdf, 0.867f, 0.867f, 0.867f);
        Assert.Equal(2, boxes.Count);
        Near(boxes[0].Top, boxes[1].Top, Pixel);
        Near(30.0f, boxes[1].Height, Pixel);
    }

    [Fact]
    public void An_inline_block_wider_than_the_line_goes_on_a_line_of_its_own()
    {
        var pdf = Page(".ib{display:inline-block;background:#ddd;padding:2px 4px}",
            "<div style='width:100px'>Word <span class='ib' style='width:120px'>wide</span> after</div>");

        Near(45.75f, At(pdf, "wide").X, Word);
        Assert.True(At(pdf, "wide").Y > At(pdf, "Word").Y + 10);
        Assert.True(At(pdf, "after").Y > At(pdf, "wide").Y + 10);
        Near(96.0f, Assert.Single(Filled(pdf, 0.867f, 0.867f, 0.867f)).Width, Pixel);
    }

    [Fact]
    public void A_line_break_in_a_flex_item_of_loose_text_breaks_the_line()
    {
        var pdf = Page("body{font-size:14px}",
            "<div style='width:100px;height:100px;display:flex;align-items:center;justify-content:center;text-align:center'>VERIFIED<br>2026</div>");

        Near(12.75f, At(pdf, "2026").Y - At(pdf, "VERIFIED").Y, Word);
        Near(57.43f, At(pdf, "VERIFIED").X, Word);
        Near(68.06f, At(pdf, "2026").X, Word);
    }

    // ---- breaking lines ----

    [Fact]
    public void A_slash_is_not_a_place_to_break_a_line()
    {
        var pdf = Page("body{font-size:14px} table{border-collapse:collapse} td{border:1px solid #ccc;padding:3px}",
            "<table><tr><td style='width:40px'>mL/min/1.73m²</td><td>next</td></tr></table>");

        Near(45.75f, At(pdf, "mL/min/1.73m²").X, Word);
        Near(124.04f, At(pdf, "next").X, Word);
    }

    // ---- the fluent API ----

    [Fact]
    public void A_span_given_a_background_colour_is_painted_behind_from_the_top_of_its_font_to_the_bottom()
    {
        var pdf = Inspect(Generate(c => c.Text(text =>
        {
            text.Span("Plain ");
            text.Span("marked").BackgroundColor(Color.FromHex("#FFFF00"));
            text.Span(" plain");
        })));

        var (_, _, width, height) = Assert.Single(Filled(pdf, 1, 1, 0));
        Assert.True(width > 20);

        // Lato at 12 points reaches 11.84 above its baseline and 2.56 below it.
        Near(14.4f, height, 0.1f);
        Assert.Contains("Plain marked plain", pdf.ExtractText().Replace("\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
