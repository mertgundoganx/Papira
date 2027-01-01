using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// The families of a <c>font-family</c> list are tried in the order they are written, as a browser tries
/// them, and the default font is used only where none of them is found.
/// </summary>
public class FontFamilyListTests
{
    private const string Brand = "SourceSans3-Regular";

    private static byte[] BrandFont => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "SourceSans3-subset.woff2"));

    private static bool Uses(PdfInspector pdf, string font) => pdf.Raw.Contains($"+{font}", StringComparison.Ordinal);

    private static PdfInspector Set(string families, string text = "Hamburgefonstiv") =>
        Print($"<p style=\"font-family: {families}\">{text}</p>", options => options.Font("Brand", BrandFont));

    [Theory]
    [InlineData("Brand")]
    [InlineData("No Such Font, Brand")]
    [InlineData("'No Such Font', 'Nor This One', 'Brand', sans-serif")]
    [InlineData("sans-serif, Brand")]
    public void The_first_family_that_is_found_sets_the_text(string families)
    {
        var pdf = Set(families);

        Assert.True(Uses(pdf, Brand));
        Assert.False(Uses(pdf, "Lato-Regular"));
    }

    [Theory]
    [InlineData("Lato, Brand")]
    [InlineData("No Such Font, Lato, Brand")]
    [InlineData("No Such Font, Nor This One")]
    [InlineData("No Such Font, sans-serif, Brand")]
    public void A_family_after_the_one_that_is_found_is_not_used(string families)
    {
        var pdf = Set(families);

        Assert.True(Uses(pdf, "Lato-Regular"));
        Assert.False(Uses(pdf, Brand));
    }

    [Fact]
    public void A_font_face_named_later_in_a_list_is_read()
    {
        var data = Convert.ToBase64String(BrandFont);
        var pdf = Print(
            $"<style>@font-face {{ font-family: Web; src: url('data:font/woff2;base64,{data}') }} body {{ font: 12px 'No Such Font', Web, serif }}</style><p>Hamburgefonstiv</p>");

        Assert.True(Uses(pdf, Brand));
    }

    [Fact]
    public void A_list_is_inherited_whole_and_replaced_whole()
    {
        var inherited = Print("<div style=\"font-family: No Such Font, Brand\"><p>Ham</p></div>", o => o.Font("Brand", BrandFont));
        Assert.True(Uses(inherited, Brand));

        // The list of the element inside takes the place of the one around it rather than adding to it.
        var replaced = Print("<div style=\"font-family: No Such Font, Brand\"><p style=\"font-family: Nor This One\">Ham</p></div>", o => o.Font("Brand", BrandFont));
        Assert.False(Uses(replaced, Brand));
    }

    [Fact]
    public void Characters_the_first_family_lacks_are_taken_from_the_next()
    {
        var arabic = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "NotoSansArabic-subset.ttf"));
        var pdf = Print("<p style=\"font-family: Lato, Letters\">A \u0645\u0631\u062D\u0628\u0627</p>", options => options.Font("Letters", arabic));

        Assert.True(Uses(pdf, "Lato-Regular"));
        Assert.True(Uses(pdf, "NotoSansArabic"));
    }

    [Fact]
    public void A_list_in_a_drawing_is_tried_in_order()
    {
        // A drawing sees the registered fonts only. This one holds 漢 and 字 and is registered by other tests too.
        FontManager.RegisterFont(Path.Combine(AppContext.BaseDirectory, "Fonts", "PapiraTestFallback.ttf"));
        var svg = SvgImage.FromString("<svg viewBox='0 0 100 20'><text y='15' font-family='No Such Font, Papira Test Fallback, serif'>漢</text></svg>");
        var pdf = Inspect(Generate(c => c.Svg(svg)));

        Assert.True(Uses(pdf, "PapiraTestFallback"));
    }
}
