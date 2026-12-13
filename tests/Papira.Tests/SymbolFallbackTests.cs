using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// The symbols Papira bundles (<see cref="FontManager.SymbolFontFamily"/>): stars, check marks, triangles,
/// boxes and the other signs templates use that Lato lacks. They are drawn from the bundled font when no
/// font of the text has them, and only then. The positions in markup were read off the page Chrome printed
/// from the same markup with the same two fonts, Lato and the bundled one, named in its font list.
/// </summary>
public partial class SymbolFallbackTests
{
    private const float PageHeight = 841.89f;

    private const string Symbols = "PapiraSymbols-Regular";

    static SymbolFallbackTests() =>
        FontManager.RegisterFont(Path.Combine(AppContext.BaseDirectory, "Fonts", "NotoColorEmoji-subset.ttf"));

    /// <summary>The PostScript names of the fonts a document embeds, without their subset tags.</summary>
    private static string[] EmbeddedFonts(PdfInspector pdf) =>
        [.. SubsetFontRegex().Matches(pdf.Raw).Select(m => m.Groups[1].Value).Distinct().Order()];

    /// <summary>The text read back from the file, its runs joined: a symbol is a run of its own font.</summary>
    private static string Text(PdfInspector pdf) => string.Concat(pdf.TextRuns().Select(run => run.Text));

    [Fact]
    public void Symbols_the_default_font_lacks_are_drawn_from_the_bundled_font_and_read_back()
    {
        const string text = "Rating ★★★★☆ — Trend ▲ 12% ▼ 3% — Done ✓ ✔ ✗ ☎ ✉ ☐ ☑ ⚠ ➜ ⌘ ◆ ■";
        var pdf = Inspect(Generate(c => c.Text(text)));

        Assert.Equal(text, Text(pdf));
        Assert.Equal(["Lato-Regular", Symbols], EmbeddedFonts(pdf));
    }

    [Fact]
    public void Symbols_in_markup_are_drawn_from_the_bundled_font_and_read_back()
    {
        var pdf = Inspect(Generate(c => c.Html("<p>Rating ★★★★☆</p><ul><li>Done ✓</li><li><b>Box ☐</b></li></ul>")));

        var text = Text(pdf);
        Assert.Contains("Rating ★★★★☆", text, StringComparison.Ordinal);
        Assert.Contains("Done ✓", text, StringComparison.Ordinal);
        Assert.Contains("Box ☐", text, StringComparison.Ordinal);
        Assert.Contains(Symbols, EmbeddedFonts(pdf));
    }

    [Fact]
    public void Text_that_needs_no_symbol_does_not_embed_the_bundled_font()
    {
        var pdf = Inspect(Generate(c => c.Text("Papira → € ½ ≤ ①")));

        Assert.Equal(["Lato-Regular"], EmbeddedFonts(pdf));
    }

    [Fact]
    public void A_symbol_in_bold_or_italic_text_is_drawn_from_the_one_face_there_is()
    {
        var pdf = Inspect(Generate(c => c.Column(column =>
        {
            column.Item().Text("Bold ★").Bold();
            column.Item().Text("Italic ★").Italic();
        })));

        Assert.Equal("Bold ★Italic ★", Text(pdf));
        Assert.Equal(["Lato-Bold", "Lato-Italic", Symbols], EmbeddedFonts(pdf));

        // The italic star is slanted to the right, as the italic letters beside it are.
        Assert.Matches(@"\b1 0 0\.2 1 [\d.]+ [\d.]+ Tm", pdf.PageContents()[0]);
    }

    [Fact]
    public void A_registered_font_that_has_a_symbol_draws_it_instead_of_the_bundled_font()
    {
        // Both the registered emoji font and the bundled symbols have the heart; the registered font wins.
        var pdf = Inspect(Generate(c => c.Text("Love ❤")));

        Assert.Equal("Love ❤", Text(pdf));
        Assert.Equal(["Lato-Regular", "NotoColorEmoji"], EmbeddedFonts(pdf));
    }

    [Fact]
    public void A_character_that_is_an_emoji_by_default_is_left_to_an_emoji_font()
    {
        // No font of the tests has the check mark button; the bundled symbols leave it out, as they leave
        // out every character a browser draws as a picture unless told otherwise.
        var pdf = Inspect(Generate(c => c.Text("A✅B")));

        Assert.Equal("AB", Text(pdf));
        Assert.Equal(["Lato-Regular"], EmbeddedFonts(pdf));
    }

    [Fact]
    public void The_bundled_symbols_are_tried_after_every_other_font()
    {
        var candidates = FontManager.FallbackCandidates(TextStyle.Default).ToList();

        // Registered after the bundled symbols were, the emoji font still comes before them.
        Assert.Equal(FontManager.SymbolFontFamily, candidates[^1]);
        Assert.True(candidates.IndexOf("Noto Color Emoji") < candidates.Count - 1);
        Assert.Contains(FontManager.SymbolFontFamily, FontManager.RegisteredFamilies);

        // A style that names them has them where it names them.
        var named = FontManager.FallbackCandidates(TextStyle.Default.FontFamily("Lato", FontManager.SymbolFontFamily)).ToList();
        Assert.Equal(FontManager.SymbolFontFamily, named[0]);
        Assert.Single(named, family => family == FontManager.SymbolFontFamily);
    }

    [Fact]
    public void A_style_that_names_the_bundled_symbols_first_draws_with_them_before_a_registered_font()
    {
        var pdf = Inspect(Generate(c => c.Text("Love ❤").FontFamily("Lato", FontManager.SymbolFontFamily)));

        Assert.Equal(["Lato-Regular", Symbols], EmbeddedFonts(pdf));
    }

    [Fact]
    public void The_same_document_comes_out_the_same_byte_for_byte()
    {
        static byte[] Write() => Generate(c => c.Column(column =>
        {
            column.Item().Text("Rating ★★★★☆ ✓ ▲ ☎");
            column.Item().Html("<p>Box ☐ ☑ <b>⚠</b></p>");
        }));

        Assert.Equal(Write(), Write());
    }

    [Theory]
    [InlineData(PdfStandard.PdfA2u)]
    [InlineData(PdfStandard.PdfA3u)]
    public void Symbols_are_embedded_and_read_back_in_an_archival_document(PdfStandard standard)
    {
        var pdf = Inspect(Document.Create(d => d.Page(p => p.Content().Text("Rating ★★★★☆ ✓")))
            .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
            .WithSettings(new DocumentSettings { Standard = standard })
            .GeneratePdf());

        Assert.Equal("Rating ★★★★☆ ✓", Text(pdf));
        Assert.Contains(Symbols, EmbeddedFonts(pdf));

        // Every glyph of the bundled font says which character it is: the stars and the check mark.
        var maps = string.Concat(pdf.Streams().Where(s => s.Contains("beginbfchar", StringComparison.Ordinal)));
        Assert.Contains("<2605>", maps, StringComparison.Ordinal);
        Assert.Contains("<2606>", maps, StringComparison.Ordinal);
        Assert.Contains("<2713>", maps, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_with_a_symbol_on_it_is_as_tall_as_chrome_makes_it()
    {
        // A line of the normal height grows by what the bundled font asks for beyond Lato, as Chrome's
        // lines grow for the fonts used on them; a line of a set height does not. A table cell holds
        // them as well.
        var pdf = Print("<!DOCTYPE html><html><head><style>@page{size:A4}body{font-family:Lato;font-size:16px}</style></head><body>" +
            "<p>Rating ★★★★☆ (4.0)</p><p>Plain line</p>" +
            "<p style=\"line-height:1.5\">Trend ▲ 12% ▼ 3%</p><p style=\"line-height:1.5\">Plain set height</p>" +
            "<table style=\"border-collapse:collapse\"><tr><td>Done ✓</td><td>Box ☐</td></tr></table><p>After</p></body></html>");

        float Baseline(string text) => PageHeight - Place(pdf, 0, text).Y;

        Assert.Equal(52.5f, Baseline("Rating"), 2);
        Assert.Equal(80.25f, Baseline("Plain line"), 2);
        Assert.Equal(108f, Baseline("Trend"), 2);
        Assert.Equal(138f, Baseline("Plain set height"), 2);
        Assert.Equal(168f, Baseline("Done"), 2);
        Assert.Equal(196.5f, Baseline("After"), 2);

        // The symbols are as wide as Chrome draws them: the second cell starts where Chrome starts it.
        Assert.Equal(77.9f, Place(pdf, 0, "Box").X, 1);
    }

    [GeneratedRegex(@"/FontName/[A-Z]{6}\+([^/\s<>]+)")]
    private static partial Regex SubsetFontRegex();
}
