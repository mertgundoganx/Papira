using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Markup laid out on an A4 page with 40 pt margins, and where its words end up. The body has no margin
/// and every line is 15 px tall, so that the places the tests check depend on the layout alone and not on
/// the font a machine happens to have: they are the places Chrome prints the same markup at.
/// </summary>
internal static class MarkupLayout
{
    private const float PageHeight = 841.89f;

    public static PdfInspector Layout(string body, Action<HtmlOptions>? options = null) =>
        Inspect(Generate(c => c.Html(
            "<!DOCTYPE html><html><head><style>body{margin:0;line-height:15px}</style></head><body>" + body + "</body></html>",
            options)));

    /// <summary>
    /// Where a run of text is drawn: the page it is on, how far it starts from the left edge of the page,
    /// and how far its baseline is from the top, in points. The first run that is the text, or holds it.
    /// </summary>
    public static (int Page, float X, float Y) At(PdfInspector pdf, string text)
    {
        var runs = pdf.TextRuns();
        var index = runs.FindIndex(run => run.Text.Trim() == text);
        if (index < 0)
            index = runs.FindIndex(run => run.Text.Contains(text, StringComparison.Ordinal));

        Assert.True(index >= 0, $"'{text}' was not drawn. Drawn: {string.Join(" | ", runs.Select(run => run.Text))}");
        var found = runs[index];
        return (found.Page, found.X, PageHeight - found.Y);
    }

    /// <summary>How far below the baseline of one run of text the baseline of another is.</summary>
    public static float Below(PdfInspector pdf, string first, string second) => At(pdf, second).Y - At(pdf, first).Y;
}
