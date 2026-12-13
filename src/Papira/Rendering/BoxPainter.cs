using Papira.Infrastructure;

namespace Papira.Rendering;

/// <summary>
/// Paints a CSS box as a browser paints it: the shadows it casts, its background colour and the layers of
/// its background, the shadows cast inside it, its border, and — after what it holds — its outline.
/// </summary>
internal static class BoxPainter
{
    /// <summary>
    /// How many copies of a repeated background are drawn one by one before a pattern is used instead. A
    /// few copies drawn one by one leave no seams between them in any reader; many are a pattern, which
    /// keeps the page small however many there are. The picture itself is in the file once either way.
    /// </summary>
    private const int MaximumSeparateTiles = 16;

    /// <summary>The smallest a copy of a background may be, in points; smaller ones are not drawn.</summary>
    private const float MinimumTile = 0.05f;

    /// <summary>A rectangle of the box with the corners that go with it.</summary>
    private readonly record struct Area(float X, float Y, float Width, float Height, CornerRadii Radii)
    {
        public bool IsEmpty => Width <= 0 || Height <= 0;

        public float Right => X + Width;

        public float Bottom => Y + Height;

        public Area Inset(float left, float top, float right, float bottom) =>
            new(X + left, Y + top, Width - left - right, Height - top - bottom, Radii.Inset(left, top, right, bottom));
    }

    /// <summary>
    /// Paints everything that lies behind what the box holds, the box being the given rectangle. Without
    /// <paramref name="border"/> the border is left to whoever draws it, but still says where the padding begins.
    /// </summary>
    public static void PaintBehind(Canvas canvas, BoxPaint paint, float x, float y, float width, float height, in CornerRadii radii, bool border = true)
    {
        var box = new Area(x, y, width, height, radii);

        if (paint.Shadows.Length > 0)
            PaintShadows(canvas, paint, box);

        PaintBackground(canvas, paint, box);

        if (paint.InsetShadows.Length > 0)
        {
            var padding = AreaOf(paint, box, BoxArea.PaddingBox);
            if (!padding.IsEmpty)
            {
                canvas.BeginGroup();
                canvas.RectanglePath(padding.X, padding.Y, padding.Width, padding.Height, padding.Radii);
                canvas.ClipPath(evenOdd: false);
                for (var i = paint.InsetShadows.Length - 1; i >= 0; i--)
                    ShadowPainter.DrawInset(canvas, padding.X, padding.Y, padding.Width, padding.Height, padding.Radii, paint.InsetShadows[i]);
                canvas.EndGroup();
            }
        }

        if (border && paint.HasBorder)
            PaintBorder(canvas, box, paint.Left, paint.Top, paint.Right, paint.Bottom);
    }

    /// <summary>
    /// Paints the outline, which goes around the border at its offset, follows the rounded corners, and
    /// takes no room: it is drawn over whatever lies there.
    /// </summary>
    public static void PaintOutline(Canvas canvas, BoxPaint paint, float x, float y, float width, float height, in CornerRadii radii)
    {
        var outline = paint.Outline;
        if (!outline.Visible)
            return;

        var grow = paint.OutlineOffset + outline.Width;
        var area = new Area(x - grow, y - grow, width + (2 * grow), height + (2 * grow), default);
        if (area.IsEmpty)
            return;

        area = area with { Radii = radii.Any ? radii.Outset(grow).Fit(area.Width, area.Height) : default };
        PaintBorder(canvas, area, outline, outline, outline, outline);
    }

    /// <summary>The area of the box a background is placed against or cut off at.</summary>
    private static Area AreaOf(BoxPaint paint, Area border, BoxArea which)
    {
        if (which == BoxArea.BorderBox)
            return border;

        var padding = border.Inset(paint.Left.Width, paint.Top.Width, paint.Right.Width, paint.Bottom.Width);
        return which == BoxArea.PaddingBox
            ? padding
            : padding.Inset(paint.Padding.Left, paint.Padding.Top, paint.Padding.Right, paint.Padding.Bottom);
    }

    // ---- shadows ----

    /// <summary>
    /// The shadows cast outside the box. A shadow lies behind the box and shows only around it: a box with
    /// no background of its own does not show its shadow through itself, as a browser draws it.
    /// </summary>
    private static void PaintShadows(Canvas canvas, BoxPaint paint, Area border)
    {
        var reach = paint.Overhang + 1;
        canvas.BeginGroup();
        canvas.RectanglePath(border.X - reach, border.Y - reach, border.Width + (2 * reach), border.Height + (2 * reach), default);
        canvas.RectanglePath(border.X, border.Y, border.Width, border.Height, border.Radii);
        canvas.ClipPath(evenOdd: true);

        // The first shadow of the list is the one nearest the reader, so it is drawn last.
        for (var i = paint.Shadows.Length - 1; i >= 0; i--)
            ShadowPainter.DrawOuter(canvas, border.X, border.Y, border.Width, border.Height, border.Radii, paint.Shadows[i]);

        canvas.EndGroup();
    }

    // ---- backgrounds ----

    /// <summary>
    /// The background colour, then the layers over it from the one farthest from the reader to the nearest.
    /// The colour reaches as far as the last layer is cut off at, which is how CSS paints it.
    /// </summary>
    private static void PaintBackground(Canvas canvas, BoxPaint paint, Area border)
    {
        if (paint.BackgroundColor is { } color)
        {
            var clip = AreaOf(paint, border, paint.Layers.Length > 0 ? paint.Layers[^1].Clip : BoxArea.BorderBox);
            if (!clip.IsEmpty)
                canvas.FillRectangle(clip.X, clip.Y, clip.Width, clip.Height, clip.Radii, color, paint.BackgroundAlpha);
        }

        // Under a border that hides what lies beneath it all round, the copies of a layer that would show
        // only in the border are left out: a gradient under a plain border is one shading, not nine.
        var hidden = Opaque(paint.Left) && Opaque(paint.Top) && Opaque(paint.Right) && Opaque(paint.Bottom);
        for (var i = paint.Layers.Length - 1; i >= 0; i--)
        {
            var layer = paint.Layers[i];
            var clip = AreaOf(paint, border, layer.Clip);
            var seen = hidden && layer.Clip == BoxArea.BorderBox ? AreaOf(paint, border, BoxArea.PaddingBox) : clip;
            PaintLayer(canvas, layer, clip, seen, AreaOf(paint, border, layer.Origin));
        }
    }

    private static bool Opaque(BorderSide side) =>
        side.Width > 0 && side.Alpha >= 1 &&
        side.Style is BorderStyle.Solid or BorderStyle.Groove or BorderStyle.Ridge or BorderStyle.Inset or BorderStyle.Outset;

    /// <summary>
    /// One layer of a background: sized against the area it is placed against, placed in it, repeated as
    /// it says, and cut off at the area it is clipped to.
    /// </summary>
    private static void PaintLayer(Canvas canvas, BackgroundLayer layer, Area clip, Area seen, Area origin)
    {
        if (clip.IsEmpty || seen.IsEmpty || origin.Width < 0 || origin.Height < 0)
            return;

        var (width, height) = TileSize(layer, Math.Max(0, origin.Width), Math.Max(0, origin.Height));
        if (!(width >= MinimumTile) || !(height >= MinimumTile) || !float.IsFinite(width) || !float.IsFinite(height))
            return;

        var x = origin.X + layer.X.Resolve(origin.Width - width, default);
        var y = origin.Y + layer.Y.Resolve(origin.Height - height, default);
        var (repeatX, stepX) = Axis(layer.RepeatX, origin.Width, width, ref x, origin.X);
        var (repeatY, stepY) = Axis(layer.RepeatY, origin.Height, height, ref y, origin.Y);

        canvas.BeginGroup();
        canvas.RectanglePath(clip.X, clip.Y, clip.Width, clip.Height, clip.Radii);
        canvas.ClipPath(evenOdd: false);

        // The copies that touch the part of the clipped area that can be seen, which is all that would show.
        var (firstX, countX) = repeatX ? Copies(x, stepX, width, seen.X, seen.Right) : (x, 1);
        var (firstY, countY) = repeatY ? Copies(y, stepY, height, seen.Y, seen.Bottom) : (y, 1);

        if (countX * (long)countY <= MaximumSeparateTiles)
        {
            for (var row = 0; row < countY; row++)
            {
                for (var column = 0; column < countX; column++)
                    layer.Source.Draw(canvas, firstX + (column * stepX), firstY + (row * stepY), width, height);
            }
        }
        else
        {
            // Along a direction it does not repeat in, the copies stand so far apart that only one shows.
            var apart = clip.Width + clip.Height + width + height + MathF.Abs(x - clip.X) + MathF.Abs(y - clip.Y) + 1;
            var name = canvas.Tile(
                width,
                height,
                repeatX ? stepX : apart,
                repeatY ? stepY : apart,
                Matrix.Translation(x, y),
                tile => layer.Source.Draw(tile, 0, 0, width, height));

            canvas.BeginPatternPath(name);
            canvas.RectanglePath(clip.X, clip.Y, clip.Width, clip.Height, default);
            canvas.EndPath(fill: true, stroke: false);
        }

        canvas.EndGroup();
    }

    /// <summary>
    /// Whether a layer repeats along one direction and how far apart the copies stand. <c>space</c>
    /// spreads as many whole copies as fit over the area, from edge to edge, which moves the first one to
    /// the start of the area; where fewer than two fit it is drawn once, where its position says.
    /// </summary>
    private static (bool Repeats, float Step) Axis(TileRepeat repeat, float area, float size, ref float position, float start)
    {
        switch (repeat)
        {
            case TileRepeat.NoRepeat:
                return (false, size);

            case TileRepeat.Space:
            {
                var fits = (int)Math.Min(MathF.Floor((area + 1e-3f) / size), int.MaxValue);
                if (fits < 2)
                    return (false, size);

                position = start;
                return (true, size + ((area - (fits * size)) / (fits - 1)));
            }

            default:
                return (true, size);
        }
    }

    /// <summary>The first copy that reaches into the span from <paramref name="from"/> to <paramref name="to"/>, and how many do.</summary>
    private static (float First, int Count) Copies(float position, float step, float size, float from, float to)
    {
        var before = MathF.Ceiling((position - from) / step);
        var first = position - (before * step);
        if (first + size <= from)
            first += step;

        var count = (int)Math.Clamp(MathF.Ceiling((to - first) / step), 1, int.MaxValue);
        return (first, count);
    }

    /// <summary>
    /// The size one copy of a layer is drawn at, from <c>background-size</c>: the picture's own size, a
    /// size stated in full or in part — the rest following the shape of the picture — or as large as
    /// covers or fits in the area. <c>round</c> then stretches it so that a whole number of copies fit.
    /// </summary>
    private static (float Width, float Height) TileSize(BackgroundLayer layer, float areaWidth, float areaHeight)
    {
        var natural = layer.Source.Natural;
        float? ratio = natural is { Width: > 0, Height: > 0 } own ? own.Height / own.Width : null;

        float width, height;
        var widthAuto = false;
        var heightAuto = false;
        if (layer.Sizing != BackgroundSizing.Stated)
        {
            if (natural is { Width: > 0, Height: > 0 } size)
            {
                var scale = layer.Sizing == BackgroundSizing.Cover
                    ? Math.Max(areaWidth / size.Width, areaHeight / size.Height)
                    : Math.Min(areaWidth / size.Width, areaHeight / size.Height);
                (width, height) = (size.Width * scale, size.Height * scale);
            }
            else
            {
                (width, height) = (areaWidth, areaHeight);
            }
        }
        else
        {
            var statedWidth = layer.Width?.Resolve(areaWidth, default);
            var statedHeight = layer.Height?.Resolve(areaHeight, default);
            widthAuto = statedWidth == null;
            heightAuto = statedHeight == null;

            (width, height) = (statedWidth, statedHeight) switch
            {
                ({ } w, { } h) => (w, h),
                ({ } w, null) => (w, ratio is { } r ? w * r : natural?.Height ?? areaHeight),
                (null, { } h) => (ratio is { } r ? h / r : natural?.Width ?? areaWidth, h),
                _ => natural ?? (areaWidth, areaHeight),
            };
        }

        if (layer.RepeatX == TileRepeat.Round && width > 0 && areaWidth > 0)
        {
            var rounded = areaWidth / Math.Max(1, MathF.Round(areaWidth / width));
            if (layer.RepeatY != TileRepeat.Round && heightAuto && ratio is { } r)
                height = rounded * r;

            width = rounded;
        }

        if (layer.RepeatY == TileRepeat.Round && height > 0 && areaHeight > 0)
        {
            var rounded = areaHeight / Math.Max(1, MathF.Round(areaHeight / height));
            if (layer.RepeatX != TileRepeat.Round && widthAuto && ratio is { } r)
                width = rounded / r;

            height = rounded;
        }

        return (width, height);
    }

    // ---- borders ----

    /// <summary>
    /// A border, each side in its own style and colour. Where every side is the same solid colour it is one
    /// shape, the box less its inside; otherwise each side is drawn within the part of the box that is its
    /// own, cut off along the lines that join the outer corners to the inner ones, as a browser joins them.
    /// </summary>
    private static void PaintBorder(Canvas canvas, Area outer, BorderSide left, BorderSide top, BorderSide right, BorderSide bottom)
    {
        var inner = outer.Inset(left.Width, top.Width, right.Width, bottom.Width);

        if (Uniform(left, top, right, bottom, BorderStyle.Solid) is { } solid)
        {
            Ring(canvas, outer, inner, solid.Color, solid.Alpha);
            return;
        }

        // A double border of one colour all round is two rings, a third of its width each, as a solid one is one.
        if (Uniform(left, top, right, bottom, BorderStyle.Double) is { } twice && Doubled(left) && Doubled(top) && Doubled(right) && Doubled(bottom))
        {
            Ring(canvas, outer, outer.Inset(left.Width / 3, top.Width / 3, right.Width / 3, bottom.Width / 3), twice.Color, twice.Alpha);
            Ring(canvas, outer.Inset(left.Width * 2 / 3, top.Width * 2 / 3, right.Width * 2 / 3, bottom.Width * 2 / 3), inner, twice.Color, twice.Alpha);
            return;
        }

        // A dashed or dotted border with rounded corners runs on round them, one line all the way round.
        if (outer.Radii.Any && left.Width == top.Width && top.Width == right.Width && right.Width == bottom.Width &&
            (Uniform(left, top, right, bottom, BorderStyle.Dashed) ?? Uniform(left, top, right, bottom, BorderStyle.Dotted)) is { } round)
        {
            StrokeAround(canvas, outer, round);
            return;
        }

        PaintSide(canvas, outer, inner, Side.Top, top, (left.Width, top.Width, right.Width, bottom.Width));
        PaintSide(canvas, outer, inner, Side.Right, right, (left.Width, top.Width, right.Width, bottom.Width));
        PaintSide(canvas, outer, inner, Side.Bottom, bottom, (left.Width, top.Width, right.Width, bottom.Width));
        PaintSide(canvas, outer, inner, Side.Left, left, (left.Width, top.Width, right.Width, bottom.Width));
    }

    private enum Side : byte { Top, Right, Bottom, Left }

    /// <summary>Whether a side is wide enough to be drawn as two lines where it is double; a narrower one is drawn solid.</summary>
    private static bool Doubled(BorderSide side) => !side.Visible || side.Width / 0.75f >= 3;

    /// <summary>
    /// The one side all four sides are, where every side that shows is drawn in the given style and the
    /// same colour, and every side that does not show takes no room either.
    /// </summary>
    private static BorderSide? Uniform(BorderSide left, BorderSide top, BorderSide right, BorderSide bottom, BorderStyle style)
    {
        BorderSide? found = null;
        foreach (var side in (ReadOnlySpan<BorderSide>)[left, top, right, bottom])
        {
            if (!side.Visible)
            {
                if (side.Width > 0)
                    return null;

                continue;
            }

            if (side.Style != style || (found is { } other && (other.Color != side.Color || MathF.Abs(other.Alpha - side.Alpha) > 1e-3f)))
                return null;

            found = side;
        }

        return found;
    }

    /// <summary>
    /// Fills what lies between two edges of the box, in one colour. Where a side has no width the two edges
    /// run along the same line, and a ring of two outlines would leave a hairline there in readers that
    /// smooth their edges; so the ring is broken at such a side into pieces that each go round only the
    /// sides that show, and nothing at all is drawn along the side that has no width.
    /// </summary>
    private static void Ring(Canvas canvas, Area outer, Area inner, Color color, float alpha)
    {
        if (outer.IsEmpty || alpha <= 0)
            return;

        Span<bool> open =
        [
            inner.Y - outer.Y < Coincident,
            outer.Right - inner.Right < Coincident,
            outer.Bottom - inner.Bottom < Coincident,
            inner.X - outer.X < Coincident,
        ];
        var broken = !inner.IsEmpty && (open[0] || open[1] || open[2] || open[3]);
        if (broken && open[0] && open[1] && open[2] && open[3])
            return;

        if (alpha < 1)
            canvas.BeginOpacityGroup(alpha);

        canvas.BeginPath(color, null, 0);
        if (!broken)
        {
            canvas.RectanglePath(outer.X, outer.Y, outer.Width, outer.Height, outer.Radii);
            if (!inner.IsEmpty)
                canvas.RectanglePath(inner.X, inner.Y, inner.Width, inner.Height, inner.Radii);
        }
        else
        {
            BrokenRing(canvas, new Outline(outer), new Outline(inner), open);
        }

        canvas.EndPath(fill: true, stroke: false, evenOdd: true);

        if (alpha < 1)
            canvas.EndGroup();
    }

    /// <summary>How close two edges may lie and still count as one, in points.</summary>
    private const float Coincident = 1e-4f;

    /// <summary>
    /// The pieces of a ring broken at the sides marked open: each runs along the outer edge from one open
    /// side to the next, crosses over on that side's line, and comes back along the inner edge.
    /// </summary>
    private static void BrokenRing(Canvas canvas, in Outline outer, in Outline inner, ReadOnlySpan<bool> open)
    {
        var first = open.IndexOf(true);
        var pen = new Pen(canvas);
        for (var start = first; ;)
        {
            var end = (start + 1) % 4;
            while (!open[end])
                end = (end + 1) % 4;

            // Two open sides side by side leave only the corner between them, where the edges meet too.
            if (end != (start + 1) % 4)
            {
                pen.Move(outer.End(start));
                for (var side = (start + 1) % 4; ; side = (side + 1) % 4)
                {
                    outer.Corner(ref pen, (side + 3) % 4, reverse: false);
                    if (side == end)
                        break;

                    pen.Line(outer.End(side));
                }

                pen.Line(inner.Start(end));
                for (var side = (end + 3) % 4; ; side = (side + 3) % 4)
                {
                    inner.Corner(ref pen, side, reverse: true);
                    if (side == start)
                        break;

                    pen.Line(inner.Start(side));
                }

                canvas.ClosePath();
            }

            start = end;
            if (start == first)
                break;
        }
    }

    /// <summary>Draws lines and curves, leaving out the lines that would not go anywhere.</summary>
    private struct Pen(Canvas canvas)
    {
        private (float X, float Y) _at;

        public void Move((float X, float Y) to)
        {
            canvas.MoveTo(to.X, to.Y);
            _at = to;
        }

        public void Line((float X, float Y) to)
        {
            if (MathF.Abs(to.X - _at.X) < Coincident && MathF.Abs(to.Y - _at.Y) < Coincident)
                return;

            canvas.LineTo(to.X, to.Y);
            _at = to;
        }

        public void Curve((float X, float Y) first, (float X, float Y) second, (float X, float Y) to)
        {
            canvas.CurveTo(first.X, first.Y, second.X, second.Y, to.X, to.Y);
            _at = to;
        }
    }

    /// <summary>
    /// The edge of a box as four straight sides, clockwise from the top, and the corners that join each
    /// side to the next, drawn as <see cref="Canvas.RectanglePath"/> draws them. A corner flat in either
    /// direction is square.
    /// </summary>
    private readonly struct Outline
    {
        private const float Kappa = 0.5523f;

        private readonly Area _area;
        private readonly CornerRadii _r;

        public Outline(Area area)
        {
            _area = area;
            var r = area.Radii;
            _r = new CornerRadii(
                Round(r.TopLeftX, r.TopLeftY), Round(r.TopLeftY, r.TopLeftX),
                Round(r.TopRightX, r.TopRightY), Round(r.TopRightY, r.TopRightX),
                Round(r.BottomRightX, r.BottomRightY), Round(r.BottomRightY, r.BottomRightX),
                Round(r.BottomLeftX, r.BottomLeftY), Round(r.BottomLeftY, r.BottomLeftX));

            static float Round(float value, float other) => value > 0 && other > 0 ? value : 0;
        }

        /// <summary>Where the straight part of a side begins, going clockwise.</summary>
        public (float X, float Y) Start(int side) => side switch
        {
            0 => (_area.X + _r.TopLeftX, _area.Y),
            1 => (_area.Right, _area.Y + _r.TopRightY),
            2 => (_area.Right - _r.BottomRightX, _area.Bottom),
            _ => (_area.X, _area.Bottom - _r.BottomLeftY),
        };

        /// <summary>Where the straight part of a side ends, going clockwise.</summary>
        public (float X, float Y) End(int side) => side switch
        {
            0 => (_area.Right - _r.TopRightX, _area.Y),
            1 => (_area.Right, _area.Bottom - _r.BottomRightY),
            2 => (_area.X + _r.BottomLeftX, _area.Bottom),
            _ => (_area.X, _area.Y + _r.TopLeftY),
        };

        /// <summary>The corner after the given side, from its end to the start of the next one, or back.</summary>
        public void Corner(ref Pen pen, int side, bool reverse)
        {
            var from = End(side);
            var to = Start((side + 1) % 4);
            if (reverse)
                (from, to) = (to, from);

            pen.Line(from);
            if (MathF.Abs(from.X - to.X) < Coincident && MathF.Abs(from.Y - to.Y) < Coincident)
                return;

            var corner = side switch
            {
                0 => (X: _area.Right, Y: _area.Y),
                1 => (X: _area.Right, Y: _area.Bottom),
                2 => (X: _area.X, Y: _area.Bottom),
                _ => (X: _area.X, Y: _area.Y),
            };

            pen.Curve(
                (from.X + ((corner.X - from.X) * Kappa), from.Y + ((corner.Y - from.Y) * Kappa)),
                (to.X + ((corner.X - to.X) * Kappa), to.Y + ((corner.Y - to.Y) * Kappa)),
                to);
        }
    }

    /// <summary>One side of a border, within the part of the box that belongs to it.</summary>
    private static void PaintSide(
        Canvas canvas,
        Area outer,
        Area inner,
        Side which,
        BorderSide side,
        (float Left, float Top, float Right, float Bottom) widths)
    {
        if (!side.Visible)
            return;

        // A square box needs no clip: each band of the side is the four-sided shape between its edges and
        // the lines that join the corners, which is all there is to fill and leaves nothing along the
        // sides beside it.
        if (!outer.Radii.Any && side.Style is not (BorderStyle.Dashed or BorderStyle.Dotted))
        {
            PaintSquareSide(canvas, outer, which, side, widths);
            return;
        }

        canvas.BeginGroup();
        ClipToSide(canvas, outer, which, widths);

        var pixels = side.Width / 0.75f;
        switch (side.Style)
        {
            case BorderStyle.Double when pixels >= 3:
            {
                var third = Fraction(1f / 3);
                var twoThirds = Fraction(2f / 3);
                Ring(canvas, outer, third, side.Color, side.Alpha);
                Ring(canvas, twoThirds, inner, side.Color, side.Alpha);
                break;
            }

            case BorderStyle.Groove or BorderStyle.Ridge:
            {
                // A groove is cut into the page and a ridge stands out of it: the outer half of the one is
                // shaded as an inset border and its inner half as an outset one, and the other way round.
                var middle = Fraction(0.5f);
                var groove = side.Style == BorderStyle.Groove;
                Ring(canvas, outer, middle, Shade(groove ? BorderStyle.Inset : BorderStyle.Outset, which, side.Color), side.Alpha);
                Ring(canvas, middle, inner, Shade(groove ? BorderStyle.Outset : BorderStyle.Inset, which, side.Color), side.Alpha);
                break;
            }

            case BorderStyle.Dashed or BorderStyle.Dotted:
                StrokeSide(canvas, outer, which, side, widths);
                break;

            default:
                Ring(canvas, outer, inner, Shade(side.Style, which, side.Color), side.Alpha);
                break;
        }

        canvas.EndGroup();

        Area Fraction(float share) => outer.Inset(widths.Left * share, widths.Top * share, widths.Right * share, widths.Bottom * share);
    }

    /// <summary>One side of the border of a box without rounded corners, in bands as its style draws it.</summary>
    private static void PaintSquareSide(Canvas canvas, Area outer, Side which, BorderSide side, (float Left, float Top, float Right, float Bottom) widths)
    {
        var pixels = side.Width / 0.75f;
        switch (side.Style)
        {
            case BorderStyle.Double when pixels >= 3:
                Band(canvas, outer, which, widths, 0, 1f / 3, side.Color, side.Alpha);
                Band(canvas, outer, which, widths, 2f / 3, 1, side.Color, side.Alpha);
                break;

            case BorderStyle.Groove or BorderStyle.Ridge:
            {
                var groove = side.Style == BorderStyle.Groove;
                Band(canvas, outer, which, widths, 0, 0.5f, Shade(groove ? BorderStyle.Inset : BorderStyle.Outset, which, side.Color), side.Alpha);
                Band(canvas, outer, which, widths, 0.5f, 1, Shade(groove ? BorderStyle.Outset : BorderStyle.Inset, which, side.Color), side.Alpha);
                break;
            }

            default:
                Band(canvas, outer, which, widths, 0, 1, Shade(side.Style, which, side.Color), side.Alpha);
                break;
        }
    }

    /// <summary>
    /// Fills the part of a side that lies between two shares of its width, out to the lines from each outer
    /// corner through the inner one. Where the sides are wider than the box, those lines meet before they
    /// reach the inner corners, and the side ends where they meet.
    /// </summary>
    private static void Band(
        Canvas canvas,
        Area outer,
        Side which,
        (float Left, float Top, float Right, float Bottom) widths,
        float from,
        float to,
        Color color,
        float alpha)
    {
        if (alpha <= 0)
            return;

        var (x, y, w, h) = (outer.X, outer.Y, outer.Width, outer.Height);
        var across = widths.Left + widths.Right;
        var down = widths.Top + widths.Bottom;
        var k = Math.Min(1, Math.Min(across > 0 ? w / across : 1, down > 0 ? h / down : 1));

        if (alpha < 1)
            canvas.BeginOpacityGroup(alpha);

        canvas.BeginPath(color, null, 0);
        var (a, b, c, d) = which switch
        {
            Side.Top => (TopLeft(from), TopRight(from), TopRight(to), TopLeft(to)),
            Side.Right => (TopRight(from), BottomRight(from), BottomRight(to), TopRight(to)),
            Side.Bottom => (BottomRight(from), BottomLeft(from), BottomLeft(to), BottomRight(to)),
            _ => (BottomLeft(from), TopLeft(from), TopLeft(to), BottomLeft(to)),
        };
        canvas.MoveTo(a.X, a.Y);
        canvas.LineTo(b.X, b.Y);
        canvas.LineTo(c.X, c.Y);
        canvas.LineTo(d.X, d.Y);
        canvas.ClosePath();
        canvas.EndPath(fill: true, stroke: false);

        if (alpha < 1)
            canvas.EndGroup();

        (float X, float Y) TopLeft(float share) => (x + (share * k * widths.Left), y + (share * k * widths.Top));
        (float X, float Y) TopRight(float share) => (x + w - (share * k * widths.Right), y + (share * k * widths.Top));
        (float X, float Y) BottomRight(float share) => (x + w - (share * k * widths.Right), y + h - (share * k * widths.Bottom));
        (float X, float Y) BottomLeft(float share) => (x + (share * k * widths.Left), y + h - (share * k * widths.Bottom));
    }

    /// <summary>
    /// Clips to the part of the box a side owns: the side itself, up to the lines from each outer corner
    /// through the inner one, carried on until they meet the lines of the corners beside them.
    /// </summary>
    private static void ClipToSide(Canvas canvas, Area outer, Side which, (float Left, float Top, float Right, float Bottom) widths)
    {
        var (x, y, w, h) = (outer.X, outer.Y, outer.Width, outer.Height);
        var across = widths.Left + widths.Right;
        var down = widths.Top + widths.Bottom;
        var k = Math.Min(across > 0 ? w / across : float.PositiveInfinity, down > 0 ? h / down : float.PositiveInfinity);
        if (!float.IsFinite(k))
            k = 1;

        var topLeft = (X: x + (k * widths.Left), Y: y + (k * widths.Top));
        var topRight = (X: x + w - (k * widths.Right), Y: y + (k * widths.Top));
        var bottomRight = (X: x + w - (k * widths.Right), Y: y + h - (k * widths.Bottom));
        var bottomLeft = (X: x + (k * widths.Left), Y: y + h - (k * widths.Bottom));

        ReadOnlySpan<(float X, float Y)> corners = which switch
        {
            Side.Top => [(x, y), (x + w, y), topRight, topLeft],
            Side.Right => [(x + w, y), (x + w, y + h), bottomRight, topRight],
            Side.Bottom => [(x + w, y + h), (x, y + h), bottomLeft, bottomRight],
            _ => [(x, y + h), (x, y), topLeft, bottomLeft],
        };

        canvas.MoveTo(corners[0].X, corners[0].Y);
        for (var i = 1; i < corners.Length; i++)
            canvas.LineTo(corners[i].X, corners[i].Y);
        canvas.ClosePath();
        canvas.ClipPath(evenOdd: false);
    }

    /// <summary>
    /// A dashed or dotted side, drawn along the middle of the side. Dashes start and end on the corners,
    /// dots sit on the middle of the corners, and the gaps are stretched so that both ends come out even:
    /// what a browser does. A dash is twice as long as the border is wide, or three times for a thin one.
    /// </summary>
    private static void StrokeSide(Canvas canvas, Area outer, Side which, BorderSide side, (float Left, float Top, float Right, float Bottom) widths)
    {
        var (x, y, w, h) = (outer.X, outer.Y, outer.Width, outer.Height);
        var dotted = side.Style == BorderStyle.Dotted;
        var half = side.Width / 2;
        var ((x1, y1), (x2, y2)) = which switch
        {
            Side.Top => dotted
                ? ((x + (widths.Left / 2), y + half), (x + w - (widths.Right / 2), y + half))
                : ((x, y + half), (x + w, y + half)),
            Side.Right => dotted
                ? ((x + w - half, y + (widths.Top / 2)), (x + w - half, y + h - (widths.Bottom / 2)))
                : ((x + w - half, y), (x + w - half, y + h)),
            Side.Bottom => dotted
                ? ((x + w - (widths.Right / 2), y + h - half), (x + (widths.Left / 2), y + h - half))
                : ((x + w, y + h - half), (x, y + h - half)),
            _ => dotted
                ? ((x + half, y + h - (widths.Bottom / 2)), (x + half, y + (widths.Top / 2)))
                : ((x + half, y + h), (x + half, y)),
        };

        var length = MathF.Sqrt(((x2 - x1) * (x2 - x1)) + ((y2 - y1) * (y2 - y1)));
        var (dashes, cap) = dotted ? Dots(length, side.Width) : Dashes(length, side.Width, closed: false);

        if (side.Alpha < 1)
            canvas.BeginOpacityGroup(side.Alpha);

        // The line runs a hair past its end, so that the dot or dash that falls exactly on the end is not
        // lost to rounding.
        var (ux, uy) = length > 0 ? ((x2 - x1) / length, (y2 - y1) / length) : (0, 0);
        canvas.BeginPath(null, side.Color, side.Width);
        canvas.SetLineStyle(cap, 0, dashes, 0);
        canvas.MoveTo(x1, y1);
        canvas.LineTo(x2 + (ux * 0.01f), y2 + (uy * 0.01f));
        canvas.EndPath(fill: false, stroke: true);

        if (side.Alpha < 1)
            canvas.EndGroup();
    }

    /// <summary>A dashed or dotted border of one width and colour all round a box with rounded corners.</summary>
    private static void StrokeAround(Canvas canvas, Area outer, BorderSide side)
    {
        var half = side.Width / 2;
        var middle = outer.Inset(half, half, half, half);
        if (middle.IsEmpty)
            return;

        var r = middle.Radii;
        var straight = (2 * middle.Width) + (2 * middle.Height) -
            (r.TopLeftX + r.TopRightX + r.BottomRightX + r.BottomLeftX + r.TopLeftY + r.TopRightY + r.BottomRightY + r.BottomLeftY);
        var curved = MathF.PI / 4 * (r.TopLeftX + r.TopLeftY + r.TopRightX + r.TopRightY + r.BottomRightX + r.BottomRightY + r.BottomLeftX + r.BottomLeftY);
        var (dashes, cap) = side.Style == BorderStyle.Dotted
            ? Dots(straight + curved, side.Width)
            : Dashes(straight + curved, side.Width, closed: true);

        if (side.Alpha < 1)
            canvas.BeginOpacityGroup(side.Alpha);

        canvas.BeginPath(null, side.Color, side.Width);
        canvas.SetLineStyle(cap, 0, dashes, 0);
        canvas.RectanglePath(middle.X, middle.Y, middle.Width, middle.Height, r);
        canvas.EndPath(fill: false, stroke: true);

        if (side.Alpha < 1)
            canvas.EndGroup();
    }

    /// <summary>The dash pattern of a dashed line of the given length, and its cap; null for a solid one.</summary>
    private static (float[]? Dashes, int Cap) Dashes(float length, float width, bool closed)
    {
        var thin = width / 0.75f < 3;
        var dash = width * (thin ? 3 : 2);
        var gap = width * (thin ? 2 : 1);

        // A closed line has as many gaps as dashes; an open one has a dash at either end.
        var count = (int)Math.Min(MathF.Round((length + (closed ? 0 : gap)) / (dash + gap)), 100_000);
        while (count > 1)
        {
            var stretched = closed ? (length / count) - dash : (length - (count * dash)) / (count - 1);
            if (stretched > 0)
                return ([dash, stretched], 0);

            count--;
        }

        return (null, 0);
    }

    /// <summary>
    /// The dash pattern of a dotted line: dots as wide as the line, about two widths apart. A thick line
    /// has round dots and a thin one square dots, as a browser draws them.
    /// </summary>
    private static (float[]? Dashes, int Cap) Dots(float length, float width)
    {
        var count = Math.Max(1, (int)Math.Min(MathF.Round(length / (2 * width)), 100_000));
        var spacing = length / count;
        return spacing > 0 ? ([0, spacing], width / 0.75f >= 3 ? 1 : 2) : (null, 0);
    }

    /// <summary>
    /// The colour a side of a three-dimensional border is drawn in. An inset border is darker at the top
    /// and the left and lighter at the bottom and the right, and an outset one the other way round; the
    /// shades are worked out as Chrome works them out, so that the two look alike.
    /// </summary>
    private static Color Shade(BorderStyle style, Side side, Color color)
    {
        var topOrLeft = side is Side.Top or Side.Left;
        return style switch
        {
            BorderStyle.Inset => topOrLeft ? Dark(color) : Light(color),
            BorderStyle.Outset => topOrLeft ? Light(color) : Dark(color),
            _ => color,
        };
    }

    private static Color Dark(Color color)
    {
        if (color == Colors.Black)
            return new Color(0x54, 0x54, 0x54);

        var brightest = Math.Max(color.R, Math.Max(color.G, color.B)) / 255f;
        return Scaled(color, Math.Max(0, (brightest - 0.33f) / brightest));
    }

    private static Color Light(Color color)
    {
        if (color == Colors.Black)
            return new Color(0xA8, 0xA8, 0xA8);

        var brightest = Math.Max(color.R, Math.Max(color.G, color.B)) / 255f;
        return Scaled(color, Math.Min(1, brightest + 0.33f) / brightest);
    }

    private static Color Scaled(Color color, float factor) => new(
        (byte)Math.Clamp((int)(color.R / 255f * factor * 255.99f), 0, 255),
        (byte)Math.Clamp((int)(color.G / 255f * factor * 255.99f), 0, 255),
        (byte)Math.Clamp((int)(color.B / 255f * factor * 255.99f), 0, 255));
}
