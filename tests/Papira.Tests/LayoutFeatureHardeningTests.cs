using System.Diagnostics;
using System.Text;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Grids, flexible boxes, counters and lists written to make the layout spend its time or its memory: a
/// grid of ten thousand items, tracks repeated a hundred thousand times, items spanning lines that do not
/// exist, nesting as deep as the parser allows. Each must finish quickly and draw what it can.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class LayoutFeatureHardeningTests
{
    /// <summary>Generous enough for a slow build machine, yet far below what an unbounded layout would take.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static PdfInspector Quickly(string html)
    {
        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Generate(c => c.Html(html)));
        watch.Stop();
        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
        return pdf;
    }

    [Fact]
    public void A_grid_of_ten_thousand_items_is_laid_out_quickly()
    {
        var items = string.Concat(Enumerable.Range(0, 10_000).Select(i => $"<div>i{i}</div>"));
        var pdf = Quickly($"<div style='display:grid;grid-template-columns:repeat(4,1fr)'>{items}</div>");

        Assert.Contains("i9999", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_flexible_box_of_ten_thousand_items_is_laid_out_quickly()
    {
        var items = string.Concat(Enumerable.Range(0, 10_000).Select(i => $"<div style='width:100px'>i{i}</div>"));
        var pdf = Quickly($"<div style='display:flex;flex-wrap:wrap'>{items}</div>");

        Assert.Contains("i9999", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("repeat(100000, 10px)")]
    [InlineData("repeat(auto-fill, 0px)")]
    [InlineData("repeat(auto-fill, minmax(0, 0.001px))")]
    [InlineData("repeat(100000, [a] 1fr [b] auto)")]
    [InlineData("repeat(1000, repeat(1000, 1px))")]
    public void Tracks_repeated_without_end_are_held_to_a_number_a_page_can_hold(string columns)
    {
        var pdf = Quickly($"<div style='display:grid;grid-template-columns:{columns}'><div>bir</div><div>iki</div></div>");

        // A track too narrow for a word breaks it letter by letter; every letter is still drawn.
        Assert.Contains("biriki", string.Concat(pdf.ExtractText().Where(c => !char.IsWhiteSpace(c))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("grid-column:span 100000")]
    [InlineData("grid-column:99999 / -99999")]
    [InlineData("grid-row:-100000;grid-column:100000")]
    [InlineData("grid-area:1 / 1 / span 2147483647 / span 2147483647")]
    [InlineData("grid-column:nowhere 50000 / span nowhere 50000")]
    public void An_item_placed_far_past_the_grid_is_placed_at_its_edge(string placement)
    {
        var pdf = Quickly($"<div style='display:grid'><div style='{placement}'>uzak</div><div>yakin</div></div>");

        Assert.Contains("uzak", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("yakin", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Named_areas_of_a_thousand_rows_and_columns_are_held_to_the_limit()
    {
        var row = "\"" + string.Join(' ', Enumerable.Range(0, 1200).Select(i => $"a{i}")) + "\"";
        var areas = string.Join(' ', Enumerable.Repeat(row, 1200));
        var pdf = Quickly($"<div style='display:grid;grid-template-areas:{areas}'><div style='grid-area:a1199'>son</div></div>");

        Assert.NotNull(pdf);
    }

    [Theory]
    [InlineData("display:grid")]
    [InlineData("display:flex")]
    [InlineData("display:flex;flex-direction:column")]
    [InlineData("display:contents")]
    [InlineData("display:grid;grid-template-columns:min-content auto 1fr")]
    [InlineData("display:flex;width:max-content")]
    [InlineData("width:fit-content")]
    [InlineData("display:inline-flex")]
    public void Layouts_nested_as_deep_as_the_markup_may_go_finish(string style)
    {
        var markup = new StringBuilder();
        for (var i = 0; i < 60; i++)
            markup.Append(System.Globalization.CultureInfo.InvariantCulture, $"<div style='{style}'>");

        markup.Append("ic");
        for (var i = 0; i < 60; i++)
            markup.Append("</div>");

        var pdf = Quickly(markup.ToString());

        Assert.Contains("ic", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("display:flex")]
    [InlineData("display:grid")]
    [InlineData("display:grid;align-items:baseline")]
    [InlineData("display:inline-grid;align-items:baseline")]
    [InlineData("display:inline-flex;align-items:baseline")]
    [InlineData("display:inline-block")]
    [InlineData("display:table")]
    [InlineData("display:list-item")]
    [InlineData("border:1px solid")]
    [InlineData("float:left")]
    [InlineData("width:fit-content")]
    [InlineData("width:min-content")]
    [InlineData("padding:1px")]
    public void Markup_nested_as_deep_as_it_may_go_is_laid_out_on_a_small_stack(string style)
    {
        // A stack that overflows ends the process. A thread of the pool on macOS has half a megabyte; this
        // one has a quarter of that, and the markup still comes out. Laying it out goes deeper than reading
        // it, and goes deeper still where the frames of a call are larger, as they are on Windows.
        var markup = string.Concat(Enumerable.Repeat($"<div style='{style}'>", 60)) + "ic" + string.Concat(Enumerable.Repeat("</div>", 60));
        PdfInspector? pdf = null;
        var thread = new Thread(() => pdf = Inspect(Generate(c => c.Html(markup))), 128 * 1024);
        thread.Start();
        thread.Join();

        Assert.NotNull(pdf);
        Assert.Contains("ic", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Markup_laid_out_on_a_stack_of_its_own_keeps_the_size_of_a_rem()
    {
        // Past some depth the layout carries on on a thread of its own; what a rem is goes there with it.
        var markup = "<html><head><style>html{font-size:20px}</style></head><body>" +
            string.Concat(Enumerable.Repeat("<div>", 60)) + "<div style='padding-left:2rem'>ic</div>" +
            string.Concat(Enumerable.Repeat("</div>", 60)) + "</body></html>";
        float Indent(int stack)
        {
            PdfInspector? pdf = null;
            var thread = new Thread(() => pdf = Inspect(Generate(c => c.Html(markup))), stack);
            thread.Start();
            thread.Join();
            return pdf!.TextRuns().Single(run => run.Text.Contains("ic", StringComparison.Ordinal)).X;
        }

        Assert.Equal(Indent(64 * 1024 * 1024), Indent(256 * 1024), 2);
    }

    [Fact]
    public void Counters_nested_and_named_without_end_stay_within_bounds()
    {
        var names = string.Join(' ', Enumerable.Range(0, 5000).Select(i => $"c{i} 99999999999"));
        var markup = new StringBuilder($"<style>ol{{padding:0;counter-reset:{names}}}li::before{{content:counters(list-item, '.') ' ' counter(c1, lower-roman)}}</style>");
        for (var i = 0; i < 30; i++)
            markup.Append("<ol><li>");

        markup.Append("ic");
        var pdf = Quickly(markup.ToString());

        Assert.Contains("ic", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Numbers_past_what_a_counter_style_can_write_fall_back_to_digits()
    {
        var pdf = Quickly(
            "<ol start='2147483647' style='list-style-type:upper-roman'><li>a</li><li>b</li></ol>" +
            "<ol start='-5' style='list-style-type:lower-alpha'><li>c</li></ol>");

        var text = pdf.ExtractText();
        Assert.Contains("2147483647.", text, StringComparison.Ordinal);
        Assert.Contains("-5.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_of_ten_thousand_items_is_laid_out_quickly()
    {
        var items = string.Concat(Enumerable.Range(0, 10_000).Select(i => $"<li>m{i}</li>"));
        var pdf = Quickly($"<ol>{items}</ol>");

        Assert.Contains("10000.", pdf.ExtractText(), StringComparison.Ordinal);
    }
}
