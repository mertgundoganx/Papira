using Papira.Elements;

namespace Papira.Charts;

/// <summary>
/// Bar, line and area charts: values over categories. Upright charts have the categories along the
/// bottom and the values up the left; horizontal bar charts the other way round. Everything is worked
/// out in two coordinates — where a category is along its axis and where a value is along the other —
/// and only turned into x and y at the end, so the two orientations share their code.
/// </summary>
internal sealed class CategoryChart(ChartFrame frame)
{
    private const float BarGap = 1.5f;
    private const float MaxBarWidth = 24;
    private const float MaxStackedBarWidth = 36;
    private const float LineWidth = 1.75f;
    private const float Sine45 = 0.70710677f;

    /// <summary>Past this many categories the labels are not all measured: they are turned and thinned out at once.</summary>
    private const int MeasuredCategories = 500;

    private readonly ChartModel _model = frame.Model;
    private readonly List<Box> _dataLabels = [];

    /// <summary>The bars drawn, kept for their labels, which are written after everything else so that no mark covers them.</summary>
    private readonly List<(Box Rect, int Series, int Category, bool Forward)> _labelledBars = [];

    private bool _horizontal;
    private bool _atEdges;
    private int _count;
    private Color[] _colors = [];

    // Per series and category: the span of a bar along the value axis, starting at the end nearer zero;
    // the value a line or the top of an area passes through; and the bottom of an area.
    private (double Start, double End, double Value)?[][] _bars = [];
    private double?[][] _tops = [];
    private double?[][] _bottoms = [];
    private double?[][] _shown = [];
    private int[] _outerPositive = [];
    private int[] _outerNegative = [];

    private ChartScale _scale = null!;
    private Box _plot;
    private ChartLabel? _valueTitle;
    private ChartLabel? _categoryTitle;
    private readonly List<(ChartLabel Label, double Tick)> _ticks = [];
    private readonly List<(ChartLabel Label, int Index)> _categoryLabels = [];
    private bool _rotated;
    private float _categoryLabelOffset;

    private bool IsPercent => _model.Stack == StackMode.Percent;

    private bool IsStacked => _model.Stack != StackMode.None;

    private bool IsBarSeries(ChartSeries series) => _model.Kind == ChartKind.Bar && !series.AsLine;

    public void Draw()
    {
        Prepare();

        var entries = new List<LegendEntry>(_model.Series.Count);
        for (var s = 0; s < _model.Series.Count; s++)
        {
            var series = _model.Series[s];
            var key = _model.Kind == ChartKind.Line || series.AsLine ? LegendKey.Line : LegendKey.Swatch;
            entries.Add(new LegendEntry(series.Name, _colors[s], key));
        }

        var box = frame.DrawFrame(entries, _model.Series.Count > 1 ? LegendPosition.Bottom : LegendPosition.None);
        if (box.Width < 10 || box.Height < 10)
            return;

        if (_horizontal)
            LayOutHorizontal(box);
        else
            LayOutUpright(box);

        if (_plot.Width < 1 || _plot.Height < 1)
            return;

        DrawGrid();
        DrawBars();
        DrawAreas();
        DrawLines();
        DrawBaseline();
        DrawAxisLabels(box);
        if (_model.DataLabels)
            DrawDataLabels();
    }

    // ---- Data ------------------------------------------------------------------------------------

    private void Prepare()
    {
        _horizontal = _model.Kind == ChartKind.Bar && _model.Horizontal;
        _atEdges = _model.Kind is ChartKind.Line or ChartKind.Area;

        var seriesCount = _model.Series.Count;
        _count = _model.Categories.Count;
        foreach (var series in _model.Series)
            _count = Math.Max(_count, series.Values.Length);

        _colors = new Color[seriesCount];
        _bars = new (double, double, double)?[seriesCount][];
        _tops = new double?[seriesCount][];
        _bottoms = new double?[seriesCount][];
        _shown = new double?[seriesCount][];
        for (var s = 0; s < seriesCount; s++)
        {
            _colors[s] = _model.ColorOf(s, _model.Series[s].Color);
            _bars[s] = new (double, double, double)?[_count];
            _tops[s] = new double?[_count];
            _bottoms[s] = new double?[_count];
            _shown[s] = new double?[_count];
        }

        _outerPositive = new int[_count];
        _outerNegative = new int[_count];

        for (var i = 0; i < _count; i++)
        {
            // A share of a category is its value over the sum of the sizes of all values of the category,
            // so that the positive shares stack up and the negative ones down, together making a whole.
            double total = 0;
            for (var s = 0; s < seriesCount; s++)
            {
                if (IsStacked && (IsBarSeries(_model.Series[s]) || _model.Kind == ChartKind.Area))
                    total += Math.Abs(ValueAt(s, i) ?? 0);
            }

            double positive = 0, negative = 0;
            _outerPositive[i] = _outerNegative[i] = -1;
            for (var s = 0; s < seriesCount; s++)
            {
                var series = _model.Series[s];
                var value = ValueAt(s, i);
                var stacks = IsStacked && (IsBarSeries(series) || _model.Kind == ChartKind.Area);
                var share = value is { } v && stacks && IsPercent ? (total > 0 ? v / total : 0) : value;
                _shown[s][i] = share;

                if (IsBarSeries(series))
                {
                    if (share is not { } amount)
                        continue;

                    if (!IsStacked)
                    {
                        _bars[s][i] = (0, amount, amount);
                    }
                    else if (amount >= 0)
                    {
                        _bars[s][i] = (positive, positive + amount, amount);
                        positive += amount;
                        if (amount > 0)
                            _outerPositive[i] = s;
                    }
                    else
                    {
                        _bars[s][i] = (negative, negative + amount, amount);
                        negative += amount;
                        _outerNegative[i] = s;
                    }
                }
                else if (_model.Kind == ChartKind.Area && IsStacked)
                {
                    // Stacked areas count a missing value as nothing, so that the layers above stay joined.
                    var amount = share ?? 0;
                    _bottoms[s][i] = positive;
                    positive += amount;
                    _tops[s][i] = positive;
                }
                else
                {
                    _tops[s][i] = share;
                    _bottoms[s][i] = share is null ? null : 0;
                }
            }
        }
    }

    private double? ValueAt(int series, int category)
    {
        var values = _model.Series[series].Values;
        return category < values.Length ? values[category] : null;
    }

    /// <summary>The range of everything drawn, with zero in it where the bars or areas stand on zero.</summary>
    private (double Low, double High) Extent()
    {
        double low = double.PositiveInfinity, high = double.NegativeInfinity;
        for (var s = 0; s < _model.Series.Count; s++)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_bars[s][i] is { } bar)
                    Include(bar.Start, bar.End);
                if (_tops[s][i] is { } top)
                    Include(top, top);
                if (_bottoms[s][i] is { } bottom && _model.Kind == ChartKind.Area)
                    Include(bottom, bottom);
            }
        }

        if (double.IsInfinity(low))
            return (0, 0);

        // Bars and areas are measured from zero, so zero is on their axis. Lines are about change, and
        // are given zero only when the data reaches at least halfway down to it anyway.
        var fromZero = _model.Kind != ChartKind.Line || (low > 0 ? low <= high / 2 : high < 0 && high >= low / 2);
        if (fromZero)
            Include(0, 0);

        // Labels written beyond the ends of bars and above points need room inside the plot, so the axis
        // reaches a little further than the data before it is rounded out to a tick.
        if (_model.DataLabels && !IsStacked)
        {
            var room = (high - low) * 0.08;
            if (high > 0)
                high += room;
            if (low < 0)
                low -= room;
        }

        return (low, high);

        void Include(double a, double b)
        {
            low = Math.Min(low, Math.Min(a, b));
            high = Math.Max(high, Math.Max(a, b));
        }
    }

    // ---- Layout ----------------------------------------------------------------------------------

    private ChartScale Scale(double low, double high, int count)
    {
        var (min, max) = IsPercent && _model.ValueMin is null && _model.ValueMax is null && low >= 0
            ? ((double?)0, (double?)1)
            : (_model.ValueMin, _model.ValueMax);
        return ChartScale.Create(low, high, count, min, max);
    }

    private string TickText(double tick) =>
        IsPercent ? frame.FormatPercent(tick) : frame.FormatTick(tick, _scale, _model.ValueFormat);

    private void MakeTicks()
    {
        _ticks.Clear();
        foreach (var tick in _scale.Ticks)
            _ticks.Add((frame.Text.Label(TickText(tick), frame.LabelStyle), tick));
    }

    /// <summary>Categories along the bottom, values up the left.</summary>
    private void LayOutUpright(Box box)
    {
        var lineHeight = frame.LineHeight;
        var (low, high) = Extent();

        float left = box.Left, bottom = box.Bottom;
        if (_model.ValueAxisTitle is { Length: > 0 } valueTitle)
        {
            _valueTitle = frame.Text.FitLine(valueTitle, frame.LabelStyle, box.Height);
            if (_valueTitle is not null)
                left += _valueTitle.Height + ChartFrame.Gap;
        }

        if (_model.CategoryAxisTitle is { Length: > 0 } categoryTitle)
        {
            _categoryTitle = frame.Text.FitLine(categoryTitle, frame.LabelStyle, box.Width);
            if (_categoryTitle is not null)
                bottom -= _categoryTitle.Height + ChartFrame.Gap;
        }

        // The top tick is written centred on the top of the plot; half a line above it is kept for it.
        var top = box.Top + lineHeight / 2;
        _categoryLabelOffset = Math.Max(ChartFrame.Gap, lineHeight * 0.6f);
        var band = lineHeight + _categoryLabelOffset;

        // The ticks depend on the height of the plot, the plot on the labels of the categories below it,
        // and those on the width the ticks leave. A few rounds settle all three.
        for (var round = 0; round < 3; round++)
        {
            var height = bottom - band - top;
            _scale = Scale(low, high, (int)(height / (lineHeight * 2.8f)));
            MakeTicks();

            var tickWidth = _ticks.Count == 0 ? 0 : _ticks.Max(tick => tick.Label.Width);
            var plotLeft = left + tickWidth + ChartFrame.Gap;
            var plotRight = box.Right - RightInset(box);
            _plot = new Box(plotLeft, top, Math.Max(plotLeft + 1, plotRight), bottom - band);

            var labels = LayOutCategoriesBelow(box, (bottom - top) * 0.4f);
            var next = labels + (labels > 0 ? _categoryLabelOffset : 0);
            if (Math.Abs(next - band) < 0.5f)
                break;

            band = next;
        }

        _plot = _plot with { Bottom = Math.Max(_plot.Top + 1, bottom - band) };
    }

    /// <summary>
    /// Room on the right of an upright chart: lines end at the edge of the plot, and the name of the last
    /// category is written centred under that end.
    /// </summary>
    private float RightInset(Box box)
    {
        if (!_atEdges || _count < 2 || _count > MeasuredCategories)
            return 3;

        var last = frame.Text.Label(CategoryName(_count - 1), frame.LabelStyle, TextAlignment.Center);
        return Math.Max(3, Math.Min(last.Width / 2, box.Width * 0.15f));
    }

    /// <summary>Categories down the left, values along the bottom.</summary>
    private void LayOutHorizontal(Box box)
    {
        var lineHeight = frame.LineHeight;
        var (low, high) = Extent();

        float left = box.Left, bottom = box.Bottom;
        if (_model.ValueAxisTitle is { Length: > 0 } valueTitle)
        {
            _valueTitle = frame.Text.FitLine(valueTitle, frame.LabelStyle, box.Width);
            if (_valueTitle is not null)
                bottom -= _valueTitle.Height + ChartFrame.Gap;
        }

        if (_model.CategoryAxisTitle is { Length: > 0 } categoryTitle)
        {
            _categoryTitle = frame.Text.FitLine(categoryTitle, frame.LabelStyle, box.Height);
            if (_categoryTitle is not null)
                left += _categoryTitle.Height + ChartFrame.Gap;
        }

        bottom -= lineHeight + ChartFrame.Gap;
        var top = box.Top;
        var slot = (bottom - top) / Math.Max(1, _count);

        // Names longer than three tenths of the chart break into as many lines as a bar's slot has room
        // for, and end in an ellipsis past that. Where the slots are thinner than a line, only every so
        // many categories is named.
        var maxLines = Math.Clamp((int)(slot / lineHeight), 1, 3);
        var every = slot < lineHeight * 1.05f ? (int)Math.Ceiling(lineHeight * 1.1f / slot) : 1;
        var budget = Math.Max(20, box.Width * 0.3f);
        float labelWidth = 0;
        _categoryLabels.Clear();
        for (var i = 0; i < _count; i += every)
        {
            if (frame.Text.Fit(CategoryName(i), frame.LabelStyle, budget, maxLines, TextAlignment.Right) is { } label)
            {
                _categoryLabels.Add((label, i));
                labelWidth = Math.Max(labelWidth, label.Width);
            }
        }

        var plotLeft = left + labelWidth + (labelWidth > 0 ? ChartFrame.Gap * 1.5f : 0);
        var right = box.Right;

        // The number of ticks follows from how wide their labels are, which follows from the ticks.
        var widest = Math.Max(
            frame.Text.Label(frame.Format(low), frame.LabelStyle).Width,
            frame.Text.Label(frame.Format(high), frame.LabelStyle).Width);
        for (var round = 0; round < 2; round++)
        {
            var width = right - plotLeft;
            _scale = Scale(low, high, (int)(width / (widest + frame.LabelSize * 3)));
            MakeTicks();
            widest = _ticks.Count == 0 ? widest : _ticks.Max(tick => tick.Label.Width);
            var inset = _ticks.Count == 0 ? 3 : Math.Max(3, _ticks[^1].Label.Width / 2);
            right = box.Right - inset;
        }

        _plot = new Box(plotLeft, top, Math.Max(plotLeft + 1, right), Math.Max(top + 1, bottom));
    }

    private string CategoryName(int index) =>
        index < _model.Categories.Count ? _model.Categories[index] : string.Empty;

    /// <summary>
    /// Lays out the names of the categories under an upright plot and returns how tall they are. They are
    /// written level when they fit side by side; broken into two lines where the words fit the slot;
    /// thinned out along a line chart; and otherwise turned at 45° and thinned out until they do not touch.
    /// </summary>
    private float LayOutCategoriesBelow(Box box, float maxHeight)
    {
        _categoryLabels.Clear();
        _rotated = false;
        if (_count == 0)
            return 0;

        var style = frame.LabelStyle;
        var lineHeight = frame.LineHeight;
        var spacing = _atEdges ? (_count > 1 ? _plot.Width / (_count - 1) : _plot.Width) : _plot.Width / _count;

        if (_count <= MeasuredCategories)
        {
            var natural = new ChartLabel[_count];
            float widest = 0, tallest = 0;
            for (var i = 0; i < _count; i++)
            {
                natural[i] = frame.Text.Label(CategoryName(i), style, TextAlignment.Center);
                widest = Math.Max(widest, natural[i].Width);
                tallest = Math.Max(tallest, natural[i].Height);
            }

            if (widest <= spacing - 4 && tallest <= maxHeight)
            {
                for (var i = 0; i < _count; i++)
                    _categoryLabels.Add((natural[i], i));
                return tallest;
            }

            if (!_atEdges && spacing >= frame.LabelSize * 3 && WordsFit(spacing - 4))
            {
                var height = 0f;
                for (var i = 0; i < _count; i++)
                {
                    if (frame.Text.Fit(CategoryName(i), style, spacing - 4, 2, TextAlignment.Center) is { } label)
                    {
                        _categoryLabels.Add((label, i));
                        height = Math.Max(height, label.Height);
                    }
                }

                return height;
            }

            if (_atEdges)
            {
                // Along a line, every so many points are named, level, and the rest left to the eye.
                var cap = Math.Min(widest, _plot.Width / 3);
                var every = Math.Max(1, (int)Math.Ceiling((cap + frame.LabelSize) / spacing));
                var height = 0f;
                for (var i = 0; i < _count; i += every)
                {
                    if (frame.Text.FitLine(CategoryName(i), style, cap + 0.5f, TextAlignment.Center) is { } label)
                    {
                        _categoryLabels.Add((label, i));
                        height = Math.Max(height, label.Height);
                    }
                }

                return height;
            }
        }

        // Turned labels stand a line's height apart across their slant; a longer name is cut short, and
        // none may reach past the left edge of the chart.
        _rotated = true;
        var step = Math.Max(1, (int)Math.Ceiling(lineHeight * 1.5f / spacing));
        var maxLength = Math.Max(lineHeight, Math.Min(maxHeight / Sine45 - lineHeight, box.Width * 0.4f));
        var tallestTurned = 0f;
        for (var i = 0; i < _count; i += step)
        {
            var room = Math.Min(maxLength, (CategoryPosition(i) - box.Left) / Sine45 - lineHeight);
            if (frame.Text.FitLine(CategoryName(i), style, room, TextAlignment.Right) is { } label)
            {
                _categoryLabels.Add((label, i));
                tallestTurned = Math.Max(tallestTurned, (label.Width + label.Height) * Sine45);
            }
        }

        return tallestTurned;
    }

    /// <summary>Whether every word of every category name fits the width, so that breaking lines never splits a word.</summary>
    private bool WordsFit(float width)
    {
        if (_count > 100)
            return false;

        for (var i = 0; i < _count; i++)
        {
            foreach (var word in CategoryName(i).Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (frame.Text.Label(word, frame.LabelStyle).Width > width)
                    return false;
            }
        }

        return true;
    }

    // ---- Coordinates -----------------------------------------------------------------------------

    /// <summary>Where a category sits along the category axis.</summary>
    private float CategoryPosition(int index)
    {
        if (_horizontal)
            return _plot.Top + (index + 0.5f) * _plot.Height / Math.Max(1, _count);

        if (!_atEdges)
            return _plot.Left + (index + 0.5f) * _plot.Width / Math.Max(1, _count);

        return _count > 1 ? _plot.Left + index * _plot.Width / (_count - 1) : _plot.Left + _plot.Width / 2;
    }

    /// <summary>Where a value sits along the value axis.</summary>
    private float ValuePosition(double value)
    {
        var fraction = (float)_scale.Fraction(value);
        return _horizontal ? _plot.Left + fraction * _plot.Width : _plot.Bottom - fraction * _plot.Height;
    }

    private double Clamp(double value) => Math.Clamp(value, _scale.Min, _scale.Max);

    /// <summary>Turns a position along the category axis and one along the value axis into x and y.</summary>
    private (float X, float Y) Point(float category, float value) => _horizontal ? (value, category) : (category, value);

    // ---- Drawing ---------------------------------------------------------------------------------

    private void DrawGrid()
    {
        if (!_model.Gridlines)
            return;

        foreach (var (_, tick) in _ticks)
        {
            var at = ValuePosition(tick);
            if (_horizontal)
                frame.Line(at, _plot.Top, at, _plot.Bottom, frame.Grid, 0.75f);
            else
                frame.Line(_plot.Left, at, _plot.Right, at, frame.Grid, 0.75f);
        }
    }

    /// <summary>The line the bars stand on: zero, or the end of the axis nearest it.</summary>
    private void DrawBaseline()
    {
        var at = ValuePosition(Clamp(0));
        if (_horizontal)
            frame.Line(at, _plot.Top, at, _plot.Bottom, frame.Axis, 1);
        else
            frame.Line(_plot.Left, at, _plot.Right, at, frame.Axis, 1);
    }

    private void DrawBars()
    {
        var barSeries = new List<int>();
        for (var s = 0; s < _model.Series.Count; s++)
        {
            if (IsBarSeries(_model.Series[s]))
                barSeries.Add(s);
        }

        if (barSeries.Count == 0 || _count == 0)
            return;

        var slot = (_horizontal ? _plot.Height : _plot.Width) / _count;
        var lanes = IsStacked ? 1 : barSeries.Count;
        var gap = BarGap;
        float width;
        if (IsStacked)
        {
            width = Math.Min(slot * 0.6f, MaxStackedBarWidth);
        }
        else
        {
            var group = slot * (lanes == 1 ? 0.6f : 0.75f);
            width = (group - gap * (lanes - 1)) / lanes;
            if (width < 3)
            {
                gap = 0;
                width = group / lanes;
            }

            width = Math.Min(width, MaxBarWidth);
        }

        var groupWidth = lanes * width + (lanes - 1) * gap;
        var radius = Math.Min(2.5f, width * 0.25f);

        for (var i = 0; i < _count; i++)
        {
            var center = CategoryPosition(i);
            for (var lane = 0; lane < barSeries.Count; lane++)
            {
                var s = barSeries[lane];
                if (_bars[s][i] is not { } bar)
                    continue;

                var offset = IsStacked ? -width / 2 : -groupWidth / 2 + lane * (width + gap);
                var from = ValuePosition(Clamp(bar.Start));
                var to = ValuePosition(Clamp(bar.End));
                if (Math.Abs(to - from) < 0.01f)
                    continue;

                // Segments of a stack are kept apart by a thin gap on the side nearer the baseline.
                if (IsStacked && bar.Start != 0)
                    from += Math.Sign(to - from) * Math.Min(BarGap / 2 + 0.25f, Math.Abs(to - from) / 2);

                var outer = !IsStacked || s == (bar.Value >= 0 ? _outerPositive[i] : _outerNegative[i]);
                var growsForward = to > from;
                var end = !outer ? BarEnd.None : _horizontal
                    ? (growsForward ? BarEnd.Right : BarEnd.Left)
                    : (growsForward ? BarEnd.Bottom : BarEnd.Top);

                var lo = Math.Min(from, to);
                var length = Math.Abs(to - from);
                Box rect;
                if (_horizontal)
                {
                    rect = new Box(lo, center + offset, lo + length, center + offset + width);
                    frame.Bar(lo, center + offset, length, width, end, radius, _colors[s]);
                }
                else
                {
                    rect = new Box(center + offset, lo, center + offset + width, lo + length);
                    frame.Bar(center + offset, lo, width, length, end, radius, _colors[s]);
                }

                if (_model.DataLabels)
                    _labelledBars.Add((rect, s, i, growsForward));
            }
        }
    }

    private void DrawAreas()
    {
        if (_model.Kind != ChartKind.Area)
            return;

        BeginPlotClip();
        var opacity = IsStacked ? 0.35f : 0.15f;
        for (var s = 0; s < _model.Series.Count; s++)
        {
            foreach (var run in Runs(s))
            {
                var tops = Points(s, run, _tops);
                var bottoms = IsStacked ? Points(s, run, _bottoms) : null;
                var baseline = ValuePosition(Clamp(0));

                frame.Canvas.BeginOpacityGroup(opacity);
                frame.Canvas.BeginPath(_colors[s], null, 0);
                MoveTo(tops[0]);
                Trace(tops, forward: true);
                if (bottoms is null)
                {
                    LineTo((tops[^1].Category, baseline));
                    LineTo((tops[0].Category, baseline));
                }
                else
                {
                    LineTo(bottoms[^1]);
                    Trace(bottoms, forward: false);
                }

                frame.Canvas.ClosePath();
                frame.Canvas.EndPath(true, false);
                frame.Canvas.EndGroup();
            }
        }

        frame.Canvas.EndGroup();
    }

    private void DrawLines()
    {
        var lines = new List<int>();
        for (var s = 0; s < _model.Series.Count; s++)
        {
            if (!IsBarSeries(_model.Series[s]))
                lines.Add(s);
        }

        if (lines.Count == 0)
            return;

        BeginPlotClip();
        frame.RoundLines();
        foreach (var s in lines)
        {
            foreach (var run in Runs(s))
            {
                var points = Points(s, run, _tops);
                if (points.Length < 2)
                    continue;

                frame.Canvas.BeginPath(null, _colors[s], LineWidth);
                MoveTo(points[0]);
                Trace(points, forward: true);
                frame.Canvas.EndPath(false, true);
            }
        }

        frame.Canvas.EndGroup();

        // Markers on request; and a value standing alone between two gaps is marked anyway, since a line
        // through one point draws nothing.
        var radius = Math.Max(2.5f, frame.LabelSize * 0.32f);
        foreach (var s in lines)
        {
            foreach (var run in Runs(s))
            {
                if (!(_model.Markers && _model.Kind == ChartKind.Line) && run.Count > 1)
                    continue;

                foreach (var point in Points(s, run, _tops))
                {
                    var (x, y) = Point(point.Category, point.Value);
                    if (Inside(x, y))
                        frame.Dot(x, y, radius, _colors[s]);
                }
            }
        }
    }

    private bool Inside(float x, float y) =>
        x >= _plot.Left - 0.5f && x <= _plot.Right + 0.5f && y >= _plot.Top - 0.5f && y <= _plot.Bottom + 0.5f;

    /// <summary>Cuts what is drawn next to the plot, with room for the width of a line, so that values outside a fixed range do not spill over.</summary>
    private void BeginPlotClip()
    {
        var canvas = frame.Canvas;
        canvas.BeginGroup();
        float pad = LineWidth, left = _plot.Left - pad, top = _plot.Top - pad, right = _plot.Right + pad, bottom = _plot.Bottom + pad;
        canvas.MoveTo(left, top);
        canvas.LineTo(right, top);
        canvas.LineTo(right, bottom);
        canvas.LineTo(left, bottom);
        canvas.ClosePath();
        canvas.ClipPath(false);
    }

    /// <summary>The stretches of a series between missing values, as (first category, count).</summary>
    private IEnumerable<(int Start, int Count)> Runs(int series)
    {
        var values = _tops[series];
        var start = -1;
        for (var i = 0; i <= _count; i++)
        {
            var present = i < _count && values[i] is not null;
            if (present && start < 0)
            {
                start = i;
            }
            else if (!present && start >= 0)
            {
                yield return (start, i - start);
                start = -1;
            }
        }
    }

    private (float Category, float Value)[] Points(int series, (int Start, int Count) run, double?[][] source)
    {
        var points = new (float, float)[run.Count];
        for (var k = 0; k < run.Count; k++)
        {
            var i = run.Start + k;
            points[k] = (CategoryPosition(i), ValuePosition(source[series][i] ?? 0));
        }

        return points;
    }

    private void MoveTo((float Category, float Value) point)
    {
        var (x, y) = Point(point.Category, point.Value);
        frame.Canvas.MoveTo(x, y);
    }

    private void LineTo((float Category, float Value) point)
    {
        var (x, y) = Point(point.Category, point.Value);
        frame.Canvas.LineTo(x, y);
    }

    /// <summary>
    /// Continues the path through the points, from the first to the last or back. A smooth line is a
    /// monotone cubic (Fritsch and Carlson): between two points it never rises above the higher or falls
    /// below the lower, so it shows no peak the data does not have.
    /// </summary>
    private void Trace((float Category, float Value)[] points, bool forward)
    {
        var count = points.Length;
        if (!_model.Smooth || count < 3)
        {
            for (var k = 1; k < count; k++)
                LineTo(points[forward ? k : count - 1 - k]);
            return;
        }

        var tangents = MonotoneTangents(points);
        for (var k = 1; k < count; k++)
        {
            var (a, b) = forward ? (k - 1, k) : (count - k, count - 1 - k);
            var h = (points[b].Category - points[a].Category) / 3;
            var c1 = (points[a].Category + h, points[a].Value + tangents[a] * h);
            var c2 = (points[b].Category - h, points[b].Value - tangents[b] * h);
            var (x1, y1) = Point(c1.Item1, c1.Item2);
            var (x2, y2) = Point(c2.Item1, c2.Item2);
            var (x3, y3) = Point(points[b].Category, points[b].Value);
            frame.Canvas.CurveTo(x1, y1, x2, y2, x3, y3);
        }
    }

    private static float[] MonotoneTangents((float Category, float Value)[] points)
    {
        var count = points.Length;
        var secants = new float[count - 1];
        for (var k = 0; k < count - 1; k++)
        {
            var dx = points[k + 1].Category - points[k].Category;
            secants[k] = Math.Abs(dx) < 1e-6f ? 0 : (points[k + 1].Value - points[k].Value) / dx;
        }

        var tangents = new float[count];
        tangents[0] = secants[0];
        tangents[count - 1] = secants[count - 2];
        for (var k = 1; k < count - 1; k++)
            tangents[k] = secants[k - 1] * secants[k] <= 0 ? 0 : (secants[k - 1] + secants[k]) / 2;

        for (var k = 0; k < count - 1; k++)
        {
            if (secants[k] == 0)
            {
                tangents[k] = tangents[k + 1] = 0;
                continue;
            }

            var a = tangents[k] / secants[k];
            var b = tangents[k + 1] / secants[k];
            var length = a * a + b * b;
            if (length > 9)
            {
                var t = 3 / MathF.Sqrt(length);
                tangents[k] = t * a * secants[k];
                tangents[k + 1] = t * b * secants[k];
            }
        }

        return tangents;
    }

    // ---- Labels ----------------------------------------------------------------------------------

    private void DrawAxisLabels(Box box)
    {
        var context = frame.Context;
        foreach (var (label, tick) in _ticks)
        {
            var at = ValuePosition(tick);
            if (_horizontal)
                label.DrawCentered(at, _plot.Bottom + ChartFrame.Gap, context);
            else
                label.DrawRightAligned(_plot.Left - ChartFrame.Gap, at - label.Height / 2, context);
        }

        foreach (var (label, index) in _categoryLabels)
        {
            var at = CategoryPosition(index);
            if (_horizontal)
            {
                label.DrawRightAligned(_plot.Left - ChartFrame.Gap * 1.5f, at - label.Height / 2, context);
            }
            else if (!_rotated)
            {
                label.DrawCentered(at, _plot.Bottom + _categoryLabelOffset, context);
            }
            else
            {
                // Turned a quarter of the way up, the name ends just below its category.
                var canvas = frame.Canvas;
                canvas.PushTransform();
                canvas.Translate(at, _plot.Bottom + _categoryLabelOffset * 0.6f + label.Height * Sine45 / 2);
                canvas.Rotate(-45);
                label.DrawAligned(-label.Width - 1, -label.Height / 2, context);
                canvas.PopTransform();
            }
        }

        if (_valueTitle is { } valueTitle)
        {
            if (_horizontal)
                valueTitle.DrawCentered(_plot.Left + _plot.Width / 2, box.Bottom - valueTitle.Height, context);
            else
                frame.DrawUpright(valueTitle, box.Left + valueTitle.Height / 2, _plot.Top + _plot.Height / 2);
        }

        if (_categoryTitle is { } categoryTitle)
        {
            if (_horizontal)
                frame.DrawUpright(categoryTitle, box.Left + categoryTitle.Height / 2, _plot.Top + _plot.Height / 2);
            else
                categoryTitle.DrawCentered(_plot.Left + _plot.Width / 2, box.Bottom - categoryTitle.Height, context);
        }
    }

    private string ValueText(int series, int category)
    {
        var value = _shown[series][category] ?? 0;
        var stacks = IsBarSeries(_model.Series[series]) || _model.Kind == ChartKind.Area;
        return IsPercent && stacks ? frame.FormatPercent(value) : frame.Format(value);
    }

    /// <summary>
    /// Writes values beside their marks: at the end of a bar, inside a segment of a stack, above a point.
    /// A label goes only where it fits whole and touches no other; the axis still carries the rest.
    /// </summary>
    private void DrawDataLabels()
    {
        var style = frame.DataLabelStyle;
        var context = frame.Context;
        // Labels may stand a little beyond the plot, but not over the title, the legend or the category names.
        var bounds = new Box(0, _plot.Top - frame.LineHeight / 2, frame.Size.Width, _plot.Bottom + frame.LineHeight / 2);

        foreach (var (rect, s, i, forward) in _labelledBars)
        {
            var label = frame.Text.Label(ValueText(s, i), style);
            float w = label.Width, h = label.Height;
            Box place;
            var inside = false;

            if (IsStacked)
            {
                // Within its segment, or not at all.
                place = new Box(rect.Left + (rect.Width - w) / 2, rect.Top + (rect.Height - h) / 2, 0, 0);
                place = place with { Right = place.Left + w, Bottom = place.Top + h };
                if (w + 4 > rect.Width || h + 2 > rect.Height)
                    continue;

                inside = true;
            }
            else if (_horizontal)
            {
                var y = rect.Top + (rect.Height - h) / 2;
                var x = forward ? rect.Right + 3 : rect.Left - 3 - w;
                place = new Box(x, y, x + w, y + h);
                if (place.Right > _plot.Right + 2 || place.Left < _plot.Left - 2)
                {
                    x = forward ? rect.Right - 3 - w : rect.Left + 3;
                    place = new Box(x, y, x + w, y + h);
                    inside = true;
                    if (w + 6 > rect.Width || h > rect.Height)
                        continue;
                }
            }
            else
            {
                var x = rect.Left + (rect.Width - w) / 2;
                var y = forward ? rect.Bottom + 2 : rect.Top - 2 - h;
                place = new Box(x, y, x + w, y + h);
                if (place.Top < _plot.Top - frame.LineHeight / 2 || place.Bottom > _plot.Bottom + frame.LineHeight / 2)
                {
                    y = forward ? rect.Bottom - 2 - h : rect.Top + 2;
                    place = new Box(x, y, x + w, y + h);
                    inside = true;
                    if (h + 4 > rect.Height || w > rect.Width + 2)
                        continue;
                }
            }

            if (!Free(place, bounds))
                continue;

            var drawn = inside
                ? frame.Text.Label(label.Text, style.FontColor(ChartFrame.TextOn(_colors[s])))
                : label;
            drawn.DrawAligned(place.Left, place.Top, context);
            _dataLabels.Add(place);
        }

        for (var s = 0; s < _model.Series.Count; s++)
        {
            if (IsBarSeries(_model.Series[s]))
                continue;

            for (var i = 0; i < _count; i++)
            {
                if (_tops[s][i] is not { } top || top < _scale.Min || top > _scale.Max)
                    continue;

                var (x, y) = Point(CategoryPosition(i), ValuePosition(top));
                var label = frame.Text.Label(ValueText(s, i), style);
                var above = (_shown[s][i] ?? 0) >= 0;
                var lift = _model.Markers ? frame.LabelSize * 0.45f : 2;
                var place = _horizontal
                    ? new Box(x + lift + 2, y - label.Height / 2, x + lift + 2 + label.Width, y + label.Height / 2)
                    : above
                        ? new Box(x - label.Width / 2, y - lift - 2 - label.Height, x + label.Width / 2, y - lift - 2)
                        : new Box(x - label.Width / 2, y + lift + 2, x + label.Width / 2, y + lift + 2 + label.Height);

                if (!Free(place, bounds))
                    continue;

                label.DrawAligned(place.Left, place.Top, context);
                _dataLabels.Add(place);
            }
        }
    }

    /// <summary>Whether a label placed there stays within its bounds and clear of the labels already written.</summary>
    private bool Free(in Box place, in Box bounds)
    {
        if (place.Left < bounds.Left || place.Right > bounds.Right || place.Top < bounds.Top || place.Bottom > bounds.Bottom)
            return false;

        // Labels are placed category by category, so a collision can only be with one of the last few.
        for (var k = _dataLabels.Count - 1; k >= 0 && k >= _dataLabels.Count - 64; k--)
        {
            if (_dataLabels[k].Overlaps(place))
                return false;
        }

        return true;
    }
}
