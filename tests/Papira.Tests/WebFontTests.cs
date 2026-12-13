using System.Buffers.Binary;
using System.Text;
using Papira.Fonts;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Web fonts, WOFF 1.0 and WOFF2. The files were made from the test fonts with fontTools: the WOFF2 files of
/// the TrueType fonts have their outlines and metrics rewritten (the glyf, loca and hmtx transforms), the one
/// of Source Sans 3 holds Compact Font Format outlines, the hinted subset of Lato Bold carries instructions
/// and composite glyphs, and the collection holds two faces. What Papira unpacks them to was also read back
/// with fontTools, for these and for the whole of Lato: every glyph, its instructions, its metrics and every
/// other table came out identical to the original. The tests check the same here, then that a document
/// drawn with a web font is the document drawn with the font it was made from.
/// </summary>
public class WebFontTests
{
    private static byte[] FontFile(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", file));

    [Theory]
    [InlineData("NotoSansArabic-subset.ttf", "NotoSansArabic-subset.woff")]
    [InlineData("NotoSansArabic-subset.ttf", "NotoSansArabic-subset.woff2")]
    [InlineData("SourceSans3-subset.otf", "SourceSans3-subset.woff2")]
    public void A_web_font_reads_as_the_font_it_was_made_from(string original, string web)
    {
        var expected = TrueTypeFont.Load(FontFile(original));
        var actual = TrueTypeFont.Load(FontFile(web));

        Assert.Equal(expected.Info, actual.Info);
        Assert.Equal(expected.PostScriptName, actual.PostScriptName);
        Assert.Equal(expected.IsCff, actual.IsCff);
        Assert.Equal(expected.GlyphCount, actual.GlyphCount);
        Assert.Equal((expected.UnitsPerEm, expected.Ascender, expected.Descender, expected.LineGap), (actual.UnitsPerEm, actual.Ascender, actual.Descender, actual.LineGap));

        for (var glyph = 0; glyph < expected.GlyphCount; glyph++)
            Assert.Equal(expected.GetAdvance((ushort)glyph), actual.GetAdvance((ushort)glyph));

        for (var codepoint = 0; codepoint <= 0xFFFF; codepoint++)
            Assert.Equal(expected.GetGlyph(codepoint), actual.GetGlyph(codepoint));

        Assert.Equal(Outlines(expected.Data), Outlines(actual.Data));

        // The tables a web font only packs come out as they went in. The outlines are written anew, and
        // 'head' names the form 'loca' is in, so those are compared by what they say rather than byte by byte.
        var expectedTables = Tables(expected.Data);
        var actualTables = Tables(actual.Data);
        Assert.Equal(expectedTables.Keys.Order(), actualTables.Keys.Order());
        foreach (var (tag, data) in expectedTables)
        {
            if (tag is not ("glyf" or "loca" or "head"))
                Assert.True(data.SequenceEqual(actualTables[tag]), $"the '{tag}' table differs");
        }
    }

    [Fact]
    public void The_rewritten_metrics_of_a_woff2_font_are_rebuilt_from_its_outlines()
    {
        // fontTools left the side bearings out of this file, since each equals the left edge of its glyph.
        var web = FontFile("NotoSansArabic-subset.woff2");
        Assert.True(Woff2Transforms(web).Contains("hmtx"), "the test font should carry the hmtx transform");

        var expected = Tables(FontFile("NotoSansArabic-subset.ttf"))["hmtx"];
        var actual = Tables(TrueTypeFont.Load(web).Data)["hmtx"];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void A_hinted_woff2_font_keeps_the_instructions_and_composite_glyphs_of_the_font_it_was_made_from()
    {
        // A subset of the Lato Bold Papira ships with: its glyphs have other numbers, so they are compared
        // by the character they draw.
        var lato = FontManager.Resolve("Lato", FontWeight.Bold, false).Font;
        var subset = TrueTypeFont.Load(FontFile("LatoBold-hinted.woff2"));
        var expected = Outlines(lato.Data);
        var actual = Outlines(subset.Data);

        var instructed = 0;
        foreach (var character in "AVTWaeoyvwPapira.,")
        {
            var original = lato.GetGlyph(character);
            var copy = subset.GetGlyph(character);
            Assert.NotEqual(0, copy);
            Assert.Equal(expected[original], actual[copy]);
            Assert.Equal(lato.GetAdvance(original), subset.GetAdvance(copy));
            instructed += expected[original].Contains(" i: p:", StringComparison.Ordinal) ? 0 : 1;
        }

        Assert.True(instructed > 0, "the glyphs compared should carry instructions");

        // Most accented letters are composites: their parts are other glyphs of the subset, at the same offsets.
        var composites = 0;
        foreach (var character in "ÄÖÜäöüçé")
        {
            composites += actual[subset.GetGlyph(character)].StartsWith("composite", StringComparison.Ordinal) ? 1 : 0;
            Assert.Equal(Components(lato, character), Components(subset, character));
        }

        Assert.True(composites > 0, "the letters compared should include composite glyphs");
    }

    [Fact]
    public void Text_set_in_a_woff2_font_is_as_wide_as_in_the_font_it_was_made_from()
    {
        // The hinted subset keeps Lato Bold's kerning, so pairs such as "AV" and "Wa" move as they do there.
        const string text = "AVTWa Papira yvwo";
        var original = TextRuns(Generate(c => c.Text(text).FontFamily("Lato").Bold().FontSize(30)));
        var web = TextRuns(
            Document.Create(d => d.Page(p =>
                {
                    p.Size(PageSizes.A4).Margin(40);
                    p.Content().Text(text).FontFamily("Web Lato").Bold().FontSize(30);
                }))
                .WithFont("Web Lato", FontFile("LatoBold-hinted.woff2"))
                .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
                .GeneratePdf());

        Assert.Equal(original, web);
    }

    [Fact]
    public void A_document_drawn_with_a_woff2_font_of_compact_outlines_is_the_document_drawn_with_the_original()
    {
        // The Compact Font Format table is only packed, so even the subset the document embeds is the same.
        var original = WithFontDocument("Web Source Sans", FontFile("SourceSans3-subset.otf"), "Papira 2026 — ĞÜŞİÖÇ");
        var web = WithFontDocument("Web Source Sans", FontFile("SourceSans3-subset.woff2"), "Papira 2026 — ĞÜŞİÖÇ");

        Assert.Contains("/FontFile3", Encoding.Latin1.GetString(web));
        Assert.Equal(original, web);
    }

    [Theory]
    [InlineData("NotoSansArabic-subset.woff")]
    [InlineData("NotoSansArabic-subset.woff2")]
    public void A_document_drawn_with_a_truetype_web_font_places_and_embeds_the_glyphs_of_the_original(string web)
    {
        const string text = "مرحبا بالعالم";
        var original = Inspect(WithFontDocument("Web Arabic", FontFile("NotoSansArabic-subset.ttf"), text));
        var packed = Inspect(WithFontDocument("Web Arabic", FontFile(web), text));

        Assert.Equal(original.TextRuns(), packed.TextRuns());
        Assert.Equal(original.ExtractText(), packed.ExtractText());

        // The outlines are written out anew when a WOFF2 file is unpacked, so the embedded subsets are
        // compared by the glyphs they draw.
        var expected = EmbeddedTrueType(original);
        var actual = EmbeddedTrueType(packed);
        Assert.Equal(Outlines(expected), Outlines(actual));
        Assert.Contains(Outlines(actual), outline => outline.Contains(" p:", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_face_of_a_woff2_collection_is_read()
    {
        var faces = TrueTypeFont.LoadAll(FontFile("PapiraCollection.woff2"));

        Assert.Equal(2, faces.Count);

        var fallback = TrueTypeFont.Load(FontFile("PapiraTestFallback.ttf"));
        Assert.Equal(fallback.Info, faces[0].Info);
        Assert.Equal(Outlines(fallback.Data), Outlines(faces[0].Data, faces[0]));

        var lato = TrueTypeFont.Load(FontFile("LatoBold-hinted.woff2"));
        Assert.Equal(lato.Info, faces[1].Info);
        Assert.Equal(Outlines(lato.Data), Outlines(faces[1].Data, faces[1]));
        Assert.Equal(lato.GetGlyph('P'), faces[1].GetGlyph('P'));
        Assert.Equal(lato.GetAdvance(lato.GetGlyph('P')), faces[1].GetAdvance(faces[1].GetGlyph('P')));
    }

    [Fact]
    public void Font_manager_registers_web_fonts()
    {
        FontManager.RegisterFontWithCustomName("Papira Web Font Woff", FontFile("NotoSansArabic-subset.woff"));
        using (var stream = new MemoryStream(FontFile("SourceSans3-subset.woff2")))
            FontManager.RegisterFontWithCustomName("Papira Web Font Woff2", stream);

        Assert.True(FontManager.TryResolveFamily("Papira Web Font Woff", FontWeight.Normal, false, out var woff));
        Assert.True(FontManager.TryResolveFamily("Papira Web Font Woff2", FontWeight.Normal, false, out var woff2));
        Assert.False(woff.Font.IsCff);
        Assert.True(woff2.Font.IsCff);

        var pdf = Inspect(Generate(c => c.Text("Papira").FontFamily("Papira Web Font Woff2")));
        Assert.Contains("SourceSans3", pdf.Raw);
        Assert.Contains("Papira", pdf.ExtractText());
    }

    [Fact]
    public void Web_fonts_are_registered_from_a_directory()
    {
        var directory = Directory.CreateTempSubdirectory("papira-webfonts-");
        try
        {
            File.WriteAllBytes(Path.Combine(directory.FullName, "a.woff"), FontFile("NotoSansArabic-subset.woff"));
            File.WriteAllBytes(Path.Combine(directory.FullName, "b.WOFF2"), FontFile("SourceSans3-subset.woff2"));
            File.WriteAllBytes(Path.Combine(directory.FullName, "c.otf"), FontFile("SourceSans3-subset.otf"));
            File.WriteAllBytes(Path.Combine(directory.FullName, "broken.woff2"), [.. "wOF2"u8, 0, 1, 0, 0]);

            Assert.Equal(3, FontManager.RegisterFontsFromDirectory(directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static byte[] WithFontDocument(string family, byte[] font, string text) =>
        Document.Create(d => d.Page(p =>
            {
                p.Size(PageSizes.A4).Margin(40);
                p.Content().Text(text).FontFamily(family).FontSize(24);
            }))
            .WithFont(family, font)
            .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
            .GeneratePdf();

    private static List<(int Page, float X, float Y, string Text)> TextRuns(byte[] pdf) => Inspect(pdf).TextRuns();

    /// <summary>The one TrueType font program a document embeds.</summary>
    private static byte[] EmbeddedTrueType(PdfInspector pdf) =>
        Encoding.Latin1.GetBytes(Assert.Single(pdf.Streams(), stream => stream.StartsWith("\0\u0001\0\0", StringComparison.Ordinal)));

    /// <summary>The tables of a font file (of its first face), by tag.</summary>
    internal static Dictionary<string, byte[]> Tables(byte[] font, int face = 0)
    {
        var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(face + 4));
        for (var i = 0; i < count; i++)
        {
            var record = face + 12 + i * 16;
            var tag = Encoding.Latin1.GetString(font, record, 4);
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));
            tables[tag] = font.AsSpan(offset, length).ToArray();
        }

        return tables;
    }

    /// <summary>The faces of a collection start at offsets its header lists; a face of one found by its data.</summary>
    private static List<string> Outlines(byte[] font, TrueTypeFont face)
    {
        if (BinaryPrimitives.ReadUInt32BigEndian(font) != 0x74746366)
            return Outlines(font);

        var count = BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(8));
        for (var i = 0; i < count; i++)
        {
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(12 + i * 4));
            var tables = Tables(font, offset);
            if (face.TryTable("glyf", out var glyf, out _) && tables.TryGetValue("glyf", out var data) &&
                font.AsSpan(glyf, data.Length).SequenceEqual(data))
            {
                return Outlines(font, offset);
            }
        }

        throw new InvalidOperationException("The face is not in the collection.");
    }

    /// <summary>
    /// What each glyph of a TrueType font draws, read straight from its tables: the points of its contours,
    /// which of them are on the curve, and its instructions; for a composite glyph, its parts. A font with
    /// Compact Font Format outlines has none of these tables and gives an empty list.
    /// </summary>
    internal static List<string> Outlines(byte[] font, int face = 0)
    {
        var tables = Tables(font, face);
        var result = new List<string>();
        if (!tables.TryGetValue("glyf", out var glyf))
            return result;

        var longLoca = BinaryPrimitives.ReadInt16BigEndian(tables["head"].AsSpan(50)) == 1;
        var glyphs = BinaryPrimitives.ReadUInt16BigEndian(tables["maxp"].AsSpan(4));
        var loca = tables["loca"];
        int Offset(int glyph) => longLoca
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca.AsSpan(glyph * 4))
            : BinaryPrimitives.ReadUInt16BigEndian(loca.AsSpan(glyph * 2)) * 2;

        for (var glyph = 0; glyph < glyphs; glyph++)
        {
            var start = Offset(glyph);
            var end = Offset(glyph + 1);
            if (end <= start)
            {
                result.Add("empty");
                continue;
            }

            var data = glyf.AsSpan(start, end - start);
            var contours = BinaryPrimitives.ReadInt16BigEndian(data);
            var box = $"[{BinaryPrimitives.ReadInt16BigEndian(data[2..])} {BinaryPrimitives.ReadInt16BigEndian(data[4..])} {BinaryPrimitives.ReadInt16BigEndian(data[6..])} {BinaryPrimitives.ReadInt16BigEndian(data[8..])}]";
            if (contours < 0)
            {
                result.Add($"composite {box} {Convert.ToHexString(CompositeParts(data[10..]))}");
                continue;
            }

            var ends = new int[contours];
            for (var c = 0; c < contours; c++)
                ends[c] = BinaryPrimitives.ReadUInt16BigEndian(data[(10 + c * 2)..]);

            var position = 10 + contours * 2;
            var instructionLength = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
            var instructions = Convert.ToHexString(data.Slice(position + 2, instructionLength));
            position += 2 + instructionLength;

            var points = contours == 0 ? 0 : ends[^1] + 1;
            var flags = new byte[points];
            for (var p = 0; p < points;)
            {
                var flag = data[position++];
                flags[p++] = flag;
                if ((flag & 0x08) != 0)
                {
                    for (var repeat = data[position++]; repeat > 0; repeat--)
                        flags[p++] = flag;
                }
            }

            var xs = Coordinates(data, ref position, flags, 0x02, 0x10);
            var ys = Coordinates(data, ref position, flags, 0x04, 0x20);
            var described = string.Join(";", Enumerable.Range(0, points).Select(p => $"{xs[p]},{ys[p]},{flags[p] & 1}"));
            result.Add($"simple {box} e:{string.Join(",", ends)} i:{instructions} p:{described}");
        }

        return result;
    }

    private static int[] Coordinates(ReadOnlySpan<byte> data, ref int position, byte[] flags, byte shortFlag, byte sameFlag)
    {
        var values = new int[flags.Length];
        var value = 0;
        for (var p = 0; p < flags.Length; p++)
        {
            if ((flags[p] & shortFlag) != 0)
            {
                var delta = data[position++];
                value += (flags[p] & sameFlag) != 0 ? delta : -delta;
            }
            else if ((flags[p] & sameFlag) == 0)
            {
                value += BinaryPrimitives.ReadInt16BigEndian(data[position..]);
                position += 2;
            }

            values[p] = value;
        }

        return values;
    }

    /// <summary>The records of a composite glyph's parts, without the padding that may follow them.</summary>
    private static byte[] CompositeParts(ReadOnlySpan<byte> data)
    {
        var position = 0;
        bool more;
        var instructions = false;
        do
        {
            var flags = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
            position += 4 + ((flags & 0x0001) != 0 ? 4 : 2);
            position += (flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0;
            instructions |= (flags & 0x0100) != 0;
            more = (flags & 0x0020) != 0;
        }
        while (more);

        if (instructions)
            position += 2 + BinaryPrimitives.ReadUInt16BigEndian(data[position..]);

        return data[..position].ToArray();
    }

    /// <summary>
    /// The parts of a composite glyph, with their flags and offsets. A part is named by what it draws rather
    /// than by its number, which differs between a font and a subset of it.
    /// </summary>
    private static List<string> Components(TrueTypeFont font, char character) => Parts(font, Outlines(font.Data), font.GetGlyph(character), 0);

    private static List<string> Parts(TrueTypeFont font, List<string> outlines, int glyph, int depth)
    {
        var outline = outlines[glyph];
        if (!outline.StartsWith("composite", StringComparison.Ordinal) || depth > 8)
            return [outline];

        var parts = new List<string>();
        var data = Convert.FromHexString(outline[(outline.LastIndexOf(' ') + 1)..]);
        for (var position = 0; position < data.Length;)
        {
            var flags = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position));
            var part = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position + 2));
            var size = 4 + ((flags & 0x0001) != 0 ? 4 : 2) + ((flags & 0x0008) != 0 ? 2 : (flags & 0x0040) != 0 ? 4 : (flags & 0x0080) != 0 ? 8 : 0);
            parts.Add($"{flags & ~0x0020:X4} {Convert.ToHexString(data, position + 4, size - 4)} [{string.Join(" | ", Parts(font, outlines, part, depth + 1))}]");
            position += size;
            if ((flags & 0x0020) == 0)
                break;
        }

        return parts;
    }

    private static HashSet<string> Woff2Transforms(byte[] woff2)
    {
        // Only the directory of a WOFF2 file is read here: a flags byte per table, its tag, its lengths.
        string[] known = ["cmap", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post", "cvt ", "fpgm", "glyf", "loca", "prep"];
        var transformed = new HashSet<string>(StringComparer.Ordinal);
        var count = BinaryPrimitives.ReadUInt16BigEndian(woff2.AsSpan(12));
        var position = 48;
        for (var i = 0; i < count; i++)
        {
            var flags = woff2[position++];
            var tag = (flags & 0x3F) == 0x3F ? Encoding.Latin1.GetString(woff2, position, 4) : (flags & 0x3F) < known.Length ? known[flags & 0x3F] : "?";
            if ((flags & 0x3F) == 0x3F)
                position += 4;

            static void Skip(byte[] data, ref int at)
            {
                while ((data[at++] & 0x80) != 0)
                {
                }
            }

            Skip(woff2, ref position);
            var version = flags >> 6;
            var isTransformed = tag is "glyf" or "loca" ? version != 3 : version != 0;
            if (isTransformed)
            {
                Skip(woff2, ref position);
                transformed.Add(tag);
            }
        }

        return transformed;
    }
}
