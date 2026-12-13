using System.Text;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// PDF/A-2u and PDF/A-3u: the archive standards that also promise every glyph reads back as Unicode.
/// Papira's samples, a page of every script it shapes and the colour glyph fonts of the tests passed
/// veraPDF at both levels; these tests guard what the promise rests on.
/// </summary>
public class PdfAUnicodeTests
{
    private const string Layers = "Papira Test Color";
    private const string LayeredGlyph = "\uE000";

    static PdfAUnicodeTests() => FontManager.RegisterFont(Path.Combine(AppContext.BaseDirectory, "Fonts", "PapiraTestColor.ttf"));

    private static byte[] Generate(Action<IContainer> content, PdfStandard standard) =>
        Document.Create(d => d.Page(p => content(p.Content())))
            .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
            .WithSettings(new DocumentSettings { Standard = standard })
            .GeneratePdf();

    [Theory]
    [InlineData(PdfStandard.PdfA2u, 2)]
    [InlineData(PdfStandard.PdfA3u, 3)]
    public void The_file_declares_the_unicode_level(PdfStandard standard, int part)
    {
        var pdf = Inspect(Generate(c => c.Text("Arşiv"), standard));
        var xmp = Assert.Single(pdf.Streams(), s => s.Contains("<x:xmpmeta"));

        Assert.Contains($"<pdfaid:part>{part}</pdfaid:part>", xmp);
        Assert.Contains("<pdfaid:conformance>U</pdfaid:conformance>", xmp);
        Assert.Contains("/Type/OutputIntent/S/GTS_PDFA1", pdf.Raw);
    }

    [Fact]
    public void Pdf_a_2u_turns_attachments_away_and_names_the_level_that_takes_them()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Document.Create(d => d.Page(p => p.Content().Text("x")))
            .WithAttachment("data.xml", [1])
            .WithSettings(new DocumentSettings { Standard = PdfStandard.PdfA2u })
            .GeneratePdf());

        Assert.Contains("PdfA3u", exception.Message);
    }

    [Fact]
    public void Pdf_a_3u_carries_attachments()
    {
        var pdf = Inspect(Document.Create(d => d.Page(p => p.Content().Text("x")))
            .WithAttachment(new DocumentAttachment("data.xml", [1]) { MediaType = "text/xml", Relationship = AttachmentRelationship.Data })
            .WithSettings(new DocumentSettings { Standard = PdfStandard.PdfA3u })
            .GeneratePdf());

        Assert.Contains("/AFRelationship/Data", pdf.Raw);
    }

    [Fact]
    public void Every_layer_of_a_colour_glyph_reads_back_as_its_character()
    {
        var plain = Inspect(Generate(c => c.Text(LayeredGlyph).FontFamily(Layers), PdfStandard.PdfA3b));
        var unicode = Inspect(Generate(c => c.Text(LayeredGlyph).FontFamily(Layers), PdfStandard.PdfA3u));

        // The glyph and its two layers: only the glyph has a character where nothing more was promised.
        Assert.Equal(1, MappingsTo(plain, "E000"));
        Assert.Equal(3, MappingsTo(unicode, "E000"));

        // The whole says it stands for the character once, so it is not read once a layer.
        Assert.Contains("/Span<</ActualText<FEFFE000>>>BDC", unicode.PageContents()[0]);
        Assert.Equal(LayeredGlyph, unicode.ExtractText().Trim());
    }

    [Fact]
    public void A_colour_glyph_is_not_wrapped_where_nothing_more_was_promised()
    {
        var pdf = Inspect(Generate(c => c.Text(LayeredGlyph).FontFamily(Layers), PdfStandard.PdfA2b));

        Assert.DoesNotContain("/ActualText", pdf.PageContents()[0]);
    }

    private static int MappingsTo(PdfInspector pdf, string unicode) =>
        pdf.Streams().Where(s => s.Contains("beginbfchar")).Sum(s => Regex.Count(s, $@"<[0-9A-F]{{4}}><{unicode}>"));
}
