using System.Text.RegularExpressions;
using Papira.Fonts;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Fonts that belong to one document (<see cref="Document.WithFont(byte[])"/>) or to one piece of markup
/// (<see cref="HtmlOptions.Font(string, byte[])"/>) rather than to the whole process. Text looks its family up
/// in the markup's fonts, then in the document's, then among the registered ones; no other document sees
/// them. The two fonts used tell themselves apart in the file by their PostScript names: Source Sans 3 and
/// a subset of Lato Bold.
/// </summary>
public class DocumentFontTests
{
    private static byte[] FontFile(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", file));

    private static byte[] SourceSans => FontFile("SourceSans3-subset.otf");

    private static byte[] LatoBold => FontFile("LatoBold-hinted.woff2");

    private static byte[] Write(Action<IContainer> content, Action<Document>? configure = null)
    {
        var document = Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.A4).Margin(40);
            content(p.Content());
        }));
        configure?.Invoke(document);
        return document.WithMetadata(new DocumentMetadata { CreationDate = CreationDate }).GeneratePdf();
    }

    /// <summary>The PostScript names of the fonts a document embeds, without their subset tags.</summary>
    private static string[] EmbeddedFonts(byte[] pdf) =>
        [.. Regex.Matches(Inspect(pdf).Raw, @"/FontDescriptor/FontName/[A-Z]{6}\+([^/\s<>]+)").Select(m => m.Groups[1].Value).Order()];

    [Fact]
    public void A_font_given_to_a_document_is_found_before_a_registered_one_and_by_no_other_document()
    {
        const string family = "Papira Scoped Brand";
        FontManager.RegisterFontWithCustomName(family, SourceSans);

        var own = Write(c => c.Text("Papira").FontFamily(family), d => d.WithFont(family, LatoBold));
        var other = Write(c => c.Text("Papira").FontFamily(family));

        Assert.Equal(["Lato-Bold"], EmbeddedFonts(own));
        Assert.Equal(["SourceSans3-Regular"], EmbeddedFonts(other));
        Assert.Contains("Papira", Inspect(own).ExtractText());
    }

    [Fact]
    public void A_font_given_without_a_name_is_found_by_the_family_its_file_names()
    {
        var pdf = Write(c => c.Text("Papira").FontFamily("Source Sans 3"), d => d.WithFont(new MemoryStream(SourceSans)));

        Assert.Equal(["SourceSans3-Regular"], EmbeddedFonts(pdf));
    }

    [Fact]
    public void A_family_no_font_has_still_falls_back_to_the_default_font()
    {
        var pdf = Write(c => c.Text("Papira").FontFamily("Papira No Such Family"), d => d.WithFont("Brand", SourceSans));

        Assert.Equal(["Lato-Regular"], EmbeddedFonts(pdf));
    }

    [Fact]
    public void Two_documents_written_at_the_same_time_each_use_their_own_font_of_the_same_name()
    {
        // Two tenants call their font "Brand". Each document is first written alone; then many of both
        // are written at once, started together, and every one has to come out exactly as it did alone.
        byte[] Tenant(byte[] font) => Write(
            c => c.Column(column =>
            {
                column.Item().Text("Papira Wave").FontFamily("Brand").FontSize(18);
                column.Item().Text("Papira").FontFamily("Brand").Bold();
            }),
            d => d.WithFont("Brand", font));

        var first = Tenant(SourceSans);
        var second = Tenant(LatoBold);
        Assert.Equal(["SourceSans3-Regular"], EmbeddedFonts(first));
        Assert.Equal(["Lato-Bold"], EmbeddedFonts(second));

        const int writers = 8;
        var results = new byte[writers * 2][];
        using var start = new Barrier(writers * 2);
        var threads = Enumerable.Range(0, writers * 2).Select(i => new Thread(() =>
        {
            start.SignalAndWait();
            for (var round = 0; round < 3; round++)
                results[i] = Tenant(i % 2 == 0 ? SourceSans : LatoBold);
        })).ToList();

        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        for (var i = 0; i < results.Length; i++)
            Assert.Equal(i % 2 == 0 ? first : second, results[i]);
    }

    [Fact]
    public void The_fonts_of_markup_are_found_before_those_of_its_document()
    {
        const string markup = "<p style=\"font-family: Brand\">Papira</p>";

        var both = Write(c => c.Html(markup, o => o.Font("Brand", LatoBold)), d => d.WithFont("Brand", SourceSans));
        var documentOnly = Write(c => c.Html(markup), d => d.WithFont("Brand", SourceSans));

        Assert.Equal(["Lato-Bold"], EmbeddedFonts(both));
        Assert.Equal(["SourceSans3-Regular"], EmbeddedFonts(documentOnly));
    }

    [Fact]
    public void The_fonts_of_markup_reach_none_of_the_text_around_it()
    {
        var pdf = Write(c => c.Column(column =>
        {
            column.Item().Html("<p style=\"font-family: Brand\">Papira</p>", o => o.Font("Brand", LatoBold));
            column.Item().Text("Papira").FontFamily("Brand");
            column.Item().Html("<p style=\"font-family: Brand\">Papira</p>");
        }));

        // Only the first piece of markup has the font; the rest falls back to the default font.
        Assert.Equal(["Lato-Bold", "Lato-Regular"], EmbeddedFonts(pdf));
        Assert.Equal(3, Regex.Count(Inspect(pdf).ExtractText(), "Papira"));
    }

    [Theory]
    [InlineData(FontWeight.Normal, "SourceSans3-Regular")]
    [InlineData(FontWeight.Light, "SourceSans3-Regular")]
    [InlineData(FontWeight.SemiBold, "Lato-Bold")]
    [InlineData(FontWeight.Bold, "Lato-Bold")]
    [InlineData(FontWeight.Black, "Lato-Bold")]
    public void A_face_is_chosen_from_the_fonts_of_a_document_by_its_weight(FontWeight weight, string expected)
    {
        var pdf = Write(
            c => c.Text("Papira").FontFamily("Brand").FontWeight(weight),
            d => d.WithFont("Brand", SourceSans).WithFont("Brand", LatoBold));

        Assert.Equal([expected], EmbeddedFonts(pdf));

        // A face of the weight asked for, or near it, is drawn as it is rather than made bolder.
        Assert.DoesNotContain("2 Tr", Inspect(pdf).PageContents()[0]);
    }

    [Fact]
    public void Bold_text_in_a_family_with_only_a_regular_face_is_made_bold_as_with_a_registered_font()
    {
        var scoped = Write(c => c.Text("Papira").FontFamily("Brand").Bold(), d => d.WithFont("Brand", SourceSans));

        Assert.Equal(["SourceSans3-Regular"], EmbeddedFonts(scoped));
        Assert.Contains("2 Tr", Inspect(scoped).PageContents()[0]);

        const string family = "Papira Scoped Synthetic Bold";
        FontManager.RegisterFontWithCustomName(family, SourceSans);
        var registered = Write(c => c.Text("Papira").FontFamily(family).Bold());

        Assert.Equal(Inspect(registered).PageContents(), Inspect(scoped).PageContents());
    }

    [Fact]
    public void A_face_declared_with_its_own_weight_is_taken_at_that_weight()
    {
        // As an @font-face rule does: the rule's weight counts, not the one written in the file.
        var options = new HtmlOptions();
        options.Fonts.Add("Brand", FontWeight.Bold, false, SourceSans);

        Assert.True(options.Fonts.TryResolve("Brand", FontWeight.Bold, false, out var bold));
        Assert.False(bold.FakeBold);
        Assert.True(options.Fonts.TryResolve("Brand", FontWeight.Normal, true, out var italic));
        Assert.True(italic.FakeItalic);
        Assert.False(options.Fonts.TryAdd("Broken", FontWeight.Normal, false, [1, 2, 3, 4]));
        Assert.False(options.Fonts.TryResolve("Broken", FontWeight.Normal, false, out _));

        // A scope inside another finds the outer one's families, and its own first.
        var inner = new FontScope(options.Fonts);
        inner.Add(LatoBold, "Brand");
        Assert.True(inner.TryResolve("Brand", FontWeight.Bold, false, out var shadowed));
        Assert.Equal("Lato-Bold", shadowed.Font.PostScriptName);
        Assert.Equal(["Brand", "Brand"], inner.Families);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_font_of_the_document_stands_in_for_characters_the_text_font_does_not_have(bool named)
    {
        // A font whose one glyph is a private-use character no other test font has.
        var font = FontHardeningTests.WithTables(FontFile("PapiraTestFallback.ttf"), ("cmap", PrivateUseCmap(0xE0E0, 1)));
        const string text = "A\uE0E0B";

        void Content(IContainer c)
        {
            var span = c.Text(text);
            if (named)
                span.FontFamily("Lato", "Papira Private Use");
        }

        var own = Write(Content, d => d.WithFont("Papira Private Use", font));
        var other = Write(Content);

        Assert.Contains("\uE0E0", Inspect(own).ExtractText());
        Assert.DoesNotContain("\uE0E0", Inspect(other).ExtractText());
    }

    [Fact]
    public void Two_fonts_of_one_name_in_one_document_are_embedded_apart()
    {
        // The markup and the document each name a different file "Brand"; both files are Noto Sans Arabic,
        // so the two subsets would carry the same name, and a reader may take one for the other.
        const string text = "مرحبا";
        var pdf = Write(
            c => c.Column(column =>
            {
                column.Item().Text(text).FontFamily("Brand");
                column.Item().Html($"<p style=\"font-family: Brand\">{text}</p>", o => o.Font("Brand", FontFile("NotoSansArabic-subset.woff2")));
            }),
            d => d.WithFont("Brand", FontFile("NotoSansArabic-subset.ttf")));

        var names = Regex.Matches(Inspect(pdf).Raw, @"/FontDescriptor/FontName/([A-Z]{6}\+[^/\s<>]+)").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(2, names.Count);
        Assert.All(names, name => Assert.EndsWith("+NotoSansArabic-Regular", name, StringComparison.Ordinal));
        Assert.NotEqual(names[0], names[1]);
    }

    [Fact]
    public void A_font_file_handed_over_again_is_read_once()
    {
        var first = FontCache.Load(LatoBold);
        var second = FontCache.Load(LatoBold);

        Assert.Same(first[0], second[0]);

        var one = new FontScope();
        var two = new FontScope();
        one.Add(LatoBold, "Brand");
        two.Add(LatoBold, "Other");
        Assert.True(one.TryResolve("Brand", FontWeight.Bold, false, out var a));
        Assert.True(two.TryResolve("Other", FontWeight.Bold, false, out var b));
        Assert.Same(a.Font, b.Font);
    }

    [Fact]
    public void Data_that_is_not_a_font_is_refused_where_it_is_given()
    {
        byte[] garbage = [.. "wOF2"u8, .. new byte[60]];

        Assert.Throws<InvalidDataException>(() => Document.Create(_ => { }).WithFont(garbage));
        Assert.Throws<InvalidDataException>(() => Document.Create(_ => { }).WithFont("Brand", [1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => new HtmlOptions().Font("Brand", garbage));
        Assert.Throws<ArgumentException>(() => Document.Create(_ => { }).WithFont(" ", SourceSans));
        Assert.Throws<ArgumentNullException>(() => new HtmlOptions().Font("Brand", null!));
    }

    /// <summary>A character map that maps one character to one glyph (format 4, Windows Unicode).</summary>
    private static byte[] PrivateUseCmap(int character, ushort glyph)
    {
        var subtable = new FontHardeningTests.Writer()
            .U16(4).U16(32).U16(0)
            .U16(4).U16(4).U16(1).U16(0)
            .U16(character).U16(0xFFFF)
            .U16(0)
            .U16(character).U16(0xFFFF)
            .U16((glyph - character) & 0xFFFF).U16(1)
            .U16(0).U16(0)
            .ToArray();

        return new FontHardeningTests.Writer().U16(0).U16(1).U16(3).U16(1).U32(12).Bytes(subtable).ToArray();
    }
}
