using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira;

/// <summary>
/// One color of a gradient and where it stands along it, from 0 at the start to 1 at the end. Two stops
/// at the same offset change the color sharply there; a stop before 0 or past 1 is placed as if the
/// gradient went on that far.
/// </summary>
/// <param name="Offset">Where the color stands, from 0 at the start of the gradient to 1 at its end.</param>
/// <param name="Color">The color at that point.</param>
/// <param name="Opacity">How much the color covers what lies behind it, from 0 (not at all) to 1 (fully).</param>
public readonly record struct GradientStop(float Offset, Color Color, float Opacity = 1);

/// <summary>
/// How a background picture is sized, placed and repeated. By default it covers the whole area, centred,
/// once; the methods name the same choices as <see cref="ImageDescriptor"/> and as CSS backgrounds.
/// </summary>
public sealed class BackgroundImageDescriptor
{
    private BackgroundSizing _sizing = BackgroundSizing.Cover;
    private CssLength? _width;
    private CssLength? _height;
    private float _x = 0.5f;
    private float _y = 0.5f;
    private TileRepeat _repeatX = TileRepeat.NoRepeat;
    private TileRepeat _repeatY = TileRepeat.NoRepeat;

    internal BackgroundImageDescriptor()
    {
    }

    /// <summary>Scales the picture to the width of the area, keeping its shape.</summary>
    public BackgroundImageDescriptor FitWidth() => Size(BackgroundSizing.Stated, new CssLength(0, 100), null);

    /// <summary>Scales the picture to the height of the area, keeping its shape.</summary>
    public BackgroundImageDescriptor FitHeight() => Size(BackgroundSizing.Stated, null, new CssLength(0, 100));

    /// <summary>Scales the picture to fit entirely in the area, keeping its shape (CSS <c>contain</c>).</summary>
    public BackgroundImageDescriptor FitArea() => Size(BackgroundSizing.Contain, null, null);

    /// <summary>Stretches the picture to the whole area, whatever its own shape.</summary>
    public BackgroundImageDescriptor Stretch() => Size(BackgroundSizing.Stated, new CssLength(0, 100), new CssLength(0, 100));

    /// <summary>Scales the picture until it covers the whole area, cutting off what hangs over (the default; CSS <c>cover</c>).</summary>
    public BackgroundImageDescriptor Cover() => Size(BackgroundSizing.Cover, null, null);

    /// <summary>Draws the picture at its own size: a pixel is three quarters of a point, as in CSS.</summary>
    public BackgroundImageDescriptor OriginalSize() => Size(BackgroundSizing.Stated, null, null);

    /// <summary>Draws the picture at the given size in points.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Either size is not a positive, finite number.</exception>
    public BackgroundImageDescriptor Size(float width, float height)
    {
        if (!float.IsFinite(width) || width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "The size of a background picture is a positive, finite number of points.");

        if (!float.IsFinite(height) || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height), height, "The size of a background picture is a positive, finite number of points.");

        return Size(BackgroundSizing.Stated, CssLength.FromPoints(width), CssLength.FromPoints(height));
    }

    /// <summary>
    /// Where the picture stands in the area, as a share of the room left beside it: 0 against the left or
    /// the top, 0.5 in the middle (the default), 1 against the right or the bottom.
    /// </summary>
    public BackgroundImageDescriptor Position(float horizontal, float vertical)
    {
        if (!float.IsFinite(horizontal) || !float.IsFinite(vertical))
            throw new ArgumentException("The position of a background picture must be given in finite numbers.");

        (_x, _y) = (horizontal, vertical);
        return this;
    }

    /// <summary>Repeats the picture across and down, from where it stands, to fill the area.</summary>
    public BackgroundImageDescriptor Repeat() => Tiles(TileRepeat.Repeat, TileRepeat.Repeat);

    /// <summary>Repeats the picture across only.</summary>
    public BackgroundImageDescriptor RepeatX() => Tiles(TileRepeat.Repeat, TileRepeat.NoRepeat);

    /// <summary>Repeats the picture down only.</summary>
    public BackgroundImageDescriptor RepeatY() => Tiles(TileRepeat.NoRepeat, TileRepeat.Repeat);

    /// <summary>Draws the picture once (the default).</summary>
    public BackgroundImageDescriptor NoRepeat() => Tiles(TileRepeat.NoRepeat, TileRepeat.NoRepeat);

    private BackgroundImageDescriptor Size(BackgroundSizing sizing, CssLength? width, CssLength? height)
    {
        (_sizing, _width, _height) = (sizing, width, height);
        return this;
    }

    private BackgroundImageDescriptor Tiles(TileRepeat x, TileRepeat y)
    {
        (_repeatX, _repeatY) = (x, y);
        return this;
    }

    internal BackgroundLayer Build(BackgroundSource source) => new(source)
    {
        Sizing = _sizing,
        Width = _width,
        Height = _height,
        X = new CssLength(0, _x * 100),
        Y = new CssLength(0, _y * 100),
        RepeatX = _repeatX,
        RepeatY = _repeatY,
        Origin = BoxArea.BorderBox,
        Clip = BoxArea.BorderBox,
    };
}
