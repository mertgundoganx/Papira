using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Papira.Html;
using Papira.Images;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Pictures made by hand to be wrong in one particular way. Each has to be turned away with
/// <see cref="InvalidDataException"/>, quickly and without asking for memory out of all proportion to
/// its size, rather than with an index out of range or a gigabyte allocated on the word of a header.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class ImageHardeningTests
{
    /// <summary>More than any of these pictures needs, and far less than the decoders were tricked into.</summary>
    private const long AllocationBudget = 64L << 20;

    // ---- WebP ----

    [Fact]
    public void A_lossy_webp_that_claims_far_more_than_its_data_holds_is_turned_away_quickly()
    {
        // Sixty bytes that claim 8000 x 8000 pixels: the arithmetic decoder would read zeros past the end
        // and decode them into a whole picture, some 800 MB of it.
        var data = LossyWebp(8000, 8000, partition: new byte[20], tokens: new byte[10]);
        Assert.Equal(60, data.Length);

        var info = WebpDecoder.ReadInfo(data);
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(() => WebpDecoder.Encode(info, CompressionLevel.Fastest));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, AllocationBudget);
    }

    [Fact]
    public void A_short_extended_header_at_the_end_of_a_webp_file_is_turned_away()
    {
        // The VP8X chunk says it holds nothing, and the file ends right after it.
        var data = Riff(Chunk("VP8X", []));
        Assert.Equal(20, data.Length);

        Assert.Throws<InvalidDataException>(() => WebpDecoder.ReadInfo(data));
        Assert.Throws<InvalidDataException>(() => Image.FromBytes(data));
    }

    [Fact]
    public void A_webp_chunk_length_that_wraps_around_is_turned_away()
    {
        // A length just under 2^31 added to the position wraps around to a negative number, which would
        // pass a check made in 32 bits. The start code is there, and the file ends right after it, where
        // the size of the picture would be read.
        var chunk = new byte[14];
        "VP8 "u8.CopyTo(chunk);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), 0x7FFFFFF0);
        ((ReadOnlySpan<byte>)[0x9D, 0x01, 0x2A]).CopyTo(chunk.AsSpan(11));
        var data = Riff(chunk);

        Assert.Throws<InvalidDataException>(() => WebpDecoder.ReadInfo(data));
    }

    [Fact]
    public void A_lossless_code_for_a_distance_that_does_not_exist_is_turned_away()
    {
        // A one-pixel lossless picture whose only green symbol starts a copy, and whose distance code is
        // written with the short form as 63, where there are only 40. Its extra bits would make the
        // distance negative and the copy read before the start of the distance table.
        var bits = new BitWriter();
        bits.Write(0x2F, 8);        // signature
        bits.Write(0, 14);          // width - 1
        bits.Write(0, 14);          // height - 1
        bits.Write(0, 1);           // alpha hint
        bits.Write(0, 3);           // version
        bits.Write(0, 1);           // no transforms
        bits.Write(0, 1);           // no colour cache
        bits.Write(0, 1);           // no meta codes

        // Green: a full code whose only symbol is 256, the first length code. The code length code gives
        // 18 one bit (0) and the lengths 0 and 1 two bits each (10 and 11).
        bits.Write(0, 1);           // not a simple code
        bits.Write(0, 4);           // four code length lengths: those of 17, 18, 0 and 1
        bits.Write(0, 3);
        bits.Write(1, 3);
        bits.Write(2, 3);
        bits.Write(2, 3);
        bits.Write(0, 1);           // every symbol is written
        bits.Write(0, 1);           // 18: 138 zeros
        bits.Write(127, 7);
        bits.Write(0, 1);           // 18: 118 zeros
        bits.Write(107, 7);
        bits.Write(1, 1);           // 1: symbol 256 has a code of one bit
        bits.Write(1, 1);
        bits.Write(0, 1);           // 18: the rest are zeros
        bits.Write(12, 7);

        for (var i = 0; i < 3; i++)
        {
            bits.Write(1, 1);       // red, blue, alpha: the simple code for symbol 0
            bits.Write(0, 1);
            bits.Write(0, 1);
            bits.Write(0, 1);
        }

        bits.Write(1, 1);           // distance: the simple code for symbol 63
        bits.Write(0, 1);
        bits.Write(1, 1);
        bits.Write(63, 8);
        bits.Write(0, 32);

        var data = Riff(Chunk("VP8L", bits.ToArray()));
        var info = WebpDecoder.ReadInfo(data);

        Assert.True(info.Lossless);
        Assert.Throws<InvalidDataException>(() => WebpDecoder.Encode(info, CompressionLevel.Fastest));
    }

    // ---- JPEG ----

    [Fact]
    public void An_adobe_segment_cut_off_at_the_end_of_a_jpeg_is_turned_away()
    {
        // The APP14 segment claims twelve bytes, but the file ends two bytes into it.
        byte[] data = [0xFF, 0xD8, 0xFF, 0xEE, 0x00, 0x0C, (byte)'A', (byte)'d'];

        Assert.Throws<InvalidDataException>(() => JpegDecoder.ReadInfo(data));
    }

    // ---- PNG ----

    [Fact]
    public void A_png_that_claims_more_than_deflate_can_hold_is_turned_away_quickly()
    {
        // 11585 x 11585 at sixteen bits a channel is a gigabyte of samples, from a dozen bytes of data. The
        // size is refused by default before anything is read; allowed as large a picture as may be, the
        // decoder still has to turn it away.
        var data = Png(11585, 11585, bitDepth: 16, colorType: 6, idat: [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]);
        Assert.Throws<InvalidDataException>(() => PngDecoder.ReadInfo(data));

        var limit = Image.MaxDecodedPixels;
        Image.MaxDecodedPixels = Image.PixelLimit;
        try
        {
            var info = PngDecoder.ReadInfo(data);
            var before = GC.GetAllocatedBytesForCurrentThread();

            Assert.Throws<InvalidDataException>(() => PngDecoder.Encode(info, CompressionLevel.Fastest));
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, AllocationBudget);
        }
        finally
        {
            Image.MaxDecodedPixels = limit;
        }
    }

    [Fact]
    public void A_png_whose_data_stops_early_costs_only_what_it_holds()
    {
        // Enough data for the size to be possible, but the stream inside it ends after a few bytes: the
        // 256 MB the header claims is never allocated.
        var idat = new byte[300_000];
        Zlib(new byte[10]).CopyTo(idat, 0);
        var data = Png(8000, 8000, bitDepth: 8, colorType: 6, idat: idat);
        var info = PngDecoder.ReadInfo(data);
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<InvalidDataException>(() => PngDecoder.Encode(info, CompressionLevel.Fastest));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, AllocationBudget);
    }

    [Fact]
    public void A_png_that_compresses_far_better_than_usual_still_decodes()
    {
        // A flat picture compresses by hundreds to one, so the buffer it inflates into has to grow.
        const int size = 512;
        var raw = new byte[size * (size * 4 + 1)];
        for (var row = 0; row < size; row++)
        {
            var line = raw.AsSpan(row * (size * 4 + 1) + 1, size * 4);
            for (var x = 0; x < size; x++)
                ((ReadOnlySpan<byte>)[10, 20, 30, 128]).CopyTo(line[(x * 4)..]);
        }

        var idat = Zlib(raw);
        Assert.True(idat.Length * 16 < raw.Length);

        var encoded = PngDecoder.Encode(PngDecoder.ReadInfo(Png(size, size, 8, 6, idat)), CompressionLevel.Fastest);
        var color = Unzlib(encoded.Data);
        var alpha = Unzlib(encoded.SoftMask!);

        Assert.Equal(size * size * 3, color.Length);
        Assert.Equal(new byte[] { 10, 20, 30 }, color[^3..]);
        Assert.Equal(size * size, alpha.Length);
        Assert.All(alpha, a => Assert.Equal((byte)128, a));
    }

    // ---- what the rest of Papira sees ----

    [Fact]
    public void A_picture_damaged_past_its_header_fails_when_it_is_drawn()
    {
        // The header is sound, so the picture can be measured; the pixels are only read when the document
        // is written, and that is where the damage shows.
        var image = Image.FromBytes(CorruptPng());

        Assert.Equal(1, image.Width);
        Assert.Throws<InvalidDataException>(() => image.Encoded);
    }

    [Fact]
    public void A_picture_in_html_damaged_past_its_header_is_left_out()
    {
        var uri = "data:image/png;base64," + Convert.ToBase64String(CorruptPng());
        var pdf = Inspect(Generate(c => c.Html($"<p>once</p><img src=\"{uri}\" width=\"40\"><p>sonra</p>")));

        Assert.Equal("once\nsonra\n", pdf.ExtractText());
        Assert.DoesNotContain("/Subtype/Image", pdf.Raw, StringComparison.Ordinal);
    }

    // ---- making the files ----

    /// <summary>A one-pixel PNG with transparency, so it is decoded, whose data is not a deflate stream.</summary>
    private static byte[] CorruptPng() => Png(1, 1, 8, 6, [0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF]);

    private static byte[] LossyWebp(int width, int height, byte[] partition, byte[] tokens)
    {
        var frame = new byte[10 + partition.Length + tokens.Length];

        // A key frame (bit 0 clear) that is shown (bit 4), with the size of its first partition above.
        var tag = (partition.Length << 5) | (1 << 4);
        frame[0] = (byte)tag;
        frame[1] = (byte)(tag >> 8);
        frame[2] = (byte)(tag >> 16);
        frame[3] = 0x9D;
        frame[4] = 0x01;
        frame[5] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(6), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8), (ushort)height);
        partition.CopyTo(frame, 10);
        tokens.CopyTo(frame, 10 + partition.Length);

        return Riff(Chunk("VP8 ", frame));
    }

    private static byte[] Chunk(string tag, byte[] payload)
    {
        var chunk = new byte[8 + payload.Length + (payload.Length & 1)];
        Encoding.ASCII.GetBytes(tag).CopyTo(chunk, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)payload.Length);
        payload.CopyTo(chunk, 8);
        return chunk;
    }

    private static byte[] Riff(byte[] chunks)
    {
        var data = new byte[12 + chunks.Length];
        "RIFF"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)(4 + chunks.Length));
        "WEBP"u8.CopyTo(data.AsSpan(8));
        chunks.CopyTo(data, 12);
        return data;
    }

    /// <summary>A PNG with the given header and data. Papira does not check the checksums, so they are left zero.</summary>
    private static byte[] Png(int width, int height, int bitDepth, int colorType, byte[] idat)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = (byte)bitDepth;
        header[9] = (byte)colorType;

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WritePngChunk(png, "IHDR", header);
        WritePngChunk(png, "IDAT", idat);
        WritePngChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WritePngChunk(Stream png, string type, byte[] body)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, body.Length);
        png.Write(length);
        png.Write(Encoding.ASCII.GetBytes(type));
        png.Write(body);
        png.Write([0, 0, 0, 0]);
    }

    private static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.SmallestSize))
            zlib.Write(data);

        return output.ToArray();
    }

    private static byte[] Unzlib(byte[] data)
    {
        using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Writes bits the way a lossless WebP stream holds them: lowest bit of each byte first.</summary>
    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private int _used = 8;

        public void Write(uint value, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (_used == 8)
                {
                    _bytes.Add(0);
                    _used = 0;
                }

                _bytes[^1] |= (byte)(((value >> i) & 1) << _used++);
            }
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
