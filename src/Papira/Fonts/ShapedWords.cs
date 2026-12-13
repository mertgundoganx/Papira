using Papira.Text;

namespace Papira.Fonts;

/// <summary>
/// A stretch of a run cut into words: <see cref="Glyphs"/> are what the font made of the
/// <see cref="Length"/> glyphs from <see cref="Start"/> on, each cluster counted from there, or null where it
/// left them as they were — the spaces between the words, and most words.
/// </summary>
internal readonly record struct ShapedPiece(int Start, int Length, ShapedGlyph[]? Glyphs);

/// <summary>
/// The words of a document as the substitution rules of their font shaped them, kept so that a word is
/// shaped once however often it is written. Text asks the font for its ligatures and contextual forms,
/// and running every rule over every letter of a long document costs more than laying the letters out;
/// most of its words, though, are words it has already had. Browsers keep shaped words for the same reason.
/// </summary>
/// <remarks>
/// A run is only cut into words where the font leaves the space between them alone (see
/// <see cref="LayoutTable.Separates"/>): no rule then matches across a space, and the words shaped one at a
/// time come out glyph for glyph as the run does shaped whole. One layout of one document owns the words,
/// so they are never shared between threads, and they go when the layout does.
/// </remarks>
internal sealed class ShapedWords
{
    // Longer words, which are rarely written twice, are shaped every time rather than kept.
    private const int MaxWordLength = 32;

    // How many words are kept for each font and set of features; a document with more goes on shaping the
    // rest every time, as it would without any kept.
    private const int MaxWords = 16_384;

    private readonly List<Words> _sets = [];
    private Words? _last;
    private ShapingBuffer? _scratch;

    /// <summary>What the last run <see cref="Apply"/> cut into words came to, piece by piece.</summary>
    public List<ShapedPiece> Pieces { get; } = [];

    /// <summary>
    /// Cuts <paramref name="glyphs"/> into words at <paramref name="space"/> and puts into
    /// <see cref="Pieces"/>, in order, what <paramref name="stages"/> of <paramref name="substitution"/>
    /// make of them, which together is what <see cref="GlyphSubstitution.Apply"/> makes of the run with the
    /// glyphs added one each, the cluster of each its position. Returns false where the run cannot be cut
    /// into words and has to be shaped whole.
    /// </summary>
    public bool Apply(GlyphSubstitution substitution, uint script, uint[][] stages, ReadOnlySpan<ushort> glyphs, ushort space)
    {
        var pieces = Pieces;
        pieces.Clear();
        if (space == 0)
            return false;

        // Shaped whole, a run long enough to use up what one pass may do would stop where the words would
        // not; such a run is shaped whole.
        var words = Find(substitution, script, stages, space);
        if (words.Separation is not { } separation || (long)separation.Lookups * glyphs.Length > LayoutTable.MaxApplications)
            return false;

        long nested = 0;
        var unchanged = 0;
        for (var start = 0; start < glyphs.Length;)
        {
            // A word none of whose glyphs a lookup starts at comes out as it went in, and is not looked up.
            var end = start;
            var starts = false;
            for (; end < glyphs.Length && glyphs[end] != space; end++)
            {
                var kind = separation.KindOf(glyphs[end]);
                if (kind == 0)
                    continue;

                if ((kind & Separation.Block) != 0)
                    return false;

                starts = true;
            }

            if (starts)
            {
                var shaped = Word(words, glyphs[start..end]);
                nested += shaped.Nested;
                if (shaped.Glyphs != null)
                {
                    // The words and spaces before it that the font left alone go first, as one piece.
                    if (start > unchanged)
                        pieces.Add(new ShapedPiece(unchanged, start - unchanged, null));

                    pieces.Add(new ShapedPiece(start, end - start, shaped.Glyphs));
                    unchanged = end;
                }
            }

            // The font does nothing to a space, so it stays as it was put in.
            start = end + 1;
        }

        if (glyphs.Length > unchanged)
            pieces.Add(new ShapedPiece(unchanged, glyphs.Length - unchanged, null));

        // The context rules of the words ran no more lookups than the run would have been allowed; were it
        // more, the run shaped whole would have stopped running them somewhere.
        return nested < LayoutTable.MaxApplications;
    }

    private Words Find(GlyphSubstitution substitution, uint script, uint[][] stages, ushort space)
    {
        if (_last is { } last && last.Matches(substitution, script, stages, space))
            return last;

        foreach (var set in _sets)
        {
            if (set.Matches(substitution, script, stages, space))
                return _last = set;
        }

        var added = new Words(substitution, script, stages, space);
        _sets.Add(added);
        return _last = added;
    }

    private Shaped Word(Words words, ReadOnlySpan<ushort> word)
    {
        if (word.Length > MaxWordLength)
            return Shape(words, word);

        var hash = Hash(word);
        if (words.Find(word, hash) is { } known)
            return known;

        var shaped = Shape(words, word);
        if (words.Count < MaxWords)
            words.Add(word.ToArray(), hash, shaped);

        return shaped;
    }

    private Shaped Shape(Words words, ReadOnlySpan<ushort> word)
    {
        var scratch = _scratch ??= new ShapingBuffer();
        scratch.Clear();
        for (var i = 0; i < word.Length; i++)
            scratch.Add(word[i], i, JoiningForm.Isolated);

        words.Substitution.Apply(words.Script, words.Stages, scratch);
        var nested = LayoutTable.MaxApplications - scratch.NestedBudget;
        return Unchanged(scratch.Glyphs, word)
            ? new Shaped(null, nested)
            : new Shaped(scratch.Glyphs.ToArray(), nested);
    }

    /// <summary>Whether the font left every glyph of the word as it was.</summary>
    private static bool Unchanged(ReadOnlySpan<ShapedGlyph> shaped, ReadOnlySpan<ushort> word)
    {
        if (shaped.Length != word.Length)
            return false;

        for (var i = 0; i < shaped.Length; i++)
        {
            if (shaped[i].Glyph != word[i] || shaped[i].Cluster != i || shaped[i].Length != 1)
                return false;
        }

        return true;
    }

    private static uint Hash(ReadOnlySpan<ushort> word)
    {
        var hash = 2166136261u;
        foreach (var glyph in word)
            hash = (hash ^ glyph) * 16777619u;

        return hash;
    }

    /// <summary>A word shaped, null where it is as it was, and how many lookups the context rules ran while shaping it.</summary>
    private sealed record Shaped(ShapedGlyph[]? Glyphs, int Nested);

    /// <summary>The words shaped with one font's substitutions, for one script and one set of features.</summary>
    private sealed class Words(GlyphSubstitution substitution, uint script, uint[][] stages, ushort space)
    {
        private int[] _buckets = new int[256];
        private Entry[] _entries = new Entry[256];

        public GlyphSubstitution Substitution => substitution;

        public uint Script => script;

        public uint[][] Stages => stages;

        /// <summary>Whether, and how, a run can be cut into words at its spaces; null where it cannot.</summary>
        public Separation? Separation { get; } = substitution.Separates(script, stages, space);

        public int Count { get; private set; }

        public bool Matches(GlyphSubstitution other, uint otherScript, uint[][] otherStages, ushort otherSpace) =>
            ReferenceEquals(substitution, other) && script == otherScript && ReferenceEquals(stages, otherStages) && space == otherSpace;

        public Shaped? Find(ReadOnlySpan<ushort> word, uint hash)
        {
            for (var i = _buckets[hash & (uint)(_buckets.Length - 1)] - 1; i >= 0; i = _entries[i].Next)
            {
                ref var entry = ref _entries[i];
                if (entry.Hash == hash && word.SequenceEqual(entry.Word))
                    return entry.Shaped;
            }

            return null;
        }

        public void Add(ushort[] word, uint hash, Shaped shaped)
        {
            if (Count == _entries.Length)
            {
                Array.Resize(ref _entries, Count * 2);
                _buckets = new int[_entries.Length];
                for (var i = 0; i < Count; i++)
                    Link(i);
            }

            _entries[Count] = new Entry { Word = word, Hash = hash, Shaped = shaped };
            Link(Count++);
        }

        private void Link(int index)
        {
            ref var bucket = ref _buckets[_entries[index].Hash & (uint)(_buckets.Length - 1)];
            _entries[index].Next = bucket - 1;
            bucket = index + 1;
        }

        private struct Entry
        {
            public ushort[] Word;
            public uint Hash;
            public Shaped Shaped;
            public int Next;
        }
    }
}
