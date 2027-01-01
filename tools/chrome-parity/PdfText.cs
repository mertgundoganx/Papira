using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ChromeParity;

/// <summary>A word, the page it is on, and where its baseline starts, in points from the top left corner.</summary>
internal sealed record Word(string Text, int Page, double X, double Y);

/// <summary>The words of a PDF as PdfPig reads them. Both files go through exactly this.</summary>
internal sealed record PdfText(IReadOnlyList<(double Width, double Height)> Pages, IReadOnlyList<Word> Words, IReadOnlyCollection<string> OtherFonts)
{
    public static PdfText Read(string path)
    {
        using PdfDocument document = PdfDocument.Open(path);
        var pages = new List<(double, double)>();
        var words = new List<Word>();
        var otherFonts = new SortedSet<string>(StringComparer.Ordinal);

        foreach (UglyToad.PdfPig.Content.Page page in document.GetPages())
        {
            pages.Add((page.Width, page.Height));
            var run = new List<Letter>();

            // Letters are in the order they are drawn. A run ends at a space, on another baseline, or where
            // the pen goes back.
            foreach (Letter letter in page.Letters)
            {
                if (string.IsNullOrWhiteSpace(letter.Value))
                {
                    End();
                    continue;
                }

                if (letter.FontName?.Contains("Lato", StringComparison.OrdinalIgnoreCase) != true)
                    otherFonts.Add(letter.FontName ?? "unnamed");

                if (run.Count > 0 && (Math.Abs(letter.StartBaseLine.Y - run[^1].StartBaseLine.Y) > 0.5 || Gap(run[^1], letter) < -0.25))
                    End();
                run.Add(letter);
            }

            End();

            void End()
            {
                words.AddRange(Split(run).Select(word => new Word(
                    string.Concat(word.Select(letter => letter.Value)).Normalize(NormalizationForm.FormKC),
                    page.Number, word[0].StartBaseLine.X, page.Height - word[0].StartBaseLine.Y)));
                run.Clear();
            }
        }

        return new PdfText(pages, words, otherFonts);
    }

    /// <summary>
    /// A file need not write its spaces: it may just move the pen. So a run is also cut where the gap is an
    /// eighth of an em wider than the usual gap of the run, which is its letter-spacing. (A space of Lato is
    /// 0.22 to 0.26 em, a little less when kerned.) The usual gap counts up to 0.3 em, for a run of a few single letters in columns.
    /// </summary>
    private static List<List<Letter>> Split(List<Letter> run)
    {
        var words = new List<List<Letter>>();
        if (run.Count == 0)
            return words;

        double[] gaps = [.. run.Zip(run.Skip(1), Gap)];
        double usual = gaps.Length == 0 ? 0 : Math.Clamp(gaps.Order().ElementAt(gaps.Length / 2), 0, 0.3);
        words.Add([run[0]]);
        for (int i = 1; i < run.Count; i++)
        {
            if (gaps[i - 1] > usual + 0.125)
                words.Add([]);
            words[^1].Add(run[i]);
        }

        return words;
    }

    /// <summary>From the end of a letter to the start of the next, in ems.</summary>
    private static double Gap(Letter before, Letter after) =>
        (after.StartBaseLine.X - before.EndBaseLine.X) / Math.Max(after.PointSize, 1);
}
