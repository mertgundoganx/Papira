using System.Diagnostics;
using System.Text;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Floats and columns written to make the layout spend its time: thousands of floats, floats and columns
/// nested as deep as markup goes, columns inside columns, and values no style sheet should hold. They
/// must finish quickly and draw what they can.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class FloatHardeningTests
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

    /// <summary>What was drawn, without the line breaks that columns a letter wide put between its letters.</summary>
    private static string Drawn(PdfInspector pdf) => string.Concat(pdf.ExtractText().Where(c => !char.IsWhiteSpace(c)));

    /// <summary>The parser refuses markup nested deeper than 64 elements; the nesting tests stay just inside that.</summary>
    private const int Deep = 60;

    private static string Nest(string open, string close, string inside, int depth) =>
        Repeat(open, depth) + inside + Repeat(close, depth);

    [Fact]
    public void Thousands_of_floats_with_text_between_them_are_laid_out()
    {
        var pdf = Quickly(Repeat("<div style='float:left;width:30px;height:20px'>f</div>word ", 5000));

        Assert.True(pdf.PageCount >= 1);
        Assert.Contains("word", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Thousands_of_floats_that_each_clear_the_one_before_run_over_pages()
    {
        var pdf = Quickly(Repeat("<div style='float:right;clear:right;width:50px;height:20px;background:#ccc'></div>", 3000) + "<p>end</p>");

        Assert.True(pdf.PageCount > 10);
    }

    [Fact]
    public void Floats_nested_as_deep_as_markup_goes_are_laid_out()
    {
        var pdf = Quickly(Nest("<div style='float:left;padding:1px'>", "</div>", "deepest", Deep) + "<p>after</p>");

        Assert.Contains("deepest", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("after", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Floats_written_in_text_nested_as_deep_as_markup_goes_are_laid_out()
    {
        var pdf = Quickly("<p>" + Nest("text <span style='float:right'>", "</span>", "inner", Deep) + "</p>");

        Assert.Contains("inner", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Columns_nested_inside_columns_are_laid_out()
    {
        var pdf = Quickly(Nest("<div style='columns:3'>", "</div>", Repeat("<p>column text</p>", 200), Deep));

        Assert.Contains("columntext", Drawn(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Floats_and_columns_inside_one_another_are_laid_out()
    {
        var inside = Repeat("<div style='float:left;width:40%'>floated text in a column</div><p>words beside the float</p>", 20);
        var pdf = Quickly(Nest("<div style='columns:2'><div style='float:right;width:60%'>", "</div></div>", inside, 6));

        Assert.Contains("words", Drawn(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Columns_running_over_many_pages_stay_cheap()
    {
        var pdf = Quickly("<div style='columns:4;column-rule:1px solid'>" + Repeat("<p>A paragraph of words that runs over a line or two in a narrow column.</p>", 4000) + "</div>");

        Assert.True(pdf.PageCount > 20);
    }

    [Fact]
    public void Floats_in_every_cell_of_a_long_table_are_laid_out()
    {
        var pdf = Quickly("<table>" + Repeat("<tr><td><div style='float:left;width:20px;height:20px;background:red'></div>cell</td><td>b</td></tr>", 1000) + "</table>");

        Assert.True(pdf.PageCount > 5);
    }

    [Theory]
    [InlineData("column-count:2147483647")]
    [InlineData("column-count:-5;column-width:-10px")]
    [InlineData("column-width:0.0001px")]
    [InlineData("columns:1000;column-gap:1e30px")]
    [InlineData("column-count:3;column-gap:-20px;column-rule:1e30px solid red")]
    [InlineData("column-count:2;column-fill:auto;height:30px")]
    public void Columns_with_absurd_values_still_draw_their_text(string style)
    {
        var pdf = Quickly($"<div style='{style}'>" + Repeat("<div>some text</div>", 50) + "</div>");

        Assert.Contains("sometext", Drawn(pdf), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("float:left;width:-5px")]
    [InlineData("float:right;width:1e30px")]
    [InlineData("float:left;height:100000px")]
    [InlineData("float:left;margin:-1000px")]
    [InlineData("float:right;margin-left:1e20px")]
    [InlineData("float:left;width:200%;clear:both")]
    public void Floats_with_absurd_sizes_do_not_stop_the_document(string style)
    {
        var pdf = Quickly($"<p>before</p><div style='{style}'>float</div><p>after</p>");

        Assert.Contains("after", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_after_a_float_taller_than_every_page_is_drawn()
    {
        var pdf = Quickly("<div style='float:left;width:100px'>" + Repeat("line<br>", 300) + "</div><p style='clear:both'>after</p>");

        Assert.Contains("after", pdf.ExtractText(), StringComparison.Ordinal);
    }
}
