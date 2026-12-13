using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Helpers for the tests of whole documents made from markup: they print a page of HTML as
/// <see cref="Document.FromHtml"/> does and tell how large each page came out, where each piece of text
/// was drawn and which boxes were filled — in PDF points, measured from the bottom left of the page.
/// </summary>
internal static partial class PrintedPages
{
    public static Document Document(string html, Action<HtmlOptions>? options = null) =>
        Papira.Document.FromHtml(html, options).WithMetadata(new DocumentMetadata { CreationDate = CreationDate });

    public static PdfInspector Print(string html, Action<HtmlOptions>? options = null) =>
        Inspect(Document(html, options).GeneratePdf());

    /// <summary>The width and height of every page, in page order.</summary>
    public static List<(float Width, float Height)> Sizes(PdfInspector pdf) =>
        [.. MediaBoxRegex().Matches(pdf.Raw).Select(match => (Number(match.Groups["w"].Value), Number(match.Groups["h"].Value)))];

    /// <summary>The text drawn on one page, with the place each run starts at.</summary>
    public static List<(float X, float Y, string Text)> Runs(PdfInspector pdf, int page) =>
        [.. pdf.TextRuns().Where(run => run.Page == page).Select(run => (run.X, run.Y, run.Text))];

    /// <summary>Where a run holding the text starts on a page.</summary>
    public static (float X, float Y) Place(PdfInspector pdf, int page, string text)
    {
        var runs = Runs(pdf, page);
        var run = runs.Find(r => r.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(run.Text != null, $"'{text}' was not drawn on page {page + 1}. Drawn: {string.Join(" | ", runs.Select(r => r.Text))}");
        return (run.X, run.Y);
    }

    /// <summary>The page a run holding the text is drawn on, or -1.</summary>
    public static int PageOf(PdfInspector pdf, string text) =>
        pdf.TextRuns().FirstOrDefault(run => run.Text.Contains(text, StringComparison.Ordinal), (-1, 0, 0, "")).Page;

    /// <summary>The text of each page, its runs joined by a bar.</summary>
    public static List<string> PageTexts(PdfInspector pdf)
    {
        var runs = pdf.TextRuns();
        return [.. Enumerable.Range(0, pdf.PageCount).Select(page => string.Join("|", runs.Where(run => run.Page == page).Select(run => run.Text.Trim())))];
    }

    /// <summary>The boxes filled on a page, with the colour each was filled in as the three numbers of its "rg".</summary>
    public static List<(float X, float Y, float Width, float Height, string Colour)> Boxes(PdfInspector pdf, int page)
    {
        var boxes = new List<(float, float, float, float, string)>();
        var colour = "0 0 0";
        foreach (Match match in BoxRegex().Matches(pdf.PageContents()[page]))
        {
            if (match.Groups["rgb"].Success)
            {
                colour = match.Groups["rgb"].Value;
                continue;
            }

            boxes.Add((Number(match.Groups["x"].Value), Number(match.Groups["y"].Value), Number(match.Groups["w"].Value), Number(match.Groups["h"].Value), colour));
        }

        return boxes;
    }

    /// <summary>The box filled in a colour on a page; there is to be exactly one.</summary>
    public static (float X, float Y, float Width, float Height) Box(PdfInspector pdf, int page, string colour)
    {
        var (x, y, width, height, _) = Assert.Single(Boxes(pdf, page), filled => filled.Colour == colour);
        return (x, y, width, height);
    }

    private static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"/MediaBox\[0 0 (?<w>[\d.]+) (?<h>[\d.]+)\]")]
    private static partial Regex MediaBoxRegex();

    [GeneratedRegex(@"(?<rgb>[\d.]+ [\d.]+ [\d.]+) rg|(?<x>-?[\d.]+) (?<y>-?[\d.]+) (?<w>[\d.]+) (?<h>[\d.]+) re f")]
    private static partial Regex BoxRegex();
}
