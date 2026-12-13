using Papira.Infrastructure;

namespace Papira.Rendering;

internal enum GradientKind : byte { Linear, Radial, Conic }

/// <summary>Which edge or corner of its box a radial gradient reaches out to, as CSS names them.</summary>
internal enum RadialExtent : byte { ClosestSide, ClosestCorner, FarthestSide, FarthestCorner }

/// <summary>
/// One stop of a gradient as it is written: a colour, how opaque it is, and where it stands — or nowhere,
/// in which case it shares the room between its neighbours. A hint has no colour of its own and only says
/// where the blend between the two stops around it is halfway.
/// </summary>
internal readonly record struct GradientColorStop(Color Color, float Alpha, CssLength? Position, bool IsHint = false);

/// <summary>
/// A gradient as CSS describes one — linear, radial or conic, repeating or not — and the drawing of it
/// into a box. Lengths are in points; the positions of the stops and of the centre may be shares of the
/// box, which is why they are only worked out once the box is known.
/// </summary>
internal sealed class Gradient
{
    /// <summary>The most stops a repeating gradient is written out with; beyond it the last colour carries on.</summary>
    private const int MaximumStops = 2048;

    /// <summary>The most stops a repeating linear gradient is written out with before a tile repeated over the box is used instead.</summary>
    private const int MaximumWrittenOut = 128;

    /// <summary>How many wedges a turn of a conic gradient is drawn with.</summary>
    private const int ConicWedges = 360;

    public GradientKind Kind { get; init; }

    public bool Repeating { get; init; }

    /// <summary>
    /// The direction of a linear gradient in CSS degrees — 0 runs to the top, 90 to the right — or the
    /// angle a conic gradient starts from.
    /// </summary>
    public float Angle { get; init; } = 180;

    /// <summary>
    /// The side or corner a linear gradient runs to (<c>to right</c>, <c>to top left</c>): -1, 0 or 1 across
    /// and down. A corner is reached at the angle that makes the halfway line join the other two corners.
    /// </summary>
    public (int X, int Y)? Toward { get; init; }

    public bool Circle { get; init; }

    public RadialExtent Extent { get; init; } = RadialExtent.FarthestCorner;

    /// <summary>The size of a radial gradient where it is stated rather than named.</summary>
    public CssLength? RadiusX { get; init; }

    public CssLength? RadiusY { get; init; }

    public CssLength CenterX { get; init; } = new(0, 50);

    public CssLength CenterY { get; init; } = new(0, 50);

    public required GradientColorStop[] Stops { get; init; }

    /// <summary>A stop once it is placed: where it stands on the line of the gradient, in points or in turns.</summary>
    private readonly record struct Placed(float Position, Color Color, float Alpha, float Exponent = 1);

    /// <summary>Fills the rectangle with the gradient, which is sized to that rectangle.</summary>
    public void Draw(Canvas canvas, float x, float y, float width, float height)
    {
        if (width <= 0 || height <= 0 || Stops.Length == 0)
            return;

        switch (Kind)
        {
            case GradientKind.Radial:
                DrawRadial(canvas, x, y, width, height);
                break;
            case GradientKind.Conic:
                DrawConic(canvas, x, y, width, height);
                break;
            default:
                DrawLinear(canvas, x, y, width, height);
                break;
        }
    }

    // ---- linear ----

    private void DrawLinear(Canvas canvas, float x, float y, float width, float height)
    {
        var angle = Toward is { } toward ? CornerAngle(toward, width, height) : Angle;
        var radians = angle * MathF.PI / 180;
        float dx = MathF.Sin(radians), dy = -MathF.Cos(radians);

        // The line the gradient is drawn along runs through the middle of the box, and is just long enough
        // for its ends to be level with the corners of the box at either end.
        var length = (MathF.Abs(width * dx)) + MathF.Abs(height * dy);
        var startX = x + (width / 2) - (dx * length / 2);
        var startY = y + (height / 2) - (dy * length / 2);

        var stops = Place(length);
        if (Repeating)
        {
            var period = stops[^1].Position - stops[0].Position;
            if (period <= 1e-3f)
            {
                Solid(canvas, x, y, width, height, Average(stops));
                return;
            }

            if (length / period * stops.Count > MaximumWrittenOut)
            {
                DrawLinearTiles(canvas, x, y, width, height, stops, (startX, startY), (dx, dy), length);
                return;
            }

            stops = Expand(stops, 0, length);
        }

        var (first, last) = Span(stops);
        var shading = new Shading(
            false,
            startX + (dx * first),
            startY + (dy * first),
            0,
            startX + (dx * last),
            startY + (dy * last),
            0,
            Normalise(stops, first, last));

        canvas.FillRectangle(x, y, width, height, default, shading, Matrix.Identity);
    }

    /// <summary>
    /// The CSS angle of a gradient that runs to a side or a corner. Toward a corner, the line is turned so
    /// that its middle joins the two corners beside the one it runs to, whatever the shape of the box.
    /// </summary>
    private static float CornerAngle((int X, int Y) toward, float width, float height)
    {
        var diagonal = MathF.Atan2(height, width) * 180 / MathF.PI;
        return toward switch
        {
            (0, < 0) => 0,
            (> 0, 0) => 90,
            (0, > 0) => 180,
            (< 0, 0) => 270,
            (> 0, < 0) => diagonal,
            (> 0, > 0) => 180 - diagonal,
            (< 0, > 0) => 180 + diagonal,
            (< 0, < 0) => 360 - diagonal,
            _ => 180,
        };
    }

    /// <summary>
    /// A repeating linear gradient of many repeats, drawn as one repeat on a tile that is laid along the
    /// line of the gradient over and over: a few bytes however many stripes it makes.
    /// </summary>
    private static void DrawLinearTiles(
        Canvas canvas,
        float x,
        float y,
        float width,
        float height,
        List<Placed> stops,
        (float X, float Y) start,
        (float X, float Y) direction,
        float length)
    {
        var first = stops[0].Position;
        var period = stops[^1].Position - first;
        var across = Math.Max(1, (2 * length) + width + height);
        var normalised = Normalise(stops, first, first + period);

        // The tile's own x runs along the gradient and its y across it; it starts where a repeat begins,
        // and is long enough across to cover the box from any side.
        var (dx, dy) = direction;
        var originX = start.X + (dx * first) + (dy * across / 2);
        var originY = start.Y + (dy * first) - (dx * across / 2);
        var placement = new Matrix(dx, dy, -dy, dx, originX, originY);

        var name = canvas.Tile(period, across, period, across, placement, tile =>
            tile.FillRectangle(0, 0, period, across, default, new Shading(false, 0, 0, 0, period, 0, 0, normalised), Matrix.Identity));

        canvas.BeginPatternPath(name);
        canvas.RectanglePath(x, y, width, height, default);
        canvas.EndPath(fill: true, stroke: false);
    }

    // ---- radial ----

    private void DrawRadial(Canvas canvas, float x, float y, float width, float height)
    {
        var cx = CenterX.Resolve(width, default);
        var cy = CenterY.Resolve(height, default);
        var (rx, ry) = Radii(cx, cy, width, height);
        if (!(rx > 1e-3f) || !(ry > 1e-3f))
        {
            // A gradient with nothing to spread over is the colour it ends in, as CSS draws one.
            Solid(canvas, x, y, width, height, Last(Place(1)));
            return;
        }

        cx += x;
        cy += y;

        var stops = Place(rx);
        var squash = ry / rx;
        if (Repeating)
        {
            var period = stops[^1].Position - stops[0].Position;
            if (period <= 1e-3f)
            {
                Solid(canvas, x, y, width, height, Average(stops));
                return;
            }

            // Out to the farthest corner, measured in the circle the ellipse is squashed from.
            var reach = 0f;
            foreach (var (cornerX, cornerY) in (ReadOnlySpan<(float, float)>)[(x, y), (x + width, y), (x, y + height), (x + width, y + height)])
                reach = Math.Max(reach, MathF.Sqrt(((cornerX - cx) * (cornerX - cx)) + ((cornerY - cy) / squash * ((cornerY - cy) / squash))));

            stops = Expand(stops, 0, reach);
        }
        else if (stops[0].Position < 0)
        {
            // A circle cannot start inside out: what lies before the centre is left out, and the colour the
            // gradient has at the centre is where it starts.
            var centre = ColorAt(stops, 0);
            stops.RemoveAll(stop => stop.Position < 0);
            stops.Insert(0, centre with { Position = 0 });
        }

        var (first, last) = Span(stops, radial: true);
        var shading = new Shading(true, cx, cy, first, cx, cy, last, Normalise(stops, first, last));

        // An ellipse is a circle squashed about its centre.
        var local = MathF.Abs(squash - 1) < 1e-4f
            ? Matrix.Identity
            : Matrix.Multiply(Matrix.Multiply(Matrix.Translation(-cx, -cy), Matrix.Scaling(1, squash)), Matrix.Translation(cx, cy));

        canvas.FillRectangle(x, y, width, height, default, shading, local);
    }

    /// <summary>How far the ending shape of a radial gradient reaches across and down from its centre.</summary>
    private (float X, float Y) Radii(float cx, float cy, float width, float height)
    {
        var (left, right, top, bottom) = (MathF.Abs(cx), MathF.Abs(width - cx), MathF.Abs(cy), MathF.Abs(height - cy));
        float closeX = Math.Min(left, right), closeY = Math.Min(top, bottom);
        float farX = Math.Max(left, right), farY = Math.Max(top, bottom);

        if (Circle)
        {
            var radius = RadiusX is { } stated
                ? stated.Resolve(0, default)
                : Extent switch
                {
                    RadialExtent.ClosestSide => Math.Min(closeX, closeY),
                    RadialExtent.FarthestSide => Math.Max(farX, farY),
                    RadialExtent.ClosestCorner => MathF.Sqrt((closeX * closeX) + (closeY * closeY)),
                    _ => MathF.Sqrt((farX * farX) + (farY * farY)),
                };

            return (radius, radius);
        }

        if (RadiusX is { } across && RadiusY is { } down)
            return (across.Resolve(width, default), down.Resolve(height, default));

        // An ellipse that reaches a corner keeps the shape it has when it reaches the sides.
        return Extent switch
        {
            RadialExtent.ClosestSide => (closeX, closeY),
            RadialExtent.FarthestSide => (farX, farY),
            RadialExtent.ClosestCorner => (closeX * MathF.Sqrt(2), closeY * MathF.Sqrt(2)),
            _ => (farX * MathF.Sqrt(2), farY * MathF.Sqrt(2)),
        };
    }

    // ---- conic ----

    /// <summary>
    /// A conic gradient, which PDF has no shading for, drawn as a fan of thin wedges around its centre,
    /// each blending from the colour at one of its edges to the colour at the other. A sharp change of
    /// colour — the slices of a pie chart — falls exactly on the edge of a wedge.
    /// </summary>
    private void DrawConic(Canvas canvas, float x, float y, float width, float height)
    {
        var cx = x + CenterX.Resolve(width, default);
        var cy = y + CenterY.Resolve(height, default);

        // Positions are in turns; the wedges reach past the farthest corner.
        var stops = Place(1);
        if (Repeating)
        {
            var period = stops[^1].Position - stops[0].Position;
            if (period <= 1e-4f)
            {
                Solid(canvas, x, y, width, height, Average(stops));
                return;
            }

            stops = Expand(stops, 0, 1);
        }

        var reach = 0f;
        foreach (var (cornerX, cornerY) in (ReadOnlySpan<(float, float)>)[(x, y), (x + width, y), (x, y + height), (x + width, y + height)])
            reach = Math.Max(reach, MathF.Sqrt(((cornerX - cx) * (cornerX - cx)) + ((cornerY - cy) * (cornerY - cy))));

        reach += 1;

        // The edges of the wedges: every degree, and every stop, so that sharp changes stay sharp.
        var edges = new List<float>(ConicWedges + stops.Count + 2);
        for (var i = 0; i <= ConicWedges; i++)
            edges.Add((float)i / ConicWedges);

        foreach (var stop in stops)
        {
            if (stop.Position > 0 && stop.Position < 1)
                edges.Add(stop.Position);
        }

        edges.Sort();

        var triangles = new List<MeshTriangle>(edges.Count);
        for (var i = 0; i + 1 < edges.Count; i++)
        {
            var (from, to) = (edges[i], edges[i + 1]);
            if (to - from < 1e-6f)
                continue;

            // The colour just after the first edge and just before the second, so that a sharp change at
            // an edge belongs to the wedge on the side of it the change is on.
            var start = ColorAt(stops, from, after: true);
            var end = ColorAt(stops, to, after: false);
            var middle = ColorAt(stops, (from + to) / 2, after: true);
            var (ax, ay) = Point(from);
            var (bx, by) = Point(to);
            triangles.Add(new MeshTriangle(
                new MeshVertex(cx, cy, middle.Color, middle.Alpha),
                new MeshVertex(ax, ay, start.Color, start.Alpha),
                new MeshVertex(bx, by, end.Color, end.Alpha)));
        }

        canvas.FillRectangle(x, y, width, height, triangles);

        (float X, float Y) Point(float turn)
        {
            var radians = ((Angle / 360) + turn) * 2 * MathF.PI;
            return (cx + (MathF.Sin(radians) * reach), cy - (MathF.Cos(radians) * reach));
        }
    }

    // ---- stops ----

    /// <summary>
    /// The stops placed on a line of the given length, as CSS places them: the first at the start and the
    /// last at the end unless they say otherwise, none before the one ahead of it, and those that say
    /// nothing spread evenly between those that do. A hint becomes the bend of the blend it stands in.
    /// </summary>
    private List<Placed> Place(float length)
    {
        var count = Stops.Length;
        var positions = new float?[count];
        for (var i = 0; i < count; i++)
            positions[i] = Stops[i].Position?.Resolve(length, default);

        var firstColour = Array.FindIndex(Stops, stop => !stop.IsHint);
        var lastColour = Array.FindLastIndex(Stops, stop => !stop.IsHint);
        if (firstColour < 0)
            return [new Placed(0, Colors.Black, 0)];

        positions[firstColour] ??= 0;
        positions[lastColour] ??= length;

        // No stop stands before one ahead of it.
        var highest = float.NegativeInfinity;
        for (var i = 0; i < count; i++)
        {
            if (positions[i] is { } position)
            {
                highest = Math.Max(highest, position);
                positions[i] = highest;
            }
        }

        // Stops that say nothing share the room between the ones that do.
        for (var i = 0; i < count; i++)
        {
            if (positions[i] != null)
                continue;

            var end = i;
            while (positions[end] == null)
                end++;

            var from = positions[i - 1]!.Value;
            var to = positions[end]!.Value;
            for (var k = i; k < end; k++)
                positions[k] = from + ((to - from) * (k - i + 1) / (end - i + 1));

            i = end;
        }

        var placed = new List<Placed>(count + 2);
        for (var i = firstColour; i <= lastColour; i++)
        {
            var stop = Stops[i];
            if (!stop.IsHint)
            {
                placed.Add(new Placed(positions[i]!.Value, stop.Color, stop.Alpha));
                continue;
            }

            // A hint between two stops bends the blend so that it is halfway where the hint stands.
            if (placed.Count == 0 || i + 1 > lastColour || Stops[i + 1].IsHint)
                continue;

            var before = placed[^1];
            var after = positions[i + 1]!.Value;
            var span = after - before.Position;
            if (span <= 1e-6f)
                continue;

            var ratio = (positions[i]!.Value - before.Position) / span;
            var exponent = ratio <= 0 ? 0.001f : ratio >= 1 ? 1000 : Math.Clamp(MathF.Log(0.5f) / MathF.Log(ratio), 0.001f, 1000);
            placed[^1] = before with { Exponent = exponent };
        }

        return Premultiply(placed);
    }

    /// <summary>
    /// A browser blends the colours of a gradient as they show, so that a stop that is fully transparent
    /// takes on the colour of the stop beside it rather than fading through black. Such a stop is split in
    /// two, one with the colour on either side of it.
    /// </summary>
    private static List<Placed> Premultiply(List<Placed> stops)
    {
        if (!stops.Exists(stop => stop.Alpha <= 0) || stops.TrueForAll(stop => stop.Alpha <= 0))
            return stops;

        var result = new List<Placed>(stops.Count + 4);
        for (var i = 0; i < stops.Count; i++)
        {
            var stop = stops[i];
            if (stop.Alpha > 0)
            {
                result.Add(stop);
                continue;
            }

            var before = Neighbour(-1);
            var after = Neighbour(1);
            result.Add(stop with { Color = (before ?? after)!.Value.Color, Exponent = 1 });
            if (after is { } next && before is { } previous && next.Color != previous.Color)
                result.Add(stop with { Color = next.Color });

            Placed? Neighbour(int step)
            {
                for (var k = i + step; k >= 0 && k < stops.Count; k += step)
                {
                    if (stops[k].Alpha > 0)
                        return stops[k];
                }

                return null;
            }
        }

        return result;
    }

    /// <summary>
    /// The stops of one repeat written out over and over from <paramref name="from"/> to <paramref name="to"/>,
    /// with the colours the repeat has at either end.
    /// </summary>
    private static List<Placed> Expand(List<Placed> stops, float from, float to)
    {
        var first = stops[0].Position;
        var period = stops[^1].Position - first;
        var repeats = (to - from) / period;
        if (repeats * stops.Count > MaximumStops)
            to = from + (period * MaximumStops / stops.Count);

        var result = new List<Placed>((int)Math.Min(MaximumStops, (repeats + 2) * stops.Count) + 2) { Periodic(from) with { Exponent = 1 } };
        var startRepeat = (int)MathF.Floor((from - first) / period);
        var endRepeat = (int)MathF.Ceiling((to - first) / period);
        for (var k = startRepeat; k <= endRepeat; k++)
        {
            foreach (var stop in stops)
            {
                var position = stop.Position + (k * period);
                if (position > from && position < to)
                    result.Add(stop with { Position = position });
            }
        }

        result.Add(Periodic(to));
        return result;

        Placed Periodic(float position)
        {
            var within = first + (((position - first) % period) + period) % period;
            return ColorAt(stops, within) with { Position = position };
        }
    }

    /// <summary>
    /// The colour and opacity of the gradient at a position. At a sharp change the colour after it is
    /// given, or the one before it where <paramref name="after"/> is false.
    /// </summary>
    private static Placed ColorAt(List<Placed> stops, float position, bool after = true)
    {
        if (position < stops[0].Position || (!after && position <= stops[0].Position))
            return stops[0] with { Position = position };

        for (var i = 0; i + 1 < stops.Count; i++)
        {
            var (a, b) = (stops[i], stops[i + 1]);
            var inside = after ? position >= a.Position && position < b.Position : position > a.Position && position <= b.Position;
            if (!inside || b.Position - a.Position <= 1e-6f)
                continue;

            var t = MathF.Pow((position - a.Position) / (b.Position - a.Position), a.Exponent);
            return new Placed(
                position,
                new Color(Mix(a.Color.R, b.Color.R, t), Mix(a.Color.G, b.Color.G, t), Mix(a.Color.B, b.Color.B, t)),
                a.Alpha + ((b.Alpha - a.Alpha) * t),
                a.Exponent);
        }

        return stops[^1] with { Position = position };

        static byte Mix(byte from, byte to, float t) => (byte)Math.Clamp(MathF.Round(from + ((to - from) * t)), 0, 255);
    }

    private static (float First, float Last) Span(List<Placed> stops, bool radial = false)
    {
        // A sharp change of colour at either end is a blend of no length there, which a shading cannot
        // hold; the colour it changes to is carried a little way past the end, so that it is the colour
        // the shading goes on with.
        if (stops.Count > 1 && stops[^1].Position - stops[^2].Position < 1e-6f)
            stops.Add(stops[^1] with { Position = stops[^1].Position + Nudge(stops) });

        // A circle cannot start before its centre, where there is nothing inside to colour anyway.
        if (stops.Count > 1 && stops[1].Position - stops[0].Position < 1e-6f && (!radial || stops[0].Position - Nudge(stops) >= 0))
            stops.Insert(0, stops[0] with { Position = stops[0].Position - Nudge(stops) });

        var first = stops[0].Position;
        var last = stops[^1].Position;

        // Stops that all stand in the same place are a sharp change there, which needs a line to lie on.
        return last - first < 1e-3f ? (first, first + 1e-3f) : (first, last);
    }

    /// <summary>
    /// How far a colour is carried past a sharp change at an end. It adds a stretch of one colour, which
    /// changes nothing on the page, and is long enough that a reader that samples the blend at a few
    /// hundred points still finds it.
    /// </summary>
    private static float Nudge(List<Placed> stops) => Math.Max(0.5f, (stops[^1].Position - stops[0].Position) * 0.05f);

    /// <summary>The stops as offsets from 0 to 1 between the two ends, as a shading wants them.</summary>
    private static ColorStop[] Normalise(List<Placed> stops, float first, float last)
    {
        var span = last - first;
        var result = new ColorStop[stops.Count];
        for (var i = 0; i < stops.Count; i++)
        {
            var offset = span > 0 ? Math.Clamp((stops[i].Position - first) / span, 0, 1) : (i == 0 ? 0 : 1);
            result[i] = new ColorStop(offset, stops[i].Color, Math.Clamp(stops[i].Alpha, 0, 1), stops[i].Exponent);
        }

        // All at one place: the first colour up to it and the last after it.
        if (stops[^1].Position - stops[0].Position < 1e-3f && result.Length > 1)
            result[^1] = result[^1] with { Offset = 1 };

        return result;
    }

    private static Placed Last(List<Placed> stops) => stops[^1];

    /// <summary>The colour a repeating gradient of no length is drawn in, which CSS says is the average of its stops.</summary>
    private static Placed Average(List<Placed> stops)
    {
        float r = 0, g = 0, b = 0, alpha = 0;
        foreach (var stop in stops)
        {
            r += stop.Color.R;
            g += stop.Color.G;
            b += stop.Color.B;
            alpha += stop.Alpha;
        }

        var n = stops.Count;
        return new Placed(0, new Color((byte)(r / n), (byte)(g / n), (byte)(b / n)), alpha / n);
    }

    private static void Solid(Canvas canvas, float x, float y, float width, float height, Placed colour) =>
        canvas.FillRectangle(x, y, width, height, default, colour.Color, colour.Alpha);
}
