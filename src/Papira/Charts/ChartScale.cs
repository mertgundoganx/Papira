namespace Papira.Charts;

/// <summary>
/// A numeric axis: the range it covers and the ticks along it. Ticks fall on round numbers, a step of
/// 1, 2 or 5 times a power of ten, which is what a reader can add up at a glance.
/// </summary>
internal sealed class ChartScale
{
    private ChartScale(double min, double max, double step, double[] ticks)
    {
        Min = min;
        Max = max;
        Step = step;
        Ticks = ticks;
    }

    public double Min { get; }

    public double Max { get; }

    public double Step { get; }

    public double[] Ticks { get; }

    /// <summary>How many decimals the ticks need to be told apart: none for a step of 5, one for 0.5.</summary>
    public int Decimals => Step >= 1 ? 0 : Math.Min(15, (int)Math.Ceiling(-Math.Log10(Step) - 1e-9));

    /// <summary>Where <paramref name="value"/> falls between the ends of the axis, as a share of its length.</summary>
    public double Fraction(double value) => (value - Min) / (Max - Min);

    /// <summary>
    /// An axis from <paramref name="low"/> to <paramref name="high"/> with about <paramref name="count"/>
    /// steps. Ends the caller fixed stay where they are; the others are rounded out to the next tick.
    /// </summary>
    public static ChartScale Create(double low, double high, int count, double? fixedMin, double? fixedMax)
    {
        // Sums of huge values overflow to infinity, and the distance between two of them can; the axis is
        // kept to numbers whose range is still a number.
        const double limit = 1e300;
        count = Math.Clamp(count, 1, 12);
        fixedMin = fixedMin is { } a ? Math.Clamp(a, -limit, limit) : null;
        fixedMax = fixedMax is { } b ? Math.Clamp(b, -limit, limit) : null;
        low = Math.Clamp(fixedMin ?? (double.IsNaN(low) ? 0 : low), -limit, limit);
        high = Math.Clamp(fixedMax ?? (double.IsNaN(high) ? 0 : high), -limit, limit);

        // A fixed end beyond all the data, or data of a single value, leaves no range to divide. The axis
        // then reaches from the value to zero, or from a fixed end as far again as it is from zero.
        if (high - low <= Math.Max(Math.Abs(high), Math.Abs(low)) * 1e-12)
        {
            if (fixedMin is { } start)
                high = start + Math.Max(1, Math.Abs(start));
            else if (fixedMax is { } end)
                low = end - Math.Max(1, Math.Abs(end));
            else if (low > 0)
                low = 0;
            else if (high < 0)
                high = 0;
            else
                (low, high) = (0, 1);
        }

        // The round step above the rough one can leave much of the axis empty — 0 to 150 for data up to
        // 118 — where the round step below it fits snugly with a few more ticks: 0 to 120 by twenties.
        var step = NiceStep((high - low) / count);
        var (min, max) = Ends(step);
        var finer = FinerStep(step);
        var (finerMin, finerMax) = Ends(finer);
        if ((finerMax - finerMin) / finer <= count * 1.5 + 1 && finerMax - finerMin < max - min - finer / 2)
            (step, min, max) = (finer, finerMin, finerMax);

        (double Min, double Max) Ends(double size)
        {
            var start = fixedMin ?? Math.Floor(low / size + 1e-9) * size;
            var end = fixedMax ?? Math.Ceiling(high / size - 1e-9) * size;
            return (start, end > start ? end : start + size);
        }

        var ticks = new List<double>();
        var first = Math.Ceiling(min / step - 1e-9);
        var digits = step >= 1e-12 ? (int)Math.Clamp(Math.Ceiling(-Math.Log10(step)) + 2, 0, 15) : -1;
        for (var i = 0; i < 64; i++)
        {
            var tick = (first + i) * step;
            if (tick > max + step * 1e-9)
                break;

            // Adding up steps leaves crumbs such as 0.30000000000000004 or -0; a tick is a round number.
            ticks.Add(Math.Abs(tick) < step * 1e-9 ? 0 : digits >= 0 ? Math.Round(tick, digits) : tick);
        }

        return new ChartScale(min, max, step, [.. ticks]);
    }

    /// <summary>The round step below <paramref name="step"/>: 5 below 10, 2 below 5, 1 below 2.</summary>
    private static double FinerStep(double step)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(step) + 1e-9));
        var leading = Math.Round(step / power);
        return leading >= 5 ? 2 * power : leading >= 2 ? power : power / 2;
    }

    /// <summary>The round step nearest above <paramref name="rough"/>: 1, 2 or 5 times a power of ten.</summary>
    public static double NiceStep(double rough)
    {
        if (!(rough > 0) || !double.IsFinite(rough))
            return 1;

        var power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var fraction = rough / power;
        var nice = fraction <= 1 + 1e-9 ? 1 : fraction <= 2 + 1e-9 ? 2 : fraction <= 5 + 1e-9 ? 5 : 10;
        return nice * power;
    }
}
