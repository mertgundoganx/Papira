using Papira.Infrastructure;
using Papira.Svg;

namespace Papira.Rendering;

/// <summary>Which of the edges of a box an area reaches to, as <c>background-origin</c> and <c>background-clip</c> name them.</summary>
internal enum BoxArea : byte { BorderBox, PaddingBox, ContentBox }

/// <summary>How a background is repeated along one direction, as <c>background-repeat</c> says.</summary>
internal enum TileRepeat : byte { Repeat, NoRepeat, Space, Round }

/// <summary>How the size of a background is found, as <c>background-size</c> says.</summary>
internal enum BackgroundSizing : byte { Stated, Cover, Contain }

internal enum BorderStyle : byte { None, Solid, Dashed, Dotted, Double, Groove, Ridge, Inset, Outset }

/// <summary>One side of a border, or an outline: how wide it is, how it is drawn, and in what colour.</summary>
internal readonly record struct BorderSide(float Width, BorderStyle Style, Color Color, float Alpha = 1)
{
    public bool Visible => Width > 0 && Style != BorderStyle.None && Alpha > 0;
}

/// <summary>
/// What a background layer shows: a picture, a drawing or a gradient. A picture and a drawing have a size
/// of their own; a gradient has none and takes the size of whatever it is drawn into.
/// </summary>
internal abstract class BackgroundSource
{
    /// <summary>The size of its own, in points, or null where it has none.</summary>
    public abstract (float Width, float Height)? Natural { get; }

    public abstract void Draw(Canvas canvas, float x, float y, float width, float height);
}

/// <summary>A raster picture. Its size of its own is its pixels, at the 96 to the inch of CSS.</summary>
internal sealed class ImageSource(Image image) : BackgroundSource
{
    public override (float Width, float Height)? Natural => (image.Width * 0.75f, image.Height * 0.75f);

    public override void Draw(Canvas canvas, float x, float y, float width, float height) =>
        canvas.DrawImage(image, x, y, width, height);
}

/// <summary>A vector drawing, drawn as vectors wherever it is repeated.</summary>
internal sealed class SvgSource(SvgImage drawing) : BackgroundSource
{
    public override (float Width, float Height)? Natural => (drawing.Width * 0.75f, drawing.Height * 0.75f);

    public override void Draw(Canvas canvas, float x, float y, float width, float height)
    {
        canvas.PushTransform();
        canvas.Translate(x, y);
        new SvgRenderer(canvas).Draw(drawing.Document, width, height);
        canvas.PopTransform();
    }
}

internal sealed class GradientSource(Gradient gradient) : BackgroundSource
{
    public override (float Width, float Height)? Natural => null;

    public override void Draw(Canvas canvas, float x, float y, float width, float height) =>
        gradient.Draw(canvas, x, y, width, height);
}

/// <summary>
/// One layer of a background: what it shows, how large it is drawn, where it stands in the box, how it
/// repeats, which edge it is placed against and which edge it is cut off at.
/// </summary>
internal sealed record BackgroundLayer(BackgroundSource Source)
{
    public BackgroundSizing Sizing { get; init; }

    /// <summary>A stated width and height; either left out is worked out from the other, or from the picture.</summary>
    public CssLength? Width { get; init; }

    public CssLength? Height { get; init; }

    /// <summary>
    /// Where the layer stands: so many points, plus a share of the room the box has left beside it — which
    /// is how CSS reads a percentage of <c>background-position</c>: 50% stands in the middle.
    /// </summary>
    public CssLength X { get; init; }

    public CssLength Y { get; init; }

    public TileRepeat RepeatX { get; init; }

    public TileRepeat RepeatY { get; init; }

    public BoxArea Origin { get; init; } = BoxArea.PaddingBox;

    public BoxArea Clip { get; init; } = BoxArea.BorderBox;
}

/// <summary>The corners of a box as CSS writes them, each across and down, possibly as a share of the box.</summary>
internal readonly record struct CornerLengths(
    CssLength TopLeftX,
    CssLength TopLeftY,
    CssLength TopRightX,
    CssLength TopRightY,
    CssLength BottomRightX,
    CssLength BottomRightY,
    CssLength BottomLeftX,
    CssLength BottomLeftY)
{
    /// <summary>The corners of a box of the given size: shares of its width across and of its height down.</summary>
    public CornerRadii Resolve(float width, float height) => new CornerRadii(
        Math.Max(0, TopLeftX.Resolve(width, default)), Math.Max(0, TopLeftY.Resolve(height, default)),
        Math.Max(0, TopRightX.Resolve(width, default)), Math.Max(0, TopRightY.Resolve(height, default)),
        Math.Max(0, BottomRightX.Resolve(width, default)), Math.Max(0, BottomRightY.Resolve(height, default)),
        Math.Max(0, BottomLeftX.Resolve(width, default)), Math.Max(0, BottomLeftY.Resolve(height, default)))
        .Fit(width, height);

    public bool Any =>
        TopLeftX != default || TopRightX != default || BottomRightX != default || BottomLeftX != default;
}

/// <summary>
/// Everything a CSS box paints around what it holds: the shadows it casts, its background colour and the
/// layers over it, the shadows inside it, its border and its outline, and the corners all of them follow.
/// </summary>
internal sealed record BoxPaint
{
    public Color? BackgroundColor { get; init; }

    public float BackgroundAlpha { get; init; } = 1;

    /// <summary>The layers of the background, the one nearest the reader first, as CSS lists them.</summary>
    public BackgroundLayer[] Layers { get; init; } = [];

    public BorderSide Left { get; init; }

    public BorderSide Top { get; init; }

    public BorderSide Right { get; init; }

    public BorderSide Bottom { get; init; }

    /// <summary>The padding, which a background placed against or cut off at the content needs to know.</summary>
    public (float Left, float Top, float Right, float Bottom) Padding { get; init; }

    public CornerLengths Radii { get; init; }

    /// <summary>The shadows cast outside the box, nearest the reader first.</summary>
    public BoxShadow[] Shadows { get; init; } = [];

    /// <summary>The shadows cast inside the box, nearest the reader first.</summary>
    public BoxShadow[] InsetShadows { get; init; } = [];

    public BorderSide Outline { get; init; }

    public float OutlineOffset { get; init; }

    /// <summary>True where what the box holds is cut off at the edge of its padding, as <c>overflow: hidden</c> asks.</summary>
    public bool ClipContent { get; init; }

    /// <summary>
    /// True where a box that carries on over a page is painted as one box cut at the fold, which is how a
    /// browser prints it: the border and the rounded corners only where the box really begins and ends,
    /// and a gradient that runs on across the fold.
    /// </summary>
    public bool Slice { get; init; }

    public bool HasBorder => Left.Visible || Top.Visible || Right.Visible || Bottom.Visible;

    /// <summary>True when the box paints nothing at all but may still cut off what it holds.</summary>
    public bool Empty =>
        BackgroundColor == null && Layers.Length == 0 && !HasBorder && Shadows.Length == 0 && InsetShadows.Length == 0 &&
        !Outline.Visible;

    /// <summary>How far outside the box anything it paints may reach: its shadows and its outline.</summary>
    public float Overhang
    {
        get
        {
            var reach = Outline.Visible ? Math.Max(0, OutlineOffset + Outline.Width) : 0;
            foreach (var shadow in Shadows)
                reach = Math.Max(reach, MathF.Abs(shadow.OffsetX) + MathF.Abs(shadow.OffsetY) + (shadow.Blur * 2) + Math.Max(0, shadow.Spread));

            return reach;
        }
    }
}
