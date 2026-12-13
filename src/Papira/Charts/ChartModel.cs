using System.Globalization;

namespace Papira.Charts;

internal enum ChartKind : byte { Bar, Line, Area, Pie, Scatter }

internal enum StackMode : byte { None, Stacked, Percent }

/// <summary>One named set of values: a row of a bar or line chart, the points of a scatter chart.</summary>
internal sealed class ChartSeries(string name, Color? color)
{
    public string Name { get; } = name;

    public Color? Color { get; } = color;

    /// <summary>One value per category; null where the series has no value, which a line leaves as a gap.</summary>
    public double?[] Values { get; init; } = [];

    public (double X, double Y)[] Points { get; init; } = [];

    /// <summary>Drawn as a line over the bars of a bar chart rather than as bars of its own.</summary>
    public bool AsLine { get; init; }
}

/// <summary>
/// Everything a chart was told, checked as it was told it. The caps keep a hostile or mistaken caller
/// from asking for a drawing no page could hold: past them, the descriptor refuses rather than writing
/// a file of hundreds of megabytes.
/// </summary>
internal sealed class ChartModel(ChartKind kind)
{
    public const int MaxSeries = 64;
    public const int MaxCategories = 10_000;
    public const int MaxPoints = 100_000;
    public const int MaxSlices = 1_000;

    /// <summary>
    /// Longer labels are cut here when they are given. Nothing longer fits on a page anyway, and every
    /// label is measured several times while the chart is laid out.
    /// </summary>
    public const int MaxLabelLength = 300;

    public ChartKind Kind { get; } = kind;

    public string? Title { get; set; }
    public string? Alt { get; set; }
    public TextStyle Style { get; set; } = TextStyle.Default;
    public LegendPosition? Legend { get; set; }
    public Color[]? Palette { get; set; }
    public string? ValueFormat { get; set; }
    public string? XValueFormat { get; set; }
    public string PercentFormat { get; set; } = "0%";
    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;
    public float AspectRatio { get; set; } = 0.6f;

    public List<string> Categories { get; } = [];
    public List<ChartSeries> Series { get; } = [];

    public string? CategoryAxisTitle { get; set; }
    public string? ValueAxisTitle { get; set; }
    public double? ValueMin { get; set; }
    public double? ValueMax { get; set; }
    public double? XMin { get; set; }
    public double? XMax { get; set; }

    public bool Gridlines { get; set; } = true;
    public bool DataLabels { get; set; }
    public bool Horizontal { get; set; }
    public StackMode Stack { get; set; }
    public bool Smooth { get; set; }
    public bool Markers { get; set; }
    public float MarkerSize { get; set; } = 7;
    public float DonutHole { get; set; }
    public PieLabels PieLabels { get; set; } = PieLabels.Percent;

    public int PointCount { get; set; }

    /// <summary>The colour of the series or slice at <paramref name="index"/>: its own, or the palette's.</summary>
    public Color ColorOf(int index, Color? own)
    {
        if (own is { } color)
            return color;

        var palette = Palette is { Length: > 0 } custom ? custom : ChartPalette.Default;
        return palette[index % palette.Length];
    }

    public void AddSeries(ChartSeries series, int points)
    {
        if (Series.Count >= MaxSeries)
            throw new ArgumentException($"A chart can hold at most {MaxSeries} series.", nameof(series));

        if (PointCount + points > MaxPoints)
            throw new ArgumentException($"A chart can hold at most {MaxPoints} values.", nameof(series));

        PointCount += points;
        Series.Add(series);
    }

    public static string Label(string? text, string paramName)
    {
        ArgumentNullException.ThrowIfNull(text, paramName);
        return text.Length > MaxLabelLength ? text[..MaxLabelLength] : text;
    }

    public static double Finite(double value, string paramName) =>
        double.IsFinite(value) ? value : throw new ArgumentException($"A chart value must be a finite number, not {value.ToString(CultureInfo.InvariantCulture)}.", paramName);

    public static (double? Min, double? Max) Range(double? min, double? max)
    {
        if (min is { } low)
            Finite(low, nameof(min));
        if (max is { } high)
            Finite(high, nameof(max));
        if (min >= max)
            throw new ArgumentException("The start of a range must be smaller than its end.", nameof(min));

        return (min, max);
    }

    public static string Format(string format, string paramName)
    {
        ArgumentNullException.ThrowIfNull(format, paramName);
        try
        {
            _ = (-1234.5).ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw new ArgumentException($"'{format}' is not a numeric format string.", paramName, exception);
        }

        return format;
    }

    public static double?[] Values(IEnumerable<double?> values, string paramName)
    {
        ArgumentNullException.ThrowIfNull(values, paramName);

        var list = new List<double?>();
        foreach (var value in values)
        {
            if (list.Count >= MaxCategories)
                throw new ArgumentException($"A series can hold at most {MaxCategories} values.", paramName);

            list.Add(value is { } v ? Finite(v, paramName) : null);
        }

        return [.. list];
    }
}

/// <summary>
/// The colours series take when they are given none. They are told apart by people with any of the
/// common kinds of colour blindness when they stand next to each other, in this order, which is why
/// the order matters: the first colours are the most distinct pair, the first three the most distinct set.
/// </summary>
internal static class ChartPalette
{
    public static readonly Color[] Default =
    [
        new(0x25, 0x7D, 0xE0), // blue
        new(0xF4, 0x72, 0x30), // orange
        new(0x00, 0xB8, 0x94), // aqua
        new(0xF2, 0xA6, 0x00), // yellow
        new(0xEE, 0x7F, 0xAC), // magenta
        new(0x00, 0x8A, 0x17), // green
        new(0x6A, 0x4C, 0xE2), // violet
        new(0xEC, 0x46, 0x47), // red
    ];
}
