using System.Globalization;
using Papira.Charts;

namespace Papira;

/// <summary>Where a chart lists what its colours stand for, or that it does not.</summary>
public enum LegendPosition
{
    /// <summary>No legend.</summary>
    None,

    /// <summary>Above the plot, under the title.</summary>
    Top,

    /// <summary>Below the plot.</summary>
    Bottom,

    /// <summary>In a column to the right of the plot.</summary>
    Right,
}

/// <summary>What the label of a slice of a pie says; combine them, e.g. <c>PieLabels.Name | PieLabels.Percent</c>.</summary>
[Flags]
public enum PieLabels
{
    /// <summary>The slices carry no labels.</summary>
    None = 0,

    /// <summary>The name of the slice.</summary>
    Name = 1,

    /// <summary>The value of the slice, written with the chart's <c>ValueFormat</c>.</summary>
    Value = 2,

    /// <summary>The share of the whole, written with the chart's <c>PercentFormat</c>.</summary>
    Percent = 4,
}

/// <summary>
/// What every chart has: a title, a legend, its colours, how its numbers are written and what a reader
/// for the blind is told about it. A chart is as wide as the space it is given; it is as tall as a
/// <c>Height</c> set on its container — padding, borders and backgrounds may stand between the two — or
/// else <see cref="AspectRatio"/> times its width. It is never split over two pages.
/// </summary>
/// <typeparam name="T">The descriptor itself, so that the calls of a derived type can be chained.</typeparam>
public abstract class ChartDescriptor<T>
    where T : ChartDescriptor<T>
{
    private protected ChartDescriptor(ChartModel model) => Model = model;

    internal ChartModel Model { get; }

    /// <summary>The title, drawn above the chart.</summary>
    public T Title(string? text)
    {
        Model.Title = text is null ? null : ChartModel.Label(text, nameof(text));
        return (T)this;
    }

    /// <summary>
    /// What a reader for the blind announces in place of the chart, which a tagged document marks as a
    /// figure. Defaults to the title. Say what the chart shows, not what it looks like.
    /// </summary>
    public T Alt(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Model.Alt = text;
        return (T)this;
    }

    /// <summary>
    /// The style of the chart's text, over the default text style around it. Labels and the legend are
    /// drawn at its size — four fifths of the surrounding size when it sets none — and the title a quarter larger.
    /// </summary>
    public T DefaultTextStyle(TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        Model.Style = style;
        return (T)this;
    }

    /// <inheritdoc cref="DefaultTextStyle(TextStyle)"/>
    public T DefaultTextStyle(Func<TextStyle, TextStyle> style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return DefaultTextStyle(style(TextStyle.Default));
    }

    /// <summary>
    /// Where the legend goes. By default a chart of two or more series has one below it and a chart of
    /// one series has none; a pie lists its slices to the right unless they are labelled with their names.
    /// </summary>
    public T Legend(LegendPosition position)
    {
        Model.Legend = position;
        return (T)this;
    }

    /// <summary>
    /// The colours series (or slices) take in turn when they are not given one of their own. The default
    /// palette has eight colours that people with colour blindness can tell apart; past eight it starts again.
    /// </summary>
    public T Palette(params Color[] colors)
    {
        ArgumentNullException.ThrowIfNull(colors);
        if (colors.Length == 0)
            throw new ArgumentException("A palette needs at least one colour.", nameof(colors));

        Model.Palette = [.. colors];
        return (T)this;
    }

    /// <summary>
    /// How values are written, as a .NET numeric format string such as <c>"N0"</c>, <c>"C"</c> or
    /// <c>"#,0.0 kg"</c>. By default the ticks of an axis get as many decimals as their step needs
    /// and other values up to two.
    /// </summary>
    public T ValueFormat(string format)
    {
        Model.ValueFormat = ChartModel.Format(format, nameof(format));
        return (T)this;
    }

    /// <summary>How shares are written, in a pie and in a chart stacked to 100 %. Default: <c>"0%"</c>.</summary>
    public T PercentFormat(string format)
    {
        Model.PercentFormat = ChartModel.Format(format, nameof(format));
        return (T)this;
    }

    /// <summary>
    /// The culture numbers are written in: its decimal separator, digit grouping and currency.
    /// Defaults to the invariant culture, so that a document comes out the same on every machine.
    /// </summary>
    public T Culture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        Model.Culture = culture;
        return (T)this;
    }

    /// <summary>
    /// The height of the chart as a share of its width, used when its container states no height.
    /// Default: 0.6. A chart is never taller than the body of the page.
    /// </summary>
    public T AspectRatio(float ratio)
    {
        if (!float.IsFinite(ratio) || ratio <= 0 || ratio > 10)
            throw new ArgumentOutOfRangeException(nameof(ratio), ratio, "The aspect ratio of a chart is a number greater than 0 and at most 10.");

        Model.AspectRatio = ratio;
        return (T)this;
    }

    private protected T Add(string name, double?[] values, Color? color, bool asLine = false)
    {
        Model.AddSeries(new ChartSeries(ChartModel.Label(name, nameof(name)), color) { Values = values, AsLine = asLine }, values.Length);
        return (T)this;
    }
}

/// <summary>
/// A chart of values over named categories — quarters, regions, products — with a value axis and a
/// category axis. Each series has one value per category; a null value is a value the series does not have.
/// </summary>
/// <typeparam name="T">The descriptor itself, so that the calls of a derived type can be chained.</typeparam>
public abstract class CategoryChartDescriptor<T> : ChartDescriptor<T>
    where T : CategoryChartDescriptor<T>
{
    private protected CategoryChartDescriptor(ChartModel model) : base(model)
    {
    }

    /// <summary>The names of the categories, in order. A label may break into lines with <c>\n</c>.</summary>
    public T Categories(params string[] names) => Categories((IEnumerable<string>)names);

    /// <inheritdoc cref="Categories(string[])"/>
    public T Categories(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        foreach (var name in names)
        {
            if (Model.Categories.Count >= ChartModel.MaxCategories)
                throw new ArgumentException($"A chart can hold at most {ChartModel.MaxCategories} categories.", nameof(names));

            Model.Categories.Add(ChartModel.Label(name, nameof(names)));
        }

        return (T)this;
    }

    /// <summary>
    /// Adds a series: its name, for the legend, and one value per category. Values must be finite;
    /// <see cref="double.NaN"/> and infinities throw an <see cref="ArgumentException"/>.
    /// </summary>
    public T Series(string name, params double[] values) => Series(name, values, null);

    /// <summary>Adds a series with a colour of its own; see <see cref="Series(string, double[])"/>.</summary>
    public T Series(string name, IEnumerable<double> values, Color? color = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Add(name, ChartModel.Values(values.Select(value => (double?)value), nameof(values)), color);
    }

    /// <summary>Adds a series in which some categories have no value (null): a line breaks there, a bar is left out.</summary>
    public T Series(string name, IEnumerable<double?> values, Color? color = null) =>
        Add(name, ChartModel.Values(values, nameof(values)), color);

    /// <summary>The title of the axis the categories are written along.</summary>
    public T CategoryAxisTitle(string? title)
    {
        Model.CategoryAxisTitle = title is null ? null : ChartModel.Label(title, nameof(title));
        return (T)this;
    }

    /// <summary>The title of the axis the values are measured on.</summary>
    public T ValueAxisTitle(string? title)
    {
        Model.ValueAxisTitle = title is null ? null : ChartModel.Label(title, nameof(title));
        return (T)this;
    }

    /// <summary>
    /// Fixes either end of the value axis, which otherwise reaches from the data's smallest value (or zero)
    /// to its largest, rounded out to a tick. Values outside the range are cut off at its edges.
    /// </summary>
    public T ValueRange(double? min = null, double? max = null)
    {
        (Model.ValueMin, Model.ValueMax) = ChartModel.Range(min, max);
        return (T)this;
    }

    /// <summary>Draws a faint line across the plot at each tick of the value axis. On by default.</summary>
    public T Gridlines(bool show = true)
    {
        Model.Gridlines = show;
        return (T)this;
    }

    /// <summary>Writes each value beside its bar or point, where there is room for it.</summary>
    public T DataLabels(bool show = true)
    {
        Model.DataLabels = show;
        return (T)this;
    }
}

/// <summary>A chart of bars: upright columns by default, or <see cref="Horizontal"/> bars.</summary>
public sealed class BarChartDescriptor : CategoryChartDescriptor<BarChartDescriptor>
{
    internal BarChartDescriptor() : base(new ChartModel(ChartKind.Bar))
    {
    }

    /// <summary>Lays the bars on their side: categories down the left, values along the bottom.</summary>
    public BarChartDescriptor Horizontal(bool value = true)
    {
        Model.Horizontal = value;
        return this;
    }

    /// <summary>Stacks the bars of a category on top of one another rather than setting them side by side.</summary>
    public BarChartDescriptor Stacked(bool value = true)
    {
        Model.Stack = value ? StackMode.Stacked : StackMode.None;
        return this;
    }

    /// <summary>Stacks the bars and draws each category as a whole, every bar its share of the category's total.</summary>
    public BarChartDescriptor StackedPercent(bool value = true)
    {
        Model.Stack = value ? StackMode.Percent : StackMode.None;
        return this;
    }

    /// <summary>
    /// Adds a series drawn as a line across the bars, on the same value axis — a target or an average,
    /// say. In a chart stacked to 100 % its values are read as fractions of the whole.
    /// </summary>
    public BarChartDescriptor LineSeries(string name, IEnumerable<double> values, Color? color = null)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Add(name, ChartModel.Values(values.Select(value => (double?)value), nameof(values)), color, asLine: true);
    }

    /// <inheritdoc cref="LineSeries(string, IEnumerable{double}, Color?)"/>
    public BarChartDescriptor LineSeries(string name, IEnumerable<double?> values, Color? color = null) =>
        Add(name, ChartModel.Values(values, nameof(values)), color, asLine: true);
}

/// <summary>A chart of lines through the values of each series, one point per category.</summary>
public sealed class LineChartDescriptor : CategoryChartDescriptor<LineChartDescriptor>
{
    internal LineChartDescriptor() : base(new ChartModel(ChartKind.Line))
    {
    }

    /// <summary>
    /// Draws the lines as smooth curves. The curves never overshoot the points they pass through, so
    /// they invent no peak or dip the data does not have.
    /// </summary>
    public LineChartDescriptor Smooth(bool value = true)
    {
        Model.Smooth = value;
        return this;
    }

    /// <summary>Marks each value with a dot.</summary>
    public LineChartDescriptor Markers(bool value = true)
    {
        Model.Markers = value;
        return this;
    }
}

/// <summary>A chart of lines with the area beneath each one filled.</summary>
public sealed class AreaChartDescriptor : CategoryChartDescriptor<AreaChartDescriptor>
{
    internal AreaChartDescriptor() : base(new ChartModel(ChartKind.Area))
    {
    }

    /// <summary>Stacks each area on the ones before it, so that the top line is the total. Missing values count as zero.</summary>
    public AreaChartDescriptor Stacked(bool value = true)
    {
        Model.Stack = value ? StackMode.Stacked : StackMode.None;
        return this;
    }

    /// <summary>Stacks the areas and draws each category as a whole, every area its share of the total.</summary>
    public AreaChartDescriptor StackedPercent(bool value = true)
    {
        Model.Stack = value ? StackMode.Percent : StackMode.None;
        return this;
    }

    /// <summary>Draws the edges as smooth curves that never overshoot the points they pass through.</summary>
    public AreaChartDescriptor Smooth(bool value = true)
    {
        Model.Smooth = value;
        return this;
    }
}

/// <summary>A pie, or with <see cref="Donut"/> a ring: the slices of one whole.</summary>
public sealed class PieChartDescriptor : ChartDescriptor<PieChartDescriptor>
{
    internal PieChartDescriptor() : base(new ChartModel(ChartKind.Pie))
    {
    }

    /// <summary>
    /// Adds a slice. Slices are drawn clockwise from the top in the order they are added. A value must be
    /// finite and not negative; a slice of zero is listed in the legend but not drawn.
    /// </summary>
    public PieChartDescriptor Slice(string name, double value, Color? color = null)
    {
        if (ChartModel.Finite(value, nameof(value)) < 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "A slice of a pie cannot be negative.");

        if (Model.Series.Count >= ChartModel.MaxSlices)
            throw new ArgumentException($"A pie can hold at most {ChartModel.MaxSlices} slices.", nameof(name));

        Model.Series.Add(new ChartSeries(ChartModel.Label(name, nameof(name)), color) { Values = [value] });
        return this;
    }

    /// <summary>
    /// Cuts a hole in the middle, which makes the pie a ring. <paramref name="innerRadius"/> is the size of
    /// the hole as a share of the radius, from 0 (no hole) to 0.9.
    /// </summary>
    public PieChartDescriptor Donut(float innerRadius = 0.6f)
    {
        if (!float.IsFinite(innerRadius) || innerRadius < 0 || innerRadius > 0.9f)
            throw new ArgumentOutOfRangeException(nameof(innerRadius), innerRadius, "The hole of a donut is between 0 and 0.9 of its radius.");

        Model.DonutHole = innerRadius;
        return this;
    }

    /// <summary>
    /// What each slice is labelled with. Default: its share. A label goes inside its slice where it fits
    /// and beside the pie, joined to it by a short line, where it does not.
    /// </summary>
    public PieChartDescriptor Labels(PieLabels labels)
    {
        Model.PieLabels = labels;
        return this;
    }
}

/// <summary>A chart of points placed by two values, one along each axis.</summary>
public sealed class ScatterChartDescriptor : ChartDescriptor<ScatterChartDescriptor>
{
    internal ScatterChartDescriptor() : base(new ChartModel(ChartKind.Scatter))
    {
    }

    /// <summary>Adds a series of points. Coordinates must be finite; NaN and infinities throw an <see cref="ArgumentException"/>.</summary>
    public ScatterChartDescriptor Series(string name, IEnumerable<(double X, double Y)> points, Color? color = null)
    {
        ArgumentNullException.ThrowIfNull(points);

        var list = new List<(double, double)>();
        foreach (var (x, y) in points)
        {
            if (Model.PointCount + list.Count >= ChartModel.MaxPoints)
                throw new ArgumentException($"A chart can hold at most {ChartModel.MaxPoints} values.", nameof(points));

            list.Add((ChartModel.Finite(x, nameof(points)), ChartModel.Finite(y, nameof(points))));
        }

        Model.AddSeries(new ChartSeries(ChartModel.Label(name, nameof(name)), color) { Points = [.. list] }, list.Count);
        return this;
    }

    /// <summary>The title of the horizontal axis.</summary>
    public ScatterChartDescriptor XAxisTitle(string? title)
    {
        Model.CategoryAxisTitle = title is null ? null : ChartModel.Label(title, nameof(title));
        return this;
    }

    /// <summary>The title of the vertical axis.</summary>
    public ScatterChartDescriptor YAxisTitle(string? title)
    {
        Model.ValueAxisTitle = title is null ? null : ChartModel.Label(title, nameof(title));
        return this;
    }

    /// <summary>Fixes either end of the horizontal axis; points outside it are left out.</summary>
    public ScatterChartDescriptor XRange(double? min = null, double? max = null)
    {
        (Model.XMin, Model.XMax) = ChartModel.Range(min, max);
        return this;
    }

    /// <summary>Fixes either end of the vertical axis; points outside it are left out.</summary>
    public ScatterChartDescriptor YRange(double? min = null, double? max = null)
    {
        (Model.ValueMin, Model.ValueMax) = ChartModel.Range(min, max);
        return this;
    }

    /// <summary>How the values of the horizontal axis are written; <c>ValueFormat</c> is used for both axes otherwise.</summary>
    public ScatterChartDescriptor XValueFormat(string format)
    {
        Model.XValueFormat = ChartModel.Format(format, nameof(format));
        return this;
    }

    /// <summary>Draws faint lines across the plot at the ticks of both axes. On by default.</summary>
    public ScatterChartDescriptor Gridlines(bool show = true)
    {
        Model.Gridlines = show;
        return this;
    }

    /// <summary>The diameter of the dots, in points. Default: 7.</summary>
    public ScatterChartDescriptor MarkerSize(float size)
    {
        if (!float.IsFinite(size) || size <= 0 || size > 100)
            throw new ArgumentOutOfRangeException(nameof(size), size, "The size of a marker is greater than 0 and at most 100 points.");

        Model.MarkerSize = size;
        return this;
    }
}
