using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// How wide a column is: a width of its own, a share of what is left over, as wide as what it holds, or a
/// percentage of the width of the table.
/// </summary>
internal enum TableColumnKind : byte { Constant, Relative, Content, Percent }

internal readonly record struct TableColumn(TableColumnKind Kind, float Value);

/// <summary>
/// Where the content of a cell stands in the height of its row. A cell of the fluent API is given the whole
/// height and places its content itself; a cell of markup is aligned as its <c>vertical-align</c> says.
/// </summary>
internal enum CellAlignment : byte { Stretch, Top, Middle, Bottom }

internal sealed class TableCell : ContainerElement, ITableCellContainer
{
    public int ColumnSpan = 1;
    public int RowSpan = 1;

    // What markup says about a cell. A cell of the fluent API leaves all of it as it is: it draws its own
    // background and borders, inside the height of its row.
    public CellAlignment Alignment;
    public TableBorders Border;
    public Color? Background;

    /// <summary>How much of <see cref="Background"/> shows, from 0 to 1: a colour such as <c>rgba(0,0,0,.05)</c> lets the row behind it show through.</summary>
    public float BackgroundAlpha = 1;

    /// <summary>
    /// What a cell of markup paints beyond a colour: pictures and gradients, rounded corners, shadows. Unset
    /// where a colour is all there is, which <see cref="Background"/> paints.
    /// </summary>
    public BoxPaint? Paint;

    /// <summary>The width the cell asks for: of its content, or of its whole box where <see cref="BorderBox"/> says so.</summary>
    public CssLength? Width;

    /// <summary>The smallest height the cell may take, measured the way <see cref="Width"/> is.</summary>
    public float Height;

    public bool BorderBox;

    /// <summary>The padding the content of the cell is laid out in, which a width of the content does not count.</summary>
    public float PaddingWidth, PaddingHeight;

    /// <summary>A place of the grid that no cell of the markup fills: nothing is drawn there.</summary>
    public bool Missing;

    /// <summary>A cell with nothing in it that draws neither its background nor its borders (<c>empty-cells: hide</c>).</summary>
    public bool HideWhenEmpty;

    /// <summary>A cell that heads its row or column, which a tagged document says.</summary>
    public bool Header;
}

/// <summary>
/// A row or a column of a table as markup describes it, with what the group it belongs to says: a
/// &lt;tbody&gt; or &lt;thead&gt; for a row, a &lt;colgroup&gt; for a column.
/// </summary>
internal sealed class TableBand
{
    public TableBorders Border;
    public Color? Background;
    public TableBorders GroupBorder;
    public Color? GroupBackground;

    /// <summary>How much of each background colour shows, from 0 to 1.</summary>
    public float BackgroundAlpha = 1, GroupBackgroundAlpha = 1;

    /// <summary>
    /// The pictures and gradients of the band and of its group, where they have any. A browser lays them
    /// out over the whole band or group and shows them through its cells, rather than once in every cell.
    /// </summary>
    public BoxPaint? Paint, GroupPaint;
    public bool GroupStart, GroupEnd;

    /// <summary>The smallest height of a row.</summary>
    public float Height;

    /// <summary>A row that moves to the next page as a whole rather than breaking (<c>break-inside: avoid</c>).</summary>
    public bool KeepTogether;
}

/// <summary>
/// Grid of cells flowing left to right into rows; cells may span columns and rows. The rows of the header
/// are repeated at the top of every page the table runs onto, and those of the footer at the bottom of each.
/// A row that does not fit breaks across the page; rows connected by row spans move to the next page together
/// where they fit on one, as the fluent API promises, and break between rows where markup lays them out.
/// </summary>
/// <remarks>
/// A table of markup (<see cref="Css"/>) is laid out as a browser lays out a table: its columns are sized
/// from what their cells need at the narrowest and at the widest, its cells are kept apart by a spacing or
/// share their borders with their neighbours, and the table draws the backgrounds and borders of its rows,
/// columns and cells itself, in the layers CSS paints them in.
/// </remarks>
internal sealed partial class TableElement : Element
{
    // A value type kept in arrays: tables are measured many times during layout, so cells should be contiguous in memory.
    private readonly record struct PlacedCell(TableCell Cell, int Row, int Column, int ColumnSpan, int RowSpan);

    /// <summary>The header, the body or the footer of the table, with its cells placed on its grid.</summary>
    private sealed class Section(PlacedCell[] cells, int rowCount, List<TableBand> bands, int offset, bool header)
    {
        /// <summary>The cells in the order they were placed, which is row by row.</summary>
        public PlacedCell[] Cells { get; } = cells;

        public int RowCount { get; } = rowCount;

        /// <summary>Where the rows of the section stand in the grid of the whole table.</summary>
        public int Offset { get; } = offset;

        public bool IsHeader { get; } = header;

        /// <summary>The index of the first cell that begins in each row; one more entry marks the end.</summary>
        public int[] FirstCell { get; } = new int[rowCount + 1];

        /// <summary>The first and the last row of the rows each row is connected to by row spans.</summary>
        public int[] GroupStart { get; } = new int[rowCount];

        public int[] GroupEnd { get; } = new int[rowCount];

        /// <summary>How far the content of each cell stands inside its box: left, top, right, bottom.</summary>
        public float[] Insets { get; set; } = [];

        public TableBand? Band(int row) => row < bands.Count ? bands[row] : null;
    }

    public readonly List<TableColumn> Columns = [];

    /// <summary>
    /// True where the table was told how wide it is, so its columns are stretched to fill it. A table told
    /// nothing is only as wide as its columns need, as a browser lays one out.
    /// </summary>
    public bool Stretch;

    public readonly List<TableCell> HeaderCells = [];
    public readonly List<TableCell> Cells = [];
    public readonly List<TableCell> FooterCells = [];

    // ---- what markup says about the table ----

    /// <summary>Laid out as CSS lays out a table, rather than as the columns of the fluent API say.</summary>
    public bool Css;

    /// <summary><c>table-layout: fixed</c>: the columns are as wide as the first row says, whatever the cells hold.</summary>
    public bool FixedLayout;

    /// <summary><c>border-collapse: collapse</c>: neighbouring cells share the border between them.</summary>
    public bool Collapse;

    /// <summary><c>border-spacing</c>, where the borders are kept apart.</summary>
    public float HorizontalSpacing, VerticalSpacing;

    public TableBorders Border;
    public float PaddingLeft, PaddingTop, PaddingRight, PaddingBottom;
    public Color? Background;
    public float BackgroundAlpha = 1;

    /// <summary>A &lt;caption&gt;: drawn above the table, or below it where <see cref="CaptionBelow"/> says so.</summary>
    public Element? Caption;

    public bool CaptionBelow;

    public readonly List<TableBand> HeaderRows = [];
    public readonly List<TableBand> BodyRows = [];
    public readonly List<TableBand> FooterRows = [];
    public readonly List<TableBand> ColumnBands = [];

    /// <summary>
    /// True for a table whose text reads right to left: its first column stands on the right. The grid is
    /// laid out with its columns the other way round, so that everything from the widths to the collapsed
    /// borders is worked out on the columns where they are drawn; <see cref="Columns"/> and
    /// <see cref="ColumnBands"/> still name the columns from the first.
    /// </summary>
    public bool RightToLeft;

    private Section? _header, _body, _footer;

    // ---- pagination state ----

    /// <summary>The first row of the body that has not been drawn in full.</summary>
    private int _nextRow;

    /// <summary>Whether <see cref="_nextRow"/> was broken by the page before, so that its cells carry on.</summary>
    private bool _resumed;

    /// <summary>Whether the first page of the table, with its caption and its top edge, has been drawn.</summary>
    private bool _started;

    /// <summary>Whether the rows are all drawn and only a caption below them is left.</summary>
    private bool _rowsDone;

    private bool _done;

    private void EnsureStructure()
    {
        if (_header != null)
            return;

        if (Columns.Count == 0)
            throw new DocumentComposeException("Table has no columns. Define them with table.ColumnsDefinition(...).");

        if (RightToLeft)
            Columns.Reverse();

        _header = BuildSection(HeaderCells, HeaderRows, 0, header: true);
        _body = BuildSection(Cells, BodyRows, _header.RowCount, header: false);
        _footer = BuildSection(FooterCells, FooterRows, _header.RowCount + _body.RowCount, header: false);

        _sizes = new float[Columns.Count];
        _left = new float[Columns.Count];
        _right = new float[Columns.Count];

        BuildGrid();
        ComputeInsets(_header);
        ComputeInsets(_body);
        ComputeInsets(_footer);
    }

    /// <summary>Places cells on the grid, skipping positions taken by row spans above, and finds the rows they connect.</summary>
    private Section BuildSection(List<TableCell> cells, List<TableBand> bands, int offset, bool header)
    {
        // Row (exclusive) up to which each column is taken by a cell placed earlier. Cells are placed in row order,
        // so a column is free at a row once that row reaches this value.
        var occupiedUntil = new int[Columns.Count];
        var placed = new PlacedCell[cells.Count];
        int row = 0, column = 0, rows = 0;

        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            var columnSpan = Math.Clamp(cell.ColumnSpan, 1, Columns.Count);

            // A cell cannot span more rows than the table has cells to fill them; a larger span is held to
            // that, rather than sizing arrays for it.
            var rowSpan = Math.Clamp(cell.RowSpan, 1, Math.Max(1, cells.Count));

            while (true)
            {
                if (column + columnSpan > Columns.Count)
                {
                    row++;
                    column = 0;
                    continue;
                }

                var free = true;
                for (var c = column; c < column + columnSpan && free; c++)
                    free = occupiedUntil[c] <= row;

                if (free)
                    break;
                column++;
            }

            placed[i] = new PlacedCell(cell, row, column, columnSpan, rowSpan);
            for (var c = column; c < column + columnSpan; c++)
                occupiedUntil[c] = row + rowSpan;

            column += columnSpan;
            rows = row + 1;
        }

        // A span reaches no further than the last row of its section, as a browser ends it there; rows that
        // only a span would make are not rows of the table. In a table that reads right to left, the cells
        // placed from the first column are put from the last.
        for (var i = 0; i < placed.Length; i++)
        {
            placed[i] = placed[i] with { RowSpan = Math.Min(placed[i].RowSpan, rows - placed[i].Row) };
            if (RightToLeft)
                placed[i] = placed[i] with { Column = Columns.Count - placed[i].Column - placed[i].ColumnSpan };
        }

        var section = new Section(placed, rows, bands, offset, header);
        var next = 0;
        for (var r = 0; r <= rows; r++)
        {
            while (next < placed.Length && placed[next].Row < r)
                next++;
            section.FirstCell[r] = next;
        }

        // A group ends at a row that no row span crosses.
        var start = 0;
        var end = -1;
        for (var r = 0; r < rows; r++)
        {
            if (r > end)
                start = r;

            for (var i = section.FirstCell[r]; i < section.FirstCell[r + 1]; i++)
                end = Math.Max(end, r + placed[i].RowSpan - 1);

            section.GroupStart[r] = start;
        }

        for (var r = rows - 1; r >= 0; r--)
            section.GroupEnd[r] = r + 1 < rows && section.GroupStart[r + 1] == section.GroupStart[r] ? section.GroupEnd[r + 1] : r;

        return section;
    }

    // ---- rows ----

    private float CellWidth(in PlacedCell cell) => _right[cell.Column + cell.ColumnSpan - 1] - _left[cell.Column];

    private static float Inset(Section section, int index, int side) => section.Insets.Length == 0 ? 0 : section.Insets[(index * 4) + side];

    private static float InnerWidth(Section section, int index, float width) =>
        Math.Max(0, width - Inset(section, index, 0) - Inset(section, index, 2));

    /// <summary>
    /// How tall the box of a cell wants to be: what it holds, with its padding and borders, and no less than
    /// the height it asks for. A cell that carried on from the page before is as tall as what is left of it.
    /// </summary>
    private float NaturalHeight(Section section, int index, bool resumed, LayoutContext context)
    {
        var placed = section.Cells[index];
        var cell = placed.Cell;

        // A cell carried on from the page before goes on at the top of its box here, with no border above
        // it: the border was drawn where the cell began, as a browser slices a box that breaks.
        var vertical = (resumed ? 0 : Inset(section, index, 1)) + Inset(section, index, 3);
        var width = InnerWidth(section, index, CellWidth(placed));
        var plan = cell.Child.Measure(new Size(width, ContentWidth.Unbounded), context);
        _forced |= plan.Kind == SpacePlanKind.Partial;

        var content = plan.HasContent ? plan.Height : Css && !resumed ? cell.PaddingHeight : 0;
        var height = vertical + content;
        if (Css && !resumed && cell.Height > 0)
            height = Math.Max(height, cell.BorderBox ? cell.Height : cell.Height + cell.PaddingHeight + vertical);

        return height;
    }

    private readonly List<int> _spanning = [];

    /// <summary>
    /// Whether a cell measured since this was last cleared breaks however much room it is given, because a
    /// break to a new page was asked for inside it. Its row is then split there rather than placed whole,
    /// which would leave out what follows the break.
    /// </summary>
    private bool _forced;

    /// <summary>
    /// The heights of the rows <paramref name="first"/> to <paramref name="last"/> of a section, which no
    /// row span crosses at either end. Each row is as tall as its tallest cell, and a cell spanning rows that
    /// need less than it does makes them taller. Cells that began above the first row count as beginning there.
    /// </summary>
    private void RowHeights(Section section, int first, int last, bool resumed, float[] heights, LayoutContext context)
    {
        var count = last - first + 1;
        Array.Clear(heights, 0, count);
        _spanning.Clear();

        for (var r = section.GroupStart[first]; r <= last; r++)
        {
            for (var i = section.FirstCell[r]; i < section.FirstCell[r + 1]; i++)
            {
                var placed = section.Cells[i];
                var end = placed.Row + placed.RowSpan - 1;
                if (end < first || placed.Cell.Missing)
                    continue;

                var start = Math.Max(placed.Row, first);
                if (start != end)
                {
                    _spanning.Add(i);
                    continue;
                }

                var carried = placed.Row < first || (resumed && placed.Row == first);
                var row = start - first;
                heights[row] = Math.Max(heights[row], NaturalHeight(section, i, carried, context));
            }
        }

        for (var row = 0; row < count; row++)
            heights[row] = Math.Max(heights[row], section.Band(first + row)?.Height ?? 0);

        if (_spanning.Count == 0)
            return;

        // The cells that span fewer rows are settled first, so that those spanning more find the rows grown.
        _spanning.Sort((a, b) => section.Cells[a].RowSpan.CompareTo(section.Cells[b].RowSpan));
        foreach (var i in _spanning)
        {
            var placed = section.Cells[i];
            var start = Math.Max(placed.Row, first) - first;
            var end = Math.Min(placed.Row + placed.RowSpan - 1, last) - first;
            var carried = placed.Row < first || (resumed && placed.Row == first);
            var needed = NaturalHeight(section, i, carried, context);

            float spanned = VerticalSpacing * (end - start);
            float rows = 0;
            for (var r = start; r <= end; r++)
                rows += heights[r];

            var excess = needed - spanned - rows;
            if (excess <= Size.Epsilon)
                continue;

            // A browser shares what a spanning cell needs among its rows in proportion to how tall they
            // already are; the fluent API has always grown the last of them.
            if (!Css)
            {
                heights[end] += excess;
            }
            else if (rows > Size.Epsilon)
            {
                for (var r = start; r <= end; r++)
                    heights[r] += excess * heights[r] / rows;
            }
            else
            {
                for (var r = start; r <= end; r++)
                    heights[r] += excess / (end - start + 1);
            }
        }
    }

    // ---- pages ----

    /// <summary>A row placed on the page being laid out.</summary>
    private readonly record struct PlacedRow(Section Section, int Row, float Y, float Height, bool Cut)
    {
        public int Global => Section.Offset + Row;
    }

    private readonly List<PlacedRow> _placed = [];

    /// <summary>What the page being laid out holds of the table.</summary>
    private struct Fragment
    {
        public SpacePlanKind Kind;
        public float Height;
        public float CaptionAbove;
        public float CaptionBelow;
        public float BoxTop;
        public float BoxBottom;
        public bool TopEdge;
        public bool BottomEdge;
        public int NextRow;
        public bool NextResumed;
        public bool RowsDone;
        public bool Done;
        public int FirstBodyRow;
    }

    private float[] _heights = new float[8];

    private void Grow(int count)
    {
        if (_heights.Length < count)
            _heights = new float[Math.Max(count, _heights.Length * 2)];
    }

    private float Spacing => Collapsed || !Css ? 0 : VerticalSpacing;

    /// <summary>How far the rows stand below the top of the box of the table: its border and padding, or half the border the first row shares with it.</summary>
    private float TopInset(int firstGlobal)
    {
        if (!Css)
            return 0;

        if (!Collapsed)
            return Border.Top.Used + PaddingTop;

        if (!_anyBorder)
            return 0;

        float widest = 0;
        for (var c = 0; c < Columns.Count; c++)
            widest = Math.Max(widest, HorizontalEdge(-1, firstGlobal, c).Used);
        return widest / 2;
    }

    private float BottomInset(int lastGlobal)
    {
        if (!Css)
            return 0;

        if (!Collapsed)
            return Border.Bottom.Used + PaddingBottom;

        if (!_anyBorder)
            return 0;

        float widest = 0;
        for (var c = 0; c < Columns.Count; c++)
            widest = Math.Max(widest, HorizontalEdge(lastGlobal, _gridRows, c).Used);
        return widest / 2;
    }

    /// <summary>
    /// Lays out what of the table goes on this page: the caption on the first, the header and the footer on
    /// every one, and as many rows of the body as fit between them. Nothing is drawn; <see cref="DrawCore"/>
    /// draws what this places.
    /// </summary>
    private Fragment Plan(Size available, LayoutContext context)
    {
        // The elements around a table measure it again and again before it is drawn, and in the end draw it
        // in the room they measured it in. Nothing about the table changes until it draws, so the page planned
        // last stands for as long as it is asked for again in the same room and the same state.
        var state = context.State;
        if (_planned is { } planned && planned.Available == available && planned.State.Same(state))
            return planned.Fragment;

        var fragment = PlanAnew(available, context);
        _planned = (available, state, fragment);
        return fragment;
    }

    /// <summary>The page planned last, the room and the state it was planned in; null once the table has drawn.</summary>
    private (Size Available, LayoutState State, Fragment Fragment)? _planned;

    private Fragment PlanAnew(Size available, LayoutContext context)
    {
        EnsureLayout(available.Width, context);
        var fragment = new Fragment { FirstBodyRow = _nextRow };
        _placed.Clear();

        if (_rowsDone)
        {
            // Only a caption below the table was left over.
            var below = MeasureCaption(context);
            fragment.CaptionBelow = below;
            fragment.Height = below;
            fragment.Kind = below <= available.Height + Size.Epsilon || context.RelaxKeepTogether ? SpacePlanKind.Full : SpacePlanKind.Wrap;
            fragment.Done = true;
            fragment.RowsDone = true;
            return fragment;
        }

        var first = !_started;
        var collapsed = Collapsed;
        var spacing = Spacing;
        float y = 0;

        if (first && Caption != null && !CaptionBelow)
        {
            fragment.CaptionAbove = MeasureCaption(context);
            y += fragment.CaptionAbove;
        }

        fragment.BoxTop = y;
        fragment.TopEdge = first || collapsed;

        ResetCells(HeaderCells);
        ResetCells(FooterCells);

        var bodyRows = _body!.RowCount;
        var hasHeader = _header!.RowCount > 0;
        var firstGlobal = hasHeader ? _header.Offset : _nextRow < bodyRows ? _body.Offset + _nextRow : _footer!.Offset;
        if (_gridRows > 0)
            y += first || collapsed ? TopInset(firstGlobal) : 0;

        var visual = 0;
        float Gap() => visual++ == 0 && !first ? 0 : spacing;

        // The header and the footer are laid out whole on every page.
        y = PlaceSection(_header, y, Gap, context);
        var footer = MeasureSection(_footer!, context, out var footerRows);
        var footerHeight = footer + (spacing * footerRows);

        float Tail(int lastBodyGlobal, bool final)
        {
            var tail = footerHeight;
            if (collapsed)
                tail += _gridRows > 0 ? BottomInset(_footer!.RowCount > 0 ? _footer.Offset + _footer.RowCount - 1 : lastBodyGlobal) : 0;
            else if (final && Css)
                tail += spacing + Border.Bottom.Used + PaddingBottom;
            return tail;
        }

        var row = _nextRow;
        var resumed = _resumed;
        var placedBody = 0;
        var split = false;

        while (row < bodyRows)
        {
            var end = _body.GroupEnd[row];
            var count = end - row + 1;
            Grow(count);
            _forced = false;
            RowHeights(_body, row, end, resumed, _heights, context);
            var forced = _forced;

            float total = 0;
            var gaps = visual;
            for (var r = 0; r < count; r++)
                total += (gaps++ == 0 && !first ? 0 : spacing) + _heights[r];

            var lastGroup = end == bodyRows - 1;
            if (y + total + Tail(_body.Offset + end, lastGroup) <= available.Height + Size.Epsilon && !forced)
            {
                for (var r = 0; r < count; r++)
                {
                    y += Gap();
                    _placed.Add(new PlacedRow(_body, row + r, y, _heights[r], Cut: false));
                    y += _heights[r];
                }

                placedBody += count;
                row = end + 1;
                resumed = false;
                continue;
            }

            // The rest does not fit. Rows tied by a span of the fluent API move on together while there is a
            // page they fit on; rows of markup break between them, as a browser breaks them.
            var relax = context.RelaxKeepTogether && placedBody == 0;
            if (!Css && count > 1 && !relax)
                break;

            var fitted = 0;
            var probe = y;
            while (fitted < count - 1 && !forced)
            {
                var next = probe + (visual + fitted == 0 && !first ? 0 : spacing) + _heights[fitted];
                if (next + Tail(_body.Offset + row + fitted, false) > available.Height + Size.Epsilon)
                    break;
                probe = next;
                fitted++;
            }

            if (fitted > 0)
            {
                for (var r = 0; r < fitted; r++)
                {
                    y += Gap();
                    _placed.Add(new PlacedRow(_body, row + r, y, _heights[r], Cut: false));
                    y += _heights[r];
                }

                placedBody += fitted;
                row += fitted;
                resumed = false;
                split = true;
                break;
            }

            // Not even the first row fits whole: it breaks, unless it is told to stay whole and there is a
            // page it could stay whole on.
            if (_body.Band(row)?.KeepTogether == true && !relax)
                break;

            var gap = visual == 0 && !first ? 0 : spacing;
            var room = available.Height - y - gap - Tail(_body.Offset + row, false);
            if (room <= Size.Epsilon || !Breaks(_body, row, room, resumed, context))
                break;

            y += Gap();
            _placed.Add(new PlacedRow(_body, row, y, room, Cut: true));
            y += room;
            placedBody++;
            resumed = true;
            split = true;
            break;
        }

        if (bodyRows > 0 && placedBody == 0 && row < bodyRows)
        {
            fragment.Kind = SpacePlanKind.Wrap;
            return fragment;
        }

        var rowsDone = row >= bodyRows && !split;
        var lastGlobal = _placed.Count > 0 ? _placed[^1].Global : firstGlobal;
        y = PlaceSection(_footer!, y, Gap, context);

        if (_gridRows > 0)
        {
            if (collapsed)
                y += BottomInset(_footer!.RowCount > 0 ? _footer.Offset + _footer.RowCount - 1 : lastGlobal);
            else if (rowsDone && Css)
                y += spacing + Border.Bottom.Used + PaddingBottom;
        }

        fragment.BottomEdge = rowsDone || collapsed;
        fragment.BoxBottom = y;
        fragment.NextRow = row;
        fragment.NextResumed = resumed && !rowsDone;
        fragment.RowsDone = rowsDone;

        if (bodyRows == 0 && y > available.Height + Size.Epsilon && !context.RelaxKeepTogether)
        {
            fragment.Kind = SpacePlanKind.Wrap;
            return fragment;
        }

        if (!rowsDone)
        {
            // A table that breaks takes the rest of the page, as a browser lets it: its sides run down to the
            // foot of the page, where the rows go on.
            fragment.Kind = SpacePlanKind.Partial;
            fragment.Height = Math.Max(y, available.Height);
            if (!collapsed && Css)
                fragment.BoxBottom = fragment.Height;
            return fragment;
        }

        if (Caption != null && CaptionBelow)
        {
            var below = MeasureCaption(context);
            if (y + below > available.Height + Size.Epsilon && !context.RelaxKeepTogether)
            {
                fragment.Kind = SpacePlanKind.Partial;
                fragment.Height = y;
                return fragment;
            }

            fragment.CaptionBelow = below;
            y += below;
        }

        fragment.Kind = SpacePlanKind.Full;
        fragment.Height = y;
        fragment.Done = true;
        return fragment;
    }

    /// <summary>Whether something of the row can be drawn in <paramref name="room"/>: a row none of whose cells fits even a line of moves on whole.</summary>
    private bool Breaks(Section section, int row, float room, bool resumed, LayoutContext context)
    {
        for (var r = section.GroupStart[row]; r <= row; r++)
        {
            for (var i = section.FirstCell[r]; i < section.FirstCell[r + 1]; i++)
            {
                var placed = section.Cells[i];
                if (placed.Cell.Missing || placed.Row + placed.RowSpan - 1 < row)
                    continue;

                var inner = room - Inset(section, i, 1) - Inset(section, i, 3);
                var width = InnerWidth(section, i, CellWidth(placed));
                if (inner > 0 && placed.Cell.Child.Measure(new Size(width, inner), context).HasContent)
                    return true;
            }
        }

        return false;
    }

    private float MeasureSection(Section section, LayoutContext context, out int rows)
    {
        rows = section.RowCount;
        if (rows == 0)
            return 0;

        Grow(rows);
        float total = 0;
        for (var row = 0; row < rows; row = section.GroupEnd[row] + 1)
        {
            var end = section.GroupEnd[row];
            RowHeights(section, row, end, resumed: false, _heights, context);
            for (var r = 0; r <= end - row; r++)
                total += _heights[r];
        }

        return total;
    }

    private float PlaceSection(Section section, float y, Func<float> gap, LayoutContext context)
    {
        Grow(section.RowCount);
        for (var row = 0; row < section.RowCount; row = section.GroupEnd[row] + 1)
        {
            var end = section.GroupEnd[row];
            RowHeights(section, row, end, resumed: false, _heights, context);
            for (var r = 0; r <= end - row; r++)
            {
                y += gap();
                _placed.Add(new PlacedRow(section, row + r, y, _heights[r], Cut: false));
                y += _heights[r];
            }
        }

        return y;
    }

    private float MeasureCaption(LayoutContext context)
    {
        if (Caption == null)
            return 0;

        var plan = Caption.Measure(new Size(_width, ContentWidth.Unbounded), context);
        return plan.HasContent ? plan.Height : 0;
    }

    private static void ResetCells(List<TableCell> cells)
    {
        foreach (var cell in cells)
            cell.Reset();
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (_done)
            return SpacePlan.Empty;

        // Every cell lays out what it holds on its own, out of reach of the floats around the table.
        using var hidden = context.HideFloats();
        EnsureStructure();
        if (_gridRows == 0 && Caption == null)
            return SpacePlan.Empty;

        var fragment = Plan(available, context);
        return fragment.Kind switch
        {
            SpacePlanKind.Wrap => SpacePlan.Wrap,
            SpacePlanKind.Partial => SpacePlan.Partial(_width, fragment.Height),
            _ => SpacePlan.Full(_width, fragment.Height),
        };
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (_done)
            return;

        using var hidden = context.HideFloats();
        EnsureStructure();
        if (_gridRows == 0 && Caption == null)
        {
            _done = true;
            return;
        }

        var fragment = Plan(available, context);
        if (fragment.Kind == SpacePlanKind.Wrap)
            return;

        using var tag = context.Tag("Table", content: false);

        if (fragment.CaptionAbove > 0)
            DrawCaption(0, fragment.CaptionAbove, context);

        if (_placed.Count > 0 || !_rowsDone)
        {
            PaintBackgrounds(fragment, context);
            DrawContent(fragment, context);
        }

        if (fragment.CaptionBelow > 0)
            DrawCaption(fragment.Height - fragment.CaptionBelow, fragment.CaptionBelow, context);

        _started = true;
        _nextRow = fragment.NextRow;
        _resumed = fragment.NextResumed;
        _rowsDone = fragment.RowsDone;
        _done = fragment.Done;
        _planned = null;
    }

    private void DrawCaption(float y, float height, LayoutContext context)
    {
        using var tag = context.Tag("Caption", content: false);
        context.Canvas.Translate(0, y);
        Caption!.Draw(new Size(_width, height), context);
        context.Canvas.Translate(0, -y);
    }

    /// <summary>
    /// Paints what lies behind the content of the rows on this page: the background and the border of the
    /// table, then for every cell the backgrounds of its column group, its column, its row group, its row and
    /// its own, then the borders of the cells.
    /// </summary>
    private void PaintBackgrounds(in Fragment fragment, LayoutContext context)
    {
        if (!Css)
            return;

        var canvas = context.Canvas;
        var height = fragment.BoxBottom - fragment.BoxTop;
        if (Background is { } background)
            canvas.FillRectangle(0, fragment.BoxTop, _width, height, default, background, BackgroundAlpha);

        if (!Collapsed)
            PaintBox(canvas, 0, fragment.BoxTop, _width, height, Border, fragment.TopEdge, fragment.BottomEdge);

        var bands = Columns.Count > 0 ? (Left: _left[0], Right: _right[Columns.Count - 1]) : (Left: 0f, Right: _width);
        foreach (var (row, section, index, x, y, width, cellHeight, cut, carried) in CellsOnPage(fragment))
        {
            var placed = section.Cells[index];
            var cell = placed.Cell;

            for (var c = placed.Column; c < placed.Column + placed.ColumnSpan; c++)
            {
                if (ColumnBand(c) is not { } column)
                    continue;

                var left = Math.Max(x, _left[c]);
                var right = Math.Min(x + width, _right[c]);
                if (column.GroupBackground is { } group)
                    canvas.FillRectangle(left, y, right - left, cellHeight, default, group, column.GroupBackgroundAlpha);
                if (column.Paint is { } painted)
                    PaintBand(canvas, painted, (_left[c], RowsTop(), _right[c] - _left[c], RowsBottom() - RowsTop()), (left, y, right - left, cellHeight));
                else if (column.Background is { } own)
                    canvas.FillRectangle(left, y, right - left, cellHeight, default, own, column.BackgroundAlpha);
            }

            if (section.Band(placed.Row) is { } band)
            {
                var placedRow = _placed[row];
                if (band.GroupPaint is { } groupPaint)
                {
                    var (top, bottom) = GroupExtent(row);
                    PaintBand(canvas, groupPaint, (bands.Left, top, bands.Right - bands.Left, bottom - top), (x, y, width, cellHeight));
                }
                else if (band.GroupBackground is { } group)
                {
                    canvas.FillRectangle(x, y, width, cellHeight, default, group, band.GroupBackgroundAlpha);
                }

                if (band.Paint is { } rowPaint)
                    PaintBand(canvas, rowPaint, (bands.Left, placedRow.Y, bands.Right - bands.Left, placedRow.Height), (x, y, width, cellHeight));
                else if (band.Background is { } rowFill)
                    canvas.FillRectangle(x, y, width, cellHeight, default, rowFill, band.BackgroundAlpha);
            }

            // An empty cell that asks to be hidden loses its own background and border, but Chrome still
            // paints the row, the group and the column behind it.
            if (cell.HideWhenEmpty && !Collapsed)
                continue;

            var rounded = false;
            if (cell.Paint is { } paint)
                rounded = PaintCell(canvas, paint, x, y, width, cellHeight, cut, carried);
            else if (cell.Background is { } fill)
                canvas.FillRectangle(x, y, width, cellHeight, default, fill, cell.BackgroundAlpha);

            // A cell the page breaks is sliced there, as a browser slices it: no border where it breaks.
            if (!Collapsed && !rounded)
                PaintBox(canvas, x, y, width, cellHeight, cell.Border, top: !carried, bottom: !cut);
        }

        if (Collapsed)
            PaintCollapsedBorders(context);
    }

    /// <summary>Where the rows placed on this page begin.</summary>
    private float RowsTop() => _placed.Count > 0 ? _placed[0].Y : 0;

    /// <summary>Where the rows placed on this page end.</summary>
    private float RowsBottom() => _placed.Count > 0 ? _placed[^1].Y + _placed[^1].Height : 0;

    /// <summary>
    /// The top and the bottom of the rows of the row group (a &lt;tbody&gt;, say) the placed row belongs
    /// to, as far as they are placed on this page.
    /// </summary>
    private (float Top, float Bottom) GroupExtent(int row)
    {
        var section = _placed[row].Section;
        var first = row;
        while (first > 0 && _placed[first - 1].Section == section && section.Band(_placed[first].Row) is { GroupStart: false })
            first--;

        var last = row;
        while (last + 1 < _placed.Count && _placed[last + 1].Section == section && section.Band(_placed[last].Row) is { GroupEnd: false })
            last++;

        return (_placed[first].Y, _placed[last].Y + _placed[last].Height);
    }

    /// <summary>
    /// Paints the pictures and gradients of a row, a group or a column laid out over the whole of it, as
    /// much of them as shows through one cell.
    /// </summary>
    private static void PaintBand(Canvas canvas, BoxPaint paint, (float X, float Y, float Width, float Height) band, (float X, float Y, float Width, float Height) cell)
    {
        if (band.Width <= 0 || band.Height <= 0 || cell.Width <= 0 || cell.Height <= 0)
            return;

        canvas.BeginGroup();
        canvas.RectanglePath(cell.X, cell.Y, cell.Width, cell.Height, default);
        canvas.ClipPath(evenOdd: false);
        BoxPainter.PaintBehind(canvas, paint, band.X, band.Y, band.Width, band.Height, default, border: false);
        canvas.EndGroup();
    }

    /// <summary>
    /// Paints a cell with more than a colour behind it: its shadows, its background and, where its corners
    /// are rounded and borders are kept apart, its border too, which follows the corners. A cell the page
    /// breaks is painted as one box cut at the fold. Returns whether the border was painted.
    /// </summary>
    private bool PaintCell(Canvas canvas, BoxPaint paint, float x, float y, float width, float height, bool cut, bool carried)
    {
        // Collapsed borders belong to the table and are drawn square, and cells there cast no shadows; the
        // background is still cut off at the rounded corners, as a browser prints it.
        var rounded = !Collapsed && paint.Radii.Any && paint.HasBorder;

        // A collapsed border is shared: half of it lies in the cell, and the padding begins there.
        if (Collapsed)
        {
            paint = paint with
            {
                Shadows = [],
                InsetShadows = [],
                Left = paint.Left with { Width = paint.Left.Width / 2 },
                Top = paint.Top with { Width = paint.Top.Width / 2 },
                Right = paint.Right with { Width = paint.Right.Width / 2 },
                Bottom = paint.Bottom with { Width = paint.Bottom.Width / 2 },
            };
        }

        // Where the page cuts the cell, the box reaches on past the fold, so that neither its corners nor its
        // border show there.
        var reach = paint.Overhang + paint.Top.Width + paint.Bottom.Width + (width / 2) + 1;
        var top = carried ? y - reach : y;
        var whole = height + (carried ? reach : 0) + (cut ? reach : 0);
        var sliced = cut || carried;
        if (sliced)
        {
            var over = paint.Overhang + 1;
            canvas.BeginGroup();
            canvas.RectanglePath(x - over, y, width + (2 * over), height, default);
            canvas.ClipPath(evenOdd: false);
        }

        var radii = paint.Radii.Any ? paint.Radii.Resolve(width, whole) : default;
        BoxPainter.PaintBehind(canvas, paint, x, top, width, whole, radii, border: rounded);

        if (sliced)
            canvas.EndGroup();

        return rounded;
    }

    /// <summary>A cell as it is drawn on this page: the box it takes and whether the page cuts it.</summary>
    private readonly record struct CellOnPage(int Row, Section Section, int Index, float X, float Y, float Width, float Height, bool Cut, bool Carried);

    private readonly List<CellOnPage> _cells = [];

    /// <summary>
    /// The cells of the rows placed on this page, each with the box it takes here. A cell that began on a
    /// page before is drawn from the first row of this one, and one that goes on past the last row placed
    /// here is cut where the page ends.
    /// </summary>
    private List<CellOnPage> CellsOnPage(in Fragment fragment)
    {
        _cells.Clear();
        for (var p = 0; p < _placed.Count; p++)
        {
            var placedRow = _placed[p];
            var section = placedRow.Section;
            var firstOfSection = p == 0 || _placed[p - 1].Section != section;
            var from = firstOfSection ? section.GroupStart[placedRow.Row] : placedRow.Row;

            for (var r = from; r <= placedRow.Row; r++)
            {
                for (var i = section.FirstCell[r]; i < section.FirstCell[r + 1]; i++)
                {
                    var cell = section.Cells[i];
                    if (cell.Cell.Missing)
                        continue;

                    // A cell that began above the first row of this page is drawn from that row.
                    if (r < placedRow.Row && cell.Row + cell.RowSpan - 1 < placedRow.Row)
                        continue;

                    var last = cell.Row + cell.RowSpan - 1;
                    var bottomIndex = p;
                    while (bottomIndex + 1 < _placed.Count && _placed[bottomIndex + 1].Section == section && _placed[bottomIndex + 1].Row <= last)
                        bottomIndex++;

                    var bottom = _placed[bottomIndex];
                    var cut = bottom.Row < last || bottom.Cut;
                    var carried = section == _body && (cell.Row < fragment.FirstBodyRow || (cell.Row == fragment.FirstBodyRow && _resumed));
                    _cells.Add(new CellOnPage(
                        p,
                        section,
                        i,
                        _left[cell.Column],
                        placedRow.Y,
                        CellWidth(cell),
                        bottom.Y + bottom.Height - placedRow.Y,
                        cut,
                        carried));
                }
            }
        }

        return _cells;
    }

    /// <summary>Draws what the cells hold, row by row, each row a row of the tagged table.</summary>
    private void DrawContent(in Fragment fragment, LayoutContext context)
    {
        var cells = CellsOnPage(fragment);
        var next = 0;
        for (var p = 0; p < _placed.Count; p++)
        {
            // A row of a tagged table is a structure element of its own, holding its cells.
            using var tag = context.Tag("TR", content: false);
            while (next < cells.Count && cells[next].Row == p)
                DrawCell(cells[next++], context);
        }
    }

    private void DrawCell(in CellOnPage onPage, LayoutContext context)
    {
        var section = onPage.Section;
        var placed = section.Cells[onPage.Index];
        var cell = placed.Cell;

        using var tag = context.Tag(cell.Header || section.IsHeader ? "TH" : "TD", content: false);
        if (context.CurrentStructure is { } structure)
        {
            structure.ColumnSpan = placed.ColumnSpan;
            structure.RowSpan = placed.RowSpan;
        }

        var left = Inset(section, onPage.Index, 0);
        var top = onPage.Carried ? 0 : Inset(section, onPage.Index, 1);
        var width = InnerWidth(section, onPage.Index, onPage.Width);
        var height = Math.Max(0, onPage.Height - top - Inset(section, onPage.Index, 3));
        var x = onPage.X + left;
        var y = onPage.Y + top;

        var size = new Size(width, height);
        var plan = cell.Child.Measure(size, context);

        // Nothing of a cell of markup fits here: the table has drawn its box, and what it holds waits for
        // the next page. A cell of the fluent API draws its own box, so it is drawn all the same.
        if (plan.IsWrap && Css)
            return;

        // A cell broken by the page starts at the top of its box on every page, as a browser draws it.
        var alignment = onPage.Cut || onPage.Carried ? CellAlignment.Top : cell.Alignment;
        if (alignment != CellAlignment.Stretch && plan.HasContent)
        {
            var offset = alignment switch
            {
                CellAlignment.Middle => (height - plan.Height) / 2,
                CellAlignment.Bottom => height - plan.Height,
                _ => 0,
            };

            offset = Math.Max(0, offset);
            y += offset;
            size = new Size(width, Math.Max(plan.Height, height - offset));
        }

        // Cells whose content is finished still draw their background and borders, so a row that
        // continues on the next page (or has empty cells) keeps its grid.
        var previous = context.DrawEmptyDecorations;
        context.Canvas.Translate(x, y);
        context.DrawEmptyDecorations = previous || !plan.HasContent;
        cell.Child.Draw(size, context);
        context.DrawEmptyDecorations = previous;
        context.Canvas.Translate(-x, -y);
    }

    internal override void Reset()
    {
        _planned = null;
        _nextRow = 0;
        _resumed = false;
        _started = false;
        _rowsDone = false;
        _done = false;
        ResetCells(HeaderCells);
        ResetCells(Cells);
        ResetCells(FooterCells);
        Caption?.Reset();
    }
}
