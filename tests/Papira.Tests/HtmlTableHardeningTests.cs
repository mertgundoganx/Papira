using System.Diagnostics;
using System.Text;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Tables written to make the layout spend its time or its memory: thousands of columns, spans as wide
/// and as long as HTML allows, and tables inside tables. They must finish quickly and draw what they can.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class HtmlTableHardeningTests
{
    /// <summary>Generous enough for a slow build machine, far below what the paths guarded against took.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static PdfInspector Quickly(string html)
    {
        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Generate(c => c.Html(html)));
        watch.Stop();
        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
        return pdf;
    }

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();

    [Theory]
    [InlineData("")]
    [InlineData("border-collapse:collapse")]
    [InlineData("table-layout:fixed;width:100%")]
    public void A_row_of_thousands_of_cells_is_laid_out(string style)
    {
        var pdf = Quickly($"<table style=\"{style}\"><tr>{Repeat("<td style=\"border:1px solid\">x</td>", 5000)}</tr></table>");

        Assert.True(pdf.PageCount >= 1);
    }

    [Fact]
    public void Cells_spanning_thousands_of_columns_above_many_short_rows_stay_cheap()
    {
        // Every short row fills the columns it leaves empty. Filled place by place, this took gigabytes.
        var pdf = Quickly($"<table><tr>{Repeat("<td colspan=1000>x</td>", 20)}</tr>{Repeat("<tr><td>y</td></tr>", 30000)}</table>");

        Assert.Contains("y", pdf.ExtractText());
    }

    [Theory]
    [InlineData("")]
    [InlineData("border-collapse:collapse")]
    public void Spans_as_wide_and_as_long_as_html_allows_are_laid_out(string style)
    {
        var pdf = Quickly(
            $"<table style=\"{style}\"><tr>{Repeat("<td colspan=1000 rowspan=65534 style=\"border:1px solid\">x</td>", 8)}</tr>" +
            $"{Repeat("<tr><td>y</td></tr>", 3000)}</table>");

        // The short rows find every column taken and open one of their own beside the spans.
        Assert.Contains("y", pdf.ExtractText());
    }

    [Fact]
    public void Cells_past_the_most_columns_a_table_has_are_dropped()
    {
        var pdf = Quickly($"<table><tr>{Repeat("<td colspan=1000>x</td>", 30)}</tr></table>");

        Assert.Equal(9, pdf.ExtractText().Count(c => c == 'x'));
    }

    [Fact]
    public void Spans_of_none_and_of_nonsense_are_held_to_the_table()
    {
        var pdf = Quickly("""
            <table border=1><tbody><tr><td rowspan=0>a</td><td colspan=-5>b</td><td rowspan=abc>c</td></tr>
            <tr><td colspan=99999999999>d</td></tr></tbody><tbody><tr><td>e</td></tr></tbody></table>
            """);

        Assert.Equal("abcde", pdf.ExtractText().Replace("\n", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void A_long_table_of_spans_with_a_repeated_header_pages_quickly()
    {
        var rows = new StringBuilder();
        for (var i = 0; i < 10000; i++)
            rows.Append("<tr><td rowspan=3 style=\"border:1px solid\">r").Append(i).Append("</td><td>v</td></tr>");

        var pdf = Quickly($"<table style=\"border-collapse:collapse\"><thead><tr><th>h</th></tr></thead>{rows}</table>");

        Assert.True(pdf.PageCount > 10);
    }

    [Fact]
    public void Tables_nested_as_deep_as_the_parser_allows_are_laid_out()
    {
        var pdf = Quickly(Repeat("<table border=1><tr><td>", 15) + "deep" + Repeat("</td></tr></table>", 15));

        Assert.Contains("deep", pdf.ExtractText());
    }
}
