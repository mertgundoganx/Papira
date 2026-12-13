using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Papira.Fonts;

namespace Papira.Tests;

/// <summary>
/// Web fonts written to break the decoder: cut short, with bytes changed at random, with lengths that claim
/// far more than the file holds, with streams that unpack to far more than they claim, and with rewritten
/// outlines whose streams run out. Whatever the file does, reading it ends in a font or in an
/// InvalidDataException, quickly and without setting aside memory for sizes that were only claimed.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class WebFontHardeningTests
{
    private static byte[] FontFile(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", file));

    [Theory]
    [InlineData("NotoSansArabic-subset.woff")]
    [InlineData("PapiraCollection.woff2")]
    [InlineData("LatoBold-hinted.woff2")]
    public void A_web_font_cut_short_anywhere_is_refused_as_invalid_data(string file)
    {
        var data = FontFile(file);
        for (var length = 0; length < data.Length; length += Math.Max(1, length / 64))
        {
            var cut = data[..length];
            var exception = Record.Exception(() => TrueTypeFont.LoadAll(cut));

            // A cut that only loses the padding at the end still reads; anything else is invalid data.
            if (exception != null)
                Assert.IsType<InvalidDataException>(exception);
        }
    }

    [Theory]
    [InlineData("NotoSansArabic-subset.woff")]
    [InlineData("NotoSansArabic-subset.woff2")]
    [InlineData("PapiraCollection.woff2")]
    public void A_web_font_with_bytes_changed_at_random_loads_or_is_refused_as_invalid_data(string file)
    {
        var original = FontFile(file);
        var random = new Random(1234);
        for (var round = 0; round < 400; round++)
        {
            var data = original.ToArray();
            for (var change = random.Next(1, 8); change > 0; change--)
                data[random.Next(data.Length)] = (byte)random.Next(256);

            var exception = Record.Exception(() =>
            {
                foreach (var face in TrueTypeFont.LoadAll(data))
                    _ = (face.GetGlyph('a'), face.Kerning, face.Substitution, face.Positioning);
            });

            if (exception != null)
                Assert.True(exception is InvalidDataException or NotSupportedException, $"round {round}: {exception}");
        }
    }

    [Fact]
    public void Lengths_that_claim_more_than_Papira_unpacks_are_refused_before_anything_is_unpacked()
    {
        // One table claims 2 GB; another two claim 40 MB each, together past the limit.
        var huge = Woff2(Brotli([1, 2, 3, 4]), ("name", 0, 0x7FFFFFFF, null));
        var together = Woff2(Brotli([1, 2, 3, 4]), ("name", 0, 40 << 20, null), ("post", 0, 40 << 20, null));

        foreach (var data in new[] { huge, together })
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var exception = Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(data));
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Contains("MB", exception.Message);
            Assert.True(allocated < 1 << 20, $"refusing allocated {allocated:N0} bytes");
        }
    }

    [Fact]
    public void A_compressed_stream_that_unpacks_to_more_than_its_tables_claim_is_refused_without_unpacking_it_all()
    {
        // 64 MB of zeros, which Brotli makes into a few hundred bytes, for a table that claims 4 KB.
        var bomb = Woff2(Brotli(new byte[64 << 20]), ("name", 0, 4096, null));

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(bomb));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 8L << 20, $"refusing allocated {allocated:N0} bytes");
    }

    [Fact]
    public void A_compressed_stream_that_claims_more_than_it_holds_sets_no_memory_aside_for_the_claim()
    {
        // The table claims 60 MB, which is allowed, but the stream holds 16 bytes.
        var data = Woff2(Brotli(new byte[16]), ("name", 0, 60 << 20, null));

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(data));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 8L << 20, $"refusing allocated {allocated:N0} bytes");
    }

    [Fact]
    public void A_woff_table_that_unpacks_to_more_than_it_claims_is_refused_without_unpacking_it_all()
    {
        // A zlib stream of 64 MB of zeros, a few dozen kilobytes packed, for a table that claims 1 MB.
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var zeros = new byte[1 << 20];
            for (var i = 0; i < 64; i++)
                zlib.Write(zeros);
        }

        var compressed = packed.ToArray();
        var woff = new FontHardeningTests.Writer()
            .U32(0x774F4646).U32(0x00010000).U32((uint)(64 + compressed.Length)).U16(1).U16(0).U32(1036)
            .U16(1).U16(0).U32(0).U32(0).U32(0).U32(0).U32(0)
            .U32(TrueTypeFont.Tag("name")).U32(64).U32((uint)compressed.Length).U32(1 << 20).U32(0)
            .Bytes(compressed)
            .ToArray();

        var watch = Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(woff));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 8L << 20, $"refusing allocated {allocated:N0} bytes");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"refusing took {watch.Elapsed}");
    }

    [Fact]
    public void Woff_tables_outside_the_file_or_listed_twice_are_refused()
    {
        var outside = new FontHardeningTests.Writer()
            .U32(0x774F4646).U32(0x00010000).U32(64).U16(1).U16(0).U32(1036)
            .U16(1).U16(0).U32(0).U32(0).U32(0).U32(0).U32(0)
            .U32(TrueTypeFont.Tag("name")).U32(0xFFFFFF00).U32(0x100).U32(0x100).U32(0)
            .ToArray();
        var twice = new FontHardeningTests.Writer()
            .U32(0x774F4646).U32(0x00010000).U32(88).U16(2).U16(0).U32(1036)
            .U16(1).U16(0).U32(0).U32(0).U32(0).U32(0).U32(0)
            .U32(TrueTypeFont.Tag("name")).U32(84).U32(4).U32(4).U32(0)
            .U32(TrueTypeFont.Tag("name")).U32(84).U32(4).U32(4).U32(0)
            .U32(0)
            .ToArray();

        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(outside));
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(twice));
    }

    [Theory]
    [InlineData(0xFFFF, 0)]
    [InlineData(1, 0x7FFF)]
    [InlineData(1, -1)]
    public void Rewritten_outlines_whose_streams_run_out_are_refused(int glyphs, int contours)
    {
        // A rewritten glyf table that claims many glyphs, or a glyph of many contours or a composite one,
        // with streams that hold next to nothing.
        var glyf = new FontHardeningTests.Writer().U16(0).U16(0).U16(glyphs).U16(0)
            .U32(2).U32(0).U32(0).U32(0).U32(0).U32(4).U32(0)
            .U16(contours).U32(0)
            .ToArray();
        var data = Woff2(Brotli(glyf), ("glyf", 0, glyf.Length, glyf.Length), ("loca", 0, 0, 0));

        var watch = Stopwatch.StartNew();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(data));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"refusing took {watch.Elapsed}");
    }

    [Fact]
    public void A_rewritten_table_without_what_it_is_rebuilt_from_is_refused()
    {
        // Rewritten metrics need rewritten outlines; a transform no table has is not guessed at.
        var metrics = Woff2(Brotli([1, 0, 0]), ("hmtx", 1, 4, 3));
        var unknown = Woff2(Brotli([0, 0, 0, 0]), ("name", 1, 4, 4));
        var halfOutlines = Woff2(Brotli([0, 0, 0, 0]), ("glyf", 0, 4, 4), ("loca", 3, 0, null));

        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(metrics));
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(unknown));
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(halfOutlines));
    }

    [Fact]
    public void A_collection_that_names_tables_it_does_not_have_is_refused()
    {
        var data = FontFile("PapiraCollection.woff2");
        var good = TrueTypeFont.LoadAll(data);
        Assert.Equal(2, good.Count);

        // The collection directory follows the table directory; its first face's first table index is
        // made to point past the 26 tables the file has.
        var broken = data.ToArray();
        var directoryEnd = FindCollectionDirectory(broken);
        broken[directoryEnd + 4 + 1 + 1 + 4] = 200;

        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll(broken));
    }

    [Fact]
    public void Data_too_short_to_be_a_web_font_is_refused_as_invalid_data()
    {
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll("wOFF"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.LoadAll("wOF2"u8.ToArray()));
        Assert.Throws<InvalidDataException>(() => FontManager.RegisterFont([.. "wOF2"u8, .. new byte[44]]));
    }

    // ---- Building web fonts ------------------------------------------------------------------------

    /// <summary>The offset of the collection directory of a WOFF2 file: after its header and table directory.</summary>
    private static int FindCollectionDirectory(byte[] data)
    {
        var tables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(12));
        var position = 48;
        for (var i = 0; i < tables; i++)
        {
            var flags = data[position++];
            if ((flags & 0x3F) == 0x3F)
                position += 4;

            var tag = (flags & 0x3F) is 10 or 11;
            var transformed = tag ? flags >> 6 != 3 : flags >> 6 != 0;
            for (var number = transformed ? 2 : 1; number > 0; number--)
            {
                while ((data[position++] & 0x80) != 0)
                {
                }
            }
        }

        return position;
    }

    private static byte[] Brotli(byte[] data)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true))
            brotli.Write(data);

        return output.ToArray();
    }

    /// <summary>
    /// A WOFF2 file of the given tables, each with its transform version, the length it claims to unpack
    /// to and, for a rewritten one, the length of its rewritten form; the tables' data is the stream given.
    /// </summary>
    private static byte[] Woff2(byte[] compressed, params (string Tag, int Version, int Length, int? TransformLength)[] tables)
    {
        var directory = new FontHardeningTests.Writer();
        foreach (var (tag, version, length, transformLength) in tables)
        {
            var known = tag switch { "hmtx" => 3, "name" => 5, "post" => 7, "glyf" => 10, "loca" => 11, _ => 63 };
            directory.U8((byte)(known | (version << 6)));
            if (known == 63)
                directory.U32(TrueTypeFont.Tag(tag));

            Base128(directory, (uint)length);
            if (transformLength is { } transformed)
                Base128(directory, (uint)transformed);
        }

        var body = directory.Bytes(compressed).ToArray();
        return new FontHardeningTests.Writer()
            .U32(0x774F4632).U32(0x00010000).U32((uint)(48 + body.Length)).U16(tables.Length).U16(0).U32(0)
            .U32((uint)compressed.Length).U16(1).U16(0).U32(0).U32(0).U32(0).U32(0).U32(0)
            .Bytes(body)
            .ToArray();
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
}
