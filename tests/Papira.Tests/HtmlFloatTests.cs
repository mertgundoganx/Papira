using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Floats: boxes taken to the left or the right edge, which the lines and the boxes after them flow
/// around, and <c>clear</c>, which moves a box below them. Every document here was printed by Chrome from
/// the same markup, on the same A4 page with the same 40 pt margin; the places asserted are the ones both
/// engines agree on. Chrome puts the page's left edge at 39.75 pt where Papira puts it at 40, so its
/// numbers read a quarter of a point less.
/// </summary>
public class HtmlFloatTests
{
    private const float PageHeight = 841.89f;

    /// <summary>The right edge of the content of an A4 page with a 40 pt margin.</summary>
    private const float Right = 595.28f - 40;

    /// <summary>Every line is 15 px tall, 11.25 pt, so that where the lines fall does not depend on the font.</summary>
    private const string Head = "<!DOCTYPE html><html><head><style>body{margin:0;font-size:12px;line-height:15px} p{margin:0}</style></head><body>";

    private static PdfInspector Html(string body) =>
        Inspect(Generate(c => c.Html(Head + body + "</body></html>", settings =>
            settings.BaseDirectory(Path.Combine(AppContext.BaseDirectory, "Assets")))));

    /// <summary>Where a run of text starts: its left edge, and its baseline from the top of the page.</summary>
    private static (float X, float Y, int Page) Place(PdfInspector pdf, string text)
    {
        var runs = pdf.TextRuns();
        var run = runs.Find(r => r.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(run.Text != null, $"'{text}' was not drawn. Drawn: {string.Join(" | ", runs.Select(r => r.Text))}");
        return (run.X, PageHeight - run.Y, run.Page);
    }

    /// <summary>The rectangles filled on a page, from the top of the page.</summary>
    private static List<(float X, float Top, float Width, float Height)> Boxes(PdfInspector pdf, int page = 0)
    {
        var boxes = new List<(float, float, float, float)>();
        foreach (Match match in Regex.Matches(pdf.PageContents()[page], @"(?<x>-?[\d.]+) (?<y>-?[\d.]+) (?<w>[\d.]+) (?<h>[\d.]+) re f"))
        {
            var (x, y, w, h) = (Value(match, "x"), Value(match, "y"), Value(match, "w"), Value(match, "h"));
            boxes.Add((x, PageHeight - y - h, w, h));
        }

        return boxes;
    }

    /// <summary>The pictures drawn on a page, from the top of the page.</summary>
    private static List<(float X, float Top, float Width, float Height)> Pictures(PdfInspector pdf, int page = 0)
    {
        var boxes = new List<(float, float, float, float)>();
        foreach (Match match in Regex.Matches(
            pdf.PageContents()[page],
            @"q (?<a>-?[\d.]+) (?<b>-?[\d.]+) (?<c>-?[\d.]+) (?<d>-?[\d.]+) (?<e>-?[\d.]+) (?<f>-?[\d.]+) cm /\w+ Do Q"))
        {
            var height = Math.Abs(Value(match, "d"));
            boxes.Add((Value(match, "e"), PageHeight - Value(match, "f") - height, Value(match, "a"), height));
        }

        return boxes;
    }

    private static float Value(Match match, string name) => float.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture);

    private static (float X, float Top, float Width, float Height) Box(PdfInspector pdf, float width, float height, int page = 0)
    {
        var boxes = Boxes(pdf, page);
        var found = boxes.FindAll(b => Math.Abs(b.Width - width) < 0.5f && Math.Abs(b.Height - height) < 0.5f);
        Assert.True(found.Count == 1, $"expected one {width} x {height} box, found: {string.Join(", ", boxes)}");
        return found[0];
    }

    // ---- lines around floats ----

    [Fact]
    public void Lines_beside_a_left_float_start_at_its_edge_and_return_to_the_margin_below_it()
    {
        // Chrome: a1-a4 at 114.75, a5 and a6 at 39.75; the float 75 x 45 at the top left.
        var pdf = Html("<div style='float:left;width:100px;height:60px;background:#ccc'></div><p>a1<br>a2<br>a3<br>a4<br>a5<br>a6</p>");

        Assert.Equal((40f, 40f), (Box(pdf, 75, 45).X, Box(pdf, 75, 45).Top));
        foreach (var line in (string[])["a1", "a2", "a3", "a4"])
            Assert.Equal(115, Place(pdf, line).X, 1);

        Assert.Equal(40, Place(pdf, "a5").X, 1);
        Assert.Equal(40, Place(pdf, "a6").X, 1);
        Assert.Equal(4 * 11.25f, Place(pdf, "a5").Y - Place(pdf, "a1").Y, 1);
    }

    [Fact]
    public void Right_floats_stack_from_the_right_edge_and_left_floats_that_clear_go_below_each_other()
    {
        // Chrome: 495.75 and 435.75 for the right floats; the left ones at 39.75, the second 15 pt lower;
        // the text beside them at 99.75; "cleared" below them all, 30 pt down.
        var pdf = Html(
            "<div style='float:right;width:80px;height:40px;background:#aaa'></div>" +
            "<div style='float:right;width:80px;height:40px;background:#888'></div>" +
            "<div style='float:left;width:80px;height:20px;background:#666;clear:left'></div>" +
            "<div style='float:left;width:40px;height:20px;background:#444;clear:left'></div>" +
            "<p>text</p><div style='clear:both;margin-top:5px'>cleared</div>");

        var boxes = Boxes(pdf).FindAll(b => Math.Abs(b.Height - 30) < 0.5f);
        Assert.Equal([Right - 60, Right - 120], boxes.Select(b => b.X).Order().Reverse(), new Tolerance(0.5f));
        Assert.Equal(55, Box(pdf, 30, 15).Top, 1);
        Assert.Equal(40, Box(pdf, 30, 15).X, 1);
        Assert.Equal(100, Place(pdf, "text").X, 1);
        Assert.Equal(30, Place(pdf, "cleared").Y - Place(pdf, "text").Y, 1);
        Assert.Equal(40, Place(pdf, "cleared").X, 1);
    }

    [Fact]
    public void A_float_written_in_a_line_goes_to_the_edge_of_that_line()
    {
        // Chrome: "Date" at the right edge of the first line, its box 18.75 wide ending at 555.75; the
        // picture aligned right in the second line at 495.75, its top at that line's top.
        var pdf = Html(
            "<p>Invoice number 12345 <span style='float:right;background:#ccc'>Date</span> after</p>" +
            "<p>x<img src='gradient-rgb.png' align='right' width='80' height='30'>y</p>");

        Assert.Equal(Place(pdf, "Invoice").Y, Place(pdf, "Date").Y, 1);
        var date = Boxes(pdf).Find(b => Math.Abs(b.Height - 11.25f) < 0.1f && b.X > 400);
        Assert.Equal(Right, date.X + date.Width, 1);
        Assert.Equal(date.X, Place(pdf, "Date").X, 1);

        var picture = Assert.Single(Pictures(pdf));
        Assert.Equal((Right - 60, 40 + 11.25f, 60f, 22.5f), picture, new Tolerance(0.1f));
    }

    [Fact]
    public void A_float_without_a_width_is_as_wide_as_what_it_holds()
    {
        // Chrome: "next" starts where the float's box ends, 24 pt from the margin.
        var pdf = Html("<div style='float:left;background:#ddd'>shrink</div><div>next</div>");

        var box = Boxes(pdf).Find(b => b.Height > 11 && b.Height < 11.5f);
        Assert.True(box.Width > 5 && box.Width < 100, $"the float is as wide as its word, not {box.Width}");
        Assert.Equal(box.X + box.Width, Place(pdf, "next").X, 1);
    }

    [Fact]
    public void A_float_is_placed_below_the_margin_of_the_block_before_it_not_below_the_next_ones()
    {
        // Chrome: the float's top at 65.25 = the first paragraph's bottom and its 7.5 pt margin; the
        // second paragraph's lines start 15 pt below the first's, beside the float.
        var pdf = Html(
            "<p style='margin:10px 0'>one</p><div style='float:left;width:100px;height:60px;background:#ccc'></div>" +
            "<p style='margin:20px 0'>two</p>");

        var one = Place(pdf, "one");
        Assert.Equal(40 + 7.5f + 11.25f + 7.5f, Box(pdf, 75, 45).Top, 1);
        Assert.Equal(11.25f + 15, Place(pdf, "two").Y - one.Y, 1);
        Assert.Equal(115, Place(pdf, "two").X, 1);
    }

    [Fact]
    public void A_float_before_the_first_block_of_a_box_goes_below_that_blocks_margin()
    {
        // Chrome: the picture's top at the paragraph's first line, 9 pt below the top of the page.
        var pdf = Html("<article><img src='gradient-rgb.png' style='float:left;width:120px;height:60px'><p style='margin:12px 0'>First</p></article>");

        Assert.Equal(49, Assert.Single(Pictures(pdf)).Top, 1);
        Assert.Equal(130, Place(pdf, "First").X, 1);
    }

    [Fact]
    public void A_word_too_long_for_the_room_beside_a_float_goes_below_it()
    {
        // Chrome: the paragraph whose first word does not fit beside the 375 pt float starts below it.
        var pdf = Html(
            "<div style='float:left;width:500px;height:60px'></div>" +
            $"<p>{new string('x', 60)} after</p>");

        Assert.Equal(40, Place(pdf, "xxxx").X, 1);
        Assert.True(Place(pdf, "xxxx").Y > 40 + 45, "the line starts below the float");
    }

    // ---- boxes beside floats ----

    [Fact]
    public void A_box_with_a_formatting_context_of_its_own_stands_beside_a_float()
    {
        // Chrome: the box beside the 75 pt float starts at its edge and reaches the right margin (441 pt
        // in Chrome's 516); with a margin wider than the float it keeps its margin (152.25); one told
        // to be wider than the room left goes below the float.
        var pdf = Html(
            "<div style='float:left;width:100px;height:60px'></div>" +
            "<div style='overflow:hidden;background:#eee;margin-left:10px'>beside</div>" +
            "<div style='overflow:hidden;background:#ddd;margin-left:150px'>margin</div>" +
            "<div style='display:flow-root;background:#bbb;width:650px'>too wide</div>");

        var beside = Boxes(pdf).Find(b => b.Top < 45 && b.X > 100 && b.X < 120);
        Assert.Equal(115, beside.X, 1);
        Assert.Equal(Right - 115, beside.Width, 1);
        Assert.Equal(152.5f, Place(pdf, "margin").X, 1);
        Assert.Equal(40, Place(pdf, "too wide").X, 1);
        Assert.True(Place(pdf, "too wide").Y > 85, "the wide box goes below the float");
    }

    [Fact]
    public void A_box_holds_its_floats_only_where_it_has_a_formatting_context_of_its_own()
    {
        // Chrome: the background of the plain box is one line tall; the one that hides its overflow is
        // as tall as the 22.5 pt float inside it, and what follows starts below it.
        var pdf = Html(
            "<div style='background:#eef'>Parent <div style='float:left;width:100px;height:30px;background:#ccc'>C</div></div>" +
            "<div style='clear:both'></div>" +
            "<div style='background:#efe;overflow:hidden'>Owner <div style='float:left;width:100px;height:30px;background:#ccc'>D</div></div>" +
            "<div>after</div>");

        var plain = Boxes(pdf).Find(b => b.Width > 500 && b.Top < 45);
        Assert.Equal(11.25f, plain.Height, 1);
        Assert.Equal(115, Place(pdf, "Parent").X, 1);

        var owner = Boxes(pdf).FindLast(b => b.Width > 500);
        Assert.Equal(22.5f, owner.Height, 1);
        Assert.Equal(22.5f, Place(pdf, "after").Y - Place(pdf, "Owner").Y, 1);
        Assert.Equal(40, Place(pdf, "after").X, 1);
    }

    [Fact]
    public void A_clearfix_makes_a_row_of_floated_columns_as_tall_as_the_tallest()
    {
        // Chrome: two halves of 258 pt and three thirds of 172 pt side by side, each row as tall as its
        // tallest column, and the text after them below.
        var pdf = Html(
            "<style>.row::after{content:'';display:table;clear:both} .half{float:left;width:50%;background:#eef} .third{float:left;width:33.33%;background:#efe}</style>" +
            "<div class='row'><div class='half'>L</div><div class='half'>R<br>R2</div></div>" +
            "<div class='row'><div class='third'>One</div><div class='third'>Two<br>2b</div><div class='third'>Three</div></div>" +
            "<p>after</p>");

        Assert.Equal(40, Place(pdf, "L").X, 1);
        Assert.Equal(40 + ((Right - 40) / 2), Place(pdf, "R").X, 1);
        Assert.Equal(40 + ((Right - 40) * 0.3333f), Place(pdf, "Two").X, 1);
        Assert.Equal(40 + ((Right - 40) * 0.6666f), Place(pdf, "Three").X, 1);
        Assert.Equal(22.5f, Place(pdf, "One").Y - Place(pdf, "L").Y, 1);
        Assert.Equal(22.5f, Place(pdf, "after").Y - Place(pdf, "One").Y, 1);
    }

    [Fact]
    public void A_float_in_a_table_cell_and_a_totals_box_floated_under_a_table()
    {
        // Chrome: the cell's text beside the 22.5 pt float and its 3 pt margin; the totals box at the
        // right edge, 150 pt wide, 6 pt below the table; "Thanks" below the box.
        var pdf = Html(
            "<table style='border-collapse:collapse;width:300px'><tr><td style='padding:4px;border:1px solid #000'>" +
            "<div style='float:left;width:30px;height:20px;background:#c00;margin-right:4px'></div>cell text</td></tr></table>" +
            "<div style='float:right;width:200px;margin-top:8px;background:#ffe'>Total: 30.00</div><p style='clear:both'>Thanks</p>");

        var mark = Box(pdf, 22.5f, 15);
        Assert.Equal(mark.X + 22.5f + 3, Place(pdf, "cell text").X, 1);

        var totals = Box(pdf, 150, 11.25f);
        Assert.Equal(Right - 150, totals.X, 1);
        Assert.Equal(totals.X, Place(pdf, "Total").X, 1);
        Assert.True(Place(pdf, "Thanks").Y > totals.Top + totals.Height, "the text clears the totals box");
    }

    [Fact]
    public void A_logo_floated_right_of_the_header_text()
    {
        var pdf = Html(
            "<div style='border-bottom:1px solid #000'><div style='float:right;width:120px;height:40px;background:#036'></div>" +
            "<h1 style='margin:0;font-size:24px;line-height:30px'>Invoice</h1><div>Acme Ltd.</div></div><p>Body</p>");

        var logo = Box(pdf, 90, 30);
        Assert.Equal((Right - 90, 40f), (logo.X, logo.Top), new Tolerance(0.1f));
        Assert.Equal(40, Place(pdf, "Invoice").X, 1);
        Assert.Equal(40, Place(pdf, "Body").X, 1);
    }

    [Fact]
    public void A_picture_floated_beside_an_article_runs_past_several_paragraphs()
    {
        var pdf = Html(
            "<img src='gradient-rgb.png' style='float:left;width:120px;height:40px;margin:0 8px 4px 0'>" +
            "<p>first</p><p>second</p><p>third</p><p>fourth</p>");

        // 30 pt tall and 3 pt of margin under it: three lines beside it, the fourth below.
        foreach (var text in (string[])["first", "second", "third"])
            Assert.Equal(40 + 90 + 6, Place(pdf, text).X, 1);

        Assert.Equal(40, Place(pdf, "fourth").X, 1);
    }

    // ---- pages ----

    [Fact]
    public void A_picture_float_that_does_not_fit_goes_on_to_the_next_page_and_the_text_does_not_wait_for_it()
    {
        // Chrome: the picture at the top of page 2; the text after it at the left margin on page 1.
        var pdf = Html(
            "<div style='height:680pt'></div><img src='gradient-rgb.png' style='float:left;width:100px;height:150px'>" +
            "<p>After the picture</p>");

        Assert.Equal((40f, 0), (Place(pdf, "After").X, Place(pdf, "After").Page));
        Assert.Empty(Pictures(pdf, 0));
        Assert.Equal((40f, 40f, 75f, 112.5f), Assert.Single(Pictures(pdf, 1)), new Tolerance(0.1f));
    }

    [Fact]
    public void A_float_of_text_taller_than_the_room_left_carries_on_at_the_top_of_the_next_page()
    {
        // Chrome: lines 1-7 at the foot of page 1, 8-10 at the top of page 2.
        var pdf = Html(
            "<div style='height:680pt'></div><div style='float:left;width:100px;background:#ccc'>" +
            string.Join("<br>", Enumerable.Range(1, 10).Select(i => $"line{i}")) + "</div><p>Beside</p>");

        Assert.Equal(0, Place(pdf, "line7").Page);
        Assert.Equal(1, Place(pdf, "line8").Page);
        Assert.Equal(1, Place(pdf, "line10").Page);
        Assert.Equal(115, Place(pdf, "Beside").X, 1);
    }

    // ---- what does not change ----

    [Fact]
    public void A_document_that_floats_nothing_comes_out_the_same_whatever_its_style_sheet_says_about_floats()
    {
        const string body = "<h1>Title</h1><p>Some text <b>bold</b></p><div style='overflow:hidden;background:#eee'>box</div>" +
            "<table><tr><td>a</td><td>b</td></tr></table><ul><li>item</li></ul>";

        var plain = Generate(c => c.Html(Head + body + "</body></html>"));
        var none = Generate(c => c.Html(Head + "<style>.x{float:none}</style>" + body + "</body></html>"));

        Assert.Equal(plain, none);
    }

    [Fact]
    public void A_float_inside_a_flexible_box_item_stays_in_that_item()
    {
        var pdf = Html(
            "<div style='display:flex'><div style='width:200px'><div style='float:left;width:40px;height:20px;background:#c00'></div>in item</div>" +
            "<div>other</div></div>");

        Assert.Equal(70, Place(pdf, "in item").X, 1);
        Assert.Equal(190, Place(pdf, "other").X, 1);
    }

    private sealed class Tolerance(float tolerance) :
        IEqualityComparer<float>,
        IEqualityComparer<(float, float)>,
        IEqualityComparer<(float, float, float, float)>
    {
        public bool Equals(float x, float y) => Math.Abs(x - y) <= tolerance;

        public int GetHashCode(float obj) => 0;

        public bool Equals((float, float) x, (float, float) y) => Equals(x.Item1, y.Item1) && Equals(x.Item2, y.Item2);

        public int GetHashCode((float, float) obj) => 0;

        public bool Equals((float, float, float, float) x, (float, float, float, float) y) =>
            Equals(x.Item1, y.Item1) && Equals(x.Item2, y.Item2) && Equals(x.Item3, y.Item3) && Equals(x.Item4, y.Item4);

        public int GetHashCode((float, float, float, float) obj) => 0;
    }
}
