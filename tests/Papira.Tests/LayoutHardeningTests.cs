using System.Diagnostics;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Layouts that used to take exponential time, write a broken file or fail the whole document, and the
/// values the public API now refuses instead of laying out nonsense.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class LayoutHardeningTests
{
    private static readonly TimeSpan Quickly = TimeSpan.FromSeconds(10);

    [Fact]
    public void Nested_padded_boxes_are_laid_out_in_time_proportional_to_their_depth()
    {
        // Each level measured what it held twice, so forty levels meant 2^40 measures.
        const int depth = 40;
        var html = string.Concat(Enumerable.Repeat("<div style='padding:1px; border:1px solid black'>", depth)) +
                   "derin" + string.Concat(Enumerable.Repeat("</div>", depth));

        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Generate(c => c.Html(html)));

        Assert.Contains("derin", pdf.ExtractText());
        Assert.True(watch.Elapsed < Quickly, $"Took {watch.Elapsed}.");
    }

    [Fact]
    public void Nested_rows_of_items_as_wide_as_their_content_are_laid_out_in_linear_time()
    {
        const int depth = 32;

        static void Nest(IContainer container, int level)
        {
            if (level == 0)
            {
                container.Text("iç");
                return;
            }

            container.Row(row => Nest(row.AutoItem(), level - 1));
        }

        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Generate(c => Nest(c, depth)));

        Assert.Contains("iç", pdf.ExtractText());
        Assert.True(watch.Elapsed < Quickly, $"Took {watch.Elapsed}.");
    }

    [Fact]
    public void A_long_paragraph_in_an_item_as_wide_as_its_content_is_broken_into_lines_a_few_times_only()
    {
        var words = string.Join(' ', Enumerable.Range(0, 30_000).Select(i => $"kelime{i}"));

        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Generate(c => c.Row(row => row.AutoItem().Text(words))));

        Assert.True(pdf.PageCount > 10);
        Assert.True(watch.Elapsed < Quickly, $"Took {watch.Elapsed}.");
    }

    [Theory]
    [InlineData("<p style='margin-left:-1e20px'>uzak</p>")]
    [InlineData("<svg width='100' height='20'><path d='M -1e20 0 L 1e20 10 L 0 10 Z'/></svg>")]
    public void Coordinates_too_large_for_any_page_still_make_a_readable_file(string html)
    {
        var pdf = Inspect(Generate(c => c.Html(html)));

        foreach (var content in pdf.PageContents())
            Assert.DoesNotContain("--", content, StringComparison.Ordinal);
    }

    [Fact]
    public void A_box_of_fixed_height_leaves_out_what_does_not_fit_instead_of_failing_the_document()
    {
        // The rest of the content was asked for on the next page with no room left in the box, which failed
        // the whole document as content that fits on no page.
        var pdf = Inspect(Generate(c => c.Html(
            "<div style='height:20px'>bir<br>iki<br>üç<br>dört</div><p>sonra</p>")));

        Assert.Equal(1, pdf.PageCount);
        Assert.Contains("sonra", pdf.ExtractText());
    }

    [Fact]
    public void A_fluent_box_of_fixed_height_leaves_out_what_does_not_fit()
    {
        var pdf = Inspect(Generate(c => c.Column(col =>
        {
            col.Item().Width(100).Height(20).Text("one two three four five six seven eight nine ten");
            col.Item().Text("after");
        })));

        Assert.Contains("after", pdf.ExtractText());
    }

    [Theory]
    [InlineData("<table><tr><td rowspan='2147483647'>a</td><td>b</td></tr></table>")]
    [InlineData("<table><tr><td colspan='2147483647'>a</td><td>b</td></tr></table>")]
    [InlineData("<table><tr><td colspan='100000000'>a</td></tr></table>")]
    public void Huge_spans_are_held_to_what_html_allows(string html)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var pdf = Inspect(Generate(c => c.Html(html)));

        Assert.Contains("a", pdf.ExtractText());
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 512L * 1024 * 1024);
    }

    [Fact]
    public void A_fluent_row_span_larger_than_the_table_is_held_to_it()
    {
        var pdf = Inspect(Generate(c => c.Table(t =>
        {
            t.ColumnsDefinition(cols =>
            {
                cols.RelativeColumn();
                cols.RelativeColumn();
            });
            t.Cell().RowSpan(int.MaxValue).Text("uzun");
            t.Cell().Text("kısa");
        })));

        Assert.Contains("uzun", pdf.ExtractText());
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(0f)]
    [InlineData(-3f)]
    public void A_font_size_that_is_not_a_positive_number_is_refused(float size)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.FontSize(size));
    }

    [Theory]
    [InlineData(float.NaN, 800f)]
    [InlineData(float.PositiveInfinity, 800f)]
    [InlineData(600f, 0f)]
    public void A_page_size_that_is_not_a_positive_number_is_refused(float width, float height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Document.Create(d => d.Page(p => p.Size(width, height))).GeneratePdf());
    }

    [Fact]
    public void A_margin_that_is_not_a_number_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Document.Create(d => d.Page(p => p.Margin(float.NaN))).GeneratePdf());
    }
}
