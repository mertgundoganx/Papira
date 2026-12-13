using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>The shapes a browser draws, rather than writes, as the marker of a list item.</summary>
internal enum MarkerShape : byte
{
    None,
    Disc,
    Circle,
    Square,
}

/// <summary>
/// A list item and its marker, which hangs outside the item at the start of its first line, where a browser
/// puts the marker of a list item whose <c>list-style-position</c> is outside. A shape that stands inside
/// the item is drawn at the start of its first line instead, which is moved along to make room for it. The
/// marker is drawn with the first piece of the item only: an item that runs onto the next page does not
/// number itself twice.
/// </summary>
internal sealed class MarkerElement : ContainerElement
{
    /// <summary>The text of a numbered marker, such as "3. ", which ends where the item's content begins.</summary>
    public TextElement? Text;

    /// <summary>The shape of a marker that is drawn rather than written.</summary>
    public MarkerShape Shape;

    /// <summary>The style of the marker, whose font decides how large a drawn shape is.</summary>
    public TextStyle Style = TextStyle.Default;

    /// <summary>
    /// The first paragraph of an item whose shape stands inside it, which starts that much further along;
    /// null for a marker outside the item.
    /// </summary>
    public TextElement? Inside;

    /// <summary>True for an item whose text reads right to left, whose marker hangs on its right instead.</summary>
    public bool RightToLeft;

    private bool _drawn;
    private bool _prepared;
    private TextStyle? _parent;
    private ResolvedTextStyle? _resolved;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        Prepare(context);
        return Child.Measure(available, context);
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        Prepare(context);
        return Child.FirstBaseline(available, context);
    }

    /// <summary>
    /// Moves the first line of an item whose shape stands inside it along by the room the shape takes: the
    /// shape, a pixel either side of it and a space as wide as the font is large, as a browser leaves it.
    /// This is done before the paragraph is first measured, since it measures its lines only once.
    /// </summary>
    internal void Prepare(LayoutContext context)
    {
        if (_prepared || Inside == null)
            return;

        _prepared = true;
        var (_, third) = Geometry(context);
        Inside.IndentPoints += (((third + 1) / 2) + 1) * Pixel + Resolve(context).Size;
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        Prepare(context);
        using var item = context.Tag("LI", content: false);
        if (!_drawn)
        {
            _drawn = true;
            DrawMarker(available, context);
        }

        using var body = context.Tag("LBody", content: false);
        Child.Draw(available, context);
    }

    internal override void Reset()
    {
        _drawn = false;
        Text?.Reset();
        base.Reset();
    }

    private void DrawMarker(Size available, LayoutContext context)
    {
        if (Text == null && Shape == MarkerShape.None)
            return;

        // The marker sits on the baseline of the item's first line; an item with no line of text has it
        // at the top, as if the marker began a line of its own.
        var baseline = Child.FirstBaseline(available, context);

        if (Text != null)
        {
            var plan = Text.Measure(new Size(ContentWidth.Unbounded, ContentWidth.Unbounded), context);
            if (!plan.HasContent)
                return;

            var size = new Size(plan.Width, plan.Height);
            var own = Text.FirstBaseline(size, context) ?? 0;
            var x = RightToLeft ? available.Width : -plan.Width;
            var y = (baseline ?? own) - own;
            context.Canvas.Translate(x, y);
            Text.Draw(size, context);
            context.Canvas.Translate(-x, -y);
            return;
        }

        DrawShape(baseline, available.Width, context);
    }

    /// <summary>
    /// Draws a disc, a circle or a square the size and in the place a browser draws it. Everything here is
    /// counted in whole screen pixels from the font's ascent, as a browser counts it, so that a bullet is
    /// as large, and stands as far from the text, as it does on screen.
    /// </summary>
    private void DrawShape(float? baseline, float width, LayoutContext context)
    {
        var (ascent, third) = Geometry(context);
        var side = (third + 1) / 2 * Pixel;
        var top = (baseline ?? ascent * Pixel) - (ascent * Pixel) + (3 * (ascent - third) / 2 * Pixel);

        // Outside, the shape stands as far before the text as two thirds of the ascent and seven pixels;
        // inside, it starts the line. Before the text is on its right where the text reads right to left.
        var left = Inside != null ? 0 : -(third + 7) * Pixel;
        if (RightToLeft)
            left = width - left - side;
        var color = Resolve(context).Color;

        var canvas = context.Canvas;
        using var tag = context.Tag("Lbl");

        // What the shape stands for is a bullet, and a reader that extracts the text is told so.
        canvas.BeginActualText([Shape == MarkerShape.Square ? 0x25AA : Shape == MarkerShape.Circle ? 0x25E6 : 0x2022]);
        switch (Shape)
        {
            case MarkerShape.Square:
                canvas.FillRectangle(left, top, side, side, color);
                break;

            case MarkerShape.Circle:
                canvas.BeginPath(null, color, Pixel);
                Ellipse(canvas, left, top, side);
                canvas.EndPath(fill: false, stroke: true);
                break;

            default:
                canvas.BeginPath(color, null, 0);
                Ellipse(canvas, left, top, side);
                canvas.EndPath(fill: true, stroke: false);
                break;
        }

        canvas.EndActualText();
    }

    private const float Pixel = 0.75f;

    /// <summary>
    /// The ascent of the marker's font and two thirds of it, in whole pixels, which is what a browser sizes
    /// and places the shape by.
    /// </summary>
    private (int Ascent, int Third) Geometry(LayoutContext context)
    {
        var style = Resolve(context);
        var ascent = (int)MathF.Round(style.Font.Font.Ascender * style.Scale / Pixel);
        return (ascent, ascent * 2 / 3);
    }

    private ResolvedTextStyle Resolve(LayoutContext context)
    {
        if (_resolved == null || !ReferenceEquals(_parent, context.DefaultStyle))
        {
            _parent = context.DefaultStyle;
            _resolved = new ResolvedTextStyle(Style.InheritFrom(context.DefaultStyle));
        }

        return _resolved;
    }

    /// <summary>A circle in the square at (x, y), approximated with four Bézier curves.</summary>
    private static void Ellipse(Canvas canvas, float x, float y, float side)
    {
        const float k = 0.5523f;
        var r = side / 2;
        var c = r * k;
        float cx = x + r, cy = y + r;
        canvas.MoveTo(cx + r, cy);
        canvas.CurveTo(cx + r, cy + c, cx + c, cy + r, cx, cy + r);
        canvas.CurveTo(cx - c, cy + r, cx - r, cy + c, cx - r, cy);
        canvas.CurveTo(cx - r, cy - c, cx - c, cy - r, cx, cy - r);
        canvas.CurveTo(cx + c, cy - r, cx + r, cy - c, cx + r, cy);
        canvas.ClosePath();
    }
}
