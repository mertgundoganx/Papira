using System.Text;
using Papira.Elements;

namespace Papira.Charts;

/// <summary>
/// A pie or a ring. Slices run clockwise from the top. A label sits inside its slice where it fits
/// whole; the others go beside the pie, joined to their slice by a thin line and moved apart so that
/// none covers another.
/// </summary>
internal sealed class PieChart(ChartFrame frame)
{
    private const float SliceGap = 1;
    private const float Leader = 8;

    private readonly ChartModel _model = frame.Model;

    private sealed class Slice
    {
        public int Index;
        public double Value;
        public double Start;   // radians, clockwise from the top
        public double Sweep;
        public Color Color;
        public ChartLabel? Label;
        public bool Inside;

        public double Middle => Start + Sweep / 2;
    }

    public void Draw()
    {
        var slices = new List<Slice>();
        var entries = new List<LegendEntry>();
        double total = 0;
        foreach (var series in _model.Series)
            total += series.Values[0] ?? 0;

        var angle = 0.0;
        for (var s = 0; s < _model.Series.Count; s++)
        {
            var series = _model.Series[s];
            var color = _model.ColorOf(s, series.Color);
            entries.Add(new LegendEntry(series.Name, color, LegendKey.Swatch));

            var value = series.Values[0] ?? 0;
            if (value <= 0 || total <= 0)
                continue;

            var sweep = value / total * Math.PI * 2;
            slices.Add(new Slice { Index = s, Value = value, Start = angle, Sweep = sweep, Color = color });
            angle += sweep;
        }

        var defaultLegend = _model.PieLabels.HasFlag(PieLabels.Name) ? LegendPosition.None : LegendPosition.Right;
        var box = frame.DrawFrame(entries, defaultLegend);
        if (box.Width < 10 || box.Height < 10)
            return;

        var cx = box.Left + box.Width / 2;
        var cy = box.Top + box.Height / 2;
        var radius = Math.Min(box.Width, box.Height) / 2 - 2;
        if (radius < 4)
            return;

        if (slices.Count == 0)
        {
            // Nothing to divide: the outline of the pie stands for the empty whole.
            frame.Canvas.BeginPath(null, frame.Grid, 1);
            frame.Circle(cx, cy, radius);
            frame.Canvas.EndPath(false, true);
            return;
        }

        foreach (var slice in slices)
            slice.Label = MakeLabel(slice, total);

        // Labels that do not fit their slice need room beside the pie, which makes the pie smaller, which
        // can push another label out of its slice. Two rounds settle it.
        var outsideWidth = 0f;
        for (var round = 0; round < 2; round++)
        {
            outsideWidth = 0;
            foreach (var slice in slices)
            {
                slice.Inside = slice.Label is { } label && FitsInside(slice, label, radius);
                if (!slice.Inside && slice.Label is { } outside)
                    outsideWidth = Math.Max(outsideWidth, outside.Width);
            }

            if (outsideWidth <= 0)
                break;

            var narrower = Math.Min(box.Width / 2 - outsideWidth - Leader * 2 - 4, box.Height / 2 - frame.LineHeight / 2 - 2);
            radius = Math.Max(Math.Min(box.Width, box.Height) / 4, Math.Min(radius, narrower));
        }

        var hole = radius * _model.DonutHole;
        foreach (var slice in slices)
            DrawSlice(cx, cy, radius, hole, slice);

        DrawInsideLabels(cx, cy, radius, slices);
        DrawOutsideLabels(cx, cy, radius, box, slices);
    }

    private ChartLabel? MakeLabel(Slice slice, double total)
    {
        var flags = _model.PieLabels;
        if (flags == PieLabels.None)
            return null;

        var text = new StringBuilder();
        if (flags.HasFlag(PieLabels.Name))
            text.Append(_model.Series[slice.Index].Name.Replace('\n', ' '));

        var numbers = new List<string>(2);
        if (flags.HasFlag(PieLabels.Value))
            numbers.Add(frame.Format(slice.Value));
        if (flags.HasFlag(PieLabels.Percent))
            numbers.Add(frame.FormatPercent(slice.Value / total));

        if (numbers.Count > 0)
        {
            if (text.Length > 0)
                text.Append('\n');
            text.AppendJoin(" · ", numbers);
        }

        return text.Length == 0 ? null : frame.Text.Label(text.ToString(), frame.DataLabelStyle, TextAlignment.Center);
    }

    private static (float X, float Y) At(float cx, float cy, float radius, double angle) =>
        (cx + radius * (float)Math.Sin(angle), cy - radius * (float)Math.Cos(angle));

    private float LabelRadius(float radius) =>
        _model.DonutHole > 0 ? radius * (1 + _model.DonutHole) / 2 : radius * 0.62f;

    /// <summary>Whether the label, centred on the middle of its slice, lies wholly inside the slice.</summary>
    private bool FitsInside(Slice slice, ChartLabel label, float radius)
    {
        var (x, y) = At(0, 0, LabelRadius(radius), slice.Middle);
        float halfWidth = label.Width / 2 + 2, halfHeight = label.Height / 2 + 1;
        var inner = radius * _model.DonutHole;
        foreach (var (dx, dy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            float px = x + dx * halfWidth, py = y + dy * halfHeight;
            var distance = MathF.Sqrt(px * px + py * py);
            if (distance > radius - 2 || distance < inner + 2)
                return false;

            if (slice.Sweep >= Math.PI * 2 - 1e-9)
                continue;

            // The angle of the corner, clockwise from the top, measured from the start of the slice.
            var angle = Math.Atan2(px, -py);
            var from = (angle - slice.Start) % (Math.PI * 2);
            if (from < 0)
                from += Math.PI * 2;

            if (from > slice.Sweep)
                return false;
        }

        return true;
    }

    private void DrawSlice(float cx, float cy, float radius, float hole, Slice slice)
    {
        var canvas = frame.Canvas;

        // A whole pie of one slice has no edges to keep apart.
        var whole = slice.Sweep >= Math.PI * 2 - 1e-9;
        canvas.BeginPath(slice.Color, whole ? null : (Color?)new Color(255, 255, 255), SliceGap);
        var end = slice.Start + slice.Sweep;
        if (hole > 0)
        {
            var (x, y) = At(cx, cy, radius, slice.Start);
            canvas.MoveTo(x, y);
            Arc(cx, cy, radius, slice.Start, end);
            var (ix, iy) = At(cx, cy, hole, end);
            canvas.LineTo(ix, iy);
            Arc(cx, cy, hole, end, slice.Start);
        }
        else if (whole)
        {
            var (x, y) = At(cx, cy, radius, slice.Start);
            canvas.MoveTo(x, y);
            Arc(cx, cy, radius, slice.Start, end);
        }
        else
        {
            canvas.MoveTo(cx, cy);
            var (x, y) = At(cx, cy, radius, slice.Start);
            canvas.LineTo(x, y);
            Arc(cx, cy, radius, slice.Start, end);
        }

        canvas.ClosePath();
        canvas.EndPath(true, !whole, evenOdd: whole && hole > 0);
    }

    /// <summary>Continues the path along a circle from one angle to another, in Bézier pieces of at most a quarter turn.</summary>
    private void Arc(float cx, float cy, float radius, double from, double to)
    {
        var pieces = Math.Max(1, (int)Math.Ceiling(Math.Abs(to - from) / (Math.PI / 2) - 1e-9));
        var step = (to - from) / pieces;
        var k = (float)(4.0 / 3 * Math.Tan(step / 4)) * radius;
        for (var p = 0; p < pieces; p++)
        {
            var a = from + p * step;
            var b = a + step;
            var (x0, y0) = At(cx, cy, radius, a);
            var (x3, y3) = At(cx, cy, radius, b);

            // The tangent of the circle at an angle clockwise from the top points along (cos, sin).
            float t0x = (float)Math.Cos(a), t0y = (float)Math.Sin(a);
            float t1x = (float)Math.Cos(b), t1y = (float)Math.Sin(b);
            frame.Canvas.CurveTo(x0 + k * t0x, y0 + k * t0y, x3 - k * t1x, y3 - k * t1y, x3, y3);
        }
    }

    private void DrawInsideLabels(float cx, float cy, float radius, List<Slice> slices)
    {
        foreach (var slice in slices)
        {
            if (!slice.Inside || slice.Label is not { } label)
                continue;

            var (x, y) = At(cx, cy, LabelRadius(radius), slice.Middle);
            var colored = frame.Text.Label(label.Text, frame.DataLabelStyle.FontColor(ChartFrame.TextOn(slice.Color)), TextAlignment.Center);
            colored.DrawCentered(x, y - colored.Height / 2, frame.Context);
        }
    }

    /// <summary>
    /// Labels beside the pie: those of the right half to its right, the left half to its left. Which
    /// slices get one is settled first, larger slices first, each needing a free place near its own
    /// height; a label that would have to move far is left out rather than joined to its slice by a long
    /// line across the others, so small slices crowded together lose theirs. The labels chosen are then
    /// set in the order of their slices, pushed apart only as far as they must, so no two lines cross.
    /// </summary>
    private void DrawOutsideLabels(float cx, float cy, float radius, Box box, List<Slice> slices)
    {
        frame.RoundLines();
        foreach (var right in new[] { true, false })
        {
            var taken = new List<(float Top, float Bottom)>();
            var chosen = new List<(Slice Slice, float Wanted)>();
            foreach (var slice in slices
                .Where(slice => !slice.Inside && slice.Label is not null && Math.Sin(slice.Middle) >= 0 == right)
                .OrderByDescending(slice => slice.Value))
            {
                var height = slice.Label!.Height;
                var wanted = At(cx, cy, radius + Leader, slice.Middle).Y - height / 2;
                if (Place(wanted, height, box, taken) is { } top)
                {
                    taken.Add((top, top + height));
                    chosen.Add((slice, wanted));
                }
            }

            chosen.Sort((a, b) => a.Wanted.CompareTo(b.Wanted));
            var tops = new float[chosen.Count];
            var floor = box.Top;
            for (var k = 0; k < chosen.Count; k++)
            {
                tops[k] = Math.Max(chosen[k].Wanted, floor);
                floor = tops[k] + chosen[k].Slice.Label!.Height + 1;
            }

            var ceiling = box.Bottom;
            for (var k = chosen.Count - 1; k >= 0; k--)
            {
                tops[k] = Math.Min(tops[k], ceiling - chosen[k].Slice.Label!.Height);
                ceiling = tops[k] - 1;
            }

            for (var k = 0; k < chosen.Count; k++)
            {
                var (slice, _) = chosen[k];
                var label = slice.Label!;
                var top = tops[k];
                var column = right ? cx + radius + Leader * 1.6f : cx - radius - Leader * 1.6f;
                var textX = right ? column + 3 : column - 3 - label.Width;
                if (top < box.Top - 0.5f || textX < 0 || textX + label.Width > frame.Size.Width)
                    continue;

                var (px, py) = At(cx, cy, radius, slice.Middle);
                var (ex, ey) = At(cx, cy, radius + Leader, slice.Middle);
                frame.Canvas.BeginPath(null, frame.Axis, 0.75f);
                frame.Canvas.MoveTo(px, py);
                frame.Canvas.LineTo(ex, ey);
                frame.Canvas.LineTo(column, top + label.Height / 2);
                frame.Canvas.EndPath(false, true);

                var aligned = frame.Text.Label(label.Text, frame.DataLabelStyle, right ? TextAlignment.Left : TextAlignment.Right);
                aligned.DrawAligned(textX, top, frame.Context);
            }
        }
    }

    /// <summary>
    /// The top of the free place nearest <paramref name="wanted"/> for a label of the given height, no
    /// further from it than two and a half times that height, or null when there is none.
    /// </summary>
    private static float? Place(float wanted, float height, Box box, List<(float Top, float Bottom)> taken)
    {
        var reach = height * 2.5f;
        for (var shift = 0f; shift <= reach; shift += 1)
        {
            for (var side = 0; side < 2; side++)
            {
                var top = side == 0 ? wanted + shift : wanted - shift;
                if (top < box.Top || top + height > box.Bottom)
                    continue;

                if (!taken.Exists(other => top < other.Bottom + 1 && other.Top < top + height + 1))
                    return top;
            }
        }

        return null;
    }
}
