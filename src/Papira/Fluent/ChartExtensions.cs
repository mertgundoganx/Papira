using Papira.Charts;

namespace Papira;

/// <summary>
/// Charts drawn as vector graphics with real, selectable text in the document's fonts. A chart is as
/// wide as its container and as tall as a <c>Height</c> set on it (or, failing that, its aspect ratio
/// times its width); it moves to the next page as a whole rather than splitting.
/// </summary>
public static class ChartExtensions
{
    /// <summary>Draws a bar chart: upright columns, or bars on their side; side by side or stacked.</summary>
    public static void BarChart(this IContainer container, Action<BarChartDescriptor> chart) =>
        container.Chart(new BarChartDescriptor(), chart);

    /// <summary>Draws a line chart, one line per series across the categories.</summary>
    public static void LineChart(this IContainer container, Action<LineChartDescriptor> chart) =>
        container.Chart(new LineChartDescriptor(), chart);

    /// <summary>Draws an area chart: lines with the area beneath them filled, overlapping or stacked.</summary>
    public static void AreaChart(this IContainer container, Action<AreaChartDescriptor> chart) =>
        container.Chart(new AreaChartDescriptor(), chart);

    /// <summary>Draws a pie, or a ring with <see cref="PieChartDescriptor.Donut"/>.</summary>
    public static void PieChart(this IContainer container, Action<PieChartDescriptor> chart) =>
        container.Chart(new PieChartDescriptor(), chart);

    /// <summary>Draws a scatter chart: points placed by an x and a y value.</summary>
    public static void ScatterChart(this IContainer container, Action<ScatterChartDescriptor> chart) =>
        container.Chart(new ScatterChartDescriptor(), chart);

    private static void Chart<T>(this IContainer container, T descriptor, Action<T> chart)
        where T : ChartDescriptor<T>
    {
        ArgumentNullException.ThrowIfNull(chart);
        chart(descriptor);
        container.Assign(new ChartElement(descriptor.Model));
    }
}
