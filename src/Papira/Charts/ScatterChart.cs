namespace Papira.Charts;

/// <summary>A scatter chart: two numeric axes, and a dot for every point of every series.</summary>
internal sealed class ScatterChart(ChartFrame frame)
{
    private readonly ChartModel _model = frame.Model;

    public void Draw()
    {
        var entries = new List<LegendEntry>(_model.Series.Count);
        var colors = new Color[_model.Series.Count];
        double xLow = double.PositiveInfinity, xHigh = double.NegativeInfinity;
        double yLow = double.PositiveInfinity, yHigh = double.NegativeInfinity;
        for (var s = 0; s < _model.Series.Count; s++)
        {
            colors[s] = _model.ColorOf(s, _model.Series[s].Color);
            entries.Add(new LegendEntry(_model.Series[s].Name, colors[s], LegendKey.Dot));
            foreach (var (x, y) in _model.Series[s].Points)
            {
                (xLow, xHigh) = (Math.Min(xLow, x), Math.Max(xHigh, x));
                (yLow, yHigh) = (Math.Min(yLow, y), Math.Max(yHigh, y));
            }
        }

        if (double.IsInfinity(xLow))
            (xLow, xHigh, yLow, yHigh) = (0, 0, 0, 0);

        // A dot on the very edge of the plot would be cut in half by the frame around it; the axes reach
        // a little past the outermost points before they are rounded out to a tick.
        (xLow, xHigh) = (xLow - (xHigh - xLow) * 0.03, xHigh + (xHigh - xLow) * 0.03);
        (yLow, yHigh) = (yLow - (yHigh - yLow) * 0.03, yHigh + (yHigh - yLow) * 0.03);

        var box = frame.DrawFrame(entries, _model.Series.Count > 1 ? LegendPosition.Bottom : LegendPosition.None);
        if (box.Width < 10 || box.Height < 10)
            return;

        var lineHeight = frame.LineHeight;
        float left = box.Left, bottom = box.Bottom;
        ChartLabel? yTitle = null, xTitle = null;
        if (_model.ValueAxisTitle is { Length: > 0 } valueTitle && frame.Text.FitLine(valueTitle, frame.LabelStyle, box.Height) is { } y0)
        {
            yTitle = y0;
            left += y0.Height + ChartFrame.Gap;
        }

        if (_model.CategoryAxisTitle is { Length: > 0 } categoryTitle && frame.Text.FitLine(categoryTitle, frame.LabelStyle, box.Width) is { } x0)
        {
            xTitle = x0;
            bottom -= x0.Height + ChartFrame.Gap;
        }

        // Room for the labels of the x axis below the plot, and for half the top label of the y axis above it.
        bottom -= lineHeight + ChartFrame.Gap;
        var top = box.Top + lineHeight / 2;
        var yScale = ChartScale.Create(yLow, yHigh, (int)((bottom - top) / (lineHeight * 2.8f)), _model.ValueMin, _model.ValueMax);
        var yLabels = yScale.Ticks.Select(tick => (Label: frame.Text.Label(frame.FormatTick(tick, yScale, _model.ValueFormat), frame.LabelStyle), Tick: tick)).ToList();
        var plotLeft = left + (yLabels.Count == 0 ? 0 : yLabels.Max(label => label.Label.Width)) + ChartFrame.Gap;

        var xFormat = _model.XValueFormat ?? _model.ValueFormat;
        var right = box.Right;
        ChartScale xScale = null!;
        List<(ChartLabel Label, double Tick)> xLabels = [];
        var widest = frame.LabelSize * 3;
        for (var round = 0; round < 2; round++)
        {
            xScale = ChartScale.Create(xLow, xHigh, (int)((right - plotLeft) / (widest + frame.LabelSize * 3)), _model.XMin, _model.XMax);
            var scale = xScale;
            xLabels = scale.Ticks.Select(tick => (frame.Text.Label(frame.FormatTick(tick, scale, xFormat), frame.LabelStyle), tick)).ToList();
            widest = xLabels.Count == 0 ? widest : xLabels.Max(label => label.Label.Width);
            right = box.Right - (xLabels.Count == 0 ? 3 : Math.Max(3, xLabels[^1].Label.Width / 2));
        }

        var plot = new Box(plotLeft, top, Math.Max(plotLeft + 1, right), Math.Max(top + 1, bottom));
        float X(double value) => plot.Left + (float)xScale.Fraction(value) * plot.Width;
        float Y(double value) => plot.Bottom - (float)yScale.Fraction(value) * plot.Height;

        if (_model.Gridlines)
        {
            foreach (var (_, tick) in yLabels)
                frame.Line(plot.Left, Y(tick), plot.Right, Y(tick), frame.Grid, 0.75f);
            foreach (var (_, tick) in xLabels)
                frame.Line(X(tick), plot.Top, X(tick), plot.Bottom, frame.Grid, 0.75f);
        }

        frame.Line(plot.Left, plot.Bottom, plot.Right, plot.Bottom, frame.Axis, 1);

        var radius = _model.MarkerSize / 2;
        for (var s = 0; s < _model.Series.Count; s++)
        {
            foreach (var (x, y) in _model.Series[s].Points)
            {
                if (x < xScale.Min || x > xScale.Max || y < yScale.Min || y > yScale.Max)
                    continue;

                frame.Dot(X(x), Y(y), radius, colors[s]);
            }
        }

        var context = frame.Context;
        foreach (var (label, tick) in yLabels)
            label.DrawRightAligned(plot.Left - ChartFrame.Gap, Y(tick) - label.Height / 2, context);
        foreach (var (label, tick) in xLabels)
            label.DrawCentered(X(tick), plot.Bottom + ChartFrame.Gap, context);

        if (yTitle is not null)
            frame.DrawUpright(yTitle, box.Left + yTitle.Height / 2, plot.Top + plot.Height / 2);
        xTitle?.DrawCentered(plot.Left + plot.Width / 2, box.Bottom - xTitle.Height, context);
    }
}
