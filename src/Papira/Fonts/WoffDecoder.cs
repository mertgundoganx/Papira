using System.Buffers.Binary;
using System.IO.Compression;

namespace Papira.Fonts;

/// <summary>
/// Unpacks the two web font formats, WOFF 1.0 and WOFF2, into the OpenType file they were made from, so
/// that the rest of Papira reads a web font exactly as it reads a .ttf or .otf. A web font is unpacked once,
/// when it is loaded; nothing else ever sees the packed form.
/// </summary>
/// <remarks>
/// WOFF 1.0 compresses each table with zlib. WOFF2 compresses all of them together with Brotli, and may
/// first rewrite the outlines (glyf and loca) and the horizontal metrics (hmtx) into a form that compresses
/// better; those are rebuilt here as the W3C recommendation describes. A WOFF2 file may also hold a whole
/// collection. The sizes a file states are checked against what it really holds, never trusted to set
/// aside memory, and nothing is unpacked past <see cref="MaxFontSize"/>.
/// </remarks>
internal static class WoffDecoder
{
    private const uint SignatureWoff = 0x774F4646; // 'wOFF'
    private const uint SignatureWoff2 = 0x774F4632; // 'wOF2'
    private const uint TagTtcf = 0x74746366; // 'ttcf'

    /// <summary>
    /// The largest font Papira unpacks a web font into. The largest fonts in use — a whole CJK family with
    /// tens of thousands of glyphs — come to a few tens of megabytes; a web font that would unpack to more is
    /// far more likely to be a few bytes written to unpack to gigabytes. It is the same limit a picture has.
    /// </summary>
    public const int MaxFontSize = 64 << 20;

    // A collection holds a family's faces; the system font index reads no more of them than this either.
    private const int MaxFaces = 256;

    /// <summary>
    /// How many times larger than its packed form a web font may unpack to, past <see cref="RatioFloor"/>.
    /// Real fonts pack to a half or a quarter of their size; a thousandfold is only reached by long runs of
    /// one byte, which no font holds but a few bytes written to fill memory are made of.
    /// </summary>
    private const int MaxRatio = 1000;

    /// <summary>Below this a font is small enough that how well it packs does not matter.</summary>
    private const int RatioFloor = 1 << 20;

    // Unpacked data is read into a buffer that starts at this size and doubles as the data keeps coming, so
    // that a size a file states but does not hold never has memory set aside for it.
    private const int InitialChunk = 64 * 1024;

    private static readonly uint TagGlyf = TrueTypeFont.Tag("glyf");
    private static readonly uint TagLoca = TrueTypeFont.Tag("loca");
    private static readonly uint TagHmtx = TrueTypeFont.Tag("hmtx");
    private static readonly uint TagHhea = TrueTypeFont.Tag("hhea");
    private static readonly uint TagHead = TrueTypeFont.Tag("head");

    /// <summary>The tags WOFF2 writes as a single byte, in the order the recommendation numbers them.</summary>
    private static readonly uint[] KnownTags =
    [
        .. new[]
        {
            "cmap", "head", "hhea", "hmtx", "maxp", "name", "OS/2", "post", "cvt ", "fpgm", "glyf", "loca", "prep",
            "CFF ", "VORG", "EBDT", "EBLC", "gasp", "hdmx", "kern", "LTSH", "PCLT", "VDMX", "vhea", "vmtx", "BASE",
            "GDEF", "GPOS", "GSUB", "EBSC", "JSTF", "MATH", "CBDT", "CBLC", "COLR", "CPAL", "SVG ", "sbix", "acnt",
            "avar", "bdat", "bloc", "bsln", "cvar", "fdsc", "feat", "fmtx", "fvar", "gvar", "hsty", "just", "lcar",
            "mort", "morx", "opbd", "prop", "trak", "Zapf", "Silf", "Glat", "Gloc", "Feat", "Sill",
        }.Select(TrueTypeFont.Tag),
    ];

    /// <summary>True when the data is a WOFF or WOFF2 file.</summary>
    public static bool IsWoff(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(data) is SignatureWoff or SignatureWoff2;

    /// <summary>
    /// The OpenType file a web font was made from; any other data is given back as it is.
    /// </summary>
    /// <exception cref="InvalidDataException">The web font is malformed, or unpacks to more than Papira supports.</exception>
    public static byte[] Unwrap(byte[] data)
    {
        if (data.Length < 4)
            return data;

        var signature = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (signature is not (SignatureWoff or SignatureWoff2))
            return data;

        try
        {
            return signature == SignatureWoff ? DecodeWoff(data) : DecodeWoff2(data);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException or IOException)
        {
            // Every offset is checked before it is used; this only catches a slip the checks did not foresee,
            // and a compressed stream the decompressor itself refuses, such as a zlib stream that asks for a
            // preset dictionary.
            throw new InvalidDataException("The web font is malformed.", e);
        }
    }

    /// <summary>
    /// How large the data a font file holds says it unpacks to, read from its table directory without
    /// unpacking anything: the tables of a web font, each of which has to unpack to exactly what it says, or
    /// the file itself for any other font. A directory that cannot be read gives the size of the file, which
    /// unpacking then refuses as soon as it reads the directory.
    /// </summary>
    public static long ClaimedSize(byte[] data)
    {
        if (!IsWoff(data))
            return data.Length;

        try
        {
            return BinaryPrimitives.ReadUInt32BigEndian(data) == SignatureWoff ? ClaimedWoff(data) : ClaimedWoff2(data);
        }
        catch (InvalidDataException)
        {
            return data.Length;
        }
    }

    private static long ClaimedWoff(byte[] data)
    {
        const int headerSize = 44;
        const int entrySize = 20;
        var numTables = data.Length >= headerSize ? U16(data, 12) : 0;
        if (headerSize + (long)numTables * entrySize > data.Length)
            return data.Length;

        long total = 0;
        for (var i = 0; i < numTables; i++)
            total += U32(data, headerSize + i * entrySize + 12);

        return Math.Max(total, data.Length);
    }

    private static long ClaimedWoff2(byte[] data)
    {
        const int headerSize = 48;
        if (data.Length < headerSize)
            return data.Length;

        // The tables unpack into one stream, from which the rewritten ones are then rebuilt: both are held at
        // once, so both count.
        var reader = new Reader(data, headerSize);
        long total = 0;
        for (var i = U16(data, 12); i > 0; i--)
        {
            var flags = reader.Byte();
            var tag = (flags & 0x3F) == 0x3F ? reader.U32() : KnownTags[flags & 0x3F];
            var version = flags >> 6;
            total += reader.Base128();
            var transformed = tag == TagGlyf || tag == TagLoca ? version != 3 : version != 0;
            if (transformed)
                total += reader.Base128();
        }

        return Math.Max(total, data.Length);
    }

    // ---- WOFF 1.0 ----------------------------------------------------------------------------------

    private static byte[] DecodeWoff(byte[] data)
    {
        const int headerSize = 44;
        const int entrySize = 20;
        if (data.Length < headerSize)
            throw Malformed("the header is cut off");

        var flavor = U32(data, 4);
        var numTables = U16(data, 12);
        if (numTables == 0 || headerSize + (long)numTables * entrySize > data.Length)
            throw Malformed("the table directory is empty or cut off");

        var tables = new List<(uint Tag, byte[] Data)>(numTables);
        var seen = new HashSet<uint>();
        long total = 12 + 16L * numTables;

        for (var i = 0; i < numTables; i++)
        {
            var entry = headerSize + i * entrySize;
            var tag = U32(data, entry);
            long offset = U32(data, entry + 4), compressed = U32(data, entry + 8), original = U32(data, entry + 12);

            if (!seen.Add(tag))
                throw Malformed("a table is listed twice");

            if (offset < headerSize + (long)numTables * entrySize || offset + compressed > data.Length)
                throw Malformed("a table lies outside the file");

            // A table is stored as it is when compressing it would not have made it smaller.
            if (compressed > original)
                throw Malformed("a table is larger packed than unpacked");

            total += Align4(original);
            if (total > MaxFontSize)
                throw TooLarge();

            if (total > RatioFloor && total > (long)MaxRatio * data.Length)
                throw Malformed("the tables unpack to over a thousand times the size of the file");

            var payload = data.AsSpan((int)offset, (int)compressed);
            if (compressed == original)
            {
                tables.Add((tag, payload.ToArray()));
                continue;
            }

            using var input = new MemoryStream(data, (int)offset, (int)compressed, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            tables.Add((tag, ReadExactly(zlib, (int)original)));
        }

        return WriteFont(flavor, tables);
    }

    /// <summary>
    /// Reads exactly <paramref name="expected"/> bytes. A stream that ends sooner, or goes on longer, does
    /// not hold what its file says it does.
    /// </summary>
    private static byte[] ReadExactly(Stream stream, int expected)
    {
        var buffer = new byte[Math.Min(expected, InitialChunk)];
        var filled = 0;
        while (filled < expected)
        {
            if (filled == buffer.Length)
                Array.Resize(ref buffer, (int)Math.Min(expected, buffer.Length * 2L));

            var read = stream.Read(buffer, filled, buffer.Length - filled);
            if (read == 0)
                throw Malformed("a table unpacks to less than its stated length");

            filled += read;
        }

        if (stream.ReadByte() >= 0)
            throw Malformed("a table unpacks to more than its stated length");

        return buffer;
    }

    // ---- WOFF2 -------------------------------------------------------------------------------------

    /// <summary>One table of a WOFF2 file: where it is in the unpacked stream, and how it was rewritten.</summary>
    private sealed record Woff2Table(uint Tag, bool Transformed, int Offset, int Length);

    private static byte[] DecodeWoff2(byte[] data)
    {
        const int headerSize = 48;
        if (data.Length < headerSize)
            throw Malformed("the header is cut off");

        var flavor = U32(data, 4);
        var numTables = U16(data, 12);
        var compressedSize = U32(data, 20);
        if (numTables == 0)
            throw Malformed("the font has no tables");

        var reader = new Reader(data, headerSize);
        var tables = new Woff2Table[numTables];
        long streamLength = 0;

        for (var i = 0; i < numTables; i++)
        {
            var flags = reader.Byte();
            var tag = (flags & 0x3F) == 0x3F ? reader.U32() : KnownTags[flags & 0x3F];
            var version = flags >> 6;
            var original = reader.Base128();

            // The outlines are rewritten unless version 3 says otherwise; any other table is stored as it is
            // unless its version says otherwise, and only the metrics have a rewritten form.
            bool transformed;
            if (tag == TagGlyf || tag == TagLoca)
            {
                transformed = version != 3;
                if (version is 1 or 2)
                    throw Malformed("the outlines use a transform that is not defined");
            }
            else
            {
                transformed = version != 0;
                if (transformed && (tag != TagHmtx || version != 1))
                    throw Malformed("a table uses a transform that is not defined");
            }

            var length = transformed ? reader.Base128() : original;
            if (tag == TagLoca && transformed && length != 0)
                throw Malformed("a rewritten 'loca' table has data of its own");

            if (original > MaxFontSize || length > MaxFontSize)
                throw TooLarge();

            tables[i] = new Woff2Table(tag, transformed, (int)streamLength, (int)length);
            streamLength += length;
            if (streamLength > MaxFontSize)
                throw TooLarge();
        }

        var faces = new List<(uint Flavor, int[] Tables)>();
        var collection = flavor == TagTtcf;
        if (collection)
        {
            var collectionVersion = reader.U32();
            if (collectionVersion is not (0x00010000 or 0x00020000))
                throw Malformed("the collection header has an unknown version");

            var faceCount = reader.UInt255();
            if (faceCount is 0 or > MaxFaces)
                throw Malformed("the collection lists no faces, or too many");

            for (var f = 0; f < faceCount; f++)
            {
                var tableCount = reader.UInt255();
                var faceFlavor = reader.U32();
                if (tableCount == 0)
                    throw Malformed("a face of the collection has no tables");

                var indices = new int[tableCount];
                for (var t = 0; t < tableCount; t++)
                {
                    indices[t] = reader.UInt255();
                    if (indices[t] >= numTables)
                        throw Malformed("a face of the collection names a table that does not exist");
                }

                faces.Add((faceFlavor, indices));
            }
        }
        else
        {
            faces.Add((flavor, Enumerable.Range(0, numTables).ToArray()));
        }

        foreach (var (_, indices) in faces)
        {
            var tags = new HashSet<uint>();
            foreach (var index in indices)
            {
                if (!tags.Add(tables[index].Tag))
                    throw Malformed("a face lists a table twice");
            }
        }

        if ((long)reader.Position + compressedSize > data.Length)
            throw Malformed("the compressed data is cut off");

        if (streamLength > RatioFloor && streamLength > (long)MaxRatio * compressedSize)
            throw Malformed("the tables unpack to over a thousand times their packed size");

        var stream = Brotli(data.AsSpan(reader.Position, (int)compressedSize), (int)streamLength);
        var rebuilt = Rebuild(tables, faces, stream);

        if (!collection)
            return WriteFont(flavor, [.. Enumerable.Range(0, numTables).Select(i => (tables[i].Tag, rebuilt[i]))]);

        return WriteCollection(faces, tables, rebuilt);
    }

    /// <summary>
    /// Unpacks the Brotli stream that holds every table. The buffer grows as the data arrives rather than
    /// being sized by what the directory claims, and the stream has to come to exactly that length.
    /// </summary>
    private static byte[] Brotli(ReadOnlySpan<byte> source, int expected)
    {
        var output = new byte[Math.Min(expected, Math.Max(InitialChunk, source.Length * 4L))];
        // The decoder is a struct that keeps its state between calls, so it is not held by a using
        // statement, which would hand each call a copy.
        var decoder = new BrotliDecoder();
        try
        {
            return Decompress(ref decoder, source, expected, output);
        }
        finally
        {
            decoder.Dispose();
        }
    }

    private static byte[] Decompress(ref BrotliDecoder decoder, ReadOnlySpan<byte> source, int expected, byte[] output)
    {
        var written = 0;
        var consumed = 0;
        while (true)
        {
            var status = decoder.Decompress(source[consumed..], output.AsSpan(written), out var read, out var wrote);
            consumed += read;
            written += wrote;

            switch (status)
            {
                case System.Buffers.OperationStatus.Done:
                    if (written != expected)
                        throw Malformed("the tables unpack to less than their stated length");

                    return output;

                case System.Buffers.OperationStatus.DestinationTooSmall:
                    if (output.Length >= expected)
                        throw Malformed("the tables unpack to more than their stated length");

                    Array.Resize(ref output, (int)Math.Min(expected, output.Length * 2L));
                    break;

                case System.Buffers.OperationStatus.NeedMoreData:
                    throw Malformed("the compressed data is cut off");

                default:
                    throw Malformed("the compressed data is damaged");
            }
        }
    }

    /// <summary>
    /// The data of every table as an OpenType file holds it: the rewritten outlines and metrics rebuilt,
    /// everything else cut out of the unpacked stream.
    /// </summary>
    private static byte[][] Rebuild(Woff2Table[] tables, List<(uint Flavor, int[] Tables)> faces, byte[] stream)
    {
        var rebuilt = new byte[]?[tables.Length];
        var outlines = new Dictionary<int, Outlines>();

        foreach (var (_, indices) in faces)
        {
            int glyf = -1, loca = -1, hmtx = -1, hhea = -1, head = -1;
            foreach (var index in indices)
            {
                var tag = tables[index].Tag;
                if (tag == TagGlyf) glyf = index;
                else if (tag == TagLoca) loca = index;
                else if (tag == TagHmtx) hmtx = index;
                else if (tag == TagHhea) hhea = index;
                else if (tag == TagHead) head = index;
            }

            var glyfTransformed = glyf >= 0 && tables[glyf].Transformed;
            var locaTransformed = loca >= 0 && tables[loca].Transformed;
            if (glyfTransformed != locaTransformed)
                throw Malformed("only one of 'glyf' and 'loca' is rewritten");

            Outlines? faceOutlines = null;
            if (glyfTransformed)
            {
                if (!outlines.TryGetValue(glyf, out faceOutlines))
                {
                    faceOutlines = RebuildOutlines(Slice(stream, tables[glyf]));
                    outlines[glyf] = faceOutlines;
                    rebuilt[glyf] = faceOutlines.Glyf;
                }

                rebuilt[loca] = faceOutlines.Loca;

                // The rebuilt 'loca' is in the format the rewritten outlines name, and 'head' has to say so.
                if (head >= 0 && rebuilt[head] == null && tables[head].Length >= 54)
                {
                    var headData = Slice(stream, tables[head]).ToArray();
                    BinaryPrimitives.WriteInt16BigEndian(headData.AsSpan(50), (short)faceOutlines.IndexFormat);
                    rebuilt[head] = headData;
                }
            }

            if (hmtx >= 0 && tables[hmtx].Transformed && rebuilt[hmtx] == null)
            {
                // The rewritten metrics leave out what the outlines already say, so they need the outlines.
                if (faceOutlines == null || hhea < 0 || tables[hhea].Length < 36)
                    throw Malformed("the rewritten 'hmtx' table has no outlines or 'hhea' table to be rebuilt from");

                var numberOfHMetrics = BinaryPrimitives.ReadUInt16BigEndian(Slice(stream, tables[hhea])[34..]);
                rebuilt[hmtx] = RebuildMetrics(Slice(stream, tables[hmtx]), faceOutlines.XMins, numberOfHMetrics);
            }
        }

        var result = new byte[tables.Length][];
        for (var i = 0; i < tables.Length; i++)
        {
            if (rebuilt[i] == null && tables[i].Transformed)
                throw Malformed("a rewritten table belongs to no face that can rebuild it");

            result[i] = rebuilt[i] ?? Slice(stream, tables[i]).ToArray();
        }

        return result;
    }

    private static ReadOnlySpan<byte> Slice(byte[] stream, Woff2Table table) => stream.AsSpan(table.Offset, table.Length);

    /// <summary>The rebuilt outlines of a face, with the left edge of each glyph, which the metrics may leave out.</summary>
    private sealed record Outlines(byte[] Glyf, byte[] Loca, short[] XMins, int IndexFormat);

    /// <summary>
    /// Rebuilds 'glyf' and 'loca' from the rewritten outlines: the numbers of contours, points, flags,
    /// coordinates, components, boxes and instructions are each stored in a stream of their own, and the
    /// glyphs are put back together from them one at a time.
    /// </summary>
    private static Outlines RebuildOutlines(ReadOnlySpan<byte> source)
    {
        const int headerSize = 36;
        if (source.Length < headerSize)
            throw Malformed("the rewritten 'glyf' table is cut off");

        var optionFlags = BinaryPrimitives.ReadUInt16BigEndian(source[2..]);
        int numGlyphs = BinaryPrimitives.ReadUInt16BigEndian(source[4..]);
        int indexFormat = BinaryPrimitives.ReadUInt16BigEndian(source[6..]);

        var position = (long)headerSize;
        ReadOnlySpan<byte> Next(int index, ReadOnlySpan<byte> all)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(all[(8 + index * 4)..]);
            if (position + size > all.Length)
                throw Malformed("a stream of the rewritten 'glyf' table lies outside it");

            var stream = all.Slice((int)position, (int)size);
            position += size;
            return stream;
        }

        var contourCounts = Next(0, source);
        var pointCounts = Next(1, source);
        var flagStream = Next(2, source);
        var glyphStream = Next(3, source);
        var compositeStream = Next(4, source);
        var boxes = Next(5, source);
        var instructionStream = Next(6, source);

        var overlaps = ReadOnlySpan<byte>.Empty;
        if ((optionFlags & 1) != 0)
        {
            var size = (numGlyphs + 7) >> 3;
            if (position + size > source.Length)
                throw Malformed("the overlap bitmap of the rewritten 'glyf' table is cut off");

            overlaps = source.Slice((int)position, size);
        }

        var boxBitmapSize = ((numGlyphs + 31) >> 5) << 2;
        if (contourCounts.Length < numGlyphs * 2 || boxes.Length < boxBitmapSize)
            throw Malformed("the rewritten 'glyf' table has fewer glyphs than it says");

        var boxBitmap = boxes[..boxBitmapSize];
        var boxStream = boxes[boxBitmapSize..];
        int points = 0, flags = 0, glyphs = 0, composites = 0, boxIndex = 0, instructions = 0;

        var output = new GlyphWriter(Math.Min(source.Length * 2, MaxFontSize));
        var offsets = new uint[numGlyphs + 1];
        var xMins = new short[numGlyphs];

        var xs = new int[64];
        var ys = new int[64];
        var onCurve = new bool[64];
        var ends = new ushort[16];

        for (var glyph = 0; glyph < numGlyphs; glyph++)
        {
            offsets[glyph] = (uint)output.Length;
            var contours = BinaryPrimitives.ReadInt16BigEndian(contourCounts[(glyph * 2)..]);
            var hasBox = (boxBitmap[glyph >> 3] & (0x80 >> (glyph & 7))) != 0;

            if (contours == 0)
            {
                // An empty glyph — a space — has nothing to put a box around.
                if (hasBox)
                    throw Malformed("an empty glyph has a bounding box");

                continue;
            }

            short xMin, yMin, xMax, yMax;
            if (contours < 0)
            {
                // A composite glyph is made of others; its box cannot be worked out from points of its own.
                if (!hasBox)
                    throw Malformed("a composite glyph has no bounding box");

                (xMin, yMin, xMax, yMax) = ReadBox(boxStream, ref boxIndex);

                var start = composites;
                var hasInstructions = false;
                bool more;
                do
                {
                    if (composites + 4 > compositeStream.Length)
                        throw Malformed("the components of a glyph are cut off");

                    var componentFlags = BinaryPrimitives.ReadUInt16BigEndian(compositeStream[composites..]);
                    composites += 4 + ((componentFlags & 0x0001) != 0 ? 4 : 2);
                    if ((componentFlags & 0x0008) != 0)
                        composites += 2;
                    else if ((componentFlags & 0x0040) != 0)
                        composites += 4;
                    else if ((componentFlags & 0x0080) != 0)
                        composites += 8;

                    if (composites > compositeStream.Length)
                        throw Malformed("the components of a glyph are cut off");

                    hasInstructions |= (componentFlags & 0x0100) != 0;
                    more = (componentFlags & 0x0020) != 0;
                }
                while (more);

                output.I16(-1);
                output.Box(xMin, yMin, xMax, yMax);
                output.Bytes(compositeStream[start..composites]);

                if (hasInstructions)
                {
                    var length = UInt255(glyphStream, ref glyphs);
                    output.U16(length);
                    output.Bytes(Take(instructionStream, ref instructions, length));
                }
            }
            else
            {
                if (ends.Length < contours)
                    ends = new ushort[contours];

                var count = 0;
                for (var c = 0; c < contours; c++)
                {
                    count += UInt255(pointCounts, ref points);
                    if (count > ushort.MaxValue)
                        throw Malformed("a glyph has more points than a glyph can hold");

                    ends[c] = (ushort)(count - 1);
                }

                if (flags + count > flagStream.Length)
                    throw Malformed("the flags of a glyph are cut off");

                if (xs.Length < count)
                {
                    var size = Math.Max(count, xs.Length * 2);
                    xs = new int[size];
                    ys = new int[size];
                    onCurve = new bool[size];
                }

                DecodeTriplets(flagStream.Slice(flags, count), glyphStream, ref glyphs, xs, ys, onCurve);
                flags += count;

                var instructionLength = UInt255(glyphStream, ref glyphs);
                var instructionBytes = Take(instructionStream, ref instructions, instructionLength);

                if (hasBox)
                {
                    (xMin, yMin, xMax, yMax) = ReadBox(boxStream, ref boxIndex);
                }
                else
                {
                    (xMin, yMin, xMax, yMax) = (0, 0, 0, 0);
                    if (count > 0)
                    {
                        int left = xs[0], bottom = ys[0], right = xs[0], top = ys[0];
                        for (var p = 1; p < count; p++)
                        {
                            left = Math.Min(left, xs[p]);
                            right = Math.Max(right, xs[p]);
                            bottom = Math.Min(bottom, ys[p]);
                            top = Math.Max(top, ys[p]);
                        }

                        (xMin, yMin, xMax, yMax) = (Clamp(left), Clamp(bottom), Clamp(right), Clamp(top));
                    }
                }

                var overlap = !overlaps.IsEmpty && (overlaps[glyph >> 3] & (0x80 >> (glyph & 7))) != 0;

                output.I16(contours);
                output.Box(xMin, yMin, xMax, yMax);
                for (var c = 0; c < contours; c++)
                    output.U16(ends[c]);

                output.U16(instructionLength);
                output.Bytes(instructionBytes);
                output.Points(xs.AsSpan(0, count), ys.AsSpan(0, count), onCurve.AsSpan(0, count), overlap);
            }

            xMins[glyph] = xMin;

            // Each glyph starts on a four-byte boundary, which the short form of 'loca' needs to be even.
            output.Pad4();
        }

        offsets[numGlyphs] = (uint)output.Length;

        byte[] loca;
        if (indexFormat == 0)
        {
            if (output.Length / 2 > ushort.MaxValue)
                throw Malformed("the outlines are too large for the short form of 'loca'");

            loca = new byte[(numGlyphs + 1) * 2];
            for (var i = 0; i <= numGlyphs; i++)
                BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(i * 2), (ushort)(offsets[i] / 2));
        }
        else
        {
            loca = new byte[(numGlyphs + 1) * 4];
            for (var i = 0; i <= numGlyphs; i++)
                BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(i * 4), offsets[i]);
        }

        return new Outlines(output.ToArray(), loca, xMins, indexFormat == 0 ? 0 : 1);
    }

    /// <summary>
    /// The points of a simple glyph. Each point has a flag byte, which says whether it is on the curve and
    /// how its move from the previous point is packed into the one to four bytes that follow.
    /// </summary>
    private static void DecodeTriplets(ReadOnlySpan<byte> flags, ReadOnlySpan<byte> data, ref int position, int[] xs, int[] ys, bool[] onCurve)
    {
        int x = 0, y = 0;
        for (var i = 0; i < flags.Length; i++)
        {
            var flag = flags[i];
            onCurve[i] = flag >> 7 == 0;
            flag &= 0x7F;

            var size = flag switch { < 84 => 1, < 120 => 2, < 124 => 3, _ => 4 };
            if (position + size > data.Length)
                throw Malformed("the coordinates of a glyph are cut off");

            var bytes = data.Slice(position, size);
            position += size;

            int dx, dy;
            if (flag < 10)
            {
                dx = 0;
                dy = WithSign(flag, ((flag & 14) << 7) + bytes[0]);
            }
            else if (flag < 20)
            {
                dx = WithSign(flag, (((flag - 10) & 14) << 7) + bytes[0]);
                dy = 0;
            }
            else if (flag < 84)
            {
                var b0 = flag - 20;
                dx = WithSign(flag, 1 + (b0 & 0x30) + (bytes[0] >> 4));
                dy = WithSign(flag >> 1, 1 + ((b0 & 0x0C) << 2) + (bytes[0] & 0x0F));
            }
            else if (flag < 120)
            {
                var b0 = flag - 84;
                dx = WithSign(flag, 1 + ((b0 / 12) << 8) + bytes[0]);
                dy = WithSign(flag >> 1, 1 + (((b0 % 12) >> 2) << 8) + bytes[1]);
            }
            else if (flag < 124)
            {
                dx = WithSign(flag, (bytes[0] << 4) + (bytes[1] >> 4));
                dy = WithSign(flag >> 1, ((bytes[1] & 0x0F) << 8) + bytes[2]);
            }
            else
            {
                dx = WithSign(flag, (bytes[0] << 8) + bytes[1]);
                dy = WithSign(flag >> 1, (bytes[2] << 8) + bytes[3]);
            }

            x += dx;
            y += dy;
            xs[i] = x;
            ys[i] = y;
        }
    }

    private static int WithSign(int flag, int value) => (flag & 1) != 0 ? value : -value;

    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    private static (short, short, short, short) ReadBox(ReadOnlySpan<byte> boxes, ref int position)
    {
        if (position + 8 > boxes.Length)
            throw Malformed("the bounding boxes of the glyphs are cut off");

        var box = boxes.Slice(position, 8);
        position += 8;
        return (
            BinaryPrimitives.ReadInt16BigEndian(box),
            BinaryPrimitives.ReadInt16BigEndian(box[2..]),
            BinaryPrimitives.ReadInt16BigEndian(box[4..]),
            BinaryPrimitives.ReadInt16BigEndian(box[6..]));
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> stream, ref int position, int length)
    {
        if (position + length > stream.Length)
            throw Malformed("the instructions of a glyph are cut off");

        var bytes = stream.Slice(position, length);
        position += length;
        return bytes;
    }

    /// <summary>
    /// Rebuilds 'hmtx'. The rewritten table may leave out the left side bearings, since they equal the left
    /// edge of each glyph's box, which the outlines already hold.
    /// </summary>
    private static byte[] RebuildMetrics(ReadOnlySpan<byte> source, short[] xMins, int numberOfHMetrics)
    {
        if (source.Length < 1)
            throw Malformed("the rewritten 'hmtx' table is empty");

        var flags = source[0];
        var hasBearings = (flags & 1) == 0;
        var hasMonospacedBearings = (flags & 2) == 0;
        if ((flags & 0xFC) != 0 || (hasBearings && hasMonospacedBearings))
            throw Malformed("the rewritten 'hmtx' table has flags that are not defined");

        var numGlyphs = xMins.Length;
        var metrics = Math.Min(numberOfHMetrics, numGlyphs);
        var expected = 1 + (metrics * 2) + (hasBearings ? metrics * 2 : 0) + (hasMonospacedBearings ? (numGlyphs - metrics) * 2 : 0);
        if (source.Length != expected)
            throw Malformed("the rewritten 'hmtx' table is not the length its glyphs need");

        var advances = source.Slice(1, metrics * 2);
        var bearings = hasBearings ? source.Slice(1 + metrics * 2, metrics * 2) : default;
        var rest = hasMonospacedBearings ? source[(1 + metrics * 2 + (hasBearings ? metrics * 2 : 0))..] : default;

        var table = new byte[metrics * 4 + (numGlyphs - metrics) * 2];
        for (var i = 0; i < metrics; i++)
        {
            advances.Slice(i * 2, 2).CopyTo(table.AsSpan(i * 4));
            var bearing = hasBearings ? BinaryPrimitives.ReadInt16BigEndian(bearings[(i * 2)..]) : xMins[i];
            BinaryPrimitives.WriteInt16BigEndian(table.AsSpan(i * 4 + 2), bearing);
        }

        for (var i = metrics; i < numGlyphs; i++)
        {
            var bearing = hasMonospacedBearings ? BinaryPrimitives.ReadInt16BigEndian(rest[((i - metrics) * 2)..]) : xMins[i];
            BinaryPrimitives.WriteInt16BigEndian(table.AsSpan(metrics * 4 + (i - metrics) * 2), bearing);
        }

        return table;
    }

    // ---- Writing the OpenType file -----------------------------------------------------------------

    private static byte[] WriteFont(uint flavor, List<(uint Tag, byte[] Data)> tables)
    {
        var tags = tables.Select(table => table.Tag).ToArray();
        var data = tables.Select(table => table.Data).ToArray();
        return Write([(flavor, Enumerable.Range(0, tables.Count).ToArray())], tags, data, collection: false);
    }

    private static byte[] WriteCollection(List<(uint Flavor, int[] Tables)> faces, Woff2Table[] tables, byte[][] data) =>
        Write(faces, [.. tables.Select(table => table.Tag)], data, collection: true);

    /// <summary>
    /// Writes an OpenType file, or a collection of faces that share tables: the header, the directory of
    /// each face, then the data of every table once, each on a four-byte boundary.
    /// </summary>
    private static byte[] Write(List<(uint Flavor, int[] Tables)> faces, uint[] tags, byte[][] data, bool collection)
    {
        long size = collection ? 12 + 4L * faces.Count : 0;
        foreach (var (_, indices) in faces)
            size += 12 + 16L * indices.Length;

        var tableOffsets = new long[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            tableOffsets[i] = size;
            size += Align4(data[i].Length);
        }

        if (size > MaxFontSize)
            throw TooLarge();

        // The faces of a collection share their tables, and each table is summed once however many list it.
        var checksums = new uint[data.Length];
        for (var i = 0; i < data.Length; i++)
            checksums[i] = Checksum(data[i]);

        var output = new byte[size];
        var span = output.AsSpan();
        var position = 0;

        if (collection)
        {
            BinaryPrimitives.WriteUInt32BigEndian(span, TagTtcf);
            BinaryPrimitives.WriteUInt32BigEndian(span[4..], 0x00010000);
            BinaryPrimitives.WriteUInt32BigEndian(span[8..], (uint)faces.Count);
            position = 12 + 4 * faces.Count;
        }

        for (var f = 0; f < faces.Count; f++)
        {
            var (flavor, indices) = faces[f];
            if (collection)
                BinaryPrimitives.WriteUInt32BigEndian(span[(12 + 4 * f)..], (uint)position);

            // The directory is sorted by tag, as the format asks, so that a reader may search it by halving.
            var sorted = indices.OrderBy(index => tags[index]).ToArray();
            var selector = 0;
            while (2 << selector <= sorted.Length)
                selector++;

            var searchRange = (1 << selector) * 16;
            BinaryPrimitives.WriteUInt32BigEndian(span[position..], flavor);
            BinaryPrimitives.WriteUInt16BigEndian(span[(position + 4)..], (ushort)sorted.Length);
            BinaryPrimitives.WriteUInt16BigEndian(span[(position + 6)..], (ushort)searchRange);
            BinaryPrimitives.WriteUInt16BigEndian(span[(position + 8)..], (ushort)selector);
            BinaryPrimitives.WriteUInt16BigEndian(span[(position + 10)..], (ushort)(sorted.Length * 16 - searchRange));
            position += 12;

            foreach (var index in sorted)
            {
                BinaryPrimitives.WriteUInt32BigEndian(span[position..], tags[index]);
                BinaryPrimitives.WriteUInt32BigEndian(span[(position + 4)..], checksums[index]);
                BinaryPrimitives.WriteUInt32BigEndian(span[(position + 8)..], (uint)tableOffsets[index]);
                BinaryPrimitives.WriteUInt32BigEndian(span[(position + 12)..], (uint)data[index].Length);
                position += 16;
            }
        }

        for (var i = 0; i < data.Length; i++)
            data[i].CopyTo(span[(int)tableOffsets[i]..]);

        return output;
    }

    private static uint Checksum(byte[] table)
    {
        uint sum = 0;
        var i = 0;
        for (; i + 4 <= table.Length; i += 4)
            sum += BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(i));

        if (i < table.Length)
        {
            Span<byte> last = stackalloc byte[4];
            last.Clear();
            table.AsSpan(i).CopyTo(last);
            sum += BinaryPrimitives.ReadUInt32BigEndian(last);
        }

        return sum;
    }

    // ---- Reading -----------------------------------------------------------------------------------

    private static long Align4(long length) => (length + 3) & ~3L;

    private static uint U32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));

    private static ushort U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset, 2));

    /// <summary>A number of WOFF2's 255UInt16 form, which takes one byte for small values and up to three for large.</summary>
    private static int UInt255(ReadOnlySpan<byte> data, ref int position)
    {
        if (position >= data.Length)
            throw Malformed("a number is cut off");

        int code = data[position++];
        switch (code)
        {
            case 253:
                if (position + 2 > data.Length)
                    throw Malformed("a number is cut off");

                var value = BinaryPrimitives.ReadUInt16BigEndian(data[position..]);
                position += 2;
                return value;

            case 254:
            case 255:
                if (position >= data.Length)
                    throw Malformed("a number is cut off");

                return data[position++] + (code == 254 ? 253 * 2 : 253);

            default:
                return code;
        }
    }

    private static InvalidDataException Malformed(string reason) => new($"The web font is malformed: {reason}.");

    private static InvalidDataException TooLarge() =>
        new($"The web font unpacks to more than the {MaxFontSize / (1024 * 1024)} MB Papira supports.");

    /// <summary>Reads the header and directory of a WOFF2 file, checking each read against the end of the data.</summary>
    private sealed class Reader(byte[] data, int position)
    {
        public int Position => position;

        public byte Byte()
        {
            if (position >= data.Length)
                throw Malformed("the table directory is cut off");

            return data[position++];
        }

        public uint U32()
        {
            if (position + 4 > data.Length)
                throw Malformed("the table directory is cut off");

            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position));
            position += 4;
            return value;
        }

        public int UInt255() => WoffDecoder.UInt255(data, ref position);

        /// <summary>A number of WOFF2's UIntBase128 form: seven bits a byte, at most five bytes, no leading zeros.</summary>
        public uint Base128()
        {
            uint value = 0;
            for (var i = 0; i < 5; i++)
            {
                var b = Byte();
                if (i == 0 && b == 0x80)
                    throw Malformed("a length starts with a zero");

                if ((value & 0xFE000000) != 0)
                    throw Malformed("a length does not fit in 32 bits");

                value = (value << 7) | (uint)(b & 0x7F);
                if ((b & 0x80) == 0)
                    return value;
            }

            throw Malformed("a length runs on past five bytes");
        }
    }

    /// <summary>Writes rebuilt glyphs into a buffer that grows as they come, up to the size Papira supports.</summary>
    private sealed class GlyphWriter(int capacity)
    {
        private byte[] _buffer = new byte[Math.Max(capacity, 1024)];

        public int Length { get; private set; }

        public byte[] ToArray() => _buffer.AsSpan(0, Length).ToArray();

        private Span<byte> Take(int count)
        {
            var end = (long)Length + count;
            if (end > MaxFontSize)
                throw TooLarge();

            if (end > _buffer.Length)
                Array.Resize(ref _buffer, (int)Math.Min(MaxFontSize, Math.Max(end, _buffer.Length * 2L)));

            var span = _buffer.AsSpan(Length, count);
            Length = (int)end;
            return span;
        }

        public void U16(int value) => BinaryPrimitives.WriteUInt16BigEndian(Take(2), (ushort)value);

        public void I16(int value) => BinaryPrimitives.WriteInt16BigEndian(Take(2), (short)value);

        public void Bytes(ReadOnlySpan<byte> bytes) => bytes.CopyTo(Take(bytes.Length));

        public void Box(short xMin, short yMin, short xMax, short yMax)
        {
            I16(xMin);
            I16(yMin);
            I16(xMax);
            I16(yMax);
        }

        public void Pad4()
        {
            var padding = (4 - (Length & 3)) & 3;
            Take(padding).Clear();
        }

        /// <summary>
        /// The flags and coordinates of a simple glyph as 'glyf' stores them: each move from the previous
        /// point in one byte where it fits, in none where it is zero, and a flag repeated rather than written
        /// again.
        /// </summary>
        public void Points(ReadOnlySpan<int> xs, ReadOnlySpan<int> ys, ReadOnlySpan<bool> onCurve, bool overlap)
        {
            const byte onCurvePoint = 0x01, xShort = 0x02, yShort = 0x04, repeat = 0x08, xSame = 0x10, ySame = 0x20, overlapSimple = 0x40;

            var count = xs.Length;
            Span<byte> flags = count <= 512 ? stackalloc byte[count] : new byte[count];
            int previousX = 0, previousY = 0;
            for (var i = 0; i < count; i++)
            {
                int dx = xs[i] - previousX, dy = ys[i] - previousY;
                previousX = xs[i];
                previousY = ys[i];

                var flag = onCurve[i] ? onCurvePoint : (byte)0;
                if (dx == 0)
                    flag |= xSame;
                else if (dx is >= -255 and <= 255)
                    flag |= (byte)(xShort | (dx > 0 ? xSame : 0));

                if (dy == 0)
                    flag |= ySame;
                else if (dy is >= -255 and <= 255)
                    flag |= (byte)(yShort | (dy > 0 ? ySame : 0));

                flags[i] = flag;
            }

            if (overlap && count > 0)
                flags[0] |= overlapSimple;

            for (var i = 0; i < count;)
            {
                var run = 0;
                while (i + 1 + run < count && flags[i + 1 + run] == flags[i] && run < 255)
                    run++;

                if (run > 0)
                {
                    var pair = Take(2);
                    pair[0] = (byte)(flags[i] | repeat);
                    pair[1] = (byte)run;
                }
                else
                {
                    Take(1)[0] = flags[i];
                }

                i += 1 + run;
            }

            Coordinates(xs, flags, xShort, xSame);
            Coordinates(ys, flags, yShort, ySame);
        }

        private void Coordinates(ReadOnlySpan<int> values, ReadOnlySpan<byte> flags, byte shortFlag, byte sameFlag)
        {
            var previous = 0;
            for (var i = 0; i < values.Length; i++)
            {
                var delta = values[i] - previous;
                previous = values[i];

                if ((flags[i] & shortFlag) != 0)
                    Take(1)[0] = (byte)Math.Abs(delta);
                else if ((flags[i] & sameFlag) == 0)
                    BinaryPrimitives.WriteInt16BigEndian(Take(2), (short)delta);
            }
        }
    }
}
