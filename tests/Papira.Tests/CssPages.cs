using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Helpers for the tests of the style sheet engine: they lay out a piece of markup and tell which words
/// came out in which colour, which is how a test sees which rules applied — the pages these tests make
/// were printed by Chrome from the same markup, and the words it printed red are the ones asserted here.
/// </summary>
internal static partial class CssPages
{
    public static PdfInspector Render(string html, Action<HtmlOptions>? options = null) =>
        Inspect(Generate(c => c.Html(html, settings => options?.Invoke(settings))));

    /// <summary>The colour each word on the first page was drawn in, as the three numbers of its "rg".</summary>
    public static Dictionary<string, string> Colours(PdfInspector pdf)
    {
        var content = pdf.PageContents()[0];
        var runs = pdf.TextRuns().Where(run => run.Page == 0).ToList();
        var colours = new Dictionary<string, string>(StringComparer.Ordinal);
        var current = "0 0 0";
        var run = 0;
        foreach (Match match in OperatorRegex().Matches(content))
        {
            if (match.Groups["rgb"].Success)
            {
                current = match.Groups["rgb"].Value;
                continue;
            }

            var text = runs[run++].Text.Trim();
            if (text.Length > 0)
                colours[text] = current;
        }

        return colours;
    }

    /// <summary>The words of the first page drawn in pure red, which is the colour every test rule paints with.</summary>
    public static HashSet<string> Red(string html, Action<HtmlOptions>? options = null) => Red(Render(html, options));

    public static HashSet<string> Red(PdfInspector pdf) =>
        [.. Colours(pdf).Where(pair => pair.Value == "1 0 0").Select(pair => pair.Key)];

    /// <summary>Where a word was drawn on the first page, in PDF points from the bottom left.</summary>
    public static (float X, float Y) Place(PdfInspector pdf, string word)
    {
        var run = pdf.TextRuns().Find(r => r.Page == 0 && r.Text.Trim() == word);
        Assert.True(run.Text != null, $"'{word}' was not drawn.");
        return (run.X, run.Y);
    }

    /// <summary>The size of the font each word on the first page was drawn at.</summary>
    public static Dictionary<string, float> Sizes(PdfInspector pdf)
    {
        var content = pdf.PageContents()[0];
        var runs = pdf.TextRuns().Where(run => run.Page == 0).ToList();
        var sizes = new Dictionary<string, float>(StringComparer.Ordinal);
        var current = 0f;
        var run = 0;
        foreach (Match match in SizeRegex().Matches(content))
        {
            if (match.Groups["size"].Success)
            {
                current = float.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture);
                continue;
            }

            var text = runs[run++].Text.Trim();
            if (text.Length > 0)
                sizes[text] = current;
        }

        return sizes;
    }

    // The glyph runs are found the way PdfInspector finds them, so that the n-th run here is its n-th run.
    [GeneratedRegex(@"(?<rgb>-?[\d.]+ -?[\d.]+ -?[\d.]+) rg\b|1 0 0(?:\.2)? 1 -?[\d.]+ -?[\d.]+ Tm (?:<[0-9A-F]*> Tj|\[[^\]]*\] TJ)")]
    private static partial Regex OperatorRegex();

    [GeneratedRegex(@"/F\d+ (?<size>[\d.]+) Tf|1 0 0(?:\.2)? 1 -?[\d.]+ -?[\d.]+ Tm (?:<[0-9A-F]*> Tj|\[[^\]]*\] TJ)")]
    private static partial Regex SizeRegex();
}
