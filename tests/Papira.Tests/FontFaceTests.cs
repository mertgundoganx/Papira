using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// The fonts the <c>@font-face</c> rules of the markup declare: read from a file beside it, from a data URI
/// or from a font Papira already knows, chosen by family, weight and style as a browser chooses them.
/// Text set in Source Sans 3 this way was compared with what Chrome prints: the same widths and baselines.
/// </summary>
public sealed class FontFaceTests : IDisposable
{
    private const string Words = "Hamburgefonstiv";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-fontface-");

    public FontFaceTests()
    {
        foreach (var file in (string[])["SourceSans3-subset.woff2", "LatoBold-hinted.woff2"])
            File.Copy(FontFile(file), Path.Combine(_folder.FullName, file));
    }

    public void Dispose() => _folder.Delete(recursive: true);

    private static string FontFile(string file) => Path.Combine(AppContext.BaseDirectory, "Fonts", file);

    private PdfInspector Fonts(string css, string body = $"<p>{Words}</p>", Action<HtmlOptions>? options = null) =>
        Print($"<style>{css} body {{ font-family: Brand, serif }}</style>{body}", o =>
        {
            o.BaseDirectory(_folder.FullName);
            options?.Invoke(o);
        });

    private static bool Uses(PdfInspector pdf, string font) => pdf.Raw.Contains($"+{font}", StringComparison.Ordinal);

    [Fact]
    public void A_font_beside_the_markup_sets_its_text()
    {
        var pdf = Fonts("@font-face { font-family: Brand; src: url(SourceSans3-subset.woff2) format('woff2') }");

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
        Assert.Contains(Words, pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_font_may_be_written_into_the_markup_as_a_data_URI()
    {
        var data = Convert.ToBase64String(File.ReadAllBytes(FontFile("SourceSans3-subset.woff2")));
        var pdf = Fonts($"@font-face {{ font-family: 'Brand'; src: url('data:font/woff2;base64,{data}') }}");

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void A_source_that_cannot_be_had_gives_way_to_the_next()
    {
        var pdf = Fonts(
            "@font-face { font-family: Brand; src: url(missing.woff2) format('woff2'), local('No Such Font'), " +
            "url(SourceSans3-subset.woff2) format('woff2') }");

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Theory]
    [InlineData("svg")]
    [InlineData("embedded-opentype")]
    [InlineData("nonsense")]
    public void A_source_in_a_format_Papira_does_not_read_is_not_fetched(string format)
    {
        // The file is a font Papira reads; the hint says otherwise, and a browser trusts the hint.
        var pdf = Fonts($"@font-face {{ font-family: Brand; src: url(SourceSans3-subset.woff2) format('{format}') }}");

        Assert.False(Uses(pdf, "SourceSans3-Regular"));
        Assert.Contains(Words, pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("woff2")]
    [InlineData("woff2-variations")]
    [InlineData("truetype")]
    [InlineData("opentype")]
    public void A_source_in_a_format_Papira_reads_is_used(string format)
    {
        var pdf = Fonts($"@font-face {{ font-family: Brand; src: url(SourceSans3-subset.woff2) format('{format}') }}");

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void A_local_source_names_a_font_given_in_the_options()
    {
        var pdf = Fonts(
            "@font-face { font-family: Brand; src: local('Corporate Sans') }",
            options: o => o.Font("Corporate Sans", File.ReadAllBytes(FontFile("SourceSans3-subset.woff2"))));

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void A_family_without_a_font_falls_back_to_the_next_one_named()
    {
        var pdf = Fonts("@font-face { font-family: Brand; src: url(missing.woff2) }");

        Assert.False(Uses(pdf, "SourceSans3-Regular"));
        Assert.Contains(Words, pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_weight_takes_the_face_declared_for_it()
    {
        const string css =
            "@font-face { font-family: Brand; src: url(LatoBold-hinted.woff2); font-weight: normal } " +
            "@font-face { font-family: Brand; src: url(SourceSans3-subset.woff2); font-weight: 600 900 }";

        var bold = Fonts(css, $"<p><b>{Words}</b></p>");
        var heavy = Fonts(css, $"<p style='font-weight:800'>{Words}</p>");
        var regular = Fonts(css);

        Assert.True(Uses(bold, "SourceSans3-Regular"), "bold falls inside the range 600 to 900");
        Assert.True(Uses(heavy, "SourceSans3-Regular"), "800 falls inside the range 600 to 900");
        Assert.False(Uses(regular, "SourceSans3-Regular"), "regular text takes the face declared normal");
    }

    [Fact]
    public void An_italic_face_sets_only_the_italic_text()
    {
        const string css =
            "@font-face { font-family: Brand; src: url(LatoBold-hinted.woff2) } " +
            "@font-face { font-family: Brand; src: url(SourceSans3-subset.woff2); font-style: italic }";

        Assert.True(Uses(Fonts(css, $"<p><i>{Words}</i></p>"), "SourceSans3-Regular"));
        Assert.False(Uses(Fonts(css), "SourceSans3-Regular"));
    }

    [Fact]
    public void A_later_rule_for_the_same_face_wins()
    {
        var pdf = Fonts(
            "@font-face { font-family: Brand; src: url(LatoBold-hinted.woff2) } " +
            "@font-face { font-family: Brand; src: url(SourceSans3-subset.woff2) }");

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void Margin_boxes_are_set_in_the_fonts_of_the_markup_too()
    {
        var pdf = Fonts(
            "@font-face { font-family: Brand; src: url(SourceSans3-subset.woff2) } " +
            $"@page {{ @top-center {{ content: '{Words}'; font-family: Brand }} }}",
            "<p style='font-family:serif'>x</p>");

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void Markup_in_a_container_takes_the_fonts_it_declares()
    {
        var pdf = Inspect(Generate(c => c.Html(
            $"<style>@font-face {{ font-family: Brand; src: url(SourceSans3-subset.woff2) }}</style><p style='font-family:Brand'>{Words}</p>",
            o => o.BaseDirectory(_folder.FullName))));

        Assert.True(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void A_font_outside_the_folder_of_the_markup_is_not_read()
    {
        var outside = _folder.CreateSubdirectory("outside");
        var inside = _folder.CreateSubdirectory("inside");
        File.Copy(FontFile("SourceSans3-subset.woff2"), Path.Combine(outside.FullName, "font.woff2"));

        var pdf = Print(
            $"<style>@font-face {{ font-family: Brand; src: url(../outside/font.woff2) }}</style><p style='font-family:Brand'>{Words}</p>",
            o => o.BaseDirectory(inside.FullName));

        Assert.False(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void A_font_on_the_network_is_not_fetched_unless_allowed()
    {
        var pdf = Fonts("@font-face { font-family: Brand; src: url(http://127.0.0.1:9/font.woff2) }");

        Assert.False(Uses(pdf, "SourceSans3-Regular"));
    }

    [Fact]
    public void A_rule_without_a_family_or_a_source_is_ignored()
    {
        var pdf = Fonts(
            "@font-face { src: url(SourceSans3-subset.woff2) } @font-face { font-family: Brand } " +
            "@font-face { font-family: Brand; src: } @font-face { font-family: Brand; src: url() }");

        Assert.False(Uses(pdf, "SourceSans3-Regular"));
        Assert.Contains(Words, pdf.ExtractText(), StringComparison.Ordinal);
    }
}
