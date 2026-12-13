using Papira.Text;
using static Papira.Fonts.TrueTypeFont;

namespace Papira.Fonts;

/// <summary>The classes GDEF gives a glyph; lookups use them to skip glyphs they do not apply to.</summary>
internal enum GlyphKind : byte { Unknown = 0, Base = 1, Ligature = 2, Mark = 3, Component = 4 }

/// <summary>What GDEF says about the glyphs: their class, and the mark groups that lookups filter by.</summary>
internal readonly record struct GlyphDefinitions(GlyphKind[] Kinds, ushort[] MarkAttachClasses, int[][] MarkSets);

/// <summary>One of the lookups a context rule runs, at the position it names.</summary>
internal readonly record struct LookupRecord(ushort Position, ushort Lookup);

/// <summary>
/// What a rule expects to find at a position: a particular glyph, a glyph of a class, or one the
/// coverage table lists. A glyph a rule may step over — a joiner — is only stepped over when it is
/// not what the rule was looking for.
/// </summary>
internal readonly struct GlyphMatch
{
    private readonly ushort[]? _classes;
    private readonly int[]? _coverage;
    private readonly ushort _expected;
    private readonly bool _any;

    private GlyphMatch(ushort[]? classes, int[]? coverage, ushort expected, bool any)
    {
        _classes = classes;
        _coverage = coverage;
        _expected = expected;
        _any = any;
    }

    /// <summary>Matches whatever comes next, which is what a pair or a mark lookup asks for.</summary>
    public static GlyphMatch Any => new(null, null, 0, true);

    public static GlyphMatch Glyph(ushort glyph) => new(null, null, glyph, false);

    public static GlyphMatch Class(ushort[]? classes, ushort expected) =>
        classes == null ? Glyph(expected) : new(classes, null, expected, false);

    public static GlyphMatch Covered(int[] coverage) => new(null, coverage, 0, false);

    public bool Matches(ushort glyph)
    {
        if (_any)
            return true;

        if (_coverage != null)
            return glyph < _coverage.Length && _coverage[glyph] >= 0;

        if (_classes != null)
            return (glyph < _classes.Length ? _classes[glyph] : (ushort)0) == _expected;

        return glyph == _expected;
    }
}

/// <summary>
/// What a subtable needs from the table it belongs to: which glyphs its lookup skips, and how to run
/// another lookup of the same table, as a context rule does.
/// </summary>
internal interface ILayoutEngine
{
    bool Skips(ushort flags, int markSet, ushort glyph);

    /// <summary>
    /// The next position a lookup looks at. <paramref name="input"/> tells whether this is part of what
    /// the rule replaces or only the context around it: the context is matched over every glyph, while
    /// the input only matches glyphs the feature applies to.
    /// </summary>
    int Next(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input = true);

    int Previous(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input = true);

    /// <summary>The next position that holds what the rule expects, or -1 when the rule does not match.</summary>
    int Next(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input, in GlyphMatch expected);

    int Previous(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input, in GlyphMatch expected);

    void ApplyNested(ShapingBuffer buffer, int position, int lookupIndex);
}

/// <summary>One subtable of a lookup. What it returns is how many positions the caller moves on by.</summary>
internal abstract class LayoutSubtable
{
    public abstract int Apply(ILayoutEngine owner, ShapingBuffer buffer, int position, ushort flags, int markSet);

    /// <summary>
    /// Whether the subtable would put something else in the place of exactly these glyphs. This asks
    /// what a font can do without changing anything: the shaper of the Indic scripts decides how to
    /// order a syllable by what the font offers. With <paramref name="zeroContext"/> a rule that needs
    /// glyphs around it does not count; without it, only what the rule itself matches has to fit.
    /// </summary>
    public virtual bool WouldApply(ReadOnlySpan<ushort> glyphs, bool zeroContext) => false;

    /// <summary>
    /// The glyphs the subtable can start at, as its coverage lists them: every subtable looks at the glyph
    /// it is applied at first, and does nothing where that glyph is not covered. Null where it could start
    /// anywhere.
    /// </summary>
    public virtual int[]? Starts => null;

    /// <summary>
    /// Whether the subtable can look at <paramref name="glyph"/> at all: start at it, put it into what it
    /// makes or need it in the context around what it replaces. True where that is not known.
    /// </summary>
    public virtual bool Mentions(ushort glyph) => true;

    /// <summary>The lookups the subtable runs inside what it matched, as a context rule does.</summary>
    public virtual IEnumerable<int> Nested => [];

    /// <summary>Whether the subtable can make a run longer, as one that turns a glyph into several does.</summary>
    public virtual bool Lengthens => false;

    /// <summary>The glyphs the subtable can put in the place of others; null where that is not known.</summary>
    public virtual IEnumerable<int>? Produces => null;

    protected static int Index(int[] coverage, ushort glyph) => glyph < coverage.Length ? coverage[glyph] : -1;
}

/// <summary>
/// The glyphs a lookup can start at, one bit each, and two short digests of them. A run whose own digests
/// share no bit with these has none of the glyphs, so the lookup is passed over without trying it at each
/// of them: most lookups of a font are for letters a given run does not have.
/// </summary>
internal sealed class GlyphStarts
{
    private static readonly GlyphStarts Anywhere = new(null, ulong.MaxValue, ulong.MaxValue);

    private readonly ulong[]? _bits;

    private GlyphStarts(ulong[]? bits, ulong low, ulong high)
    {
        _bits = bits;
        Low = low;
        High = high;
    }

    /// <summary>One bit for each value the lowest six bits of a glyph that can start the lookup take.</summary>
    public ulong Low { get; }

    /// <summary>The same for the six bits above the lowest four.</summary>
    public ulong High { get; }

    public static ulong LowBit(ushort glyph) => 1UL << (glyph & 63);

    public static ulong HighBit(ushort glyph) => 1UL << ((glyph >> 4) & 63);

    public bool Contains(ushort glyph) =>
        _bits == null || ((glyph >> 6) < _bits.Length && (_bits[glyph >> 6] & (1UL << glyph)) != 0);

    public static GlyphStarts Of(LayoutSubtable[] subtables)
    {
        var length = 0;
        foreach (var subtable in subtables)
        {
            if (subtable.Starts is not { } coverage)
                return Anywhere;

            length = Math.Max(length, coverage.Length);
        }

        var bits = new ulong[(length + 63) >> 6];
        ulong low = 0, high = 0;
        foreach (var subtable in subtables)
        {
            var coverage = subtable.Starts!;
            for (var glyph = 0; glyph < coverage.Length; glyph++)
            {
                if (coverage[glyph] < 0)
                    continue;

                bits[glyph >> 6] |= 1UL << glyph;
                low |= LowBit((ushort)glyph);
                high |= HighBit((ushort)glyph);
            }
        }

        return new GlyphStarts(bits, low, high);
    }
}

/// <summary>A lookup: the subtables that are tried in turn, and the glyphs they skip over.</summary>
internal sealed class LayoutLookup(ushort flags, int markSet, LayoutSubtable[] subtables)
{
    // The glyphs any subtable of the lookup can start at; worked out the first time the lookup is applied.
    // A lookup is tried at every glyph of a run, and at most glyphs none of its subtables can start.
    private GlyphStarts? _starts;

    public ushort Flags => flags;

    public int MarkSet => markSet;

    /// <summary>The glyphs the lookup can start at.</summary>
    public GlyphStarts Starts => _starts ??= GlyphStarts.Of(subtables);

    public int Apply(ILayoutEngine owner, ShapingBuffer buffer, int position)
    {
        var glyph = buffer[position].Glyph;
        if (!Starts.Contains(glyph) || owner.Skips(flags, markSet, glyph))
            return 0;

        foreach (var subtable in subtables)
        {
            var consumed = subtable.Apply(owner, buffer, position, flags, markSet);
            if (consumed > 0)
                return consumed;
        }

        return 0;
    }

    public IReadOnlyList<LayoutSubtable> Subtables => subtables;

    /// <summary>Whether any subtable would replace exactly these glyphs.</summary>
    public bool WouldApply(ReadOnlySpan<ushort> glyphs, bool zeroContext)
    {
        foreach (var subtable in subtables)
        {
            if (subtable.WouldApply(glyphs, zeroContext))
                return true;
        }

        return false;
    }
}

/// <summary>
/// Where a run may be cut at a glyph no rule matches across; see <see cref="LayoutTable.Separates"/>.
/// <paramref name="kinds"/> holds, for every glyph, whether any of the lookups of a pass can start at it
/// (<see cref="Start"/>) and whether a rule that looks at the glyph cut at starts at it (<see cref="Block"/>).
/// One byte a glyph is a few kilobytes for a font, and is read once for every letter of the text.
/// </summary>
internal sealed class Separation(int lookups, byte[] kinds)
{
    public const int Start = 1;
    public const int Block = 2;

    /// <summary>How many lookups a pass runs; none of them is tried more than once at each glyph.</summary>
    public int Lookups => lookups;

    /// <summary>
    /// <see cref="Start"/> where a lookup of the pass can start at <paramref name="glyph"/> — a stretch
    /// without such a glyph comes out of the pass as it went in: no lookup starts in it, and only a lookup
    /// that started can run others — and <see cref="Block"/> where a rule that looks across the cut can.
    /// </summary>
    public int KindOf(int glyph) => (uint)glyph < (uint)kinds.Length ? kinds[glyph] : 0;

    /// <summary>Whether a rule that looks across the cut can start at <paramref name="glyph"/>.</summary>
    public bool Blocks(int glyph) => (KindOf(glyph) & Block) != 0;
}

/// <summary>
/// What the two layout tables of OpenType have in common: the scripts and features that lead to lookups,
/// what GDEF says about the glyphs, and the context rules that run other lookups. GSUB substitutes glyphs
/// on top of this, GPOS positions them.
/// </summary>
internal abstract class LayoutTable : ILayoutEngine
{
    internal const int MaxLookups = 4096;
    internal const int MaxSubtablesPerLookup = 256;
    protected const int MaxSequenceLength = 64;
    internal const int MaxApplications = 100_000;

    // How deeply context rules may run other lookups inside one another. This is the limit HarfBuzz
    // keeps (HB_MAX_NESTING_LEVEL), so a font that nests deeply is shaped the way HarfBuzz shapes it;
    // each level only takes a few small frames, so even lookups that call themselves cannot use up the
    // stack.
    private const int MaxNesting = 64;

    private readonly LayoutLookup?[] _lookups;
    private readonly Dictionary<long, int[]> _features;
    private readonly GlyphKind[] _kinds;
    private readonly ushort[] _markAttachClasses;
    private readonly int[][] _markSets;

    // The lookups a script needs, stage by stage, with the forms each one applies to. The features asked
    // for are part of the key: the same script is shaped differently when the ligatures are left out.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Script, uint[][] Stages), (int Lookup, byte Forms)[][]> _plans = new();

    protected LayoutTable(LayoutLookup?[] lookups, Dictionary<long, int[]> features, GlyphDefinitions definitions)
    {
        _lookups = lookups;
        _features = features;
        _kinds = definitions.Kinds;
        _markAttachClasses = definitions.MarkAttachClasses;
        _markSets = definitions.MarkSets;
    }

    public bool IsEmpty => _features.Count == 0;

    public bool Has(uint script, uint feature) => TryLookups(script, feature, out _);

    /// <summary>True when the font has rules of its own for the script, rather than only the default ones.</summary>
    public bool HasScript(uint script)
    {
        foreach (var key in _features.Keys)
        {
            if ((uint)(key >> 32) == script)
                return true;
        }

        return false;
    }

    /// <summary>The form features are applied only where the letter takes that form.</summary>
    public static JoiningForm? FormOf(uint feature)
    {
        if (feature == Tag("isol"))
            return JoiningForm.Isolated;

        if (feature == Tag("init"))
            return JoiningForm.Initial;

        if (feature == Tag("medi"))
            return JoiningForm.Medial;

        if (feature == Tag("fina"))
            return JoiningForm.Final;

        return null;
    }

    /// <summary>
    /// Runs the lookups of each stage over the buffer. Within a stage the lookups run in the order the
    /// font lists them, not feature by feature: that is the order OpenType prescribes, and later lookups
    /// are written to work on what earlier ones produced.
    /// </summary>
    protected void RunStages(uint script, uint[][] stages, ShapingBuffer buffer)
    {
        var budget = MaxApplications;
        StartRun(buffer);
        var (low, high) = Digest(buffer);

        foreach (var stage in Plan(script, stages))
        {
            foreach (var (index, forms) in stage)
            {
                if (_lookups[index] is not { } lookup)
                    continue;

                var starts = lookup.Starts;
                if ((starts.Low & low) == 0 || (starts.High & high) == 0)
                    continue;

                var applied = false;
                for (var position = 0; position < buffer.Length && budget > 0;)
                {
                    // A positional feature only applies where the letter takes that form.
                    if ((forms & (1 << (int)buffer[position].Form)) == 0)
                    {
                        position++;
                        continue;
                    }

                    budget--;
                    var consumed = lookup.Apply(this, buffer, position);
                    applied |= consumed > 0;
                    position += consumed > 0 ? consumed : 1;
                }

                // What the lookup put in the run is there for the lookups after it to start at.
                if (applied)
                    (low, high) = Digest(buffer);
            }
        }
    }

    /// <summary>The digests of the glyphs in the buffer, as <see cref="GlyphStarts"/> keeps them for a lookup.</summary>
    private static (ulong Low, ulong High) Digest(ShapingBuffer buffer)
    {
        ulong low = 0, high = 0;
        for (var i = 0; i < buffer.Length; i++)
        {
            var glyph = buffer[i].Glyph;
            low |= GlyphStarts.LowBit(glyph);
            high |= GlyphStarts.HighBit(glyph);
        }

        return (low, high);
    }

    /// <summary>
    /// The lookups of each stage, sorted by their index in the font, which is the order OpenType applies
    /// the lookups of one stage in.
    /// </summary>
    private (int Lookup, byte Forms)[][] Plan(uint script, uint[][] stages)
    {
        if (_plans.TryGetValue((script, stages), out var cached))
            return cached;

        const byte anyForm = 0x0F;
        var plan = new (int Lookup, byte Forms)[stages.Length][];
        for (var stage = 0; stage < stages.Length; stage++)
        {
            var masks = new SortedDictionary<int, byte>();
            foreach (var feature in stages[stage])
            {
                if (!TryLookups(script, feature, out var lookups))
                    continue;

                var form = FormOf(feature);
                var mask = form == null ? anyForm : (byte)(1 << (int)form);
                foreach (var index in lookups)
                    masks[index] = (byte)(masks.GetValueOrDefault(index) | mask);
            }

            plan[stage] = masks.Select(entry => (entry.Key, entry.Value)).ToArray();
        }

        _plans.TryAdd((script, stages), plan);
        return plan;
    }

    // Where a run can be cut and shaped a piece at a time, per script, stages and glyph; see Separates.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Script, uint[][] Stages, ushort Glyph), Separation?> _separations = new();

    /// <summary>
    /// Whether a run can be cut at <paramref name="glyph"/> and the pieces between shaped on their own, with
    /// the same glyphs coming out as when the run is shaped whole; null where it cannot. It can where none of
    /// the lookups a pass of <paramref name="stages"/> runs, nor any their context rules run, steps over the
    /// glyph or makes a run longer, and the rules that do look at the glyph — a font may change a letter by
    /// what stands on the other side of a space — start only at glyphs that no rule makes. A run that holds
    /// none of those glyphs is then never matched across the cut. This is how a browser shapes a word once
    /// however often it is written.
    /// </summary>
    public Separation? Separates(uint script, uint[][] stages, ushort glyph)
    {
        if (_separations.TryGetValue((script, stages, glyph), out var known))
            return known;

        var separation = Separate(script, stages, glyph);
        _separations.TryAdd((script, stages, glyph), separation);
        return separation;
    }

    private Separation? Separate(uint script, uint[][] stages, ushort glyph)
    {
        var count = 0;
        var pending = new Stack<int>();
        var starts = new List<int[]>();
        foreach (var stage in Plan(script, stages))
        {
            foreach (var (index, _) in stage)
            {
                count++;
                pending.Push(index);
                if ((uint)index >= (uint)_lookups.Length || _lookups[index] is not { } first)
                    continue;

                foreach (var subtable in first.Subtables)
                {
                    if (subtable.Starts is not { } covered)
                        return null;

                    starts.Add(covered);
                }
            }
        }

        var seen = new HashSet<int>();
        var blocked = new List<int[]>();
        var produced = new List<IEnumerable<int>>();
        while (pending.Count > 0)
        {
            var index = pending.Pop();
            if ((uint)index >= (uint)_lookups.Length || !seen.Add(index) || _lookups[index] is not { } lookup)
                continue;

            if (Skips(lookup.Flags, lookup.MarkSet, glyph))
                return null;

            foreach (var subtable in lookup.Subtables)
            {
                if (subtable.Lengthens || subtable.Produces is not { } made)
                    return null;

                produced.Add(made);
                if (subtable.Mentions(glyph))
                {
                    if (subtable.Starts is not { } looking)
                        return null;

                    blocked.Add(looking);
                }

                foreach (var nested in subtable.Nested)
                    pending.Push(nested);
            }
        }

        // A rule that starts at the glyph itself, or at one a rule makes, could look across it anywhere.
        var kinds = new byte[starts.Concat(blocked).Select(coverage => coverage.Length).DefaultIfEmpty().Max()];
        Mark(starts, Separation.Start);
        Mark(blocked, Separation.Block);
        var separation = new Separation(count, kinds);
        return separation.Blocks(glyph) || (blocked.Count > 0 && produced.Exists(made => made.Any(separation.Blocks))) ? null : separation;

        // Marks every glyph that one of the coverages lists.
        void Mark(List<int[]> coverages, int kind)
        {
            foreach (var coverage in coverages)
            {
                for (var g = 0; g < coverage.Length; g++)
                {
                    if (coverage[g] >= 0)
                        kinds[g] |= (byte)kind;
                }
            }
        }
    }

    /// <summary>
    /// Applies the lookups of one feature to the glyphs that carry <paramref name="mask"/>, or to every
    /// glyph when it is zero. This is how the scripts that reorder their syllables drive the font: one
    /// feature at a time, over the glyphs it is meant for.
    /// </summary>
    public bool ApplyFeature(uint script, uint feature, ShapingBuffer buffer, uint mask, bool stepOverJoiners = true)
    {
        if (!TryLookups(script, feature, out var lookups))
            return false;

        var applied = false;
        var budget = MaxApplications;
        StartRun(buffer);
        buffer.ActiveMask = mask;
        buffer.StepOverJoiners = stepOverJoiners;

        foreach (var index in lookups)
        {
            if ((uint)index >= (uint)_lookups.Length || _lookups[index] is not { } lookup)
                continue;

            for (var position = 0; position < buffer.Length && budget > 0;)
            {
                if (mask != 0 && (buffer[position].Features & mask) == 0)
                {
                    position++;
                    continue;
                }

                budget--;
                var consumed = lookup.Apply(this, buffer, position);
                applied |= consumed > 0;
                position += consumed > 0 ? consumed : 1;
            }
        }

        buffer.ActiveMask = 0;
        buffer.StepOverJoiners = true;
        return applied;
    }

    // What each stage of features comes to, per script; the features are the same array every time.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(uint Script, (uint Feature, uint Mask, bool StepOverJoiners)[] Features), (int Lookup, uint Mask, bool StepOverJoiners)[]> _stages = new();

    /// <summary>
    /// Applies several features at once, in the order the font lists their lookups rather than feature
    /// by feature. Fonts are written expecting that order — the lookups of different features are
    /// interleaved on purpose — so the scripts that ask for a group of features apply them this way.
    /// </summary>
    public void ApplyStage(uint script, (uint Feature, uint Mask, bool StepOverJoiners)[] features, ShapingBuffer buffer)
    {
        var budget = MaxApplications;
        StartRun(buffer);
        foreach (var (index, mask, stepOver) in StagePlan(script, features))
        {
            if ((uint)index >= (uint)_lookups.Length || _lookups[index] is not { } lookup)
                continue;

            buffer.ActiveMask = mask;
            buffer.StepOverJoiners = stepOver;
            for (var position = 0; position < buffer.Length && budget > 0;)
            {
                if (mask != 0 && (buffer[position].Features & mask) == 0)
                {
                    position++;
                    continue;
                }

                budget--;
                var consumed = lookup.Apply(this, buffer, position);
                position += consumed > 0 ? consumed : 1;
            }
        }

        buffer.ActiveMask = 0;
        buffer.StepOverJoiners = true;
    }

    /// <summary>The lookups a group of features comes to, in the order the font lists them.</summary>
    private (int Lookup, uint Mask, bool StepOverJoiners)[] StagePlan(uint script, (uint Feature, uint Mask, bool StepOverJoiners)[] features)
    {
        if (_stages.TryGetValue((script, features), out var cached))
            return cached;

        var masks = new SortedDictionary<int, (uint Mask, bool StepOver)>();
        foreach (var (feature, mask, stepOver) in features)
        {
            if (!TryLookups(script, feature, out var lookups))
                continue;

            foreach (var index in lookups)
            {
                if (masks.TryGetValue(index, out var existing))
                {
                    // A lookup that any feature applies to every glyph is applied to every glyph, and
                    // one that any feature wants the joiners kept for keeps them.
                    masks[index] = (existing.Mask == 0 || mask == 0 ? 0 : existing.Mask | mask, existing.StepOver && stepOver);
                }
                else
                {
                    masks[index] = (mask, stepOver);
                }
            }
        }

        var plan = masks.Select(entry => (entry.Key, entry.Value.Mask, entry.Value.StepOver)).ToArray();
        _stages.TryAdd((script, features), plan);
        return plan;
    }

    /// <summary>
    /// Whether a feature would put something else in the place of the given glyphs. The shaper asks
    /// this to find out what a font can do — whether a letter has a below-base form, say — before it
    /// decides how to order the syllable.
    /// </summary>
    public bool WouldSubstitute(uint script, uint feature, ReadOnlySpan<ushort> glyphs, bool zeroContext)
    {
        if (glyphs.Length == 0 || !TryLookups(script, feature, out var lookups))
            return false;

        foreach (var index in lookups)
        {
            if ((uint)index >= (uint)_lookups.Length || _lookups[index] is not { } lookup)
                continue;

            if (lookup.WouldApply(glyphs, zeroContext))
                return true;
        }

        return false;
    }

    private bool TryLookups(uint script, uint feature, out int[] lookups) =>
        _features.TryGetValue(Key(script, feature), out lookups!) ||
        _features.TryGetValue(Key(Tag("DFLT"), feature), out lookups!);

    private static long Key(uint script, uint feature) => ((long)script << 32) | feature;

    internal GlyphKind KindOf(ushort glyph) => glyph < _kinds.Length ? _kinds[glyph] : GlyphKind.Unknown;

    /// <summary>
    /// True when a lookup skips this glyph: it can ignore bases, ligatures or marks altogether, or work
    /// on one group of marks only — either an attachment class or a set the font lists for the lookup.
    /// </summary>
    public bool Skips(ushort flags, int markSet, ushort glyph)
    {
        switch (KindOf(glyph))
        {
            case GlyphKind.Base when (flags & 0x0002) != 0:
            case GlyphKind.Ligature when (flags & 0x0004) != 0:
            case GlyphKind.Mark when (flags & 0x0008) != 0:
                return true;

            case GlyphKind.Mark:
                var attachment = flags >> 8;
                if (attachment != 0 && (glyph >= _markAttachClasses.Length || _markAttachClasses[glyph] != attachment))
                    return true;

                if (markSet >= 0 && markSet < _markSets.Length)
                    return glyph >= _markSets[markSet].Length || _markSets[markSet][glyph] < 0;

                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// The next position a lookup looks at, or -1 past the end of the buffer. A glyph the feature does
    /// not apply to ends the match rather than being stepped over.
    /// </summary>
    public int Next(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input = true) =>
        Next(buffer, position, flags, markSet, input, GlyphMatch.Any);

    public int Previous(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input = true) =>
        Previous(buffer, position, flags, markSet, input, GlyphMatch.Any);

    public int Next(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input, in GlyphMatch expected)
    {
        for (var i = position + 1; i < buffer.Length; i++)
        {
            if (Skips(flags, markSet, buffer[i].Glyph))
                continue;

            if (Accepts(buffer, i, input, expected))
                return i;

            // A joiner the rule was not looking for is stepped over; anything else ends the match.
            if (StepsOver(buffer, i, input))
                continue;

            return -1;
        }

        return -1;
    }

    public int Previous(ShapingBuffer buffer, int position, ushort flags, int markSet, bool input, in GlyphMatch expected)
    {
        for (var i = position - 1; i >= 0; i--)
        {
            if (Skips(flags, markSet, buffer[i].Glyph))
                continue;

            if (Accepts(buffer, i, input, expected))
                return i;

            if (StepsOver(buffer, i, input))
                continue;

            return -1;
        }

        return -1;
    }

    /// <summary>Whether the glyph is what the rule expects, and one the feature applies to.</summary>
    private static bool Accepts(ShapingBuffer buffer, int index, bool input, in GlyphMatch expected)
    {
        if (input && buffer.ActiveMask != 0 && (buffer[index].Features & buffer.ActiveMask) == 0)
            return false;

        return expected.Matches(buffer[index].Glyph);
    }

    /// <summary>
    /// Whether a rule looks straight past a joiner. The context around a rule is always read without
    /// them; what the rule itself replaces reads them, unless the feature is one of those that leave
    /// the joiners to the shaper.
    /// </summary>
    private static bool StepsOver(ShapingBuffer buffer, int index, bool input) => buffer[index].JoinerKind switch
    {
        JoinerKind.Joiner => !input || buffer.StepOverJoiners,
        JoinerKind.NonJoiner => !input && buffer.StepOverJoiners,
        _ => false,
    };

    /// <summary>
    /// Every pass over the buffer starts with the full allowance of nested lookups. The allowance is
    /// kept on the buffer, which belongs to this run alone, rather than on the table, which is shared.
    /// </summary>
    private static void StartRun(ShapingBuffer buffer)
    {
        buffer.Nesting = 0;
        buffer.NestedBudget = MaxApplications;
    }

    /// <summary>
    /// Runs a lookup on behalf of a context rule. A rule can name any lookup, its own included, so the
    /// nesting is limited, and every lookup run this way counts against what the pass may still do.
    /// </summary>
    public void ApplyNested(ShapingBuffer buffer, int position, int lookupIndex)
    {
        if ((uint)lookupIndex >= (uint)_lookups.Length || _lookups[lookupIndex] is not { } lookup)
            return;

        if ((uint)position >= (uint)buffer.Length || buffer.Nesting >= MaxNesting || buffer.NestedBudget <= 0)
            return;

        buffer.NestedBudget--;
        buffer.Nesting++;
        try
        {
            lookup.Apply(this, buffer, position);
        }
        finally
        {
            buffer.Nesting--;
        }
    }

    // ---- Reading -----------------------------------------------------------------------------------

    /// <summary>
    /// What GDEF says about the glyphs of a font; both layout tables are steered by it. A broken table is
    /// read as an empty one, as the other layout tables are: the text is then drawn without what it says.
    /// </summary>
    internal static GlyphDefinitions ReadDefinitions(TrueTypeFont font)
    {
        try
        {
            return TryReadDefinitions(font);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or OverflowException or InvalidDataException)
        {
            return new GlyphDefinitions([], [], []);
        }
    }

    private static GlyphDefinitions TryReadDefinitions(TrueTypeFont font)
    {
        if (!font.TryTable("GDEF", out var gdef, out _))
            return new GlyphDefinitions([], [], []);

        var data = font.Data;
        var reader = new LayoutReader(data, font.GlyphCount);
        var kinds = Array.Empty<GlyphKind>();
        if (U16(data, gdef + 4) is var classDef and > 0)
        {
            // Every glyph gets a kind, the ones the table leaves out too: that the font classes its glyphs
            // at all is what tells the shaper not to guess which of them are marks.
            var classes = reader.ClassDef(gdef + classDef);
            kinds = new GlyphKind[font.GlyphCount];
            for (var i = 0; i < classes.Length; i++)
                kinds[i] = classes[i] <= 4 ? (GlyphKind)classes[i] : GlyphKind.Unknown;
        }

        var attachClasses = U16(data, gdef + 10) is var markAttach and > 0
            ? reader.ClassDef(gdef + markAttach)
            : [];

        // Mark glyph sets arrived with version 1.2 of the table.
        var sets = Array.Empty<int[]>();
        if (U16(data, gdef + 2) >= 2 && U16(data, gdef + 12) is var markSets and > 0)
        {
            var table = gdef + markSets;
            var count = Math.Min((int)U16(data, table + 2), 256);
            sets = new int[count][];
            for (var i = 0; i < count; i++)
                sets[i] = reader.Coverage(table + (int)U32(data, table + 4 + i * 4));
        }

        return new GlyphDefinitions(kinds, attachClasses, sets);
    }

    /// <summary>
    /// Reads the shared part of a layout table: which lookups every script and feature leads to, and the
    /// lookups themselves, whose subtables the caller reads because they differ between GSUB and GPOS.
    /// </summary>
    protected static bool TryReadTable(
        byte[] data,
        int table,
        int length,
        int glyphCount,
        int extensionType,
        Func<LayoutReader, int, int, LayoutSubtable?> readSubtable,
        out LayoutLookup?[] lookups,
        out Dictionary<long, int[]> features)
    {
        lookups = [];
        features = [];

        var end = table + length;
        var scriptList = table + U16(data, table + 4);
        var featureList = table + U16(data, table + 6);
        var lookupList = table + U16(data, table + 8);

        var featureCount = U16(data, featureList);
        var lookupCount = Math.Min((int)U16(data, lookupList), MaxLookups);

        // Which lookups every (script, feature) pair uses. Only the default language system is read:
        // the language specific ones differ in details Papira does not expose.
        var scriptCount = U16(data, scriptList);
        for (var s = 0; s < scriptCount; s++)
        {
            var record = scriptList + 2 + s * 6;
            var script = U32(data, record);
            var scriptTable = scriptList + U16(data, record + 4);
            var defaultLangSys = U16(data, scriptTable);
            if (defaultLangSys == 0 || scriptTable + defaultLangSys >= end)
                continue;

            var langSys = scriptTable + defaultLangSys;
            var indexCount = U16(data, langSys + 4);
            for (var f = 0; f < indexCount; f++)
            {
                var featureIndex = U16(data, langSys + 6 + f * 2);
                if (featureIndex >= featureCount)
                    continue;

                var featureRecord = featureList + 2 + featureIndex * 6;
                var feature = featureList + U16(data, featureRecord + 4);
                var lookupIndexCount = U16(data, feature + 2);

                var indices = new List<int>(lookupIndexCount);
                for (var i = 0; i < lookupIndexCount; i++)
                {
                    var index = U16(data, feature + 4 + i * 2);
                    if (index < lookupCount)
                        indices.Add(index);
                }

                if (indices.Count == 0)
                    continue;

                var key = ((long)script << 32) | U32(data, featureRecord);
                if (features.TryGetValue(key, out var existing))
                    indices.AddRange(existing);

                indices.Sort();
                features[key] = [.. indices.Distinct()];
            }
        }

        if (features.Count == 0)
            return false;

        var reader = new LayoutReader(data, glyphCount);
        lookups = new LayoutLookup?[lookupCount];
        for (var i = 0; i < lookupCount; i++)
            lookups[i] = ReadLookup(reader, lookupList + U16(data, lookupList + 2 + i * 2), table, end, extensionType, readSubtable);

        return true;
    }

    private static LayoutLookup? ReadLookup(
        LayoutReader reader,
        int lookup,
        int table,
        int end,
        int extensionType,
        Func<LayoutReader, int, int, LayoutSubtable?> readSubtable)
    {
        var data = reader.Data;
        var type = U16(data, lookup);
        var flags = U16(data, lookup + 2);
        var subtableCount = Math.Min((int)U16(data, lookup + 4), MaxSubtablesPerLookup);

        // A lookup that filters by mark set names it after its subtable offsets.
        var markSet = (flags & 0x0010) != 0 ? U16(data, lookup + 6 + U16(data, lookup + 4) * 2) : -1;

        var subtables = new List<LayoutSubtable>(subtableCount);
        for (var s = 0; s < subtableCount; s++)
        {
            var subtable = lookup + U16(data, lookup + 6 + s * 2);
            var subtableType = type;

            // An extension subtable only points at a subtable of another type, so that it can live
            // beyond the 64 KB an offset reaches. GSUB numbers it 7, GPOS numbers it 9.
            if (type == extensionType)
            {
                subtableType = U16(data, subtable + 2);
                subtable += (int)U32(data, subtable + 4);
            }

            if (subtable < table || subtable >= end)
                continue;

            var parsed = reader.Subtable(subtable, subtableType, readSubtable);
            if (parsed != null)
                subtables.Add(parsed);
        }

        return subtables.Count > 0 ? new LayoutLookup(flags, markSet, [.. subtables]) : null;
    }

    // ---- Context rules -----------------------------------------------------------------------------

    private readonly record struct ContextRule(ushort[] Backtrack, ushort[] Input, ushort[] Lookahead, LookupRecord[] Records);

    /// <summary>
    /// Reads a context or chaining context subtable, which both tables share: the rules say which glyphs
    /// have to stand around a position, and which lookups run there when they do.
    /// </summary>
    internal static LayoutSubtable? ReadContext(LayoutReader reader, int subtable, int format, bool chaining)
    {
        var data = reader.Data;
        switch (format)
        {
            case 1:
            {
                var coverage = reader.Coverage(subtable + U16(data, subtable + 2));
                var sets = ReadRuleSets(reader, subtable, subtable + 4, chaining);
                return new ContextSubtable(coverage, sets, null, null, null);
            }

            case 2:
            {
                var coverage = reader.Coverage(subtable + U16(data, subtable + 2));
                int backtrackClassDef = 0, inputClassDef, lookaheadClassDef = 0, setsOffset;
                if (chaining)
                {
                    backtrackClassDef = U16(data, subtable + 4);
                    inputClassDef = U16(data, subtable + 6);
                    lookaheadClassDef = U16(data, subtable + 8);
                    setsOffset = subtable + 10;
                }
                else
                {
                    inputClassDef = U16(data, subtable + 4);
                    setsOffset = subtable + 6;
                }

                var sets = ReadRuleSets(reader, subtable, setsOffset, chaining);
                return new ContextSubtable(
                    coverage,
                    sets,
                    inputClassDef == 0 ? null : reader.ClassDef(subtable + inputClassDef),
                    backtrackClassDef == 0 ? null : reader.ClassDef(subtable + backtrackClassDef),
                    lookaheadClassDef == 0 ? null : reader.ClassDef(subtable + lookaheadClassDef));
            }

            case 3 when chaining:
            {
                // Backtrack, input and lookahead, each a count followed by that many coverage tables.
                var backtrack = ReadCoverageList(reader, subtable, subtable + 2, out var position);
                var input = ReadCoverageList(reader, subtable, position, out position);
                var lookahead = ReadCoverageList(reader, subtable, position, out position);
                return new CoverageContextSubtable(backtrack, input, lookahead, ReadLookupRecords(reader, position));
            }

            case 3:
            {
                // Without chaining both counts come first, and the coverage tables follow them.
                var glyphs = Math.Min((int)U16(data, subtable + 2), MaxSequenceLength);
                var records = Math.Min((int)U16(data, subtable + 4), MaxSequenceLength);
                var input = new int[glyphs][];
                for (var i = 0; i < glyphs; i++)
                    input[i] = reader.Coverage(subtable + U16(data, subtable + 6 + i * 2));

                return new CoverageContextSubtable([], input, [], ReadLookupRecords(reader, subtable + 6 + glyphs * 2, records));
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// The rule sets of formats 1 and 2: a count, then an offset per set, each set a count of rules and an
    /// offset per rule. Every rule counts against what the table may take, as a few bytes of offsets can
    /// point at the same rules again and again.
    /// </summary>
    private static ContextRule[][] ReadRuleSets(LayoutReader reader, int subtable, int offsets, bool chaining)
    {
        var data = reader.Data;
        var setCount = U16(data, offsets);
        reader.Charge(setCount, 8);

        var sets = new ContextRule[setCount][];
        for (var i = 0; i < setCount; i++)
        {
            var offset = U16(data, offsets + 2 + i * 2);
            if (offset == 0)
            {
                sets[i] = [];
                continue;
            }

            var set = subtable + offset;
            var count = U16(data, set);
            reader.Charge(count, 32);

            var rules = new ContextRule[count];
            for (var r = 0; r < count; r++)
            {
                var rule = set + U16(data, set + 2 + r * 2);
                rules[r] = chaining ? ReadChainRule(reader, rule) : ReadRule(reader, rule);
            }

            sets[i] = rules;
        }

        return sets;
    }

    private static int[][] ReadCoverageList(LayoutReader reader, int subtable, int offset, out int next)
    {
        var data = reader.Data;
        var count = Math.Min((int)U16(data, offset), MaxSequenceLength);
        var coverages = new int[count][];
        for (var i = 0; i < count; i++)
            coverages[i] = reader.Coverage(subtable + U16(data, offset + 2 + i * 2));

        next = offset + 2 + count * 2;
        return coverages;
    }

    private static ContextRule ReadRule(LayoutReader reader, int rule)
    {
        var data = reader.Data;
        var glyphCount = Math.Min((int)U16(data, rule), MaxSequenceLength);
        var input = new ushort[Math.Max(glyphCount - 1, 0)];
        reader.Charge(input.Length, 2);
        for (var i = 0; i < input.Length; i++)
            input[i] = U16(data, rule + 4 + i * 2);

        return new ContextRule([], input, [], ReadLookupRecords(reader, rule + 4 + input.Length * 2, U16(data, rule + 2)));
    }

    private static ContextRule ReadChainRule(LayoutReader reader, int rule)
    {
        var data = reader.Data;
        var offset = rule;
        var backtrackCount = Math.Min((int)U16(data, offset), MaxSequenceLength);
        var backtrack = new ushort[backtrackCount];
        reader.Charge(backtrackCount, 2);
        for (var i = 0; i < backtrackCount; i++)
            backtrack[i] = U16(data, offset + 2 + i * 2);

        offset += 2 + backtrackCount * 2;
        var inputCount = Math.Min((int)U16(data, offset), MaxSequenceLength);
        var input = new ushort[Math.Max(inputCount - 1, 0)];
        reader.Charge(input.Length, 2);
        for (var i = 0; i < input.Length; i++)
            input[i] = U16(data, offset + 2 + i * 2);

        offset += 2 + input.Length * 2;
        var lookaheadCount = Math.Min((int)U16(data, offset), MaxSequenceLength);
        var lookahead = new ushort[lookaheadCount];
        reader.Charge(lookaheadCount, 2);
        for (var i = 0; i < lookaheadCount; i++)
            lookahead[i] = U16(data, offset + 2 + i * 2);

        offset += 2 + lookaheadCount * 2;
        return new ContextRule(backtrack, input, lookahead, ReadLookupRecords(reader, offset));
    }

    /// <summary>Reads a count followed by that many lookup records.</summary>
    private static LookupRecord[] ReadLookupRecords(LayoutReader reader, int offset) =>
        ReadLookupRecords(reader, offset + 2, Math.Min((int)U16(reader.Data, offset), MaxSequenceLength));

    private static LookupRecord[] ReadLookupRecords(LayoutReader reader, int offset, int count)
    {
        var data = reader.Data;
        count = Math.Min(count, MaxSequenceLength);
        reader.Charge(count, 4);
        var records = new LookupRecord[count];
        for (var i = 0; i < count; i++)
            records[i] = new LookupRecord(U16(data, offset + i * 4), U16(data, offset + 2 + i * 4));

        return records;
    }

    /// <summary>Formats 1 and 2 of a context rule: the context is listed by glyph or by class.</summary>
    private sealed class ContextSubtable(
        int[] coverage,
        ContextRule[][] sets,
        ushort[]? inputClasses,
        ushort[]? backtrackClasses,
        ushort[]? lookaheadClasses) : LayoutSubtable
    {
        public override int[]? Starts => coverage;

        public override IEnumerable<int> Nested => sets.SelectMany(set => set.SelectMany(rule => rule.Records.Select(record => (int)record.Lookup)));

        public override IEnumerable<int>? Produces => [];

        public override bool Mentions(ushort glyph)
        {
            if (Index(coverage, glyph) >= 0)
                return true;

            // A rule names the glyphs around its first by class where it has classes, and by glyph where not.
            var (back, input, ahead) = (Value(backtrackClasses), Value(inputClasses), Value(lookaheadClasses));
            foreach (var set in sets)
            {
                foreach (var rule in set)
                {
                    if (Array.IndexOf(rule.Backtrack, back) >= 0 || Array.IndexOf(rule.Input, input) >= 0 || Array.IndexOf(rule.Lookahead, ahead) >= 0)
                        return true;
                }
            }

            return false;

            ushort Value(ushort[]? classes) => classes == null ? glyph : glyph < classes.Length ? classes[glyph] : (ushort)0;
        }

        public override int Apply(ILayoutEngine owner, ShapingBuffer buffer, int position, ushort flags, int markSet)
        {
            var glyph = buffer[position].Glyph;
            int index;
            if (inputClasses != null)
            {
                if (Index(coverage, glyph) < 0)
                    return 0;

                index = glyph < inputClasses.Length ? inputClasses[glyph] : 0;
            }
            else
            {
                index = Index(coverage, glyph);
            }

            if (index < 0 || index >= sets.Length)
                return 0;

            foreach (var rule in sets[index])
            {
                if (Matches(owner, buffer, position, flags, markSet, rule, out var positions))
                    return Run(owner, buffer, positions, rule.Records);
            }

            return 0;
        }

        public override bool WouldApply(ReadOnlySpan<ushort> glyphs, bool zeroContext)
        {
            if (glyphs.Length == 0)
                return false;

            var glyph = glyphs[0];
            int index;
            if (inputClasses != null)
            {
                if (Index(coverage, glyph) < 0)
                    return false;

                index = glyph < inputClasses.Length ? inputClasses[glyph] : 0;
            }
            else
            {
                index = Index(coverage, glyph);
            }

            if (index < 0 || index >= sets.Length)
                return false;

            foreach (var rule in sets[index])
            {
                if (zeroContext && (rule.Backtrack.Length > 0 || rule.Lookahead.Length > 0))
                    continue;

                if (rule.Input.Length + 1 != glyphs.Length)
                    continue;

                var matched = true;
                for (var i = 0; i < rule.Input.Length && matched; i++)
                    matched = Same(glyphs[i + 1], rule.Input[i], inputClasses);

                if (matched)
                    return true;
            }

            return false;
        }

        private bool Matches(ILayoutEngine owner, ShapingBuffer buffer, int position, ushort flags, int markSet, ContextRule rule, out List<int> positions)
        {
            positions = [position];

            var previous = position;
            foreach (var expected in rule.Backtrack)
            {
                previous = owner.Previous(buffer, previous, flags, markSet, false, GlyphMatch.Class(backtrackClasses, expected));
                if (previous < 0)
                    return false;
            }

            var next = position;
            foreach (var expected in rule.Input)
            {
                next = owner.Next(buffer, next, flags, markSet, true, GlyphMatch.Class(inputClasses, expected));
                if (next < 0)
                    return false;

                positions.Add(next);
            }

            foreach (var expected in rule.Lookahead)
            {
                next = owner.Next(buffer, next, flags, markSet, false, GlyphMatch.Class(lookaheadClasses, expected));
                if (next < 0)
                    return false;
            }

            return true;
        }

        private static bool Same(ushort glyph, ushort expected, ushort[]? classes) =>
            classes == null ? glyph == expected : (glyph < classes.Length ? classes[glyph] : 0) == expected;

        /// <summary>
        /// Runs the lookups a matched rule names, each at the position it gives, and returns how many
        /// positions the caller moves on by. A lookup that merges glyphs into a ligature or splits one into
        /// several moves everything after it, so the positions still to come are adjusted the way HarfBuzz
        /// does it: a glyph a lookup added takes a position of its own, one it removed gives its position up.
        /// </summary>
        internal static int Run(ILayoutEngine owner, ShapingBuffer buffer, List<int> positions, LookupRecord[] records)
        {
            var count = positions.Count;
            var end = positions[^1] + 1;
            var originalEnd = end;

            foreach (var record in records)
            {
                var index = record.Position;
                if (index >= positions.Count)
                    continue;

                // An earlier lookup may have merged away the glyph this one was to run on.
                var at = positions[index];
                if (at >= buffer.Length)
                    continue;

                var before = buffer.Length;
                owner.ApplyNested(buffer, at, record.Lookup);
                var delta = buffer.Length - before;
                if (delta == 0)
                    continue;

                // What the rule spans cannot shrink back past the glyph the lookup ran on.
                end += delta;
                if (end < at)
                {
                    delta += at - end;
                    end = at;
                }

                var next = index + 1;
                if (delta > 0)
                {
                    // The glyphs a lookup added follow the one it ran on, each at a position of its own;
                    // a rule is never longer than the longest sequence a lookup may name.
                    if (delta + positions.Count > MaxSequenceLength)
                        break;

                    for (var k = 0; k < delta; k++)
                        positions.Insert(next + k, at + 1 + k);

                    next += delta;
                }
                else
                {
                    // The glyphs a lookup took away were the ones right after it in the sequence.
                    delta = Math.Max(delta, next - positions.Count);
                    positions.RemoveRange(next, -delta);
                }

                for (var k = next; k < positions.Count; k++)
                    positions[k] += delta;
            }

            return Math.Max(count + end - originalEnd, 1);
        }
    }

    /// <summary>Format 3 of a context rule: the context is given as coverage tables.</summary>
    private sealed class CoverageContextSubtable(int[][] backtrack, int[][] input, int[][] lookahead, LookupRecord[] records) : LayoutSubtable
    {
        public override int[]? Starts => input.Length > 0 ? input[0] : [];

        public override IEnumerable<int> Nested => records.Select(record => (int)record.Lookup);

        public override IEnumerable<int>? Produces => [];

        public override bool Mentions(ushort glyph) =>
            backtrack.Any(coverage => Index(coverage, glyph) >= 0) ||
            input.Any(coverage => Index(coverage, glyph) >= 0) ||
            lookahead.Any(coverage => Index(coverage, glyph) >= 0);

        public override bool WouldApply(ReadOnlySpan<ushort> glyphs, bool zeroContext)
        {
            if (zeroContext && (backtrack.Length > 0 || lookahead.Length > 0))
                return false;

            if (input.Length != glyphs.Length)
                return false;

            for (var i = 0; i < input.Length; i++)
            {
                if (Index(input[i], glyphs[i]) < 0)
                    return false;
            }

            return true;
        }

        public override int Apply(ILayoutEngine owner, ShapingBuffer buffer, int position, ushort flags, int markSet)
        {
            if (input.Length == 0 || Index(input[0], buffer[position].Glyph) < 0)
                return 0;

            var positions = new List<int>(input.Length) { position };

            var previous = position;
            foreach (var coverage in backtrack)
            {
                previous = owner.Previous(buffer, previous, flags, markSet, false, GlyphMatch.Covered(coverage));
                if (previous < 0)
                    return 0;
            }

            var next = position;
            for (var i = 1; i < input.Length; i++)
            {
                next = owner.Next(buffer, next, flags, markSet, true, GlyphMatch.Covered(input[i]));
                if (next < 0)
                    return 0;

                positions.Add(next);
            }

            foreach (var coverage in lookahead)
            {
                next = owner.Next(buffer, next, flags, markSet, false, GlyphMatch.Covered(coverage));
                if (next < 0)
                    return 0;
            }

            return ContextSubtable.Run(owner, buffer, positions, records);
        }
    }
}

/// <summary>
/// Reads the parts of one layout table that its subtables share. Fonts point many subtables at the same
/// coverage and class tables, so each one is read once and handed out again. And since a few crafted
/// bytes can stand for a great many entries — offsets may point at the same data over and over — what
/// reading the table allocates is counted, and a table that would take more than any real font needs is
/// refused with an <see cref="InvalidDataException"/>; the font is then drawn without it.
/// </summary>
internal sealed class LayoutReader(byte[] data, int glyphCount)
{
    // The largest fonts, with 65,535 glyphs and hundreds of subtables, take a few tens of megabytes; this
    // leaves room for them while keeping a crafted table from exhausting memory.
    private const long MaxBytes = 128L << 20;

    private readonly Dictionary<int, int[]> _coverages = [];
    private readonly Dictionary<int, ushort[]> _classDefs = [];
    private readonly Dictionary<(int Offset, int Type), LayoutSubtable?> _subtables = [];
    private long _spent;

    public byte[] Data => data;

    public int GlyphCount => glyphCount;

    /// <summary>Counts <paramref name="count"/> entries of <paramref name="size"/> bytes against the budget.</summary>
    public void Charge(long count, int size)
    {
        _spent += count * size;
        if (_spent > MaxBytes)
            throw new InvalidDataException("The font has a larger layout table than Papira supports.");
    }

    /// <summary>
    /// A subtable, read once however many lookups list it. Subtables do not change once read, so the
    /// lookups can share them.
    /// </summary>
    public LayoutSubtable? Subtable(int offset, int type, Func<LayoutReader, int, int, LayoutSubtable?> read)
    {
        if (_subtables.TryGetValue((offset, type), out var cached))
            return cached;

        var subtable = read(this, offset, type);
        _subtables[(offset, type)] = subtable;
        return subtable;
    }

    /// <summary>
    /// The coverage index of every glyph, or -1 for a glyph the table does not list. The array ends with
    /// the last glyph that is listed; whoever reads it treats a glyph beyond its end as not covered.
    /// </summary>
    public int[] Coverage(int offset)
    {
        if (_coverages.TryGetValue(offset, out var cached))
            return cached;

        var format = TrueTypeFont.U16(data, offset);
        var count = TrueTypeFont.U16(data, offset + 2);
        int[] indices;

        if (format == 1)
        {
            var length = 0;
            for (var i = 0; i < count; i++)
            {
                var glyph = TrueTypeFont.U16(data, offset + 4 + i * 2);
                if (glyph < glyphCount)
                    length = Math.Max(length, glyph + 1);
            }

            Charge(length + count, sizeof(int));
            indices = NewCoverage(length);
            for (var i = 0; i < count; i++)
            {
                var glyph = TrueTypeFont.U16(data, offset + 4 + i * 2);
                if (glyph < glyphCount)
                    indices[glyph] = i;
            }
        }
        else if (format == 2)
        {
            // Ranges may overlap, and each is walked glyph by glyph, so the walk counts as well.
            var length = 0;
            long work = 0;
            for (var r = 0; r < count; r++)
            {
                var record = offset + 4 + r * 6;
                int start = TrueTypeFont.U16(data, record), end = Math.Min((int)TrueTypeFont.U16(data, record + 2), glyphCount - 1);
                if (start <= end)
                {
                    length = Math.Max(length, end + 1);
                    work += end - start + 1;
                }
            }

            Charge(length + work, sizeof(int));
            indices = NewCoverage(length);
            for (var r = 0; r < count; r++)
            {
                var record = offset + 4 + r * 6;
                int start = TrueTypeFont.U16(data, record), end = TrueTypeFont.U16(data, record + 2), startIndex = TrueTypeFont.U16(data, record + 4);
                for (var glyph = start; glyph <= end && glyph < glyphCount; glyph++)
                    indices[glyph] = startIndex + glyph - start;
            }
        }
        else
        {
            indices = [];
        }

        _coverages[offset] = indices;
        return indices;
    }

    private static int[] NewCoverage(int length)
    {
        var indices = new int[length];
        Array.Fill(indices, -1);
        return indices;
    }

    /// <summary>
    /// The class of every glyph, zero for a glyph the table does not list. The array ends with the last
    /// glyph that is listed; whoever reads it gives a glyph beyond its end class zero.
    /// </summary>
    public ushort[] ClassDef(int offset)
    {
        if (_classDefs.TryGetValue(offset, out var cached))
            return cached;

        var format = TrueTypeFont.U16(data, offset);
        ushort[] classes;

        if (format == 1)
        {
            var start = TrueTypeFont.U16(data, offset + 2);
            var count = TrueTypeFont.U16(data, offset + 4);
            var length = Math.Max(Math.Min(start + count, glyphCount), 0);
            Charge(length, sizeof(ushort));

            classes = new ushort[length];
            for (var i = 0; i < count && start + i < glyphCount; i++)
                classes[start + i] = TrueTypeFont.U16(data, offset + 6 + i * 2);
        }
        else if (format == 2)
        {
            var count = TrueTypeFont.U16(data, offset + 2);
            var length = 0;
            long work = 0;
            for (var r = 0; r < count; r++)
            {
                var record = offset + 4 + r * 6;
                int start = TrueTypeFont.U16(data, record), end = Math.Min((int)TrueTypeFont.U16(data, record + 2), glyphCount - 1);
                if (start <= end)
                {
                    length = Math.Max(length, end + 1);
                    work += end - start + 1;
                }
            }

            Charge(length + work, sizeof(ushort));
            classes = new ushort[length];
            for (var r = 0; r < count; r++)
            {
                var record = offset + 4 + r * 6;
                int start = TrueTypeFont.U16(data, record), end = TrueTypeFont.U16(data, record + 2);
                var value = TrueTypeFont.U16(data, record + 4);
                for (var glyph = start; glyph <= end && glyph < glyphCount; glyph++)
                    classes[glyph] = value;
            }
        }
        else
        {
            classes = [];
        }

        _classDefs[offset] = classes;
        return classes;
    }
}
