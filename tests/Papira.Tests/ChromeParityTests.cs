using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Whole documents laid out as Chrome prints them. Every number here was read off a page Chrome printed
/// from the same markup, set in the same Lato that Papira has built in, on A4 paper: where a box
/// begins, how wide it is, which page a line falls on.
/// </summary>
public partial class ChromeParityTests
{
    private const float PageHeight = 841.89f;

    private const string Red = "1 0 0";
    private const string Green = "0 1 0";
    private const string Blue = "0 0 1";
    private const string Yellow = "1 1 0";

    private static string Html(string css, string body, bool doctype = true) =>
        (doctype ? "<!DOCTYPE html>" : "") +
        "<html><head><style>@page{size:A4}body{font-family:Lato;font-size:16px}" + css + "</style></head><body>" +
        body + "</body></html>";

    private static string Filled(string colour, int height = 10, string style = "") =>
        $"<div style=\"height:{height}px;background:rgb({Rgb(colour)}){style}\"></div>";

    private static string Rgb(string colour) =>
        string.Join(',', colour.Split(' ').Select(part => part == "1" ? "255" : "0"));

    /// <summary>A box filled in a colour on a page, its top measured down from the top of the page as Chrome's numbers are.</summary>
    private static (float X, float Top, float Width, float Height) Filled(PdfInspector pdf, int page, string colour)
    {
        var (x, y, width, height) = Box(pdf, page, colour);
        return (x, PageHeight - y - height, width, height);
    }

    // ---- margins that collapse ----

    [Fact]
    public void The_margin_of_the_first_paragraph_collapses_with_the_margin_of_the_body()
    {
        var pdf = Print(Html("", $"<p style=\"height:10px;background:rgb(255,0,0)\"></p>"));

        // 37px of page margin and the paragraph's 16px, into which the body's 8px collapse.
        var box = Filled(pdf, 0, Red);
        Assert.Equal(33.75f, box.X, 2);
        Assert.Equal(39.75f, box.Top, 2);
        Assert.Equal(528f, box.Width, 2);
    }

    [Fact]
    public void The_top_margins_of_a_block_and_its_first_child_collapse_into_the_larger()
    {
        var pdf = Print(Html("", Filled(Red) + "<div style=\"margin-top:30px\"><div style=\"margin-top:50px\">" + Filled(Green) + "</div></div>"));

        Assert.Equal(33.75f, Filled(pdf, 0, Red).Top, 2);
        Assert.Equal(78.75f, Filled(pdf, 0, Green).Top, 2);
    }

    [Fact]
    public void The_bottom_margin_of_a_last_child_collapses_through_a_parent_of_no_height()
    {
        var pdf = Print(Html("body{margin:0}", "<div style=\"margin-bottom:10px\"><div style=\"margin-bottom:40px\">" + Filled(Red) + "</div></div>" + Filled(Green)));

        Assert.Equal(27.75f, Filled(pdf, 0, Red).Top, 2);
        Assert.Equal(65.25f, Filled(pdf, 0, Green).Top, 2);
    }

    [Fact]
    public void Empty_blocks_let_their_margins_collapse_through_them()
    {
        var pdf = Print(Html("body{margin:0}", Filled(Red) + "<div style=\"margin:20px 0\"></div><div style=\"margin:30px 0\"></div>" + Filled(Green)));

        Assert.Equal(57.75f, Filled(pdf, 0, Green).Top, 2);
    }

    [Fact]
    public void Negative_margins_take_the_most_negative_off_the_largest_positive()
    {
        var pdf = Print(Html(
            "body{margin:0}",
            Filled(Red, style: ";margin-bottom:30px") + Filled(Green, style: ";margin-top:-10px") +
            Filled(Blue, style: ";margin:-10px 0 -25px") + Filled(Yellow)));

        Assert.Equal(50.25f, Filled(pdf, 0, Green).Top, 2);
        Assert.Equal(50.25f, Filled(pdf, 0, Blue).Top, 2);
        Assert.Equal(39f, Filled(pdf, 0, Yellow).Top, 2);
    }

    [Theory]
    [InlineData("padding-top:1px", 81f)]
    [InlineData("display:flow-root", 80.25f)]
    public void A_parent_with_padding_or_a_context_of_its_own_keeps_its_childs_margin(string style, float top)
    {
        var pdf = Print(Html("body{margin:0}", Filled(Red) + $"<div style=\"margin-top:20px;{style}\"><div style=\"margin-top:40px\">" + Filled(Green) + "</div></div>"));

        Assert.Equal(top, Filled(pdf, 0, Green).Top, 2);
    }

    [Fact]
    public void A_forced_page_break_keeps_the_top_margin_of_the_block_after_it()
    {
        var pdf = Print(Html("body{margin:0}", Filled(Red) + "<div style=\"break-before:page;margin-top:40px\">" + Filled(Green) + "</div>"));

        Assert.Equal(57.75f, Filled(pdf, 1, Green).Top, 2);
    }

    [Fact]
    public void A_page_break_the_layout_makes_drops_the_margin_at_the_top_of_the_next_page()
    {
        var pdf = Print(Html("body{margin:0}", Filled(Red, 1040) + "<div style=\"margin-top:40px\">" + Filled(Green) + "</div>"));

        Assert.Equal(27.75f, Filled(pdf, 1, Green).Top, 2);
    }

    [Fact]
    public void Without_a_doctype_the_default_margin_of_the_first_paragraph_is_dropped_in_the_body()
    {
        var pdf = Print(Html("", "<p style=\"height:10px;background:rgb(255,0,0)\"></p>", doctype: false));

        Assert.Equal(33.75f, Filled(pdf, 0, Red).Top, 2);
    }

    [Theory]
    [InlineData(false, 45.75f, 40.5f)]
    [InlineData(true, 54f, 51f)]
    public void Without_a_doctype_a_table_does_not_inherit_the_size_of_the_text_around_it(bool doctype, float x, float top)
    {
        var pdf = Print(Html("", "<div style=\"font-size:30px\"><table><tr><td>Q<span style=\"display:inline-block;width:10px;height:10px;background:rgb(255,0,0)\"></span></td></tr></table></div>", doctype));

        // Chrome puts a box in a line on whole pixels; Papira puts it where the text before it ends.
        var marker = Filled(pdf, 0, Red);
        Assert.Equal(x, marker.X, 0.5f);
        Assert.Equal(top, marker.Top, 0.5f);
    }

    // ---- paragraphs over pages ----

    [Fact]
    public void Paragraphs_fall_on_the_pages_chrome_puts_them_on()
    {
        string[] words = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore et dolore magna aliqua enim ad minim veniam quis nostrud exercitation ullamco laboris nisi aliquip ex ea commodo consequat".Split(' ');
        var paragraphs = Enumerable.Range(0, 60).Select(i =>
            "<p>" + string.Join(' ', Enumerable.Range(0, 40 + (i % 5 * 9)).Select(k => words[((i * 7) + k) % words.Length])) + "</p>");

        var pages = PageTexts(Print(Html("", string.Concat(paragraphs))));

        Assert.Equal(6, pages.Count);
        Assert.StartsWith("lorem ipsum dolor sit amet con", pages[0], StringComparison.Ordinal);
        Assert.StartsWith("dolor sit amet consectetur adi", pages[1], StringComparison.Ordinal);
        Assert.StartsWith("consequat lorem ipsum dolor si", pages[2], StringComparison.Ordinal);
        Assert.StartsWith("ut labore et dolore magna aliq", pages[3], StringComparison.Ordinal);
        Assert.StartsWith("tempor incididunt ut labore et", pages[4], StringComparison.Ordinal);
        Assert.StartsWith("nostrud exercitation ullamco l", pages[5], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3, 1003, "L1|L2", "L3")]
    [InlineData(3, 1023, "", "L1|L2|L3")]
    [InlineData(4, 983, "L1|L2", "L3|L4")]
    [InlineData(5, 963, "L1|L2|L3", "L4|L5")]
    public void A_paragraph_too_short_for_both_its_orphans_and_its_widows_keeps_the_orphans(int lines, int above, string first, string second)
    {
        var text = string.Concat(Enumerable.Range(1, lines).Select(i => $"L{i}<br>"));
        var pages = PageTexts(Print(Html("body{margin:0;line-height:20px}p{margin:0}", $"<div style=\"height:{above}px\"></div><p>{text}</p>")));

        Assert.Equal([first, second], pages);
    }

    // ---- flexible boxes that shrink to fit ----

    [Theory]
    [InlineData("display:inline-block", "display:flex;gap:10px", "<div style=\"width:50px\">a</div><div style=\"width:30px\">b</div>", 67.5f)]
    [InlineData("float:left", "display:flex", "<div style=\"width:40px;height:10px\"></div><div style=\"width:25px;height:10px\"></div>", 48.75f)]
    [InlineData("width:fit-content", "display:flex;gap:5px", "<div style=\"width:40px;height:10px\"></div><div style=\"width:25px;height:10px\"></div>", 52.5f)]
    [InlineData("display:inline-block", "display:flex;gap:10px", "<span style=\"padding:0 7px;margin-left:4px\">Pad</span><span style=\"flex-basis:100px\">Basis</span>", 67.5f)]
    [InlineData("width:min-content", "display:flex;gap:10px", "<span>Min one</span><span>Min two</span>", 48.75f)]
    public void A_box_that_shrinks_to_fit_is_as_wide_as_the_flexible_box_inside_it_needs(string outer, string flex, string items, float width)
    {
        var pdf = Print(Html("body{margin:0}", $"<div style=\"{outer};background:rgb(255,0,0)\"><div style=\"{flex}\">{items}</div></div>"));

        Assert.Equal(width, Filled(pdf, 0, Red).Width, 0.2f);
    }

    [Fact]
    public void A_row_in_a_column_that_does_not_stretch_its_items_is_as_wide_as_its_items()
    {
        var pdf = Print(Html("body{margin:0}", "<div style=\"display:flex;flex-direction:column;align-items:flex-start\"><div style=\"display:flex;background:rgb(255,0,0)\"><div style=\"width:40px;height:10px\"></div><div style=\"width:35px;height:10px\"></div></div></div>"));

        Assert.Equal(56.25f, Filled(pdf, 0, Red).Width, 0.2f);
    }

    [Fact]
    public void A_table_cell_is_as_wide_as_the_flexible_box_inside_it_needs()
    {
        var pdf = Print(Html("body{margin:0}", "<table style=\"border-spacing:0\"><tr><td style=\"padding:0;background:rgb(255,0,0)\"><div style=\"display:flex;gap:4px\"><div style=\"width:40px;height:10px\"></div><div style=\"width:20px;height:10px\"></div></div></td></tr></table>"));

        Assert.Equal(48f, Filled(pdf, 0, Red).Width, 0.2f);
    }

    // ---- ligatures and kerning ----

    private const string Marker = "<span style=\"display:inline-block;width:5px;height:5px;background:rgb(255,0,0)\"></span>";

    /// <summary>Where the text ends: where the marker written after it stands.</summary>
    private static float End(string style, string text, out PdfInspector pdf)
    {
        pdf = Print(Html("body{margin:0;font-size:24px}", $"<p style=\"margin:0;{style}\">{text}{Marker}</p>"));
        return Filled(pdf, 0, Red).X;
    }

    [Theory]
    [InlineData("", 72f)]
    [InlineData("letter-spacing:1px", 77.25f)]
    [InlineData("font-variant-ligatures:none", 72.75f)]
    [InlineData("font-feature-settings:'liga' 0", 72.75f)]
    public void The_letters_of_markup_are_joined_into_ligatures_unless_the_text_says_otherwise(string style, float end)
    {
        // "ffi" joined is a glyph narrower than the three letters side by side. Chrome puts the marker on
        // whole pixels, which is the most the two may differ by.
        Assert.Equal(end, End(style, "office", out var pdf), 0.4f);
        Assert.Contains("office", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Letters_are_joined_across_spans_that_differ_only_in_colour()
    {
        Assert.Equal(73.5f, End("", "e<span style=\"color:rgb(0,0,255)\">f</span>fect", out var pdf), 0.4f);
        Assert.Equal("effect", string.Concat(pdf.TextRuns().Select(run => run.Text)));
    }

    [Fact]
    public void Letters_are_kerned_across_spans_that_differ_only_in_colour()
    {
        Assert.Equal(91.5f, End("", "WAV<span style=\"color:rgb(0,0,255)\">AV</span>", out _), 0.4f);
    }

    // ---- the backgrounds of table cells and rows ----

    private static string ContentOf(string body) =>
        Print(Html("body{margin:0}table{border-spacing:10px}td{width:100px;height:40px;padding:0}", body)).PageContents()[0];

    [Fact]
    public void A_gradient_on_a_row_runs_across_the_whole_row_and_shows_through_each_cell()
    {
        var content = ContentOf("<table><tr style=\"background:linear-gradient(to right, red, blue)\"><td>r1</td><td>r2</td><td>r3</td></tr></table>");

        // Each cell paints the one gradient laid over the row, from the left of the first cell to the right
        // of the last: three cells of 75pt and the two gaps of 7.5pt between them.
        var fills = PatternFillRegex().Matches(content).Select(match => match.Groups["box"].Value).ToList();
        Assert.Equal(3, fills.Count);
        Assert.All(fills, box => Assert.Equal("35.25 776.64 240 30", box));
    }

    [Fact]
    public void A_gradient_on_a_row_group_runs_down_all_of_its_rows()
    {
        var content = ContentOf("<table><tbody style=\"background:linear-gradient(red, blue)\"><tr><td>g1</td><td>g2</td></tr><tr><td>g3</td><td>g4</td></tr></tbody></table>");

        // Two rows of 30pt and the gap of 7.5pt between them.
        var fills = PatternFillRegex().Matches(content).Select(match => match.Groups["box"].Value).ToList();
        Assert.Equal(4, fills.Count);
        Assert.All(fills, box => Assert.EndsWith(" 157.5 67.5", box, StringComparison.Ordinal));
    }

    [Fact]
    public void A_cell_paints_its_own_gradient_in_its_own_box()
    {
        var content = ContentOf("<table><tr><td style=\"background:linear-gradient(to right, red, blue)\">grad</td></tr></table>");

        // The page margin of 27.75pt and the spacing of 7.5pt above and to the left of it.
        Assert.Equal("35.25 776.64 75 30", Assert.Single(PatternFillRegex().Matches(content)).Groups["box"].Value);
    }

    [Fact]
    public void A_cell_with_rounded_corners_is_painted_and_bordered_round_them()
    {
        var content = ContentOf("<table><tr><td style=\"background:rgb(255,255,0);border:3px solid black;border-radius:12px\">round</td></tr></table>");

        // The yellow is filled, and the black ring of the border drawn, in paths with curved corners.
        Assert.Matches(@"1 1 0 rg\n[^\n]* c [^\n]* h f\n", content);
        Assert.Matches(@"0 0 0 rg\n[^\n]* c [^\n]* h f\*\n", content);
    }

    [Fact]
    public void A_cell_casts_its_shadow()
    {
        var pdf = Print(Html(
            "body{margin:0}table{border-spacing:10px}td{width:100px;height:40px;padding:0}",
            "<table><tr><td style=\"background:rgb(204,204,204);box-shadow:5px 5px 0 rgb(255,0,255)\">shadow</td></tr></table>"));

        // The cell is 75pt by 30pt at 35.25pt from the left and the top; its shadow lies 3.75pt below and to the right.
        var (x, top, width, height) = Filled(pdf, 0, "1 0 1");
        Assert.Equal(39f, x, 2);
        Assert.Equal(39f, top, 2);
        Assert.Equal(75f, width, 2);
        Assert.Equal(30f, height, 2);
    }

    [GeneratedRegex(@"/Pattern cs /Sh\d+ scn\n ?(?<box>[\d.]+ [\d.]+ [\d.]+ [\d.]+) re f")]
    private static partial Regex PatternFillRegex();

    // ---- reading the text back ----

    [Fact]
    public void Text_is_read_back_with_the_font_each_run_is_drawn_in()
    {
        // The Latin and the Arabic font both use the code 002D, for "a" and for "ل": read through one map
        // for every font at once, one of the two came back as the other.
        var pdf = Print(
            Html("", "<p>Papira draws text</p><p style=\"font-family:Ar\" dir=\"rtl\">مرحبا بالعالم</p>"),
            options => options.Font("Ar", File.ReadAllBytes(Asset("NotoSansArabic-subset.ttf"))));

        Assert.Contains("Papira draws text", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("Papira draws text", string.Concat(pdf.TextRuns().Select(run => run.Text)), StringComparison.Ordinal);
    }
}
