namespace ChromeParity;

/// <summary>A word of Chrome's file and the same word in Papira's.</summary>
internal sealed record Pair(Word Expected, Word Actual)
{
    public bool SamePage => Expected.Page == Actual.Page;
    public double Across => Actual.X - Expected.X;
    public double Down => Actual.Y - Expected.Y;
}

/// <summary>Which words of the two files belong together.</summary>
internal sealed record Comparison(List<Pair> Pairs, List<Word> OnlyExpected, List<Word> OnlyActual)
{
    /// <summary>How far apart baselines may be and still count as one line when words are put in order.</summary>
    private const double Line = 3;

    public static Comparison Of(IReadOnlyList<Word> expected, IReadOnlyList<Word> actual)
    {
        var result = new Comparison([], [], []);
        ILookup<string, Word> theirs = expected.ToLookup(word => word.Text, StringComparer.Ordinal);
        ILookup<string, Word> ours = actual.ToLookup(word => word.Text, StringComparer.Ordinal);

        foreach (string text in theirs.Select(group => group.Key).Union(ours.Select(group => group.Key), StringComparer.Ordinal))
        {
            List<Word> left = InOrder(theirs[text]);
            List<Word> right = InOrder(ours[text]);

            if (left.Count == right.Count)
            {
                // The first "the" with the first "the", the second with the second. Nothing is paired with
                // whatever happens to be closest, which would hide a line that moved.
                result.Pairs.AddRange(left.Zip(right, (a, b) => new Pair(a, b)));
                continue;
            }

            // One file has this word more often than the other, so counting does not say which one is
            // missing: take the closest pairs on the same page, then what is left over in order.
            foreach (var (a, b) in left.SelectMany(a => right.Where(b => b.Page == a.Page).Select(b => (a, b)))
                         .OrderBy(pair => Math.Abs(pair.a.X - pair.b.X) + Math.Abs(pair.a.Y - pair.b.Y)).ToList())
            {
                if (left.Exists(word => ReferenceEquals(word, a)) && right.Exists(word => ReferenceEquals(word, b)))
                    Take(a, b);
            }

            while (left.Count > 0 && right.Count > 0)
                Take(left[0], right[0]);

            result.OnlyExpected.AddRange(left);
            result.OnlyActual.AddRange(right);

            void Take(Word a, Word b)
            {
                result.Pairs.Add(new Pair(a, b));
                left.RemoveAll(word => ReferenceEquals(word, a));
                right.RemoveAll(word => ReferenceEquals(word, b));
            }
        }

        return result;
    }

    /// <summary>Reading order: by page, then line by line, then from left to right.</summary>
    private static List<Word> InOrder(IEnumerable<Word> words)
    {
        var ordered = new List<Word>();
        var line = new List<Word>();
        foreach (Word word in words.OrderBy(word => word.Page).ThenBy(word => word.Y))
        {
            if (line.Count > 0 && (word.Page != line[0].Page || word.Y - line[0].Y > Line))
            {
                ordered.AddRange(line.OrderBy(item => item.X));
                line.Clear();
            }

            line.Add(word);
        }

        ordered.AddRange(line.OrderBy(item => item.X));
        return ordered;
    }
}
