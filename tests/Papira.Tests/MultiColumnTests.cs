using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Content laid out in columns: CSS <c>columns</c> and the fluent <c>MultiColumn</c>. The HTML documents
/// were printed by Chrome from the same markup on the same A4 page with the same 40 pt margin; the places
/// asserted are the ones both engines agree on (Chrome's read a quarter of a point less, as its page
/// starts at 39.75).
/// </summary>
public class MultiColumnTests
{
    private const float PageHeight = 841.89f;

    /// <summary>The width of the content of an A4 page with a 40 pt margin.</summary>
    private const float Width = 595.28f - 80;

    private const string Head = "<!DOCTYPE html><html><head><style>body{margin:0;font-size:12px;line-height:15px} p{margin:0}</style></head><body>";

    private static PdfInspector Html(string body) => Inspect(Generate(c => c.Html(Head + body + "</body></html>")));

    private static (float X, float Y, int Page) Place(PdfInspector pdf, string text)
    {
        var runs = pdf.TextRuns();
        var run = runs.Find(r => r.Text == text) is { Text: not null } exact ? exact : runs.Find(r => r.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(run.Text != null, $"'{text}' was not drawn. Drawn: {string.Join(" | ", runs.Select(r => r.Text))}");
        return (run.X, PageHeight - run.Y, run.Page);
    }

    /// <summary>The rectangles filled on a page, from the top of the page.</summary>
    private static List<(float X, float Top, float Width, float Height)> Boxes(PdfInspector pdf, int page = 0)
    {
        var boxes = new List<(float, float, float, float)>();
        foreach (Match match in Regex.Matches(pdf.PageContents()[page], @"(?<x>-?[\d.]+) (?<y>-?[\d.]+) (?<w>[\d.]+) (?<h>[\d.]+) re f"))
        {
            float Value(string name) => float.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture);
            boxes.Add((Value("x"), PageHeight - Value("y") - Value("h"), Value("w"), Value("h")));
        }

        return boxes;
    }

    private static string Paragraphs(string prefix, int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"<p>{prefix}{i}</p>"));

    // ---- CSS ----

    [Fact]
    public void Two_balanced_columns_share_the_lines_and_a_rule_runs_between_them()
    {
        // Chrome: l1-l3 at 39.75, l4-l6 at 305.25 on the same lines; the rule 1.5 pt wide at 297, as tall
        // as the three lines; "after" right below them.
        var pdf = Html($"<div style='column-count:2;column-gap:20px;column-rule:2px solid #f00'>{Paragraphs("l", 6)}</div><p>after</p>");

        var second = 40 + ((Width - 15) / 2) + 15;
        Assert.Equal(40, Place(pdf, "l3").X, 1);
        Assert.Equal(second, Place(pdf, "l4").X, 1);
        Assert.Equal(Place(pdf, "l1").Y, Place(pdf, "l4").Y, 1);
        Assert.Equal(Place(pdf, "l3").Y, Place(pdf, "l6").Y, 1);
        Assert.Equal(11.25f, Place(pdf, "after").Y - Place(pdf, "l3").Y, 1);

        var rule = Assert.Single(Boxes(pdf), b => Math.Abs(b.Width - 1.5f) < 0.01f);
        Assert.Equal(second - 7.5f - 0.75f, rule.X, 1);
        Assert.Equal(40, rule.Top, 1);
        Assert.Equal(33.75f, rule.Height, 1);
    }

    [Fact]
    public void A_box_across_the_columns_ends_the_columns_above_it_and_a_column_break_starts_a_new_one()
    {
        // Chrome: a1-a3 one to a column; the heading across all three; b1 and b2 in the first column below
        // it, b3 and b4 in the second, where the break put them.
        var pdf = Html(
            "<div style='columns:3;column-gap:12px'>" + Paragraphs("a", 3) +
            "<h2 style='column-span:all;margin:0;line-height:30px;font-size:12px'>span</h2>" +
            "<p>b1</p><p>b2</p><p style='break-before:column'>b3</p><p>b4</p></div>");

        var column = (Width - 18) / 3;
        Assert.Equal([40, 40 + column + 9, 40 + (2 * (column + 9))], new[] { Place(pdf, "a1").X, Place(pdf, "a2").X, Place(pdf, "a3").X }, new Within(0.1f));
        Assert.Equal(40, Place(pdf, "span").X, 1);
        // The heading's line is 22.5 pt tall, so its baseline is 5.625 pt further down in it than a paragraph's.
        Assert.Equal(11.25 + 5.625, Place(pdf, "span").Y - Place(pdf, "a1").Y, 0.5);
        Assert.Equal(40, Place(pdf, "b2").X, 1);
        Assert.Equal(40 + column + 9, Place(pdf, "b3").X, 1);
        Assert.Equal(Place(pdf, "b1").Y, Place(pdf, "b3").Y, 1);
    }

    [Fact]
    public void A_column_width_sets_how_many_columns_fit()
    {
        // Chrome: four columns of at least 150 px, at 39.75, 171, 302.25 and 433.5.
        var pdf = Html($"<div style='column-width:150px'>{Paragraphs("c", 8)}</div>");

        var column = (Width - 27) / 4;
        for (var i = 0; i < 4; i++)
            Assert.Equal(40 + (i * (column + 9)), Place(pdf, $"c{(2 * i) + 1}").X, 1);
    }

    [Fact]
    public void Columns_filled_one_after_the_other_take_the_height_they_are_given()
    {
        // Chrome: d1-d3 fill the first 33.75 pt column, d4 starts the second.
        var pdf = Html($"<div style='column-count:2;column-fill:auto;height:45px'>{Paragraphs("d", 4)}</div>");

        Assert.Equal(40, Place(pdf, "d3").X, 1);
        Assert.Equal(40 + ((Width - 9) / 2) + 9, Place(pdf, "d4").X, 1);
    }

    [Fact]
    public void A_margin_is_kept_at_the_top_of_the_columns_and_cut_off_where_a_column_breaks()
    {
        // Chrome: e1 7.5 pt down at the top of the first column, e3 at the very top of the second.
        var pdf = Html("<div style='columns:2'>" + string.Concat(Enumerable.Range(1, 4).Select(i => $"<p style='margin:10px 0'>e{i}</p>")) + "</div>");

        Assert.Equal(Place(pdf, "e1").Y - 7.5f, Place(pdf, "e3").Y, 1);
        Assert.Equal(7.5f + 11.25f, Place(pdf, "e2").Y - Place(pdf, "e1").Y, 1);
        Assert.Equal(Place(pdf, "e3").Y + 7.5f + 11.25f, Place(pdf, "e4").Y, 1);
    }

    [Fact]
    public void Columns_fill_a_page_and_are_balanced_on_the_last()
    {
        var lines = string.Join("<br>", Enumerable.Range(1, 200).Select(i => $"w{i}"));
        var pdf = Html($"<div style='columns:2'><p>{lines}</p></div><p>after</p>");

        // A page of 761.89 pt holds 67 lines of 11.25 pt a column: 134 on the first page, the other 66
        // shared out 33 and 33 on the second.
        Assert.Equal((40f, 0), (Place(pdf, "w67").X, Place(pdf, "w67").Page));
        Assert.Equal(0, Place(pdf, "w134").Page);
        Assert.Equal(1, Place(pdf, "w135").Page);
        Assert.Equal(Place(pdf, "w135").Y, Place(pdf, "w168").Y, 1);
        Assert.True(Place(pdf, "w168").X > 300, "the second column on the last page");
        Assert.Equal(Place(pdf, "w167").Y + 11.25f, Place(pdf, "after").Y, 1);
    }

    [Fact]
    public void Columns_inside_columns_are_laid_out_in_the_column_they_stand_in()
    {
        var pdf = Html($"<div style='columns:2;column-gap:0'><div style='columns:2;column-gap:0'>{Paragraphs("n", 4)}</div></div>");

        // Chrome: the inner box is cut between the two outer columns, and each piece has two columns of
        // its own: one paragraph to each quarter of the page.
        var quarter = Width / 4;
        for (var i = 0; i < 4; i++)
            Assert.Equal(40 + (i * quarter), Place(pdf, $"n{i + 1}").X, 1);

        Assert.Equal(Place(pdf, "n1").Y, Place(pdf, "n4").Y, 1);
    }

    [Fact]
    public void A_float_inside_a_column_stays_in_it()
    {
        var pdf = Html(
            "<div style='columns:2;column-gap:0'><div style='float:left;width:40px;height:20px;background:#c00'></div>" +
            "<p>beside</p><p>more</p></div>");

        // Chrome: "beside" next to the float in the first column; the rest of the float carries on at the
        // top of the second, and "more" beside it there.
        Assert.Equal(70, Place(pdf, "beside").X, 1);
        Assert.Equal(40 + (Width / 2) + 30, Place(pdf, "more").X, 1);
    }

    // ---- fluent ----

    [Fact]
    public void The_fluent_columns_flow_their_content_and_balance_where_it_ends()
    {
        var pdf = Inspect(Generate(c => c.MultiColumn(columns =>
        {
            columns.Columns(2).Spacing(12).Divider(1, Colors.Red);
            columns.Content().Column(column =>
            {
                for (var i = 1; i <= 6; i++)
                    column.Item().Height(20).Text($"t{i}");
            });
        })));

        var second = 40 + ((Width - 12) / 2) + 12;
        Assert.Equal(40, Place(pdf, "t3").X, 1);
        Assert.Equal(second, Place(pdf, "t4").X, 1);
        Assert.Equal(Place(pdf, "t1").Y, Place(pdf, "t4").Y, 1);

        var divider = Assert.Single(Boxes(pdf), b => Math.Abs(b.Width - 1) < 0.01f);
        Assert.Equal(60, divider.Height, 1);
        Assert.Equal(second - 6.5f, divider.X, 1);
    }

    [Fact]
    public void Unbalanced_fluent_columns_fill_the_first_before_the_second()
    {
        var pdf = Inspect(Generate(c => c.MultiColumn(columns =>
        {
            columns.Columns(3).Balance(false);
            columns.Content().Column(column =>
            {
                for (var i = 1; i <= 6; i++)
                    column.Item().Height(20).Text($"u{i}");
            });
        })));

        Assert.Equal(40, Place(pdf, "u6").X, 1);
    }

    [Fact]
    public void A_page_break_in_fluent_columns_starts_the_next_column()
    {
        var pdf = Inspect(Generate(c => c.MultiColumn(columns => columns.Content().Column(column =>
        {
            column.Item().Text("first");
            column.Item().PageBreak();
            column.Item().Text("second");
        }))));

        Assert.Equal(1, pdf.PageCount);
        Assert.Equal(Place(pdf, "first").Y, Place(pdf, "second").Y, 1);
        Assert.True(Place(pdf, "second").X > 300);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Fewer_than_one_column_is_refused(int count) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.MultiColumn(columns => columns.Columns(count))));

    [Fact]
    public void Fluent_columns_with_nothing_in_them_draw_nothing()
    {
        var pdf = Inspect(Generate(c => c.MultiColumn(columns => columns.Columns(4).Divider())));

        Assert.Equal(1, pdf.PageCount);
        Assert.Empty(Boxes(pdf));
    }

    private sealed class Within(float tolerance) : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => Math.Abs(x - y) <= tolerance;

        public int GetHashCode(float obj) => 0;
    }
}
