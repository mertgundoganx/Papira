using Papira.Elements;
using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Charts;

/// <summary>
/// A piece of text of a chart: shaped and drawn by the same paragraph element as any other text, so it
/// uses the document's fonts, falls back for missing letters, and can be selected and searched.
/// </summary>
internal sealed class ChartLabel
{
    private readonly TextElement _element;

    public ChartLabel(string text, TextStyle style, TextAlignment alignment, LayoutContext context, float maxWidth = ChartText.Unbounded)
    {
        Text = text;
        _element = new TextElement { ParagraphStyle = style, Alignment = alignment };
        _element.Spans.Add(new TextSpan { Text = text });
        MaxWidth = maxWidth;

        var plan = _element.Measure(new Size(maxWidth, ChartText.Unbounded), context);
        (Width, Height) = plan.HasContent ? (plan.Width, plan.Height) : (0, 0);
    }

    public string Text { get; }

    public float Width { get; }

    public float Height { get; }

    /// <summary>The width the text was broken into lines at, and is drawn in.</summary>
    public float MaxWidth { get; }

    public bool IsEmpty => Width <= 0;

    /// <summary>
    /// Draws the text with its top left corner at (<paramref name="x"/>, <paramref name="y"/>), in a box of
    /// <paramref name="boxWidth"/> its alignment places the lines in.
    /// </summary>
    public void Draw(float x, float y, float boxWidth, LayoutContext context)
    {
        if (IsEmpty)
            return;

        var canvas = context.Canvas;
        canvas.Translate(x, y);
        _element.Reset();
        _element.Draw(new Size(boxWidth, Height + 1), context);
        canvas.Translate(-x, -y);
    }

    /// <summary>Draws the text with the middle of its top edge at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void DrawCentered(float x, float y, LayoutContext context) => DrawAligned(x - Width / 2, y, context);

    /// <summary>Draws the text with its right edge at <paramref name="right"/>.</summary>
    public void DrawRightAligned(float right, float y, LayoutContext context) => DrawAligned(right - Width, y, context);

    public void DrawAligned(float left, float y, LayoutContext context)
    {
        // The box the lines are aligned in is the width they were broken at, or else just the text's own,
        // with a little room so that the width measured is never a hair too narrow to hold the line again.
        var box = MaxWidth < ChartText.Unbounded ? MaxWidth : Width + 1;
        var offset = _element.Alignment switch
        {
            TextAlignment.Center => (Width - box) / 2,
            TextAlignment.Right => Width - box,
            _ => 0,
        };

        Draw(left + offset, y, box, context);
    }
}

/// <summary>Measures and shortens the text of a chart.</summary>
internal sealed class ChartText(LayoutContext context)
{
    public const float Unbounded = 100_000;

    private const string Ellipsis = "…";

    public LayoutContext Context { get; } = context;

    public ChartLabel Label(string text, TextStyle style, TextAlignment alignment = TextAlignment.Left, float maxWidth = Unbounded) =>
        new(text, style, alignment, Context, maxWidth);

    /// <summary>The height of one line of text in the style.</summary>
    public static float LineHeight(TextStyle style) => new ResolvedTextStyle(style).LineHeight;

    /// <summary>
    /// The text broken into lines no wider than <paramref name="maxWidth"/>, and cut short with an
    /// ellipsis where it would need more than <paramref name="maxLines"/> of them. Returns null when not
    /// even the ellipsis fits.
    /// </summary>
    public ChartLabel? Fit(string text, TextStyle style, float maxWidth, int maxLines, TextAlignment alignment = TextAlignment.Left)
    {
        if (maxWidth <= 1 || maxLines < 1 || text.Length == 0)
            return null;

        var limit = LineHeight(style) * maxLines + 0.5f;
        var whole = Label(text, style, alignment, maxWidth);
        if (whole.Height <= limit)
            return whole;

        // The longest beginning of the text that fits with an ellipsis after it, found by halving.
        ChartLabel? best = null;
        int low = 0, high = text.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var cut = middle;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
                cut--;

            var candidate = Label(text[..cut].TrimEnd() + Ellipsis, style, alignment, maxWidth);
            if (candidate.Height <= limit && candidate.Width <= maxWidth + 0.01f)
            {
                best = candidate;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return best;
    }

    /// <summary>The text on one line, cut short with an ellipsis where it is wider than <paramref name="maxWidth"/>.</summary>
    public ChartLabel? FitLine(string text, TextStyle style, float maxWidth, TextAlignment alignment = TextAlignment.Left)
    {
        var line = text.Replace('\n', ' ');
        return Fit(line, style, maxWidth, 1, alignment);
    }
}
