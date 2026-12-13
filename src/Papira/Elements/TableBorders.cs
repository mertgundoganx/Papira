using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// How a border of a table is drawn. The order is the one CSS settles a conflict between two collapsed
/// borders of the same width by: a double border wins over a solid one, a solid one over a dashed one, and
/// so on down to an inset one. A hidden border wins over everything; one that is not there loses to all.
/// </summary>
internal enum TableBorderStyle : byte { None, Inset, Groove, Outset, Ridge, Dotted, Dashed, Solid, Double, Hidden }

/// <summary>
/// One side of the border of a table, a row, a column or a cell, and how much of its colour shows: a
/// transparent border takes its room and paints nothing.
/// </summary>
internal readonly record struct TableBorder(float Width, TableBorderStyle Style, Color Color, float Alpha = 1)
{
    /// <summary>The width the border takes: none at all where it is not drawn.</summary>
    public float Used => Style is TableBorderStyle.None or TableBorderStyle.Hidden ? 0 : Width;
}

internal readonly record struct TableBorders(TableBorder Left, TableBorder Top, TableBorder Right, TableBorder Bottom)
{
    public bool Any => Left.Used > 0 || Top.Used > 0 || Right.Used > 0 || Bottom.Used > 0;
}

internal sealed partial class TableElement
{
    /// <summary>
    /// What a collapsed border belongs to. Where two borders of the same width and style meet, the one that
    /// belongs to the smaller box wins: a cell over a row, a row over its group, and so on out to the table.
    /// </summary>
    private enum Origin : byte { Table, ColumnGroup, Column, RowGroup, Row, Cell }

    /// <summary>
    /// The most places a table whose borders collapse is worked out for. Each place of the grid is looked up
    /// to find its neighbours; a grid larger than this is drawn with every cell keeping its own borders,
    /// which costs nothing to work out and stops a hostile document from asking for billions of places.
    /// </summary>
    private const int MaxCollapsedPlaces = 1 << 20;

    /// <summary>Which cell fills each place of the whole grid, header, body and footer one after another; -1 where none does.</summary>
    private int[] _owner = [];

    private int _gridRows;

    /// <summary>The section and the cell of every index the grid holds.</summary>
    private (Section Section, int Index)[] _cellOf = [];

    private bool Collapsed => Collapse && _owner.Length > 0;

    /// <summary>
    /// Whether any border that has a say where borders collapse takes room: of the table, a column, a row, one
    /// of their groups or a cell. Where none does, every collapsed border is nothing, and none is worked out.
    /// </summary>
    private bool _anyBorder;

    /// <summary>Puts every cell where it stands in the whole grid, so that its neighbours can be found.</summary>
    private void BuildGrid()
    {
        _gridRows = _header!.RowCount + _body!.RowCount + _footer!.RowCount;
        var columns = Columns.Count;
        if (!Collapse || _gridRows == 0 || (long)_gridRows * columns > MaxCollapsedPlaces)
            return;

        _owner = new int[_gridRows * columns];
        _anyBorder = Border.Any || AnyBorder(HeaderCells) || AnyBorder(Cells) || AnyBorder(FooterCells) ||
            AnyBorder(HeaderRows) || AnyBorder(BodyRows) || AnyBorder(FooterRows) || AnyBorder(ColumnBands);

        // Where no border takes room, no cell is asked for its neighbours.
        if (!_anyBorder)
            return;

        Array.Fill(_owner, -1);
        var cells = new (Section, int)[HeaderCells.Count + Cells.Count + FooterCells.Count];
        var count = 0;

        foreach (var section in (Section[])[_header, _body, _footer])
        {
            for (var i = 0; i < section.Cells.Length; i++)
            {
                var cell = section.Cells[i];
                if (cell.Cell.Missing)
                    continue;

                var index = count;
                cells[count++] = (section, i);
                for (var r = cell.Row; r < cell.Row + cell.RowSpan; r++)
                {
                    for (var c = cell.Column; c < cell.Column + cell.ColumnSpan; c++)
                        _owner[((section.Offset + r) * columns) + c] = index;
                }
            }
        }

        _cellOf = cells;
    }

    private static bool AnyBorder(List<TableCell> cells)
    {
        foreach (var cell in cells)
        {
            if (cell.Border.Any)
                return true;
        }

        return false;
    }

    private static bool AnyBorder(List<TableBand> bands)
    {
        foreach (var band in bands)
        {
            if (band.Border.Any || band.GroupBorder.Any)
                return true;
        }

        return false;
    }

    private int Owner(int row, int column) => _owner[(row * Columns.Count) + column];

    private TableBand? BandOf(int row)
    {
        // Asked for every edge of every cell, so the three sections are looked at one by one rather than
        // gathered into an array each time.
        var section = row < _header!.Offset + _header.RowCount ? _header
            : row < _body!.Offset + _body.RowCount ? _body
            : row < _footer!.Offset + _footer.RowCount ? _footer
            : null;

        return section?.Band(row - section.Offset);
    }

    private TableBand? ColumnBand(int column)
    {
        // The bands are named from the first column, which stands on the right of a table read right to left.
        var band = RightToLeft ? Columns.Count - 1 - column : column;
        return band >= 0 && band < ColumnBands.Count ? ColumnBands[band] : null;
    }

    private TableCell CellAt(int index) => _cellOf[index].Section.Cells[_cellOf[index].Index].Cell;

    /// <summary>Weighs one more border against the one that has won so far, as CSS settles a conflict.</summary>
    private static void Weigh(ref TableBorder best, ref Origin bestOrigin, ref bool any, in TableBorder border, Origin origin)
    {
        if (!any)
        {
            (best, bestOrigin, any) = (border, origin, true);
            return;
        }

        if (best.Style == TableBorderStyle.Hidden || border.Style == TableBorderStyle.None)
            return;

        var wins = border.Style == TableBorderStyle.Hidden || best.Style == TableBorderStyle.None ||
            (border.Width != best.Width ? border.Width > best.Width :
            border.Style != best.Style ? border.Style > best.Style :
            origin > bestOrigin);

        if (wins)
            (best, bestOrigin) = (border, origin);
    }

    /// <summary>
    /// The border drawn where the row <paramref name="above"/> meets the row <paramref name="below"/> over one
    /// column; -1 stands for the top of the table and the number of rows for its bottom. Where one cell spans
    /// both rows there is no border between them.
    /// </summary>
    private TableBorder HorizontalEdge(int above, int below, int column)
    {
        var upper = above >= 0 ? Owner(above, column) : -1;
        var lower = below < _gridRows ? Owner(below, column) : -1;
        if (upper >= 0 && upper == lower)
            return default;

        TableBorder best = default;
        var origin = Origin.Table;
        var any = false;

        if (upper >= 0)
            Weigh(ref best, ref origin, ref any, CellAt(upper).Border.Bottom, Origin.Cell);
        if (lower >= 0)
            Weigh(ref best, ref origin, ref any, CellAt(lower).Border.Top, Origin.Cell);

        if (above >= 0 && BandOf(above) is { } top)
        {
            Weigh(ref best, ref origin, ref any, top.Border.Bottom, Origin.Row);
            if (top.GroupEnd)
                Weigh(ref best, ref origin, ref any, top.GroupBorder.Bottom, Origin.RowGroup);
        }

        if (below < _gridRows && BandOf(below) is { } bottom)
        {
            Weigh(ref best, ref origin, ref any, bottom.Border.Top, Origin.Row);
            if (bottom.GroupStart)
                Weigh(ref best, ref origin, ref any, bottom.GroupBorder.Top, Origin.RowGroup);
        }

        // The columns and the table itself only have a say along the outer edges of the table.
        var outer = above < 0 || below >= _gridRows;
        if (outer && ColumnBand(column) is { } band)
        {
            Weigh(ref best, ref origin, ref any, above < 0 ? band.Border.Top : band.Border.Bottom, Origin.Column);
            Weigh(ref best, ref origin, ref any, above < 0 ? band.GroupBorder.Top : band.GroupBorder.Bottom, Origin.ColumnGroup);
        }

        if (outer)
            Weigh(ref best, ref origin, ref any, above < 0 ? Border.Top : Border.Bottom, Origin.Table);

        return best;
    }

    /// <summary>
    /// The border drawn in a row where the column before <paramref name="column"/> meets it; 0 stands for the
    /// left edge of the table and the number of columns for its right edge.
    /// </summary>
    private TableBorder VerticalEdge(int row, int column)
    {
        var count = Columns.Count;
        var left = column > 0 ? Owner(row, column - 1) : -1;
        var right = column < count ? Owner(row, column) : -1;
        if (left >= 0 && left == right)
            return default;

        TableBorder best = default;
        var origin = Origin.Table;
        var any = false;

        if (left >= 0)
            Weigh(ref best, ref origin, ref any, CellAt(left).Border.Right, Origin.Cell);
        if (right >= 0)
            Weigh(ref best, ref origin, ref any, CellAt(right).Border.Left, Origin.Cell);

        if (column == 0 || column == count)
        {
            var start = column == 0;
            if (BandOf(row) is { } band)
            {
                Weigh(ref best, ref origin, ref any, start ? band.Border.Left : band.Border.Right, Origin.Row);
                Weigh(ref best, ref origin, ref any, start ? band.GroupBorder.Left : band.GroupBorder.Right, Origin.RowGroup);
            }

            if (ColumnBand(start ? 0 : count - 1) is { } edge)
            {
                Weigh(ref best, ref origin, ref any, start ? edge.Border.Left : edge.Border.Right, Origin.Column);
                if (start ? edge.GroupStart : edge.GroupEnd)
                    Weigh(ref best, ref origin, ref any, start ? edge.GroupBorder.Left : edge.GroupBorder.Right, Origin.ColumnGroup);
            }

            Weigh(ref best, ref origin, ref any, start ? Border.Left : Border.Right, Origin.Table);
            return best;
        }

        if (ColumnBand(column - 1) is { } before)
        {
            Weigh(ref best, ref origin, ref any, before.Border.Right, Origin.Column);
            if (before.GroupEnd)
                Weigh(ref best, ref origin, ref any, before.GroupBorder.Right, Origin.ColumnGroup);
        }

        if (ColumnBand(column) is { } after)
        {
            Weigh(ref best, ref origin, ref any, after.Border.Left, Origin.Column);
            if (after.GroupStart)
                Weigh(ref best, ref origin, ref any, after.GroupBorder.Left, Origin.ColumnGroup);
        }

        return best;
    }

    /// <summary>
    /// How far the content of each cell stands inside its box: the width of its own borders where they are
    /// kept apart, and half of each border it shares with its neighbours where they collapse.
    /// </summary>
    private void ComputeInsets(Section section)
    {
        // Collapsed borders that are all nothing leave the content of every cell at the edge of its box.
        if (Collapsed && !_anyBorder)
            return;

        section.Insets = new float[section.Cells.Length * 4];
        for (var i = 0; i < section.Cells.Length; i++)
        {
            var placed = section.Cells[i];
            var cell = placed.Cell;
            if (cell.Missing)
                continue;

            if (!Collapsed)
            {
                section.Insets[i * 4] = cell.Border.Left.Used;
                section.Insets[(i * 4) + 1] = cell.Border.Top.Used;
                section.Insets[(i * 4) + 2] = cell.Border.Right.Used;
                section.Insets[(i * 4) + 3] = cell.Border.Bottom.Used;
                continue;
            }

            var first = section.Offset + placed.Row;
            var last = first + placed.RowSpan - 1;
            float left = 0, top = 0, right = 0, bottom = 0;
            for (var r = first; r <= last; r++)
            {
                left = Math.Max(left, VerticalEdge(r, placed.Column).Used / 2);
                right = Math.Max(right, VerticalEdge(r, placed.Column + placed.ColumnSpan).Used / 2);
            }

            for (var c = placed.Column; c < placed.Column + placed.ColumnSpan; c++)
            {
                top = Math.Max(top, HorizontalEdge(first - 1, first, c).Used / 2);
                bottom = Math.Max(bottom, HorizontalEdge(last, last + 1, c).Used / 2);
            }

            section.Insets[i * 4] = left;
            section.Insets[(i * 4) + 1] = top;
            section.Insets[(i * 4) + 2] = right;
            section.Insets[(i * 4) + 3] = bottom;
        }
    }

    // ---- painting ----

    /// <summary>A stretch of a collapsed border, drawn after the ones it wins over.</summary>
    private readonly record struct Stroke(float X, float Y, float Width, float Height, TableBorder Border, bool Horizontal);

    private readonly List<Stroke> _strokes = [];

    /// <summary>
    /// Draws the collapsed borders of the rows placed on this page. Each border is centred on the line
    /// between the rows or columns it separates, as a browser draws it, and the wider of two borders that
    /// cross is drawn over the narrower one.
    /// </summary>
    private void PaintCollapsedBorders(LayoutContext context)
    {
        _strokes.Clear();
        var columns = Columns.Count;
        var rows = _placed;
        if (rows.Count == 0 || !_anyBorder)
            return;

        for (var i = 0; i <= rows.Count; i++)
        {
            var above = i > 0 ? rows[i - 1].Global : -1;
            var below = i < rows.Count ? rows[i].Global : _gridRows;
            var y = i < rows.Count ? rows[i].Y : rows[i - 1].Y + rows[i - 1].Height;

            var start = 0;
            for (var c = 1; c <= columns; c++)
            {
                var edge = HorizontalEdge(above, below, start);
                if (c < columns && HorizontalEdge(above, below, c) == edge)
                    continue;

                if (edge.Used > 0)
                {
                    var from = GridLine(start) - (Joint(above, below, start) / 2);
                    var to = GridLine(c) + (Joint(above, below, c) / 2);
                    _strokes.Add(new Stroke(from, y - (edge.Used / 2), to - from, edge.Used, edge, true));
                }

                start = c;
            }
        }

        foreach (var row in rows)
        {
            for (var c = 0; c <= columns; c++)
            {
                var edge = VerticalEdge(row.Global, c);
                if (edge.Used > 0)
                    _strokes.Add(new Stroke(GridLine(c) - (edge.Used / 2), row.Y, edge.Used, row.Height, edge, false));
            }
        }

        // The border that wins a conflict is drawn last, so that it covers the corners it shares.
        _strokes.Sort(static (a, b) => a.Border.Width != b.Border.Width
            ? a.Border.Width.CompareTo(b.Border.Width)
            : a.Border.Style.CompareTo(b.Border.Style));

        foreach (var stroke in _strokes)
            PaintSide(context.Canvas, stroke.X, stroke.Y, stroke.Width, stroke.Height, stroke.Border, stroke.Horizontal, topOrLeft: false);
    }

    /// <summary>How wide the borders are that cross a horizontal border where it meets a column line.</summary>
    private float Joint(int above, int below, int column)
    {
        float widest = 0;
        if (above >= 0)
            widest = Math.Max(widest, VerticalEdge(above, column).Used);
        if (below < _gridRows)
            widest = Math.Max(widest, VerticalEdge(below, column).Used);
        return widest;
    }

    private float GridLine(int column) => column < Columns.Count ? _left[column] : _right[^1];

    /// <summary>Draws the four borders of a box inside it, each side in the colour its style gives it.</summary>
    private static void PaintBox(Canvas canvas, float x, float y, float width, float height, in TableBorders border, bool top = true, bool bottom = true)
    {
        var (l, t, r, b) = (border.Left.Used, top ? border.Top.Used : 0, border.Right.Used, bottom ? border.Bottom.Used : 0);
        if (t > 0)
            PaintSide(canvas, x, y, width, t, border.Top, horizontal: true, topOrLeft: true);
        if (b > 0)
            PaintSide(canvas, x, y + height - b, width, b, border.Bottom, horizontal: true, topOrLeft: false);
        if (l > 0)
            PaintSide(canvas, x, y + t, l, height - t - b, border.Left, horizontal: false, topOrLeft: true);
        if (r > 0)
            PaintSide(canvas, x + width - r, y + t, r, height - t - b, border.Right, horizontal: false, topOrLeft: false);
    }

    /// <summary>One side of a border, filling the rectangle it takes in the style it is drawn in.</summary>
    private static void PaintSide(Canvas canvas, float x, float y, float width, float height, in TableBorder border, bool horizontal, bool topOrLeft)
    {
        if (width <= 0 || height <= 0 || border.Alpha <= 0)
            return;

        if (border.Alpha < 1)
        {
            canvas.BeginOpacityGroup(border.Alpha);
            PaintOpaqueSide(canvas, x, y, width, height, border, horizontal, topOrLeft);
            canvas.EndGroup();
        }
        else
        {
            PaintOpaqueSide(canvas, x, y, width, height, border, horizontal, topOrLeft);
        }
    }

    private static void PaintOpaqueSide(Canvas canvas, float x, float y, float width, float height, in TableBorder border, bool horizontal, bool topOrLeft)
    {

        var thickness = horizontal ? height : width;
        switch (border.Style)
        {
            case TableBorderStyle.Double when thickness >= 2.25f:
            {
                // Two lines with a gap between them, each a third of the width, as browsers draw it.
                var line = thickness / 3;
                if (horizontal)
                {
                    canvas.FillRectangle(x, y, width, line, border.Color);
                    canvas.FillRectangle(x, y + height - line, width, line, border.Color);
                }
                else
                {
                    canvas.FillRectangle(x, y, line, height, border.Color);
                    canvas.FillRectangle(x + width - line, y, line, height, border.Color);
                }

                return;
            }

            case TableBorderStyle.Dashed or TableBorderStyle.Dotted:
            {
                // Dashes three times as long as the border is wide; dots as long as it is wide, round once
                // the border is thick enough for a round dot to be seen as one.
                var round = border.Style == TableBorderStyle.Dotted && thickness >= 2.25f;
                float[] dashes = border.Style == TableBorderStyle.Dashed
                    ? [thickness * 3, thickness * 3]
                    : round ? [0, thickness * 2] : [thickness, thickness];

                canvas.SetLineStyle(round ? 1 : 0, 0, dashes, 0);
                canvas.BeginPath(null, border.Color, thickness);
                if (horizontal)
                {
                    var middle = y + (height / 2);
                    canvas.MoveTo(x + (round ? thickness / 2 : 0), middle);
                    canvas.LineTo(x + width, middle);
                }
                else
                {
                    var middle = x + (width / 2);
                    canvas.MoveTo(middle, y + (round ? thickness / 2 : 0));
                    canvas.LineTo(middle, y + height);
                }

                canvas.EndPath(fill: false, stroke: true);
                canvas.SetLineStyle(0, 0, null, 0);
                return;
            }

            case TableBorderStyle.Inset or TableBorderStyle.Outset or TableBorderStyle.Groove or TableBorderStyle.Ridge:
                canvas.FillRectangle(x, y, width, height, Shade(border, topOrLeft));
                return;

            default:
                canvas.FillRectangle(x, y, width, height, border.Color);
                return;
        }
    }

    /// <summary>
    /// The colour of one side of a border drawn to look raised or sunk. The side in shadow is darkened and
    /// the lit side lightened, as Chrome works them out; a colour too dark to darken is lightened instead.
    /// </summary>
    private static Color Shade(in TableBorder border, bool topOrLeft)
    {
        var color = border.Color;
        var sunk = border.Style is TableBorderStyle.Inset or TableBorderStyle.Groove;
        var shadow = topOrLeft == sunk;
        var tooDark = Math.Max(color.R, Math.Max(color.G, color.B)) <= 0x20;
        var tooLight = Math.Min(color.R, Math.Min(color.G, color.B)) >= 0xEB;

        if (shadow)
            return tooDark ? Light(color) : Dark(color);

        if (tooDark)
            return Light(Light(color));

        return tooLight ? color : Light(color);
    }

    private static Color Dark(Color color)
    {
        if (color == Colors.White)
            return new Color(0xAB, 0xAB, 0xAB);

        var value = Math.Max(color.R, Math.Max(color.G, color.B)) / 255f;
        return Scaled(color, value > 0 ? Math.Max(0, (value - 0.33f) / value) : 0);
    }

    private static Color Light(Color color)
    {
        if (color == Colors.Black)
            return new Color(0x54, 0x54, 0x54);

        var value = Math.Max(color.R, Math.Max(color.G, color.B)) / 255f;
        return Scaled(color, Math.Min(1, value + 0.33f) / value);
    }

    private static Color Scaled(Color color, float factor)
    {
        static byte Channel(byte value, float factor) => (byte)Math.Clamp((int)(value / 255f * factor * 255.99998f), 0, 255);
        return new Color(Channel(color.R, factor), Channel(color.G, factor), Channel(color.B, factor));
    }
}
