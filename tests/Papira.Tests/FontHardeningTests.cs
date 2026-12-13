using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using Papira.Fonts;
using Papira.Text;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Fonts built to break the font code: layout tables whose lookups call themselves or point at the same
/// data over and over, offsets past the end of the file, charstrings cut off in the middle, and pictures
/// that unpack to far more than they are. Each font is one of the test fonts with a crafted table put in
/// the place of its own; whatever the table does, the font has to load, shape and draw without crashing,
/// hanging or exhausting memory, and anything it cannot do is reported as an InvalidDataException.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class FontHardeningTests
{
    private static byte[] FontFile(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", file));

    private static byte[] SourceSans => FontFile("SourceSans3-subset.otf");

    // ---- Context rules that run lookups ------------------------------------------------------------

    [Fact]
    public void A_context_rule_that_runs_its_own_lookup_does_not_overflow_the_stack()
    {
        // Lookup 0 matches any glyph and runs lookup 0 on it again, which without a limit never ends.
        var gsub = Gsub([0], Lookup(6, ChainContext([CoverageAll()], [(0, 0)])));
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        var glyphs = Shape(font, "aaaa");

        Assert.Equal(Enumerable.Repeat(font.GetGlyph('a'), 4), glyphs);
    }

    [Fact]
    public void Context_rules_that_each_run_many_lookups_stay_bounded()
    {
        // Every application runs the lookup 64 more times; nested 64 deep that is 64^64 applications.
        var records = Enumerable.Repeat<(int, int)>((0, 0), 64).ToArray();
        var gsub = Gsub([0], Lookup(6, ChainContext([CoverageAll()], records)));
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        var watch = Stopwatch.StartNew();
        var glyphs = Shape(font, "aaaa");

        Assert.Equal(4, glyphs.Length);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"shaping took {watch.Elapsed}");
    }

    [Fact]
    public void A_lookup_that_merges_glyphs_leaves_no_rule_pointing_past_the_buffer()
    {
        // The rule makes a ligature of its two glyphs, then splits the second one, which is gone by then.
        var font = TrueTypeFont.Load(SourceSansWith(out var a, out var b, out var c));
        var gsub = Gsub(
            [0],
            Lookup(6, ChainContext([CoverageAll(), CoverageAll()], [(0, 1), (1, 2)])),
            Lookup(4, Ligature(a, b, a)),
            Lookup(2, Multiple(a, c, c)));
        font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        Assert.Equal([b], Shape(font, "aa"));
    }

    [Fact]
    public void A_lookup_that_splits_a_glyph_moves_the_rest_of_the_rule_along_as_HarfBuzz_does()
    {
        // The first glyph becomes two. HarfBuzz gives the glyph it added the next position of the rule,
        // so the rule now has three positions, and the third is the second glyph of the text.
        var font = TrueTypeFont.Load(SourceSansWith(out var a, out var b, out var c));
        var gsub = Gsub(
            [0],
            Lookup(6, ChainContext([Coverage(a), Coverage(b)], [(0, 1), (2, 2)])),
            Lookup(2, Multiple(a, c, c)),
            Lookup(1, SingleDelta(CoverageAll(), 1)));
        font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        Assert.Equal([c, c, (ushort)(b + 1)], Shape(font, "ab"));
    }

    [Fact]
    public void A_rule_that_makes_a_ligature_moves_on_from_the_ligature_as_HarfBuzz_does()
    {
        // Two glyphs become one, so the rule moves on by one position, not two, and the next pair is
        // looked at from the glyph right after the ligature.
        var font = TrueTypeFont.Load(SourceSansWith(out var a, out var b, out _));
        var gsub = Gsub(
            [0],
            Lookup(6, ChainContext([Coverage(a), Coverage(a)], [(0, 1)])),
            Lookup(4, Ligature(a, b, a)));
        font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        Assert.Equal([b, b], Shape(font, "aaaa"));
    }

    [Fact]
    public void A_set_of_many_ligatures_that_do_not_match_does_not_overflow_the_stack()
    {
        var font = TrueTypeFont.Load(SourceSansWith(out var a, out var b, out _));

        // 30,000 ligatures of 64 glyphs each, none of which the text matches.
        var subtable = new Writer();
        subtable.U16(1).U16(8).U16(1).U16(14);
        subtable.Bytes(Coverage(a));
        subtable.U16(30_000);
        for (var i = 0; i < 30_000; i++)
            subtable.U16(2 + 30_000 * 2);

        subtable.U16(b).U16(64);
        for (var i = 0; i < 63; i++)
            subtable.U16(0xFFFE);

        var gsub = Gsub([0], Lookup(4, subtable.ToArray()));
        font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        Assert.Equal([a, a], Shape(font, "aa"));
    }

    // ---- Tables that point at the same data over and over ------------------------------------------

    [Fact]
    public void Subtables_that_share_their_coverage_read_it_once()
    {
        // 150 chaining rules, each with 64 backtrack, input and lookahead coverages, all of them the
        // same table. Read one by one for a font of 4,000 glyphs, that was 460 MB.
        const int subtables = 150;
        const int subtableSize = 2 + 3 * (2 + 64 * 2) + 2;
        var header = 6 + subtables * 2;
        var coverage = header + subtables * subtableSize;

        var lookup = new Writer();
        lookup.U16(6).U16(0).U16(subtables);
        for (var i = 0; i < subtables; i++)
            lookup.U16(header + i * subtableSize);

        for (var i = 0; i < subtables; i++)
        {
            var shared = coverage - (header + i * subtableSize);
            lookup.U16(3);
            for (var list = 0; list < 3; list++)
            {
                lookup.U16(64);
                for (var k = 0; k < 64; k++)
                    lookup.U16(shared);
            }

            lookup.U16(0);
        }

        lookup.Bytes(CoverageAll());

        var data = WithTables(WithGlyphCount(SourceSans, 4000), ("GSUB", Gsub([0], lookup.ToArray())));
        var font = TrueTypeFont.Load(data);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.False(font.Substitution.IsEmpty);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 32L << 20, $"reading the table allocated {allocated:N0} bytes");
    }

    [Fact]
    public void A_table_whose_rules_point_at_the_same_rules_over_and_over_is_refused()
    {
        var font = TrueTypeFont.Load(SourceSansWith(out var a, out _, out _));

        // 30,000 rule sets, each the same set of 2,000 rules: 60 million rules out of 64 KB.
        var subtable = new Writer();
        subtable.U16(1).U16(6 + 30_000 * 2).U16(30_000);
        var set = 6 + 30_000 * 2 + 6;
        for (var i = 0; i < 30_000; i++)
            subtable.U16(set);

        subtable.Bytes(Coverage(a));
        subtable.U16(2000);
        for (var i = 0; i < 2000; i++)
            subtable.U16(2 + 2000 * 2);

        subtable.U16(1).U16(0);

        font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", Gsub([0], Lookup(5, subtable.ToArray())))));

        // The font is still usable: the text is only drawn unshaped.
        Assert.True(font.Substitution.IsEmpty);
        Assert.Equal([a, a], Shape(font, "aa"));
    }

    // ---- Glyph definitions -------------------------------------------------------------------------

    [Fact]
    public void A_glyph_definition_table_pointing_past_the_end_of_the_file_is_ignored()
    {
        // The class table is 65,520 bytes past the start of the GDEF table, which is the last in the file.
        var gdef = new Writer().U32(0x00010000).U16(0xFFF0).U16(0).U16(0).U16(0).ToArray();
        var data = WithTables(SourceSans, ("GDEF", gdef));
        var font = TrueTypeFont.Load(data);

        Assert.False(font.HasGlyphClasses);

        const string family = "Papira Hardening Broken GDEF";
        FontManager.RegisterFontWithCustomName(family, data);
        var pdf = Inspect(Generate(c => c.Text("Papira").FontFamily(family)));

        Assert.Contains("Papira", pdf.ExtractText());
    }

    // ---- Compact Font Format -----------------------------------------------------------------------

    [Theory]
    [InlineData(new byte[] { 28 })]
    [InlineData(new byte[] { 139, 28, 1 })]
    [InlineData(new byte[] { 255, 0, 1 })]
    [InlineData(new byte[] { 247 })]
    public void A_charstring_that_ends_inside_a_number_is_not_followed(byte[] charstring)
    {
        var usage = new CffCharstrings.Usage(0, 0);

        Assert.False(CffCharstrings.TryMark([charstring], [], [], usage));
        Assert.Null(CffCharstrings.Rewrite(charstring, [], [], 107, 107, 107, 107, usage, 0));
    }

    [Fact]
    public void What_follows_the_end_of_a_charstring_is_carried_over_as_it_is()
    {
        // A call after endchar with no number before it: never read, and nothing to rewrite.
        byte[] charstring = [139, 139, 21, 14, 10, 29];
        var usage = new CffCharstrings.Usage(0, 0);

        Assert.True(CffCharstrings.TryMark([charstring], [], [], usage));
        Assert.Equal(charstring, CffCharstrings.Rewrite(charstring, [], [], 107, 107, 107, 107, usage, 0));
    }

    [Fact]
    public void A_call_the_walk_did_not_see_is_refused_rather_than_rewritten()
    {
        // A call with no number before it, and one to a subroutine that does not exist.
        var usage = new CffCharstrings.Usage(1, 0);

        Assert.Null(CffCharstrings.Rewrite(new byte[] { 10 }, [0], [], 107, 107, 107, 107, usage, 0));
        Assert.Null(CffCharstrings.Rewrite(new byte[] { 139 + 50, 10 }, [0], [], 107, 107, 107, 107, usage, 0));
    }

    [Fact]
    public void Subroutines_that_call_each_other_many_times_are_not_followed_without_end()
    {
        // Ten subroutines, each calling the next a hundred times: 100^10 steps to follow them all.
        var subrs = new List<ReadOnlyMemory<byte>>();
        for (var i = 0; i < 10; i++)
        {
            var body = new List<byte>();
            if (i < 9)
            {
                for (var call = 0; call < 100; call++)
                    body.AddRange([(byte)(i + 1 - 107 + 139), 10]);
            }

            body.Add(11);
            subrs.Add(body.ToArray());
        }

        byte[] charstring = [0 - 107 + 139, 10, 14];
        var watch = Stopwatch.StartNew();

        // Following them is given up, and the subset then keeps every subroutine.
        Assert.False(CffCharstrings.TryMark([charstring], subrs, [], new CffCharstrings.Usage(subrs.Count, 0)));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"the walk took {watch.Elapsed}");
    }

    [Theory]
    [InlineData(new byte[] { 28 })]
    [InlineData(new byte[] { 29, 0 })]
    [InlineData(new byte[] { 12 })]
    [InlineData(new byte[] { 247 })]
    public void A_compact_font_whose_dictionary_ends_inside_an_entry_fails_as_invalid_data(byte[] tail)
    {
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("CFF ", CompactFont(_ => tail, []))));

        Assert.Throws<InvalidDataException>(() => FontSubsetter.Subset(font, [0, 1], "ABCDEF+Broken"));
    }

    [Fact]
    public void A_compact_font_whose_private_dictionary_wraps_around_fails_as_invalid_data()
    {
        // A size so large that the end of the dictionary wraps around past the largest offset.
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("CFF ", CompactFont(_ => [.. Int(0x7FFFFFF0), .. Int(16), 18], []))));

        Assert.Throws<InvalidDataException>(() => FontSubsetter.Subset(font, [0, 1], "ABCDEF+Broken"));
    }

    [Fact]
    public void A_compact_font_whose_subroutines_lie_before_the_table_fails_as_invalid_data()
    {
        // The private dictionary follows the glyphs and places its subroutines 1,000 bytes before itself.
        byte[] privateDict = [.. Int(-1000), 19];
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("CFF ", CompactFont(trailer => [.. Int(privateDict.Length), .. Int(trailer), 18], privateDict))));

        Assert.Throws<InvalidDataException>(() => FontSubsetter.Subset(font, [0, 1], "ABCDEF+Broken"));
    }

    [Fact]
    public void A_compact_font_whose_font_selection_ends_early_fails_as_invalid_data()
    {
        // A CID-keyed font whose FDSelect, in format 0, has its format byte and nothing after it.
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("CFF ", CompactFont(
            trailer => [139, 139, 139, 12, 30, .. Int(trailer - 8), 12, 36, .. Int(trailer), 12, 37],
            [0]))));

        Assert.Throws<InvalidDataException>(() => FontSubsetter.Subset(font, [0, 1], "ABCDEF+Broken"));
    }

    [Fact]
    public void A_compact_font_whose_index_runs_past_the_table_fails_as_invalid_data()
    {
        // A name index of 60,000 entries in a table of a few bytes.
        var cff = new Writer().U8(1).U8(0).U8(4).U8(4).U16(60_000).U8(4).U32(1);
        var font = TrueTypeFont.Load(WithTables(SourceSans, ("CFF ", cff.ToArray())));

        Assert.Throws<InvalidDataException>(() => FontSubsetter.Subset(font, [0], "ABCDEF+Broken"));
    }

    // ---- Colour glyphs -----------------------------------------------------------------------------

    [Fact]
    public void A_picture_whose_offsets_point_past_the_file_is_drawn_without_it()
    {
        var original = TrueTypeFont.Load(FontFile("PapiraTestColor.ttf"));

        // One strike, with every picture far beyond the end of the file.
        var sbix = new Writer().U16(1).U16(1).U32(1).U32(12).U16(72).U16(72);
        for (var i = 0; i <= original.GlyphCount; i++)
            sbix.U32(0x10000000u + (uint)i * 0x1000);

        var font = TrueTypeFont.Load(WithTables(FontFile("PapiraTestColor.ttf"), ("sbix", sbix.ToArray())));

        for (var glyph = 0; glyph < font.GlyphCount; glyph++)
        {
            Assert.Null(font.Colors.Bitmap((ushort)glyph));
            Assert.NotEqual(ColorGlyphKind.Bitmap, font.Colors.KindOf((ushort)glyph));
        }
    }

    [Fact]
    public void A_bitmap_location_table_pointing_past_the_file_is_drawn_without_pictures()
    {
        // One size, whose index subtables are 15 MB past the start of the table.
        var cblc = new Writer().U32(0x00030000).U32(1);
        cblc.U32(0x00F00000).U32(8).U32(1).U32(0);
        cblc.Bytes(new byte[24]);
        cblc.U16(0).U16(0xFFFF).U8(109).U8(109).U8(32).U8(1);

        var font = TrueTypeFont.Load(WithTables(FontFile("PapiraTestBitmap.ttf"), ("CBLC", cblc.ToArray())));

        for (var glyph = 0; glyph < font.GlyphCount; glyph++)
        {
            Assert.Null(font.Colors.Bitmap((ushort)glyph));
            Assert.Equal(ColorGlyphKind.None, font.Colors.KindOf((ushort)glyph));
        }
    }

    [Fact]
    public void A_drawing_that_unpacks_to_far_more_than_it_is_is_not_unpacked()
    {
        // 64 MB of zeros, which gzip makes into a few dozen kilobytes.
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var zeros = new byte[1 << 20];
            for (var i = 0; i < 64; i++)
                gzip.Write(zeros);
        }

        var font = TrueTypeFont.Load(WithTables(FontFile("PapiraTestFallback.ttf"), ("SVG ", Svg((0, 0xFFFF, packed.ToArray())))));
        Assert.False(font.Colors.IsEmpty);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Null(font.Colors.Drawing(1));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 32L << 20, $"unpacking allocated {allocated:N0} bytes");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Drawings_are_found_by_glyph_whether_or_not_the_font_lists_them_in_order(bool sorted)
    {
        var document = "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\"/></svg>"u8.ToArray();
        (int, int, byte[])[] documents = [(1, 1, document), (3, 4, document), (6, 6, document)];
        if (!sorted)
            documents = [.. Enumerable.Reverse(documents)];

        var font = TrueTypeFont.Load(WithTables(FontFile("PapiraTestFallback.ttf"), ("SVG ", Svg(documents))));

        var drawn = Enumerable.Range(0, 8).Where(glyph => font.Colors.KindOf((ushort)glyph) == ColorGlyphKind.Drawing);
        Assert.Equal([1, 3, 4, 6], drawn);
    }

    // ---- Positioning -------------------------------------------------------------------------------

    [Fact]
    public void A_long_chain_of_attached_glyphs_does_not_overflow_the_stack()
    {
        // Every glyph hangs on the one after it, as the letters of a cursive script do, along one run.
        var buffer = new ShapingBuffer();
        for (var i = 0; i < 500_000; i++)
        {
            buffer.Add(1, i, JoiningForm.Isolated);
            buffer[i].AttachType = i + 1 < 500_000 ? AttachmentKind.Cursive : AttachmentKind.None;
            buffer[i].AttachChain = 1;
            buffer[i].YOffset = 1;
        }

        GlyphPositioning.None.Apply(TrueTypeFont.Tag("latn"), buffer, rightToLeft: false);

        // Each glyph carries the height of every glyph after it, which only the whole chain gives.
        Assert.Equal(1, buffer[499_999].YOffset);
        Assert.Equal(2, buffer[499_998].YOffset);
        Assert.Equal(unchecked((short)500_000), buffer[0].YOffset);
    }

    // ---- Kerning -----------------------------------------------------------------------------------

    [Fact]
    public void Kerning_features_that_list_the_same_lookups_over_and_over_stay_bounded()
    {
        // 65,535 'kern' features, each pointing at the bytes of the feature records themselves, which read
        // as a feature of 29,294 lookups: two billion lookup indices, read once each before.
        var gpos = new Writer().U32(0x00010000).U16(10).U16(14).U16(12).U16(0).U16(0);
        gpos.U16(0xFFFF);
        for (var i = 0; i < 0xFFFF; i++)
            gpos.U32(TrueTypeFont.Tag("kern")).U16(2);

        var font = TrueTypeFont.Load(WithTables(SourceSans, ("GPOS", gpos.ToArray())));

        var watch = Stopwatch.StartNew();
        _ = font.Kerning;
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"reading the kerning took {watch.Elapsed}");
    }

    [Fact]
    public void Kerning_subtables_that_share_a_huge_coverage_table_are_read_once_and_kept_few()
    {
        // 30,000 subtables of one lookup, all the same class kerning subtable, whose coverage lists every
        // glyph 65,535 times over. Each subtable used to read the coverage afresh, glyph by glyph.
        const int subtables = 30_000;
        var gpos = new Writer().U32(0x00010000).U16(10).U16(12).U16(26);
        gpos.U16(0);
        gpos.U16(1).U32(TrueTypeFont.Tag("kern")).U16(8);
        gpos.U16(0).U16(1).U16(0);
        gpos.U16(1).U16(4);

        var subtable = 6 + subtables * 2;
        gpos.U16(2).U16(0).U16(subtables);
        for (var i = 0; i < subtables; i++)
            gpos.U16(subtable);

        // Class kerning: format 2, coverage at 22, every glyph in class 0, a 1 by 1 grid that takes 50 off.
        gpos.U16(2).U16(22).U16(0x0004).U16(0).U16(18).U16(18).U16(1).U16(1).U16(unchecked((ushort)-50));
        gpos.U16(2).U16(0);
        gpos.U16(2).U16(0xFFFF);
        for (var i = 0; i < 0xFFFF; i++)
            gpos.U16(0).U16(0xFFFF).U16(0);

        var font = TrueTypeFont.Load(WithTables(SourceSans, ("GPOS", gpos.ToArray())));

        var watch = Stopwatch.StartNew();
        var kerning = font.Kerning;
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"reading the kerning took {watch.Elapsed}");

        // The table is still read: the first subtable that covers a pair gives its adjustment.
        Assert.Equal(-50, kerning.Get(font.GetGlyph('A'), font.GetGlyph('V')));
    }

    [Fact]
    public void A_legacy_kerning_table_that_claims_more_pairs_than_it_holds_reads_only_those_it_has()
    {
        // Version 0, one horizontal subtable claiming 65,535 pairs, of which one is there.
        var a = TrueTypeFont.Load(SourceSans).GetGlyph('A');
        var v = TrueTypeFont.Load(SourceSans).GetGlyph('V');
        var kern = new Writer().U16(0).U16(1).U16(0).U16(20).U16(0x0001).U16(0xFFFF).U16(0).U16(0).U16(0)
            .U16(a).U16(v).U16(unchecked((ushort)-80)).ToArray();

        var font = TrueTypeFont.Load(WithTables(SourceSans, ("kern", kern), ("GPOS", [0, 1, 0, 0, 0, 0, 0, 0, 0, 0])));

        Assert.Equal(-80, font.Kerning.Get(a, v));
    }

    // ---- Growing the run ---------------------------------------------------------------------------

    [Fact]
    public void A_font_that_keeps_multiplying_its_glyphs_stops_at_a_bounded_length()
    {
        // Every glyph runs a rule 64 times that turns an "a" into 64 of them: unbounded, four letters would
        // become billions of glyphs.
        var font = TrueTypeFont.Load(SourceSansWith(out var a, out _, out _));
        var records = Enumerable.Repeat<(int, int)>((0, 1), 64).ToArray();
        var gsub = Gsub(
            [0],
            Lookup(6, ChainContext([CoverageAll()], records)),
            Lookup(2, Multiple(a, [.. Enumerable.Repeat(a, 64)])));
        font = TrueTypeFont.Load(WithTables(SourceSans, ("GSUB", gsub)));

        var watch = Stopwatch.StartNew();
        var glyphs = Shape(font, "aaaa");

        Assert.InRange(glyphs.Length, 64, 256);
        Assert.All(glyphs, glyph => Assert.Equal(a, glyph));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"shaping took {watch.Elapsed}");
    }

    [Fact]
    public void A_run_grows_by_at_most_a_multiple_of_what_went_in()
    {
        var buffer = new ShapingBuffer();
        for (var i = 0; i < 100; i++)
            buffer.Add(1, i, JoiningForm.Isolated);

        ushort[] many = [.. Enumerable.Repeat((ushort)2, 64)];
        while (buffer.Expand(0, many))
        {
        }

        Assert.True(buffer.Length <= buffer.MaxLength);
        Assert.True(buffer.Length > buffer.MaxLength - 64);
        Assert.Equal(800, buffer.MaxLength);

        // Replacing a glyph by one, or by none, never grows the run and is always done.
        Assert.True(buffer.Expand(0, [3]));
        Assert.True(buffer.Expand(0, []));
    }

    // ---- Damaged pictures in colour fonts ----------------------------------------------------------

    [Fact]
    public void A_colour_glyph_whose_picture_is_damaged_past_its_header_is_drawn_as_an_outline()
    {
        // A PNG whose header reads well but whose pixels do not unpack: it used to be taken for a picture
        // and fail the document when the picture was written.
        var original = TrueTypeFont.Load(FontFile("PapiraTestColor.ttf"));
        const int codepoint = 0xE001;
        var glyph = original.GetGlyph(codepoint);
        Assert.Equal(ColorGlyphKind.Bitmap, original.Colors.KindOf(glyph));

        var png = new Writer().Bytes([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            .U32(13).Bytes("IHDR"u8.ToArray()).U32(4).U32(4).U8(8).U8(6).U8(0).U8(0).U8(0).U32(0)
            .U32(8).Bytes("IDAT"u8.ToArray()).Bytes([0x78, 0x9C, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x01]).U32(0)
            .U32(0).Bytes("IEND"u8.ToArray()).U32(0)
            .ToArray();

        // One strike; the damaged picture belongs to the glyph, every other glyph has none.
        var record = new Writer().U16(0).U16(0).U32(TrueTypeFont.Tag("png ")).Bytes(png).ToArray();
        var sbix = new Writer().U16(1).U16(1).U32(1).U32(12).U16(72).U16(72);
        var start = 4 + (original.GlyphCount + 1) * 4;
        for (var i = 0; i <= original.GlyphCount; i++)
            sbix.U32((uint)(start + (i > glyph ? record.Length : 0)));

        sbix.Bytes(record);
        var data = WithTables(FontFile("PapiraTestColor.ttf"), ("sbix", sbix.ToArray()));
        var font = TrueTypeFont.Load(data);

        Assert.Null(font.Colors.Bitmap(glyph));
        Assert.NotEqual(ColorGlyphKind.Bitmap, font.Colors.KindOf(glyph));

        const string family = "Papira Hardening Damaged Picture";
        FontManager.RegisterFontWithCustomName(family, data);
        var text = char.ConvertFromUtf32(codepoint);
        var pdf = Inspect(Generate(c => c.Text(text).FontFamily(family)));

        Assert.Contains(text, pdf.ExtractText());
    }

    // ---- Building fonts ----------------------------------------------------------------------------

    private static ushort[] Shape(TrueTypeFont font, string text)
    {
        var buffer = new ShapingBuffer();
        var codepoints = text.EnumerateRunes().Select(rune => rune.Value).ToArray();
        TextShaper.Shape(font, codepoints, 0, false, buffer);
        return buffer.Glyphs.ToArray().Select(glyph => glyph.Glyph).ToArray();
    }

    /// <summary>Source Sans as it is, with the glyphs of a, b and c.</summary>
    private static byte[] SourceSansWith(out ushort a, out ushort b, out ushort c)
    {
        var data = SourceSans;
        var font = TrueTypeFont.Load(data);
        (a, b, c) = (font.GetGlyph('a'), font.GetGlyph('b'), font.GetGlyph('c'));
        Assert.True(a != 0 && b != 0 && c != 0);
        return data;
    }

    /// <summary>
    /// The font with the given tables in place of its own, or added to them. The crafted tables come last
    /// in the file, so that an offset past their end is past the end of the file too.
    /// </summary>
    internal static byte[] WithTables(byte[] font, params (string Tag, byte[] Data)[] crafted)
    {
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        var tables = new List<(uint Tag, byte[] Data)>();
        for (var i = 0; i < count; i++)
        {
            var record = 12 + i * 16;
            var tag = BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record));
            if (crafted.Any(table => TrueTypeFont.Tag(table.Tag) == tag))
                continue;

            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12));
            tables.Add((tag, font.AsSpan(offset, length).ToArray()));
        }

        foreach (var (tag, data) in crafted)
            tables.Add((TrueTypeFont.Tag(tag), data));

        var output = new Writer();
        output.Bytes(font.AsSpan(0, 4).ToArray()).U16(tables.Count).U16(0).U16(0).U16(0);

        var position = 12 + tables.Count * 16;
        var offsets = new int[tables.Count];
        for (var i = 0; i < tables.Count; i++)
        {
            offsets[i] = position;
            position += (tables[i].Data.Length + 3) & ~3;
        }

        // The directory is kept in the order of the tags, the tables in the order chosen above.
        foreach (var i in Enumerable.Range(0, tables.Count).OrderBy(i => tables[i].Tag))
            output.U32(tables[i].Tag).U32(0).U32((uint)offsets[i]).U32((uint)tables[i].Data.Length);

        foreach (var (_, data) in tables)
        {
            output.Bytes(data);
            while (output.Length % 4 != 0)
                output.U8(0);
        }

        return output.ToArray();
    }

    /// <summary>The font, claiming to have <paramref name="glyphs"/> glyphs.</summary>
    private static byte[] WithGlyphCount(byte[] font, int glyphs)
    {
        var maxp = TrueTypeFont.Load(font).TryTable("maxp", out var offset, out _) ? offset : throw new InvalidOperationException();
        var data = (byte[])font.Clone();
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(maxp + 4), (ushort)glyphs);
        return data;
    }

    /// <summary>
    /// A compact font of two glyphs, each a bare endchar. Its top dictionary gives where the glyphs are and
    /// then what <paramref name="tail"/> writes, which is told where <paramref name="trailer"/> lands: right
    /// after the glyphs, at the end of the table.
    /// </summary>
    private static byte[] CompactFont(Func<int, byte[]> tail, byte[] trailer)
    {
        // The tail has the same length whatever number it is given, as every number is written in full.
        var dictLength = 6 + tail(0).Length;
        var charStrings = 4 + 6 + 5 + dictLength + 2 + 2;
        var trailerOffset = charStrings + 8;
        byte[] dict = [.. Int(charStrings), 17, .. tail(trailerOffset)];

        var cff = new Writer().U8(1).U8(0).U8(4).U8(4);
        cff.U16(1).U8(1).U8(1).U8(2).U8((byte)'A');
        cff.U16(1).U8(1).U8(1).U8((byte)(1 + dict.Length)).Bytes(dict);
        cff.U16(0).U16(0);
        cff.U16(2).U8(1).U8(1).U8(2).U8(3).U8(14).U8(14);
        cff.Bytes(trailer);
        return cff.ToArray();
    }

    /// <summary>A number of a compact font dictionary, in its five byte form.</summary>
    private static byte[] Int(int value) => [29, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    /// <summary>A substitution table whose default script has one feature, ccmp, made of the given lookups.</summary>
    private static byte[] Gsub(int[] featureLookups, params byte[][] lookups)
    {
        var featureList = 30;
        var lookupList = featureList + 8 + 4 + featureLookups.Length * 2;

        var gsub = new Writer().U32(0x00010000).U16(10).U16(featureList).U16(lookupList);

        // Script list: DFLT, whose default language system has feature 0.
        gsub.U16(1).U32(TrueTypeFont.Tag("DFLT")).U16(8);
        gsub.U16(4).U16(0);
        gsub.U16(0).U16(0xFFFF).U16(1).U16(0);

        gsub.U16(1).U32(TrueTypeFont.Tag("ccmp")).U16(8);
        gsub.U16(0).U16(featureLookups.Length);
        foreach (var lookup in featureLookups)
            gsub.U16(lookup);

        gsub.U16(lookups.Length);
        var offset = 2 + lookups.Length * 2;
        foreach (var lookup in lookups)
        {
            gsub.U16(offset);
            offset += lookup.Length;
        }

        foreach (var lookup in lookups)
            gsub.Bytes(lookup);

        return gsub.ToArray();
    }

    private static byte[] Lookup(int type, params byte[][] subtables)
    {
        var lookup = new Writer().U16(type).U16(0).U16(subtables.Length);
        var offset = 6 + subtables.Length * 2;
        foreach (var subtable in subtables)
        {
            lookup.U16(offset);
            offset += subtable.Length;
        }

        foreach (var subtable in subtables)
            lookup.Bytes(subtable);

        return lookup.ToArray();
    }

    /// <summary>Chaining context, format 3: the input glyphs given by coverage, without context around them.</summary>
    private static byte[] ChainContext(byte[][] input, (int Position, int Lookup)[] records)
    {
        var size = 2 + 2 + 2 + input.Length * 2 + 2 + 2 + records.Length * 4;
        var subtable = new Writer().U16(3).U16(0).U16(input.Length);
        var offset = size;
        foreach (var coverage in input)
        {
            subtable.U16(offset);
            offset += coverage.Length;
        }

        subtable.U16(0).U16(records.Length);
        foreach (var (position, lookup) in records)
            subtable.U16(position).U16(lookup);

        foreach (var coverage in input)
            subtable.Bytes(coverage);

        return subtable.ToArray();
    }

    /// <summary>Ligature substitution of one ligature: <paramref name="first"/> and the components become it.</summary>
    private static byte[] Ligature(ushort first, ushort ligature, params ushort[] components)
    {
        var subtable = new Writer().U16(1).U16(8).U16(1).U16(14);
        subtable.Bytes(Coverage(first));
        subtable.U16(1).U16(4);
        subtable.U16(ligature).U16(components.Length + 1);
        foreach (var component in components)
            subtable.U16(component);

        return subtable.ToArray();
    }

    /// <summary>Multiple substitution of one glyph into several.</summary>
    private static byte[] Multiple(ushort glyph, params ushort[] sequence)
    {
        var subtable = new Writer().U16(1).U16(8).U16(1).U16(14);
        subtable.Bytes(Coverage(glyph));
        subtable.U16(sequence.Length);
        foreach (var output in sequence)
            subtable.U16(output);

        return subtable.ToArray();
    }

    /// <summary>Single substitution, format 1: every covered glyph is moved on by <paramref name="delta"/>.</summary>
    private static byte[] SingleDelta(byte[] coverage, short delta) =>
        new Writer().U16(1).U16(6).U16((ushort)delta).Bytes(coverage).ToArray();

    private static byte[] Coverage(params ushort[] glyphs)
    {
        var coverage = new Writer().U16(1).U16(glyphs.Length);
        foreach (var glyph in glyphs.Order())
            coverage.U16(glyph);

        return coverage.ToArray();
    }

    /// <summary>A coverage table of every glyph there can be.</summary>
    private static byte[] CoverageAll() => new Writer().U16(2).U16(1).U16(0).U16(0xFFFF).U16(0).ToArray();

    /// <summary>An SVG table with the given documents, each drawing the glyphs from First to Last.</summary>
    private static byte[] Svg(params (int First, int Last, byte[] Document)[] documents)
    {
        var svg = new Writer().U16(0).U32(10).U32(0);
        svg.U16(documents.Length);
        var offset = 2 + documents.Length * 12;
        foreach (var (first, last, document) in documents)
        {
            svg.U16(first).U16(last).U32((uint)offset).U32((uint)document.Length);
            offset += document.Length;
        }

        foreach (var (_, _, document) in documents)
            svg.Bytes(document);

        return svg.ToArray();
    }

    /// <summary>Writes the big-endian numbers font tables are made of.</summary>
    internal sealed class Writer
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        public Writer U8(byte value)
        {
            _bytes.Add(value);
            return this;
        }

        public Writer U16(int value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
            return this;
        }

        public Writer U32(uint value)
        {
            U16((int)(value >> 16));
            return U16((int)(value & 0xFFFF));
        }

        public Writer Bytes(byte[] bytes)
        {
            _bytes.AddRange(bytes);
            return this;
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
