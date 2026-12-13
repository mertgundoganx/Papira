using System.Diagnostics;
using System.Text;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Markup written to make Papira read the same thing again and again or lay the same thing out again and
/// again: sheets that import themselves thousands of times, paths of thousands of folders, one large file
/// named by thousands of font sources, grids packed densely and columns inside columns inside columns.
/// Each must finish quickly, and what can be drawn is drawn.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public sealed class MarkupResourceHardeningTests : IDisposable
{
    /// <summary>Generous enough for a slow build machine, yet far below what the work took unbounded.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-resources-");

    public void Dispose() => _folder.Delete(recursive: true);

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_folder.FullName, name), text);

    private PdfInspector Quickly(string html, bool inFolder = true, TimeSpan? limit = null)
    {
        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Generate(c => c.Html(html, o =>
        {
            if (inFolder)
                o.BaseDirectory(_folder.FullName);
        })));
        watch.Stop();
        Assert.True(watch.Elapsed < (limit ?? Limit), $"took {watch.Elapsed.TotalSeconds:0.0} s");
        return pdf;
    }

    [Fact]
    public void A_sheet_that_imports_itself_thousands_of_times_is_read_once()
    {
        // 8,000 imports of itself: every one was read from the disk and kept, some 3 GB in all.
        Write("a.css", string.Concat(Enumerable.Repeat("@import \"a.css\";\n", 8000)) + ".x { color: #ff0000 }");

        var before = GC.GetAllocatedBytesForCurrentThread();
        var red = CssPages.Red(Quickly("""<link rel="stylesheet" href="a.css"><span class="x">red</span>"""));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(["red"], red);
        Assert.True(allocated < 256L << 20, $"allocated {allocated:N0} bytes");
    }

    [Fact]
    public void Two_sheets_that_import_each_other_thousands_of_times_are_read_quickly()
    {
        // Each import of y read y again, and each of y's imports of x was read before it was found to be a
        // circle: sixteen million reads.
        Write("x.css", string.Concat(Enumerable.Repeat("@import \"y.css\";\n", 4000)) + ".x { color: #ff0000 }");
        Write("y.css", string.Concat(Enumerable.Repeat("@import \"x.css\";\n", 4000)) + ".y { color: #ff0000 }");

        var red = CssPages.Red(Quickly("""<link rel="stylesheet" href="x.css"><span class="x">ex</span> <span class="y">why</span>"""));

        Assert.Equal(["ex", "why"], red.Order());
    }

    [Fact]
    public void Imports_that_lead_nowhere_count_towards_how_many_a_document_may_try()
    {
        // 300 imports of sheets that are not there, then one that is: the 256 a document may try are spent
        // before it is reached.
        Write("real.css", ".r { color: #ff0000 }");
        var imports = string.Concat(Enumerable.Range(0, 300).Select(i => $"@import \"missing{i}.css\";\n"));

        var red = CssPages.Red(Quickly($"""<style>{imports}@import "real.css";</style><span class="r">real</span>"""));

        Assert.Empty(red);
    }

    [Fact]
    public void A_path_of_more_names_than_a_real_one_has_names_nothing()
    {
        // The same picture 10 folders down and 70 folders down: the first is drawn, the second is not even
        // looked for, as a path of thousands of names is not.
        var deep = Path.Combine([_folder.FullName, .. Enumerable.Repeat("a", 70)]);
        Directory.CreateDirectory(deep);
        var png = RemoteFetchIsolationTests.Png();
        File.WriteAllBytes(Path.Combine(deep, "bg.png"), png);
        File.WriteAllBytes(Path.Combine([_folder.FullName, .. Enumerable.Repeat("a", 10), "bg.png"]), png);

        var shallow = Quickly($"""<img src="{string.Concat(Enumerable.Repeat("a/", 10))}bg.png">""");
        var tooDeep = Quickly($"""<img src="{string.Concat(Enumerable.Repeat("a/", 70))}bg.png">""");
        var thousands = Quickly(string.Concat(Enumerable.Range(0, 200).Select(i => $"""<img src="{string.Concat(Enumerable.Repeat("b/", 5000))}{i}.png">""")));

        Assert.Contains("/Subtype/Image", shallow.Raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/Subtype/Image", tooDeep.Raw, StringComparison.Ordinal);
        Assert.DoesNotContain("/Subtype/Image", thousands.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_large_file_named_by_thousands_of_font_sources_is_read_once()
    {
        // 4 MB that is no font, named 32 times by each of 256 rules: it was read from the disk 8,192 times.
        File.WriteAllBytes(Path.Combine(_folder.FullName, "big.bin"), new byte[4 << 20]);
        var sources = string.Join(", ", Enumerable.Repeat("url(big.bin)", 32));
        var css = string.Concat(Enumerable.Range(0, 256).Select(i => $"@font-face {{ font-family: F{i}; src: {sources} }}\n"));
        var families = string.Join(", ", Enumerable.Range(0, 256).Select(i => $"F{i}"));

        var pdf = Quickly($"<style>{css} p {{ font-family: {families} }}</style><p>Fallback</p>");

        Assert.Contains("Fallback", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_densely_packed_grid_of_items_of_many_spans_is_placed_quickly()
    {
        // Packed densely, every item searched the grid from its first cell: twelve thousand items took more
        // than a minute.
        var items = new StringBuilder();
        for (var k = 0; k < 12_000; k++)
            items.Append(System.Globalization.CultureInfo.InvariantCulture, $"<i style=\"grid-column: span {1 + (k * 37) % 999}; grid-row: span {1 + (k * 13) % 50}\">x</i>");

        var pdf = Quickly($"<div style=\"display: grid; grid-auto-flow: dense; grid-template-columns: repeat(1000, 1px)\">{items}</div>", inFolder: false);

        Assert.Contains("x", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Grids_inside_grids_lined_up_on_their_text_are_laid_out_quickly()
    {
        // Each grid asked the one inside it for its baseline twice, so sixty of them took twice as long as
        // fifty-nine: thirty were already past a minute.
        var markup = string.Concat(Enumerable.Repeat("<div style='display:grid;align-items:baseline'>", 60)) + "ic" +
            string.Concat(Enumerable.Repeat("</div>", 60));

        var pdf = Quickly(markup, inFolder: false);

        Assert.Contains("ic", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Columns_inside_columns_inside_columns_of_a_long_document_are_laid_out_quickly()
    {
        // Every height the outer boxes tried laid the inner ones out again, with all their earlier columns:
        // six thousand paragraphs three boxes deep took close to a minute. Laid out once, they still take a
        // few seconds, more than twice that on a shared build machine, so the bound is a wider one that only
        // laying them out again and again goes past.
        var paragraphs = string.Concat(Enumerable.Repeat("<p>text text text</p>", 6000));

        var pdf = Quickly($"<style>div {{ columns: 8; column-gap: 1px }}</style><div><div><div>{paragraphs}</div></div></div>", inFolder: false,
            limit: TimeSpan.FromSeconds(30));

        // The innermost columns are a point wide, so the words are broken letter by letter.
        Assert.Contains("t", pdf.ExtractText(), StringComparison.Ordinal);
    }
}
