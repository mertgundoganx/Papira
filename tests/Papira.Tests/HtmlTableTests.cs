using System.Globalization;
using System.Text.RegularExpressions;
using Papira.Html;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// HTML tables as Chrome prints them. Each expected position was read from a page Chrome printed from the
/// same markup with the same font and page margins; Chrome puts the page a quarter of a point higher and
/// further left than the margin says, so its numbers are given here with that quarter put back.
/// </summary>
public class HtmlTableTests
{
    private const float PageHeight = 841.89f;

    private static PdfInspector Html(string html) => Inspect(Generate(c => c.Html(html)));

    private static Dictionary<string, (int Page, float X, float Y, string Text)> Runs(PdfInspector pdf) =>
        pdf.TextRuns().ToDictionary(run => run.Text);

    /// <summary>
    /// The rectangles filled on the first page, with the colour each was filled with, measured from the
    /// top of the page as a browser measures them.
    /// </summary>
    private static List<(string Color, float X, float Top, float Width, float Height)> Fills(PdfInspector pdf)
    {
        var fills = new List<(string, float, float, float, float)>();
        var color = "0 0 0";
        foreach (Match match in Regex.Matches(pdf.PageContents()[0],
            @"(?<color>[\d.]+ [\d.]+ [\d.]+) rg|(?<x>-?[\d.]+) (?<y>-?[\d.]+) (?<w>-?[\d.]+) (?<h>-?[\d.]+) re f"))
        {
            if (match.Groups["color"].Success)
            {
                color = match.Groups["color"].Value;
                continue;
            }

            float Number(string name) => float.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture);
            var (y, h) = (Number("y"), Number("h"));
            fills.Add((color, Number("x"), PageHeight - y - h, Number("w"), h));
        }

        return fills;
    }

    private static void Near(double expected, double actual, double tolerance = 0.5) =>
        Assert.InRange(actual, expected - tolerance, expected + tolerance);

    // ---- column widths ----

    [Fact]
    public void An_auto_table_shares_its_width_as_chrome_does()
    {
        var runs = Runs(Html("""
            <table style="width:100%;border-collapse:collapse"><tr><th>Item</th><th>Qty</th><th>Price</th></tr>
            <tr><td>Gadget with a longer description</td><td>1</td><td>99.95</td></tr></table>
            """));

        // The width left over goes to the columns in proportion to the widest each could be. Chrome
        // measures text a fraction of a pixel differently, which moves the columns by up to two thirds of
        // a point here.
        Near(447.53, runs["Qty"].X, 1);
        Near(505.91, runs["Price"].X, 1);
        Near(483.53, runs["99.95"].X, 1);
        Near(40.75, runs["Gadget with a longer description"].X);
    }

    [Fact]
    public void Percent_widths_take_their_share_of_the_table()
    {
        var runs = Runs(Html("""<table style="width:400px"><tr><td style="width:25%">a</td><td style="width:50%">b</td><td>c</td></tr></table>"""));

        Near(117.25, runs["b"].X);
        Near(265.75, runs["c"].X);
    }

    [Fact]
    public void A_fixed_layout_takes_widths_from_the_columns_and_shares_the_rest()
    {
        var runs = Runs(Html("""
            <table style="width:400px;table-layout:fixed"><col style="width:100px">
            <tr><td>a</td><td>b has much longer</td><td>c</td></tr></table>
            """));

        Near(118.75, runs["b has much longer"].X);
        Near(229.75, runs["c"].X);
    }

    [Fact]
    public void A_cell_spanning_columns_widens_them_by_what_it_needs()
    {
        var runs = Runs(Html("""
            <table><tr><td colspan=2>A very wide spanning header cell text</td><td>x</td></tr>
            <tr><td>a</td><td>bb</td><td>ccc</td></tr></table>
            """));

        Near(108.81, runs["bb"].X);
        Near(240.55, runs["ccc"].X);
    }

    [Fact]
    public void A_cell_goes_to_the_first_place_no_span_from_above_has_taken()
    {
        var runs = Runs(Html("""
            <table border=1><tr><td rowspan=3>A</td><td colspan=2 rowspan=2>B</td></tr>
            <tr><td>c</td></tr><tr><td>d</td><td>e</td></tr></table>
            """));

        // The second row has every column it knows of taken, so its cell opens a third one.
        Near(78.45, runs["c"].X);
        Near(67.61, runs["e"].X);
    }

    // ---- heights and alignment ----

    [Fact]
    public void A_tall_cell_spanning_rows_shares_its_height_between_them()
    {
        var runs = Runs(Html("""<table border=1><tr><td rowspan=2 style="height:100px">tall</td><td>one</td></tr><tr><td>two</td></tr></table>"""));

        Near(39.75, runs["one"].Y - runs["two"].Y);
        Near(20.25, runs["one"].Y - runs["tall"].Y);
    }

    [Fact]
    public void Cells_stand_in_the_middle_unless_they_say_otherwise()
    {
        var runs = Runs(Html("""
            <table><tr><td style="height:80px">mid</td><td style="vertical-align:top">top</td>
            <td valign=bottom>bot</td><td style="vertical-align:baseline">base</td></tr></table>
            """));

        Near(23.25, runs["top"].Y - runs["mid"].Y);
        Near(45.75, runs["top"].Y - runs["bot"].Y);

        // Chrome prints a cell lined up on its text at the top of the row.
        Near(0, runs["top"].Y - runs["base"].Y);
    }

    // ---- captions and spacing ----

    [Fact]
    public void A_caption_is_centred_above_the_table_or_set_below_it()
    {
        var runs = Runs(Html("""
            <table border=1 style="width:300px"><caption>Title</caption><tr><td>cell</td></tr></table>
            <table style="width:300px"><caption style="caption-side:bottom;text-align:left">Below</caption><tr><td>last</td></tr></table>
            """));

        Near(140.79, runs["Title"].X);
        Near(18, runs["Title"].Y - runs["cell"].Y);
        Near(40, runs["Below"].X);
        Near(16.5, runs["last"].Y - runs["Below"].Y);
    }

    [Fact]
    public void Border_spacing_can_differ_across_and_down()
    {
        var runs = Runs(Html("""<table style="border-spacing:10px 4px"><tr><td>a</td><td>b</td></tr><tr><td>c</td><td>d</td></tr></table>"""));

        Near(48.25, runs["a"].X);
        Near(63.21, runs["b"].X);
        Near(18.75, runs["a"].Y - runs["c"].Y);
    }

    // ---- borders and backgrounds ----

    [Fact]
    public void Collapsed_borders_are_shared_and_the_wider_one_wins()
    {
        var fills = Fills(Html("""
            <table style="border-collapse:collapse"><tr><td style="border:2px solid red">a</td>
            <td style="border:1px solid blue">b</td></tr></table>
            """));

        var red = fills.Where(f => f.Color == "1 0 0").ToList();
        var blue = fills.Where(f => f.Color == "0 0 1").ToList();

        // The line between the cells is the red one, two pixels wide and centred on the grid line.
        Assert.Contains(red, f => Math.Abs(f.X - 49) < 0.5 && Math.Abs(f.Width - 1.5) < 0.01 && f.Height > 15);
        Assert.DoesNotContain(blue, f => f.Height > 15 && f.X < 55);

        // The blue cell keeps a single pixel on its outer side.
        Assert.Contains(blue, f => Math.Abs(f.X - 58.75) < 0.5 && Math.Abs(f.Width - 0.75) < 0.01 && f.Height > 15);
    }

    [Fact]
    public void The_border_attribute_draws_a_raised_table_around_sunken_cells()
    {
        var fills = Fills(Html("<table border=1><tr><td>a</td></tr></table>"));

        // Chrome's lighter and darker shades of grey for an outset table and inset cells.
        Assert.Contains(fills, f => f.Color == "0.659 0.659 0.659" && Math.Abs(f.Top - 40) < 0.5 && f.Width > 13);
        Assert.Contains(fills, f => f.Color == "0.329 0.329 0.329" && Math.Abs(f.Top - 61) < 0.5 && f.Width > 13);
        Assert.Contains(fills, f => f.Color == "0.329 0.329 0.329" && Math.Abs(f.Top - 42.25) < 0.5 && f.Width < 10);
        Assert.Contains(fills, f => f.Color == "0.659 0.659 0.659" && Math.Abs(f.Top - 58.75) < 0.5 && f.Width < 10);
    }

    [Fact]
    public void Backgrounds_are_layered_from_the_column_group_up_to_the_cell()
    {
        var fills = Fills(Html("""
            <table style="background:#eeeeee"><colgroup style="background:#ff0000"><col style="background:#00ff00"></colgroup>
            <tbody style="background:#0000ff"><tr style="background:#ffff00"><td style="background:#00ffff">a</td><td>b</td></tr></tbody></table>
            """));

        string[] first = ["0.933 0.933 0.933", "1 0 0", "0 1 0", "0 0 1", "1 1 0", "0 1 1"];
        Assert.Equal(first, fills.Where(f => f.X < 50).Select(f => f.Color));
        Assert.Equal(["0 0 1", "1 1 0"], fills.Where(f => f.X > 50).Select(f => f.Color));
        Assert.All(fills.Skip(1), f => Near(15.75, f.Height));
    }

    [Fact]
    public void A_row_outside_any_group_is_coloured_by_rules_for_tbody()
    {
        var root = HtmlParser.Parse("<table><tr><td>a</td></tr><tbody><tr><td>b</td></tr><tbody><tr><td>c</td></tr></table>");
        Assert.Equal(["tbody", "tbody", "tbody"], root.Children[0].Children.Select(child => child.Tag));

        var fills = Fills(Html("<style>tbody { background: #ff0000 }</style><table><tr><td>a</td></tr></table>"));
        Assert.Contains(fills, f => f.Color == "1 0 0");
    }

    [Fact]
    public void An_empty_cell_can_hide_its_background_and_border()
    {
        var fills = Fills(Html("""<table style="empty-cells:hide"><tr><td>x</td><td style="background:#ff0000;border:1px solid #ff0000"></td></tr></table>"""));

        Assert.DoesNotContain(fills, f => f.Color == "1 0 0");
    }

    // ---- pages ----

    private static string LongTable(string style, int rows) =>
        $"<table style=\"{style}\"><thead><tr><th>Head</th></tr></thead><tfoot><tr><td>Foot</td></tr></tfoot><tbody>" +
        string.Concat(Enumerable.Range(1, rows).Select(i => $"<tr><td>Row {i}</td></tr>")) +
        "</tbody></table>";

    [Theory]
    [InlineData("")]
    [InlineData("border-collapse:collapse")]
    public void The_header_and_the_footer_repeat_on_every_page(string style)
    {
        var pdf = Html(LongTable(style, 80));
        var runs = pdf.TextRuns();

        Assert.True(pdf.PageCount > 1);
        for (var page = 0; page < pdf.PageCount; page++)
        {
            var onPage = runs.Where(run => run.Page == page).ToList();
            Assert.Single(onPage, run => run.Text == "Head");
            Assert.Single(onPage, run => run.Text == "Foot");

            // The footer comes right after the last row of the page.
            var foot = onPage.Single(run => run.Text == "Foot");
            var last = onPage.Where(run => run.Text.StartsWith("Row", StringComparison.Ordinal)).Min(run => run.Y);
            Assert.InRange(last - foot.Y, 10, 25);
        }

        Assert.Equal(80, runs.Count(run => run.Text.StartsWith("Row", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_row_taller_than_what_is_left_of_the_page_is_split()
    {
        var lines = string.Join("<br>", Enumerable.Range(1, 30).Select(i => $"Line {i}"));
        var pdf = Html($"<div style=\"height:600px\"></div><table><tr><td>{lines}</td></tr></table>");
        var runs = pdf.TextRuns();

        Assert.Equal(2, pdf.PageCount);
        Assert.Contains(runs, run => run.Page == 0 && run.Text == "Line 1");
        Assert.Contains(runs, run => run.Page == 1 && run.Text == "Line 30");
    }

    [Fact]
    public void A_row_that_avoids_breaking_moves_to_the_next_page_whole()
    {
        var lines = string.Join("<br>", Enumerable.Range(1, 30).Select(i => $"Line {i}"));
        var pdf = Html($"<div style=\"height:600px\"></div><table><tr style=\"break-inside:avoid\"><td>{lines}</td></tr></table>");

        Assert.All(pdf.TextRuns().Where(run => run.Text.StartsWith("Line", StringComparison.Ordinal)), run => Assert.Equal(1, run.Page));
    }

    [Fact]
    public void Rows_held_together_by_a_span_still_break_between_them()
    {
        var rows = string.Concat(Enumerable.Range(2, 59).Select(i => $"<tr><td>Row {i}</td></tr>"));
        var pdf = Html($"<table border=1><tr><td rowspan=60>Span</td><td>Row 1</td></tr>{rows}</table>");
        var runs = pdf.TextRuns();

        // Chrome fills the first page with as many of the rows as fit, rather than moving them all on.
        Assert.Equal(2, pdf.PageCount);
        Assert.Contains(runs, run => run.Page == 0 && run.Text == "Row 1");
        Assert.Contains(runs, run => run.Page == 0 && run.Text == "Row 40");
        Assert.Contains(runs, run => run.Page == 1 && run.Text == "Row 60");
    }
}
