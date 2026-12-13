using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Papira.Fonts;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Web fonts written to make Papira spend memory or time rather than to break the decoder: files of a few
/// hundred kilobytes that unpack to tens of megabytes, named by hundreds of rules; files that unpack and are
/// then no font, named thousands of times; collections whose faces all share one huge table. A document
/// reads only so much of them, the process keeps only so much of them, and nothing is unpacked twice.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class WebFontBudgetHardeningTests
{
    /// <summary>Generous enough for a slow build machine, yet far below what reading every font would take.</summary>
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static byte[] FontFile(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", file));

    [Fact]
    public void A_document_reads_no_more_than_its_share_of_fonts_that_unpack_to_tens_of_megabytes()
    {
        // Eight faces of Source Sans, each carrying 40 MB of padding: a few hundred kilobytes of markup for
        // 320 MB of fonts. Three fit in what one document may read; the rest of the text falls back.
        var css = new StringBuilder();
        var body = new StringBuilder();
        for (var i = 0; i < 8; i++)
        {
            var font = Convert.ToBase64String(Padded(FontFile("SourceSans3-subset.otf"), 40, seed: i));
            css.Append(CultureInfo.InvariantCulture, $"@font-face {{ font-family: F{i}; src: url(data:font/woff2;base64,{font}) }}\n");
            body.Append(CultureInfo.InvariantCulture, $"<p style=\"font-family: F{i}\">Face {i}</p>");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        var watch = Stopwatch.StartNew();
        var pdf = Inspect(Document.FromHtml($"<style>{css}</style>{body}").WithMetadata(new DocumentMetadata { CreationDate = CreationDate }).GeneratePdf());
        watch.Stop();

        var faces = System.Text.RegularExpressions.Regex.Matches(pdf.Raw, @"/([A-Z]{6})\+SourceSans3-Regular")
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .Count();
        Assert.Equal(3, faces);
        Assert.Contains("Face 7", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");

        // None of them is kept once the document is written: each is too large for the cache of fonts.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var kept = GC.GetTotalMemory(forceFullCollection: true) - before;
        Assert.True(kept < 32L << 20, $"kept {kept:N0} bytes");
    }

    [Fact]
    public void The_fonts_kept_between_documents_are_counted_at_the_size_they_unpack_to()
    {
        // Twenty fonts of 20 MB each, read and let go: the cache of fonts keeps no more than 256 MB of them,
        // where counting them at the few hundred kilobytes of their files it kept all 400 MB.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        for (var i = 0; i < 20; i++)
            Assert.NotEmpty(FontCache.Load(Padded(FontFile("SourceSans3-subset.otf"), 20, seed: 100 + i)));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var kept = GC.GetTotalMemory(forceFullCollection: true) - before;
        Assert.True(kept < 300L << 20, $"kept {kept:N0} bytes");
    }

    [Fact]
    public void A_file_that_unpacks_and_is_then_no_font_is_unpacked_once_however_often_it_is_handed_over()
    {
        // 30 MB that unpack to a table no font is made of.
        var data = Woff2(0x00010000, [("zzzz", Padding(30, seed: 7))]);

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++)
            Assert.Throws<InvalidDataException>(() => FontCache.Load(data));

        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public void A_style_sheet_that_names_a_broken_font_thousands_of_times_is_written_quickly()
    {
        // 64 rules of 32 sources each, every one the same file beside the markup: 60 MB that is no font.
        // Each source was read from the disk and unpacked again, for minutes.
        var folder = Directory.CreateTempSubdirectory("papira-fontbudget-");
        try
        {
            File.WriteAllBytes(Path.Combine(folder.FullName, "broken.woff2"), Woff2(0x00010000, [("zzzz", Padding(60, seed: 8))]));
            var sources = string.Join(", ", Enumerable.Repeat("url(broken.woff2)", 32));
            var css = string.Concat(Enumerable.Range(0, 64).Select(i => $"@font-face {{ font-family: F{i}; src: {sources} }}\n"));
            var families = string.Join(", ", Enumerable.Range(0, 64).Select(i => $"F{i}"));

            var watch = Stopwatch.StartNew();
            var pdf = Inspect(Generate(c => c.Html($"<style>{css} p {{ font-family: {families} }}</style><p>Fallback</p>", o => o.BaseDirectory(folder.FullName))));
            watch.Stop();

            Assert.Contains("Fallback", pdf.ExtractText(), StringComparison.Ordinal);
            Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void A_web_font_that_unpacks_to_over_a_thousand_times_its_size_is_refused_before_it_is_unpacked()
    {
        // 60 MB of zeros, which Brotli makes into a few hundred bytes. No real font packs that well.
        var bomb = Woff2(0x00010000, [("zzzz", new byte[60 << 20])], CompressionLevel.SmallestSize);
        Assert.True(bomb.Length < 4096, $"{bomb.Length} bytes");

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(bomb));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 1 << 20, $"refusing allocated {allocated:N0} bytes");
    }

    [Theory]
    [InlineData("SourceSans3-subset.woff2")]
    [InlineData("LatoBold-hinted.woff2")]
    [InlineData("PapiraCollection.woff2")]
    [InlineData("NotoSansArabic-subset.woff")]
    public void Real_web_fonts_pack_well_below_the_limit_and_still_load(string file) =>
        Assert.NotEmpty(TrueTypeFont.LoadAll(FontFile(file)));

    [Fact]
    public void A_woff_table_whose_stream_asks_for_a_preset_dictionary_is_refused_as_invalid_data()
    {
        var data = PresetDictionary(FontFile("NotoSansArabic-subset.woff"));

        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(data));
        Assert.Throws<InvalidDataException>(() => Document.Create(d => d.Page(p => p.Content().Text("x"))).WithFont(data));

        // In markup the rule is left out, as any font that cannot be read is, and the document is written.
        var font = Convert.ToBase64String(data);
        var pdf = Inspect(Generate(c => c.Html($"<style>@font-face {{ font-family: Broken; src: url(data:font/woff;base64,{font}) }}</style><p style=\"font-family: Broken\">Written</p>")));
        Assert.Contains("Written", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_collection_of_many_faces_sharing_one_large_table_sums_the_table_once()
    {
        // 256 faces, every one listing the same 48 MB table; the faces are no fonts, which is found once the
        // collection has been put together.
        var data = Collection(256, Padding(48, seed: 9));

        var watch = Stopwatch.StartNew();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(data));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public void Font_face_rules_are_ignored_where_web_fonts_are_turned_off()
    {
        var font = Convert.ToBase64String(FontFile("SourceSans3-subset.woff2"));
        var html = $"<style>@font-face {{ font-family: Brand; src: url(data:font/woff2;base64,{font}) }} p {{ font-family: Brand }}</style><p>Words</p>";

        var on = Inspect(Generate(c => c.Html(html)));
        var off = Inspect(Generate(c => c.Html(html, o => o.WebFonts(false))));

        Assert.Contains("+SourceSans3-Regular", on.Raw, StringComparison.Ordinal);
        Assert.DoesNotContain("+SourceSans3-Regular", off.Raw, StringComparison.Ordinal);
        Assert.Contains("Words", off.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Glyphs_that_share_one_picture_share_it_decoded()
    {
        // The picture of one glyph of the colour font, which every other glyph is then pointed at: each
        // even glyph's record starts at it and ends where it ends, each odd one's is empty.
        var original = TrueTypeFont.Load(FontFile("PapiraTestColor.ttf"));
        var glyph = original.GetGlyph(0xE001);
        Assert.True(original.TryTable("sbix", out var table, out _));
        var data = original.Data;
        var strike = table + (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(table + 8));
        var start = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(strike + 4 + glyph * 4));
        var end = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(strike + 4 + (glyph + 1) * 4));
        var record = data[(strike + start)..(strike + end)];

        var sbix = new FontHardeningTests.Writer().U16(1).U16(1).U32(1).U32(12).U16(72).U16(72);
        var first = 4 + (original.GlyphCount + 1) * 4;
        for (var i = 0; i <= original.GlyphCount; i++)
            sbix.U32((uint)(first + (i % 2 == 0 ? 0 : record.Length)));

        sbix.Bytes(record);
        var font = TrueTypeFont.Load(FontHardeningTests.WithTables(FontFile("PapiraTestColor.ttf"), ("sbix", sbix.ToArray())));

        var pictures = Enumerable.Range(0, (font.GlyphCount + 1) / 2)
            .Select(i => font.Colors.Bitmap((ushort)(i * 2)))
            .ToList();

        Assert.True(pictures.Count > 2);
        Assert.All(pictures, picture => Assert.Same(pictures[0]!.Value.Image, picture!.Value.Image));
    }

    // ---- Building web fonts ------------------------------------------------------------------------

    /// <summary>
    /// <paramref name="megabytes"/> of padding: the first 128 KB at random, the rest zeros, so that it packs
    /// to a few hundred kilobytes — well within what a real font may unpack to for its size.
    /// </summary>
    private static byte[] Padding(int megabytes, int seed)
    {
        var padding = new byte[megabytes << 20];
        new Random(seed).NextBytes(padding.AsSpan(0, 128 << 10));
        return padding;
    }

    /// <summary>An OpenType font made into a WOFF2 with an extra table of padding, which no reader looks at.</summary>
    private static byte[] Padded(byte[] sfnt, int megabytes, int seed)
    {
        var count = BinaryPrimitives.ReadUInt16BigEndian(sfnt.AsSpan(4));
        var tables = new List<(string Tag, byte[] Data)>();
        for (var i = 0; i < count; i++)
        {
            var entry = 12 + 16 * i;
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(entry + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(entry + 12));
            tables.Add((Encoding.ASCII.GetString(sfnt, entry, 4), sfnt[offset..(offset + length)]));
        }

        tables.Add(("zzzz", Padding(megabytes, seed)));
        return Woff2(BinaryPrimitives.ReadUInt32BigEndian(sfnt), tables);
    }

    /// <summary>A WOFF2 of the given tables, none of them rewritten, every tag written out in full.</summary>
    private static byte[] Woff2(uint flavor, List<(string Tag, byte[] Data)> tables, CompressionLevel level = CompressionLevel.Fastest)
    {
        var directory = new FontHardeningTests.Writer();
        foreach (var (tag, data) in tables)
        {
            // Version 3 leaves the outlines as they are; any other table is left as it is by version 0.
            directory.U8((byte)(0x3F | (tag is "glyf" or "loca" ? 3 << 6 : 0))).Bytes(Encoding.ASCII.GetBytes(tag));
            Base128(directory, (uint)data.Length);
        }

        return Assemble(flavor, tables.Count, directory, Brotli(tables.SelectMany(table => table.Data).ToArray(), level));
    }

    /// <summary>A WOFF2 collection of faces that each list the one table it has.</summary>
    private static byte[] Collection(int faces, byte[] table)
    {
        var directory = new FontHardeningTests.Writer().U8(0x3F).Bytes("zzzz"u8.ToArray());
        Base128(directory, (uint)table.Length);
        directory.U32(0x00010000).U8(253).U16(faces);
        for (var i = 0; i < faces; i++)
            directory.U8(1).U32(0x00010000).U8(0);

        return Assemble(0x74746366, 1, directory, Brotli(table, CompressionLevel.Fastest));
    }

    private static byte[] Assemble(uint flavor, int tables, FontHardeningTests.Writer directory, byte[] compressed)
    {
        var body = directory.Bytes(compressed).ToArray();
        return new FontHardeningTests.Writer()
            .U32(0x774F4632).U32(flavor).U32((uint)(48 + body.Length)).U16(tables).U16(0).U32(0)
            .U32((uint)compressed.Length).U16(1).U16(0).U32(0).U32(0).U32(0).U32(0).U32(0)
            .Bytes(body)
            .ToArray();
    }

    private static byte[] Brotli(byte[] data, CompressionLevel level)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, level, leaveOpen: true))
            brotli.Write(data);

        return output.ToArray();
    }

    private static void Base128(FontHardeningTests.Writer writer, uint value)
    {
        var bytes = new List<byte>();
        do
        {
            bytes.Insert(0, (byte)(value & 0x7F));
            value >>= 7;
        }
        while (value != 0);

        for (var i = 0; i < bytes.Count; i++)
            writer.U8((byte)(bytes[i] | (i + 1 < bytes.Count ? 0x80 : 0)));
    }

    /// <summary>
    /// The WOFF file with the zlib stream of its first packed table made to ask for a preset dictionary,
    /// which a font has no way to give: the flag is set, and the check bits put right so that it is read.
    /// </summary>
    private static byte[] PresetDictionary(byte[] woff)
    {
        var data = woff.ToArray();
        var count = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(12));
        for (var i = 0; i < count; i++)
        {
            var entry = 44 + 20 * i;
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 4));
            var packed = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 8));
            var original = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entry + 12));
            if (packed >= original)
                continue;

            int method = data[offset], flags = (data[offset + 1] & 0xC0) | 0x20;
            flags |= (31 - ((method * 256) + flags) % 31) % 31;
            data[offset + 1] = (byte)flags;
            return data;
        }

        throw new InvalidOperationException("The font has no packed table.");
    }
}
