using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>How wide the columns of a table are.</summary>
internal sealed partial class TableElement
{
    /// <summary>The left and the right edge of each column, from the left edge of the table.</summary>
    private float[] _left = [];

    private float[] _right = [];

    /// <summary>How wide the whole table is, its borders included.</summary>
    private float _width;

    private float _widthsFor = -1;

    // What each column needs at the narrowest and at the widest, the percentage of the table it asks for, and
    // whether it was given a width of its own: what a browser sizes the columns of a table from.
    private float[] _min = [];
    private float[] _max = [];
    private float[] _percent = [];
    private bool[] _fixed = [];
    private float _captionMin;
    private bool _constrained;

    private float[] _sizes = [];

    private void EnsureLayout(float width, LayoutContext context)
    {
        EnsureStructure();
        if (Math.Abs(_widthsFor - width) < Size.Epsilon)
            return;

        _widthsFor = width;
        var count = Columns.Count;
        if (!Css)
        {
            FluentWidths(width, context);
            Place(0, 0);
            _width = _right[^1];
            return;
        }

        EnsureConstraints(context);
        var (before, after, spacing) = HorizontalEdges();
        var edges = before + after + (spacing * (count + 1));

        // Measured in all the room there is, a table is as wide as its columns want to be: a table that was
        // told to fill its container fills nothing yet.
        var intrinsic = width >= ContentWidth.Unbounded / 2;
        var tableWidth = FixedLayout && Stretch && !intrinsic
            ? FixedWidths(width - edges) + edges
            : AutoWidths(width, edges, intrinsic);

        Place(before + spacing, spacing);
        _width = Math.Max(tableWidth, _right[^1] + spacing + after);
    }

    /// <summary>What stands before the first column and after the last: the border and padding of the table, or half the borders it shares.</summary>
    private (float Before, float After, float Spacing) HorizontalEdges()
    {
        if (Collapsed && !_anyBorder)
            return (0, 0, 0);

        if (Collapsed)
            return (_gridRows > 0 ? VerticalEdge(0, 0).Used / 2 : 0, _gridRows > 0 ? VerticalEdge(0, Columns.Count).Used / 2 : 0, 0);

        return (Border.Left.Used + PaddingLeft, Border.Right.Used + PaddingRight, HorizontalSpacing);
    }

    private void Place(float start, float spacing)
    {
        var x = start;
        for (var i = 0; i < _sizes.Length; i++)
        {
            _left[i] = x;
            x += _sizes[i];
            _right[i] = x;
            x += spacing;
        }
    }

    /// <summary>
    /// The columns of the fluent API: a width of their own, a share of what is left over, or as wide as what
    /// they hold — scaled down to the room there is where they would need more.
    /// </summary>
    private void FluentWidths(float width, LayoutContext context)
    {
        float constant = 0, relative = 0;
        foreach (var column in Columns)
        {
            if (column.Kind == TableColumnKind.Constant)
                constant += column.Value;
            else if (column.Kind == TableColumnKind.Relative)
                relative += column.Value;
        }

        var content = FluentContentWidths(width, context, out var contentTotal);
        var room = Math.Max(0, width - constant);

        // Columns as wide as what they hold take what they need; where that is more than there is, or
        // where the table was told to fill a width, they are scaled to what is left over.
        var scale = 1f;
        if (contentTotal > 0 && (contentTotal > room || (Stretch && relative == 0)))
            scale = room / contentTotal;

        var taken = constant + (contentTotal * scale);
        var perUnit = relative > 0 ? Math.Max(0, width - taken) / relative : 0;

        for (var i = 0; i < Columns.Count; i++)
        {
            _sizes[i] = Columns[i].Kind switch
            {
                TableColumnKind.Constant => Columns[i].Value,
                TableColumnKind.Relative => Columns[i].Value * perUnit,
                _ => content![i] * scale,
            };
        }
    }

    /// <summary>
    /// How wide each column would be were it given all the room it wanted: the widest its cells are when
    /// nothing wraps them. Only the columns that are measured that way are worked out.
    /// </summary>
    private float[]? FluentContentWidths(float width, LayoutContext context, out float total)
    {
        total = 0;
        if (!Columns.Exists(column => column.Kind == TableColumnKind.Content))
            return null;

        var widths = new float[Columns.Count];
        foreach (var section in (Section[])[_header!, _body!, _footer!])
        {
            foreach (var cell in section.Cells)
            {
                if (cell.ColumnSpan != 1 || Columns[cell.Column].Kind != TableColumnKind.Content)
                    continue;

                widths[cell.Column] = Math.Max(widths[cell.Column], ContentWidth.Max(cell.Cell, context));
            }
        }

        for (var i = 0; i < widths.Length; i++)
        {
            if (Columns[i].Kind != TableColumnKind.Content)
                continue;

            // A column is never asked to be wider than the table itself.
            widths[i] = Math.Min(widths[i], width);
            total += widths[i];
        }

        return widths;
    }

    // ---- the columns of markup ----

    /// <summary>
    /// What every column needs, from the cells in it: the narrowest each cell can be without breaking a word
    /// and the widest it is when nothing wraps it, a width a cell or a &lt;col&gt; asks for, and a percentage.
    /// Cells that span columns are settled after the others, those spanning fewer first, by sharing what they
    /// need among the columns they span.
    /// </summary>
    private void EnsureConstraints(LayoutContext context)
    {
        if (_constrained)
            return;

        _constrained = true;
        var count = Columns.Count;
        _min = new float[count];
        _max = new float[count];
        _percent = new float[count];
        _fixed = new bool[count];

        for (var i = 0; i < count; i++)
        {
            switch (Columns[i].Kind)
            {
                case TableColumnKind.Constant:
                    _fixed[i] = true;
                    _max[i] = Columns[i].Value;
                    break;
                case TableColumnKind.Percent:
                    _percent[i] = Columns[i].Value;
                    break;
            }
        }

        var spanning = new List<(int Column, int Span, float Min, float Max, float Percent)>();
        foreach (var section in (Section[])[_header!, _body!, _footer!])
        {
            for (var index = 0; index < section.Cells.Length; index++)
            {
                var placed = section.Cells[index];
                if (placed.Cell.Missing)
                    continue;

                var (min, max, fixedWidth, percent) = CellWidths(section, index, context);
                if (placed.ColumnSpan > 1)
                {
                    spanning.Add((placed.Column, placed.ColumnSpan, min, fixedWidth ?? max, percent));
                    continue;
                }

                var c = placed.Column;
                _min[c] = Math.Max(_min[c], min);
                _percent[c] = Math.Max(_percent[c], percent);

                // A width a cell asks for is what its column takes where there is room for it; what the cells
                // of a column without one would hold is then no longer asked for.
                if (fixedWidth is { } asked)
                {
                    _max[c] = _fixed[c] ? Math.Max(_max[c], asked) : asked;
                    _fixed[c] = true;
                }
                else if (!_fixed[c])
                {
                    _max[c] = Math.Max(_max[c], max);
                }
            }
        }

        spanning.Sort((a, b) => a.Span.CompareTo(b.Span));
        foreach (var (column, span, min, max, percent) in spanning)
            Spread(column, span, min, max, percent);

        // Percentages that add up to more than the whole table are cut back, the last columns first.
        float total = 0;
        for (var i = 0; i < count; i++)
        {
            _max[i] = Math.Max(_max[i], _min[i]);
            _percent[i] = Math.Clamp(_percent[i], 0, Math.Max(0, 100 - total));
            total += _percent[i];
        }

        _captionMin = Caption != null ? ContentWidth.Min(Caption, context) : 0;
    }

    /// <summary>
    /// The narrowest and the widest a cell is, with its padding and borders, the width it asks for and the
    /// percentage of the table it asks for.
    /// </summary>
    private static (float Min, float Max, float? Fixed, float Percent) CellWidths(Section section, int index, LayoutContext context)
    {
        var cell = section.Cells[index].Cell;
        var insets = Inset(section, index, 0) + Inset(section, index, 2);
        var min = Math.Max(ContentWidth.Min(cell.Child, context), cell.PaddingWidth);
        var max = Math.Max(ContentWidth.Max(cell.Child, context), min);

        float? fixedWidth = null;
        float percent = 0;
        if (cell.Width is { } width)
        {
            if (width.IsAbsolute)
                fixedWidth = Math.Max(min + insets, width.Points + (cell.BorderBox ? 0 : cell.PaddingWidth + insets));
            else if (width.Points == 0 && !width.OfViewport)
                percent = Math.Max(0, width.Percent);
        }

        return (min + insets, max + insets, fixedWidth, percent);
    }

    /// <summary>Shares what a cell spanning several columns needs among them, where they do not already give it that.</summary>
    private void Spread(int column, int span, float min, float max, float percent)
    {
        var inner = HorizontalSpacingUsed * (span - 1);

        if (percent > 0)
        {
            float taken = 0, open = 0;
            var openCount = 0;
            for (var c = column; c < column + span; c++)
            {
                taken += _percent[c];
                if (_percent[c] == 0)
                {
                    open += _max[c];
                    openCount++;
                }
            }

            // What the cell asks for beyond what its columns already ask for goes to those that ask for nothing,
            // in proportion to how wide they would be.
            if (percent > taken && openCount > 0)
            {
                for (var c = column; c < column + span; c++)
                {
                    if (_percent[c] == 0)
                        _percent[c] = (percent - taken) * (open > 0 ? _max[c] / open : 1f / openCount);
                }
            }
        }

        float mins = 0, maxes = 0;
        for (var c = column; c < column + span; c++)
        {
            mins += _min[c];
            maxes += _max[c];
        }

        if (min - inner > mins + Size.Epsilon)
        {
            Distribute(min - inner, column, span, percentBasis: null);
            for (var c = column; c < column + span; c++)
                _min[c] = Math.Max(_min[c], _sizes[c]);
        }

        if (max - inner > maxes + Size.Epsilon)
        {
            Distribute(max - inner, column, span, percentBasis: null);
            for (var c = column; c < column + span; c++)
                _max[c] = Math.Max(_max[c], _sizes[c]);
        }
    }

    private float HorizontalSpacingUsed => Collapsed ? 0 : HorizontalSpacing;

    /// <summary>
    /// The width of a table laid out by its content, and the widths of its columns. A table told how wide it
    /// is takes that width; one told nothing is as wide as its columns want to be where there is room for
    /// it, and as wide as there is room for otherwise — never narrower than its columns can be.
    /// </summary>
    private float AutoWidths(float available, float edges, bool intrinsic)
    {
        var count = Columns.Count;
        float min = 0, max = 0, percentTotal = 0, otherMax = 0, fromPercent = 0;
        for (var c = 0; c < count; c++)
        {
            min += _min[c];
            max += _max[c];
            if (_percent[c] > 0)
            {
                // A column that is to be a share of the table makes the table at least as wide as that
                // share needs to hold the column.
                fromPercent = Math.Max(fromPercent, _max[c] * 100 / _percent[c]);
                percentTotal += _percent[c];
            }
            else
            {
                otherMax += _max[c];
            }
        }

        var wanted = Math.Max(max, fromPercent);
        if (percentTotal > 0 && percentTotal < 100)
            wanted = Math.Max(wanted, otherMax * 100 / (100 - percentTotal));
        else if (percentTotal >= 100 && otherMax > 0 && !intrinsic)
            wanted = Math.Max(wanted, available - edges);

        var table = Stretch && !intrinsic
            ? Math.Max(available, min + edges)
            : Math.Max(Math.Min(available, wanted + edges), min + edges);

        table = Math.Max(table, _captionMin);
        Distribute(table - edges, 0, count, percentBasis: table - edges);
        return table;
    }

    /// <summary>
    /// Shares <paramref name="target"/> among the columns from <paramref name="first"/> on, as a browser does:
    /// every column gets what it needs at the narrowest, then the columns that are a share of the table grow
    /// towards it, then those with a width of their own towards it, then the rest towards their widest; what
    /// is left over after that goes to the columns that asked for nothing, or failing those to the others.
    /// </summary>
    private void Distribute(float target, int first, int count, float? percentBasis)
    {
        float minGuess = 0, percentGuess = 0, fixedGuess = 0, maxGuess = 0;
        float autoMax = 0, fixedMax = 0, percents = 0;
        int autoCount = 0, fixedCount = 0, percentCount = 0;

        for (var c = first; c < first + count; c++)
        {
            var min = _min[c];
            minGuess += min;
            if (_percent[c] > 0 && percentBasis is { } basis)
            {
                var share = Math.Max(min, _percent[c] * basis / 100);
                percentGuess += share;
                fixedGuess += share;
                maxGuess += share;
                percents += _percent[c];
                percentCount++;
            }
            else if (_fixed[c])
            {
                percentGuess += min;
                fixedGuess += _max[c];
                maxGuess += _max[c];
                fixedMax += _max[c];
                fixedCount++;
            }
            else
            {
                percentGuess += min;
                fixedGuess += min;
                maxGuess += _max[c];
                autoMax += _max[c];
                autoCount++;
            }
        }

        for (var c = first; c < first + count; c++)
        {
            var min = _min[c];
            var isPercent = _percent[c] > 0 && percentBasis != null;
            var share = isPercent ? Math.Max(min, _percent[c] * percentBasis!.Value / 100) : 0;

            if (target <= minGuess)
            {
                _sizes[c] = min;
            }
            else if (target <= percentGuess)
            {
                var ratio = Ratio(target - minGuess, percentGuess - minGuess);
                _sizes[c] = isPercent ? min + ((share - min) * ratio) : min;
            }
            else if (target <= fixedGuess)
            {
                var ratio = Ratio(target - percentGuess, fixedGuess - percentGuess);
                _sizes[c] = isPercent ? share : _fixed[c] ? min + ((_max[c] - min) * ratio) : min;
            }
            else if (target <= maxGuess)
            {
                var ratio = Ratio(target - fixedGuess, maxGuess - fixedGuess);
                _sizes[c] = isPercent ? share : _fixed[c] ? _max[c] : min + ((_max[c] - min) * ratio);
            }
            else
            {
                var excess = target - maxGuess;
                var size = isPercent ? share : _max[c];
                if (autoCount > 0)
                {
                    if (!isPercent && !_fixed[c])
                        size += autoMax > 0 ? excess * _max[c] / autoMax : excess / autoCount;
                }
                else if (fixedCount > 0)
                {
                    if (!isPercent)
                        size += fixedMax > 0 ? excess * _max[c] / fixedMax : excess / fixedCount;
                }
                else if (percentCount > 0)
                {
                    if (isPercent)
                        size += percents > 0 ? excess * _percent[c] / percents : excess / percentCount;
                }
                else
                {
                    size += excess / count;
                }

                _sizes[c] = size;
            }
        }

        static float Ratio(float part, float whole) => whole > Size.Epsilon ? part / whole : 1;
    }

    /// <summary>
    /// <c>table-layout: fixed</c>: the columns are as wide as the &lt;col&gt; elements or the cells of the first
    /// row say, whatever the rest of the table holds, and those told nothing share what is left equally.
    /// Returns how wide the columns are together, which is more than the table was told where they ask for more.
    /// </summary>
    private float FixedWidths(float target)
    {
        var count = Columns.Count;
        target = Math.Max(0, target);
        Array.Fill(_sizes, -1);

        for (var c = 0; c < count; c++)
        {
            _sizes[c] = Columns[c].Kind switch
            {
                TableColumnKind.Constant => Columns[c].Value,
                TableColumnKind.Percent => Columns[c].Value * target / 100,
                _ => -1,
            };
        }

        var first = _header!.RowCount > 0 ? _header : _body!.RowCount > 0 ? _body : _footer!;
        for (var index = 0; index < first.FirstCell[Math.Min(1, first.RowCount)]; index++)
        {
            var placed = first.Cells[index];
            if (placed.Cell.Width is not { } width)
                continue;

            var insets = Inset(first, index, 0) + Inset(first, index, 2);
            var asked = width.IsAbsolute
                ? width.Points + (placed.Cell.BorderBox ? 0 : placed.Cell.PaddingWidth + insets)
                : width.Percent * target / 100;

            var inner = HorizontalSpacingUsed * (placed.ColumnSpan - 1);
            var each = Math.Max(0, asked - inner) / placed.ColumnSpan;
            for (var c = placed.Column; c < placed.Column + placed.ColumnSpan; c++)
            {
                if (_sizes[c] < 0)
                    _sizes[c] = each;
            }
        }

        float given = 0;
        var open = 0;
        for (var c = 0; c < count; c++)
        {
            if (_sizes[c] < 0)
                open++;
            else
                given += _sizes[c];
        }

        if (open > 0)
        {
            var each = Math.Max(0, target - given) / open;
            for (var c = 0; c < count; c++)
            {
                if (_sizes[c] < 0)
                    _sizes[c] = each;
            }
        }
        else if (given > 0 && given < target)
        {
            // Every column was told how wide it is and together they are narrower than the table: they
            // grow in proportion to what they were told.
            for (var c = 0; c < count; c++)
                _sizes[c] *= target / given;
        }

        float total = 0;
        foreach (var size in _sizes)
            total += size;
        return Math.Max(target, total);
    }

    /// <summary>The narrowest the table can be laid out: its columns at their narrowest, with what stands around them.</summary>
    internal float MinContentWidth(LayoutContext context)
    {
        EnsureStructure();
        if (!Css)
        {
            float constant = 0;
            foreach (var column in Columns)
                constant += column.Kind == TableColumnKind.Constant ? column.Value : 0;
            return constant;
        }

        EnsureConstraints(context);
        var (before, after, spacing) = HorizontalEdges();
        float min = before + after + (spacing * (Columns.Count + 1));
        foreach (var width in _min)
            min += width;

        return Math.Max(min, _captionMin);
    }
}
