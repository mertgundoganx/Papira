using Papira.Elements;
using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Charts;

/// <summary>
/// A chart in the layout. It is as wide as the space it is given and as tall as the box around it was
/// told to be, or its aspect ratio times its width; it is drawn whole, never split over a page.
/// </summary>
internal sealed class ChartElement(ChartModel model) : Element
{
    private const float MinimumSize = 1;

    private bool _drawn;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (_drawn)
            return SpacePlan.Empty;

        var height = Height(available, context);
        if (height is not { } value || available.Width < MinimumSize)
            return SpacePlan.Wrap;

        return SpacePlan.Full(available.Width, value);
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (_drawn)
            return;

        _drawn = true;
        var size = new Size(available.Width, Math.Min(Height(available, context) ?? available.Height, available.Height));
        if (size.Width < MinimumSize || size.Height < MinimumSize)
            return;

        // A tagged document gets the chart as one figure, described in words. What is drawn inside it —
        // the labels too — is the figure's own content rather than paragraphs of the document, so the
        // structure is put aside while it is drawn.
        using var tag = context.Tag("Figure", model.Alt ?? model.Title ?? DefaultAlt());
        var structure = context.Structure;
        context.Structure = null;

        // The chart sets line caps and joins of its own; the group gives the state back afterwards.
        var canvas = context.Canvas;
        canvas.BeginGroup();
        try
        {
            var frame = new ChartFrame(model, context, size);
            switch (model.Kind)
            {
                case ChartKind.Pie:
                    new PieChart(frame).Draw();
                    break;
                case ChartKind.Scatter:
                    new ScatterChart(frame).Draw();
                    break;
                default:
                    new CategoryChart(frame).Draw();
                    break;
            }
        }
        finally
        {
            canvas.EndGroup();
            context.Structure = structure;
        }
    }

    internal override void Reset() => _drawn = false;

    private string DefaultAlt() => model.Kind switch
    {
        ChartKind.Bar => "Bar chart",
        ChartKind.Line => "Line chart",
        ChartKind.Area => "Area chart",
        ChartKind.Pie => "Pie chart",
        _ => "Scatter chart",
    };

    /// <summary>
    /// The height of the chart, or null when it does not fit in what is left of the page. In a box of a
    /// stated height it fills the box; elsewhere it is its aspect ratio times its width, but never taller
    /// than the body of a page, so that it always fits on the next one.
    /// </summary>
    private float? Height(Size available, LayoutContext context)
    {
        if (FillsHeightBox(context))
            return available.Height >= MinimumSize ? available.Height : null;

        var wanted = Math.Min(available.Width * model.AspectRatio, context.BodyHeight);
        if (wanted <= available.Height + Size.Epsilon)
            return wanted;

        // On a page with nothing else on it, a chart that still does not fit takes the room there is.
        return context.RelaxKeepTogether && available.Height >= MinimumSize ? available.Height : null;
    }

    /// <summary>Whether the nearest box with a stated height holds this chart through single-child wrappers only.</summary>
    private bool FillsHeightBox(LayoutContext context)
    {
        Element? element = context.HeightBox;
        for (var depth = 0; element is ContainerElement container && depth < 256; depth++)
        {
            if (ReferenceEquals(container.Child, this))
                return true;

            element = container.Child;
        }

        return false;
    }
}

/// <summary>What a legend entry is marked with: a patch of colour, a short line, or a dot.</summary>
internal enum LegendKey : byte { Swatch, Line, Dot }

internal readonly record struct LegendEntry(string Name, Color Color, LegendKey Key);

/// <summary>A rectangle in the chart's coordinates, which are points from its top left corner.</summary>
internal readonly record struct Box(float Left, float Top, float Right, float Bottom)
{
    public float Width => Right - Left;

    public float Height => Bottom - Top;

    public bool Overlaps(in Box other) =>
        Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
}

/// <summary>
/// What every kind of chart shares: its styles, its title, its legend, the way it writes numbers, and
/// the drawing of the marks. Each kind lays out its plot in the box the frame leaves for it.
/// </summary>
internal sealed class ChartFrame
{
    /// <summary>The space between a label and what it labels, and between the parts of the chart.</summary>
    public const float Gap = 5;

    private static readonly Color White = new(255, 255, 255);
    private static readonly Color NearBlack = new(0x19, 0x19, 0x19);

    public ChartFrame(ChartModel model, LayoutContext context, Size size)
    {
        Model = model;
        Context = context;
        Canvas = context.Canvas;
        Size = size;
        Text = new ChartText(context);

        var resolved = model.Style.InheritFrom(context.DefaultStyle);
        var size0 = model.Style.Size ?? (resolved.Size ?? 12) * 0.8f;
        Ink = resolved.TextColor ?? Colors.Black;

        // Labels, ticks and the legend are quieter than the data: the text colour taken a third of the
        // way to white, unless the chart was given a colour of its own for its text.
        SecondaryInk = model.Style.TextColor is null ? Mix(Ink, White, 0.35f) : Ink;
        Grid = Mix(SecondaryInk, White, 0.85f);
        Axis = Mix(SecondaryInk, White, 0.55f);

        LabelStyle = resolved.FontSize(size0).FontColor(SecondaryInk);
        DataLabelStyle = resolved.FontSize(size0 * 0.9f).FontColor(Ink);
        TitleStyle = resolved.FontSize(size0 * 1.25f).FontColor(Ink).FontWeight(model.Style.Weight ?? FontWeight.SemiBold);
        LabelSize = size0;
        LineHeight = ChartText.LineHeight(LabelStyle);
    }

    public ChartModel Model { get; }
    public LayoutContext Context { get; }
    public Canvas Canvas { get; }
    public Size Size { get; }
    public ChartText Text { get; }

    public Color Ink { get; }
    public Color SecondaryInk { get; }
    public Color Grid { get; }
    public Color Axis { get; }

    public TextStyle LabelStyle { get; }
    public TextStyle DataLabelStyle { get; }
    public TextStyle TitleStyle { get; }
    public float LabelSize { get; }

    /// <summary>The height of a line of label text.</summary>
    public float LineHeight { get; }

    // ---- Numbers ---------------------------------------------------------------------------------

    /// <summary>A value as a label writes it: in the chart's format, or with up to two decimals.</summary>
    public string Format(double value) => Format(value, Model.ValueFormat ?? "#,0.##");

    /// <summary>A tick of an axis: in the chart's format, or with the decimals the step of the axis needs.</summary>
    public string FormatTick(double value, ChartScale scale, string? format) =>
        Format(value, format ?? "N" + scale.Decimals.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public string FormatPercent(double fraction) => Format(fraction, Model.PercentFormat);

    private string Format(double value, string format)
    {
        // A value that rounds to nothing would be written "-0"; it is zero.
        var text = value.ToString(format, Model.Culture);
        return text.StartsWith('-') && IsZero(text) ? text[1..] : text;
    }

    private static bool IsZero(string text)
    {
        foreach (var c in text)
        {
            if (char.IsAsciiDigit(c) && c != '0')
                return false;
        }

        return true;
    }

    // ---- Title and legend ------------------------------------------------------------------------

    /// <summary>
    /// Draws the title and the legend, and returns the box that is left for the plot. The legend is
    /// laid out before the plot, so that the plot is given only the room the legend does not need.
    /// </summary>
    public Box DrawFrame(IReadOnlyList<LegendEntry> entries, LegendPosition defaultLegend)
    {
        var box = new Box(0, 0, Size.Width, Size.Height);

        if (!string.IsNullOrWhiteSpace(Model.Title) &&
            Text.Fit(Model.Title, TitleStyle, Size.Width, 2) is { } title)
        {
            title.DrawAligned(0, 0, Context);
            box = box with { Top = title.Height + Gap * 1.6f };
        }

        var position = Model.Legend ?? defaultLegend;
        if (position == LegendPosition.None || entries.Count == 0)
            return box;

        var legend = new ChartLegend(this, entries, position, box);
        return legend.Draw(box);
    }

    // ---- Marks -----------------------------------------------------------------------------------

    /// <summary>
    /// The text colour for a label inside a mark: white where it stands out well enough, which reads as
    /// part of the mark, and near black on the light colours where it does not.
    /// </summary>
    public static Color TextOn(Color fill) =>
        Contrast(White, fill) >= 3.5 || Contrast(White, fill) >= Contrast(NearBlack, fill) ? White : NearBlack;

    public void Line(float x1, float y1, float x2, float y2, Color color, float width)
    {
        Canvas.BeginPath(null, color, width);
        Canvas.MoveTo(x1, y1);
        Canvas.LineTo(x2, y2);
        Canvas.EndPath(false, true);
    }

    public void Rectangle(float x, float y, float width, float height, Color color) =>
        Canvas.FillRectangle(x, y, width, height, color);

    /// <summary>A dot with a thin white ring, which keeps it apart from lines and other dots it sits on.</summary>
    public void Dot(float x, float y, float radius, Color color)
    {
        Canvas.BeginPath(color, White, Math.Max(0.5f, radius * 0.3f));
        Circle(x, y, radius);
        Canvas.EndPath(true, true);
    }

    /// <summary>Adds a circle to the path being built.</summary>
    public void Circle(float x, float y, float radius)
    {
        const float k = 0.5523f;
        var c = radius * k;
        Canvas.MoveTo(x, y - radius);
        Canvas.CurveTo(x + c, y - radius, x + radius, y - c, x + radius, y);
        Canvas.CurveTo(x + radius, y + c, x + c, y + radius, x, y + radius);
        Canvas.CurveTo(x - c, y + radius, x - radius, y + c, x - radius, y);
        Canvas.CurveTo(x - radius, y - c, x - c, y - radius, x, y - radius);
        Canvas.ClosePath();
    }

    /// <summary>
    /// A bar whose end away from the baseline is rounded: <paramref name="end"/> says which side that is.
    /// The end at the baseline stays square, so that the bars stand on it.
    /// </summary>
    public void Bar(float x, float y, float width, float height, BarEnd end, float radius, Color color)
    {
        if (width <= 0 || height <= 0)
            return;

        radius = Math.Min(radius, Math.Min(width, height) / 2);
        if (radius <= 0.1f || end == BarEnd.None)
        {
            Canvas.FillRectangle(x, y, width, height, color);
            return;
        }

        const float k = 0.5523f;
        var c = radius * k;
        float right = x + width, bottom = y + height;
        Canvas.BeginPath(color, null, 0);
        switch (end)
        {
            case BarEnd.Top:
                Canvas.MoveTo(x, bottom);
                Canvas.LineTo(x, y + radius);
                Canvas.CurveTo(x, y + radius - c, x + radius - c, y, x + radius, y);
                Canvas.LineTo(right - radius, y);
                Canvas.CurveTo(right - radius + c, y, right, y + radius - c, right, y + radius);
                Canvas.LineTo(right, bottom);
                break;
            case BarEnd.Bottom:
                Canvas.MoveTo(x, y);
                Canvas.LineTo(right, y);
                Canvas.LineTo(right, bottom - radius);
                Canvas.CurveTo(right, bottom - radius + c, right - radius + c, bottom, right - radius, bottom);
                Canvas.LineTo(x + radius, bottom);
                Canvas.CurveTo(x + radius - c, bottom, x, bottom - radius + c, x, bottom - radius);
                break;
            case BarEnd.Right:
                Canvas.MoveTo(x, y);
                Canvas.LineTo(right - radius, y);
                Canvas.CurveTo(right - radius + c, y, right, y + radius - c, right, y + radius);
                Canvas.LineTo(right, bottom - radius);
                Canvas.CurveTo(right, bottom - radius + c, right - radius + c, bottom, right - radius, bottom);
                Canvas.LineTo(x, bottom);
                break;
            default:
                Canvas.MoveTo(right, y);
                Canvas.LineTo(right, bottom);
                Canvas.LineTo(x + radius, bottom);
                Canvas.CurveTo(x + radius - c, bottom, x, bottom - radius + c, x, bottom - radius);
                Canvas.LineTo(x, y + radius);
                Canvas.CurveTo(x, y + radius - c, x + radius - c, y, x + radius, y);
                break;
        }

        Canvas.ClosePath();
        Canvas.EndPath(true, false);
    }

    /// <summary>Round caps and joins, which keep a line through sharp turns from spiking.</summary>
    public void RoundLines() => Canvas.SetLineStyle(1, 1, null, 0);

    /// <summary>Draws a label turned a quarter turn to the left, centred on (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void DrawUpright(ChartLabel label, float x, float y)
    {
        Canvas.PushTransform();
        Canvas.Translate(x, y);
        Canvas.Rotate(-90);
        label.DrawCentered(0, -label.Height / 2, Context);
        Canvas.PopTransform();
    }

    private static Color Mix(Color a, Color b, float amount) => new(
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));

    private static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(Color color)
    {
        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);

        static double Channel(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
    }
}

/// <summary>Which side of a bar is its end away from the baseline.</summary>
internal enum BarEnd : byte { None, Top, Bottom, Right, Left }

/// <summary>The legend: one entry per series (or slice), its colour beside its name.</summary>
internal sealed class ChartLegend
{
    private const float ItemGap = 14;
    private const float KeyGap = 5;

    private readonly ChartFrame _frame;
    private readonly LegendPosition _position;
    // An entry of null is the ellipsis that ends a legend that ran out of room.
    private readonly List<(LegendEntry? Entry, ChartLabel? Label, float X, float Y)> _items = [];
    private readonly float _rowHeight;
    private float _columnKey;

    public ChartLegend(ChartFrame frame, IReadOnlyList<LegendEntry> entries, LegendPosition position, Box box)
    {
        _frame = frame;
        _position = position;
        _rowHeight = frame.LineHeight + 3;

        if (position == LegendPosition.Right)
            LayOutColumn(entries, box);
        else
            LayOutRows(entries, box);
    }

    public float Width { get; private set; }

    public float Height { get; private set; }

    /// <summary>Draws the legend at its place in <paramref name="box"/> and returns what is left of the box.</summary>
    public Box Draw(Box box)
    {
        var (originX, originY, rest) = _position switch
        {
            LegendPosition.Top => (box.Left + (box.Width - Width) / 2, box.Top, box with { Top = box.Top + Height + ChartFrame.Gap * 1.6f }),
            LegendPosition.Bottom => (box.Left + (box.Width - Width) / 2, box.Bottom - Height, box with { Bottom = box.Bottom - Height - ChartFrame.Gap * 1.6f }),
            _ => (box.Right - Width, box.Top + (box.Height - Height) / 2, box with { Right = box.Right - Width - ChartFrame.Gap * 2.4f }),
        };

        foreach (var (entry, label, x, y) in _items)
        {
            var left = originX + x;
            var middle = originY + y + _rowHeight / 2;
            if (entry is { } keyed)
                DrawKey(keyed, left, middle);

            var textLeft = entry is { } e ? left + (_columnKey > 0 ? _columnKey : KeyWidth(e)) + KeyGap : left;
            label?.DrawAligned(textLeft, middle - label.Height / 2, _frame.Context);
        }

        return rest;
    }

    /// <summary>A line is keyed with a short stroke, wider than the patch or dot of the other entries.</summary>
    private float KeyWidth(LegendEntry entry) => _frame.LabelSize * (entry.Key == LegendKey.Line ? 1.6f : 0.8f);

    private void DrawKey(LegendEntry entry, float left, float middle)
    {
        var size = _frame.LabelSize * 0.8f;
        switch (entry.Key)
        {
            case LegendKey.Line:
                _frame.RoundLines();
                _frame.Line(left, middle, left + KeyWidth(entry), middle, entry.Color, 2);
                break;
            case LegendKey.Dot:
                _frame.Dot(left + size / 2, middle, size / 2, entry.Color);
                break;
            default:
                _frame.Bar(left, middle - size / 2, size, size, BarEnd.None, 0, entry.Color);
                break;
        }
    }

    /// <summary>Entries side by side, in as many centred rows as they need, up to a third of the chart's height.</summary>
    private void LayOutRows(IReadOnlyList<LegendEntry> entries, Box box)
    {
        var maxRows = Math.Max(1, (int)(_frame.Size.Height / 3 / _rowHeight));
        var available = box.Width;
        var rows = new List<List<(LegendEntry? Entry, ChartLabel? Label, float Width)>> { new() };
        float rowWidth = 0;

        foreach (var entry in entries)
        {
            var key = KeyWidth(entry);
            var label = _frame.Text.FitLine(entry.Name, _frame.LabelStyle, Math.Max(10, Math.Min(available * 0.5f, available - key - KeyGap)));
            var width = key + KeyGap + (label?.Width ?? 0);
            if (rows[^1].Count > 0 && rowWidth + ItemGap + width > available)
            {
                if (rows.Count == maxRows)
                {
                    AddMore(rows[^1], available, ref rowWidth);
                    break;
                }

                rows.Add([]);
                rowWidth = 0;
            }

            rowWidth += (rows[^1].Count > 0 ? ItemGap : 0) + width;
            rows[^1].Add((entry, label, width));
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var total = rows[r].Sum(item => item.Width) + ItemGap * Math.Max(0, rows[r].Count - 1);
            Width = Math.Max(Width, total);
        }

        for (var r = 0; r < rows.Count; r++)
        {
            var total = rows[r].Sum(item => item.Width) + ItemGap * Math.Max(0, rows[r].Count - 1);
            var x = (Width - total) / 2;
            foreach (var (entry, label, width) in rows[r])
            {
                _items.Add((entry, label, x, r * _rowHeight));
                x += width + ItemGap;
            }
        }

        Height = rows.Count * _rowHeight;
    }

    /// <summary>Ends a legend that has run out of room with an ellipsis, so that it does not pretend to be complete.</summary>
    private void AddMore(List<(LegendEntry? Entry, ChartLabel? Label, float Width)> row, float available, ref float rowWidth)
    {
        var more = _frame.Text.Label("…", _frame.LabelStyle);
        while (row.Count > 1 && rowWidth + ItemGap + more.Width > available)
        {
            rowWidth -= row[^1].Width + ItemGap;
            row.RemoveAt(row.Count - 1);
        }

        row.Add((null, more, more.Width));
        rowWidth += ItemGap + more.Width;
    }

    /// <summary>Entries one under another, at most three tenths of the chart's width wide.</summary>
    private void LayOutColumn(IReadOnlyList<LegendEntry> entries, Box box)
    {
        var maxWidth = Math.Max(30, _frame.Size.Width * 0.3f);
        var maxRows = Math.Max(1, (int)(box.Height / _rowHeight));
        var y = 0f;

        // Names line up in the column: every key takes the width of the widest one.
        _columnKey = entries.Max(KeyWidth);

        for (var i = 0; i < entries.Count; i++)
        {
            if (i == maxRows - 1 && entries.Count > maxRows)
            {
                var more = _frame.Text.Label("…", _frame.LabelStyle);
                _items.Add((null, more, 0, y));
                Width = Math.Max(Width, more.Width);
                y += _rowHeight;
                break;
            }

            var label = _frame.Text.FitLine(entries[i].Name, _frame.LabelStyle, maxWidth - _columnKey - KeyGap);
            _items.Add((entries[i], label, 0, y));
            Width = Math.Max(Width, _columnKey + KeyGap + (label?.Width ?? 0));
            y += _rowHeight;
        }

        Height = y;
    }
}
