using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>What one end of a track's size says: a length, a share of what is left, or what its content needs.</summary>
internal enum GridSizeKind : byte { Fixed, Auto, MinContent, MaxContent, Flex, FitContent }

/// <summary>
/// One of the two sizes a track is held between. A fixed size carries its length, a share of what is
/// left (<c>fr</c>) its factor, and <c>fit-content()</c> the length it stops growing at.
/// </summary>
internal readonly record struct GridSize(GridSizeKind Kind, CssLength Length = default, float Flex = 0)
{
    public static readonly GridSize Auto = new(GridSizeKind.Auto);

    /// <summary>True where the size comes from what the track holds rather than being stated.</summary>
    public bool Intrinsic => Kind is GridSizeKind.Auto or GridSizeKind.MinContent or GridSizeKind.MaxContent or GridSizeKind.FitContent;
}

/// <summary>The smallest and the largest a track may be: what <c>minmax()</c> states, and what every other size stands for.</summary>
internal readonly record struct GridTrack(GridSize Min, GridSize Max)
{
    public static readonly GridTrack Auto = new(GridSize.Auto, GridSize.Auto);
}

/// <summary>
/// One piece of a list of tracks as it was written: names for the line where it stands, a track, or a
/// <c>repeat()</c> whose count is only known once the grid knows how much room it has.
/// </summary>
internal readonly record struct GridTemplateEntry(string[]? Names, GridTrack? Track, GridTemplateEntry[]? Repeat, bool Fit = false);

/// <summary>
/// A line an item of a grid starts or ends at: a number counted from either end, the n-th line of a name,
/// a number of tracks to span, or nothing at all, which leaves the item to be placed in the next free
/// place. A name alone (<see cref="Number"/> of zero) first looks for the lines an area of that name made.
/// </summary>
internal readonly record struct GridLine(int Number, string? Name, bool Span)
{
    public bool IsAuto => Number == 0 && Name == null && !Span;
}

/// <summary>How an item sits in its area, or how the tracks sit in the grid: what the CSS alignment keywords come to.</summary>
internal enum GridAlign : byte { Stretch, Start, End, Center, Baseline }

/// <summary>
/// Where the tracks of a grid, or the lines of a flexible box that wraps, go when they do not fill it, as
/// <c>justify-content</c> and <c>align-content</c> say. <see cref="Normal"/> stretches them.
/// </summary>
internal enum ContentDistribution : byte { Normal, Start, End, Center, SpaceBetween, SpaceAround, SpaceEvenly, Stretch }

/// <summary>An item of a grid: where it asks to be placed, and how it sits in the area it is given.</summary>
internal sealed class GridItem : ContainerElement
{
    public GridLine RowStart, RowEnd, ColumnStart, ColumnEnd;

    /// <summary>The <c>order</c> it is placed and drawn in; items of the same order keep the order they were written in.</summary>
    public int Order;

    public GridAlign? JustifySelf, AlignSelf;

    /// <summary>Where the grid placed it, counted in tracks from the first one, and how many tracks it covers.</summary>
    internal int Row, RowSpan = 1, Column, ColumnSpan = 1;

    /// <summary>Where it stands in the order the items are drawn in.</summary>
    internal int Index;

    /// <summary>What it needs across, worked out once: the narrowest it can be, and its width when nothing wraps it.</summary>
    internal float MinContent = float.NaN, MaxContent = float.NaN;
}

/// <summary>
/// A grid: rows and columns of tracks sized from what they state and from what the items in them hold,
/// as the CSS grid layout sizes them, with the items placed by the lines they name or else in the next
/// free place. A grid taller than the page breaks between its rows; a row that does not fit in what is
/// left of a page is split there, each of its items carrying on over the page, as Chrome prints it.
/// </summary>
internal sealed class GridElement : Element
{
    /// <summary>
    /// The furthest line an item may name and the most tracks it may span. A browser clamps such numbers
    /// too; without a limit one rule could ask for a grid of a billion tracks.
    /// </summary>
    public const int MaxLine = 1000;

    /// <summary>The most grid cells the places of the items are worked out in; items beyond it share the last track.</summary>
    private const int MaxCells = 1 << 22;

    /// <summary>The most tracks a grid has along either axis.</summary>
    private const int MaxTracks = 100_000;

    public readonly List<GridItem> Items = [];

    public GridTemplateEntry[] Columns = [];

    public GridTemplateEntry[] Rows = [];

    /// <summary>The sizes of the tracks the template does not state, taken in turn.</summary>
    public GridTrack[] AutoColumns = [GridTrack.Auto];

    public GridTrack[] AutoRows = [GridTrack.Auto];

    /// <summary>The named areas of <c>grid-template-areas</c>: first row, first column, and the lines they end at.</summary>
    public Dictionary<string, (int Row, int Column, int RowEnd, int ColumnEnd)>? Areas;

    /// <summary>How many rows and columns the areas take up, which the explicit grid is at least as large as.</summary>
    public int AreaRows, AreaColumns;

    /// <summary>Whether items without a place of their own fill columns rather than rows, and whether they go back to fill holes.</summary>
    public bool ColumnFlow, Dense;

    public float RowGap, ColumnGap;

    public GridAlign JustifyItems, AlignItems;

    public ContentDistribution JustifyContent, AlignContent;

    /// <summary>The height the grid was given for its content, where it was given one, which its rows share out.</summary>
    public CssLength? Height;

    /// <summary>
    /// The least height the grid was given for its content, where it was given one. Rows that together are
    /// shorter share out the rest as they would share out a height, which is what stretches a sidebar down
    /// a grid of a <c>min-height</c>.
    /// </summary>
    public CssLength? MinHeight;

    /// <summary>
    /// True for a grid that stands in a line of text (<c>inline-grid</c>), which is as wide as its tracks
    /// rather than as wide as the line.
    /// </summary>
    public bool ShrinkWrap;

    /// <summary>
    /// True for a grid whose text reads right to left: its first column stands on the right and the lines
    /// between columns are counted from there, which is the grid worked out from the left and drawn
    /// mirrored, each item's own content the right way round.
    /// </summary>
    public bool RightToLeft;

    /// <summary>How wide the grid being drawn is, which a grid that reads right to left is mirrored across.</summary>
    private float _drawnWidth;

    private Plan? _plan;

    /// <summary>The first row not yet drawn in full, and how much of it a page before this one already drew.</summary>
    private int _row;

    private bool _resumed;

    /// <summary>The items of the page being drawn, gathered row by row and then drawn in the order the markup gives them.</summary>
    private readonly List<(GridItem Item, float X, float Y, Size Size, bool Finished)> _drawing = [];

    private sealed class Plan
    {
        /// <summary>The room the plan was made for, and whether the grid was to be only as wide as its tracks.</summary>
        public float Key;
        public bool Shrunk;

        public float Width;
        public int RowCount, ColumnCount;
        public float[] ColumnPosition = [], ColumnSize = [];
        public float[] RowSize = [], RowFirst = [];
        public bool[] RowCollapsed = [];
        public GridTrack[] RowTracks = [];

        /// <summary>For every row, the first row of the band it belongs to and the last: rows tied together by items spanning them.</summary>
        public int[] BandStart = [], BandEnd = [];

        /// <summary>The items in the order they are drawn, and for every row the items that start in it.</summary>
        public GridItem[] Order = [];
        public List<GridItem>?[] Starting = [];

        /// <summary>Where the first row starts, where the rows of a grid of a stated height are not at its top.</summary>
        public float RowOffset;
        public float[] RowExtra = [];

        /// <summary>For each row, how far below its top the baseline its items line up on runs.</summary>
        public float[] RowBaseline = [];
    }

    // ---- laying out ----

    private Plan Arrange(float width, LayoutContext context)
    {
        var shrink = ShrinkWrap || context.ShrinkToFit;
        if (_plan != null && Math.Abs(_plan.Key - width) < Size.Epsilon && _plan.Shrunk == shrink)
            return _plan;

        // What the grid is placed in is as wide as the grid; what the grid holds is not.
        var previous = context.ShrinkToFit;
        context.ShrinkToFit = false;
        try
        {
            var plan = Build(width, shrink, context);
            _plan = plan;
            return plan;
        }
        finally
        {
            context.ShrinkToFit = previous;
        }
    }

    private Plan Build(float width, bool shrink, LayoutContext context)
    {
        var height = DefiniteHeight(context);
        var (columns, columnNames, columnRepeat) = Expand(Columns, width, ColumnGap, context);
        var (rows, rowNames, rowRepeat) = Expand(Rows, height, RowGap, context);

        AddAreas(columns, columnNames, rows, rowNames);

        var order = Items.Count > 0 && Items.Exists(item => item.Order != 0)
            ? [.. Items.Select((item, index) => (item, index)).OrderBy(pair => pair.item.Order).ThenBy(pair => pair.index).Select(pair => pair.item)]
            : Items.ToArray();

        var (rowOffset, rowCount, columnOffset, columnCount) = Place(order, rows.Count, columns.Count, rowNames, columnNames);
        for (var i = 0; i < order.Length; i++)
            order[i].Index = i;

        var plan = new Plan { Key = width, Shrunk = shrink, Width = width, Order = order, RowCount = rowCount, ColumnCount = columnCount };
        var columnTracks = Implicit(columns, AutoColumns, columnOffset, columnCount);
        var rowTracks = Implicit(rows, AutoRows, rowOffset, rowCount);

        // Tracks repeated to fill the room the grid has collapse to nothing where they hold no item.
        var columnCollapsed = Collapsed(columnRepeat, columnOffset, columnCount, order, columns: true);
        var rowCollapsed = Collapsed(rowRepeat, rowOffset, rowCount, order, columns: false);

        // The columns first: what the items need across, in the room the grid has.
        if (shrink)
        {
            // A grid only as wide as its tracks is as wide as they are when nothing wraps, but no wider than
            // the room it has and no narrower than they can be.
            var widest = Total(SizeTracks(columnTracks, columnCollapsed, order, true, null, Constraint.MaxContent, ColumnGap, width, context), columnCollapsed, ColumnGap);
            var narrowest = Total(SizeTracks(columnTracks, columnCollapsed, order, true, null, Constraint.MinContent, ColumnGap, width, context), columnCollapsed, ColumnGap);
            plan.Width = Math.Max(narrowest, Math.Min(widest, width));
        }

        var columnSizes = SizeTracks(columnTracks, columnCollapsed, order, true, plan.Width, Constraint.Definite, ColumnGap, plan.Width, context, JustifyContent is ContentDistribution.Normal or ContentDistribution.Stretch);
        plan.ColumnSize = columnSizes;
        plan.ColumnPosition = Positions(columnSizes, columnCollapsed, ColumnGap, plan.Width, JustifyContent, out _, out _);

        // Then the rows: what each item needs down, at the width its columns now have, those lined up on
        // their text pushed down as far as lining them up takes.
        Baselines(plan, context);
        var definite = height;
        var stretch = AlignContent is ContentDistribution.Normal or ContentDistribution.Stretch;
        var rowSizes = SizeTracks(rowTracks, rowCollapsed, order, false, definite, definite == null ? Constraint.MaxContent : Constraint.Definite, RowGap, plan.Width, context,
            stretch, plan);

        // A grid shorter than the least it may be is as tall as that, and its rows are sized again in it.
        if (definite == null && Definite(MinHeight, context) is { } least && least > Total(rowSizes, rowCollapsed, RowGap) + Size.Epsilon)
        {
            definite = least;
            rowSizes = SizeTracks(rowTracks, rowCollapsed, order, false, definite, Constraint.Definite, RowGap, plan.Width, context, stretch, plan);
        }
        plan.RowSize = rowSizes;
        plan.RowFirst = (float[])rowSizes.Clone();
        plan.RowCollapsed = rowCollapsed;
        plan.RowTracks = rowTracks;

        // Rows of a grid given a height are placed in it as align-content says.
        plan.RowExtra = new float[rowCount];
        if (definite is { } room)
        {
            Positions(rowSizes, rowCollapsed, RowGap, room, AlignContent, out var leading, out var between);
            plan.RowOffset = leading;
            for (var i = 0; i < rowCount; i++)
                plan.RowExtra[i] = between;
        }

        Bands(plan);
        return plan;
    }

    /// <summary>
    /// The areas make the grid at least as large as they are, and give their names to its lines. The
    /// tracks they add beyond the template are sized as the tracks the template does not state.
    /// </summary>
    private void AddAreas(List<GridTrack> columns, List<List<string>?> columnNames, List<GridTrack> rows, List<List<string>?> rowNames)
    {
        var stated = columns.Count;
        while (columns.Count < AreaColumns)
        {
            columns.Add(AutoColumns[(columns.Count - stated) % AutoColumns.Length]);
            columnNames.Add(null);
        }

        stated = rows.Count;
        while (rows.Count < AreaRows)
        {
            rows.Add(AutoRows[(rows.Count - stated) % AutoRows.Length]);
            rowNames.Add(null);
        }

        if (Areas == null)
            return;

        foreach (var (name, area) in Areas)
        {
            Name(rowNames, area.Row, name + "-start");
            Name(rowNames, area.RowEnd, name + "-end");
            Name(columnNames, area.Column, name + "-start");
            Name(columnNames, area.ColumnEnd, name + "-end");
        }
    }

    /// <summary>The height the grid's rows share out, where it was told one it can know.</summary>
    private float? DefiniteHeight(LayoutContext context) =>
        Definite(Height, context) is { } height ? Math.Max(height, Definite(MinHeight, context) ?? 0) : null;

    private static float? Definite(CssLength? length, LayoutContext context)
    {
        if (length is not { } height)
            return null;

        if (height.Percent != 0 && context.ContainingHeight == null)
            return null;

        return Math.Max(0, height.Resolve(context.ContainingHeight ?? 0, context.Viewport));
    }

    private static void Name(List<List<string>?> names, int line, string name)
    {
        while (names.Count <= line)
            names.Add(null);

        (names[line] ??= []).Add(name);
    }

    /// <summary>
    /// The tracks a template states once its <c>repeat()</c> to fill the room is counted out, the names of
    /// the lines between them, and which tracks that repeat made.
    /// </summary>
    private static (List<GridTrack> Tracks, List<List<string>?> Names, (int Start, int Count, bool Fit)? Repeat) Expand(
        GridTemplateEntry[] template, float? room, float gap, LayoutContext context)
    {
        var tracks = new List<GridTrack>();
        var names = new List<List<string>?> { null };
        (int, int, bool)? repeat = null;

        foreach (var entry in template)
        {
            if (entry.Repeat is { } inner)
            {
                var times = Repetitions(template, inner, room, gap, context);
                var start = tracks.Count;
                for (var i = 0; i < times && tracks.Count < MaxLine; i++)
                    Walk(inner, tracks, names);

                repeat = (start, tracks.Count - start, entry.Fit);
                continue;
            }

            Walk([entry], tracks, names);
        }

        return (tracks, names, repeat);

        static void Walk(GridTemplateEntry[] entries, List<GridTrack> tracks, List<List<string>?> names)
        {
            foreach (var entry in entries)
            {
                if (entry.Names is { } lineNames)
                    (names[^1] ??= []).AddRange(lineNames);

                if (entry.Track is { } track && tracks.Count < MaxLine)
                {
                    tracks.Add(track);
                    names.Add(null);
                }
            }
        }
    }

    /// <summary>
    /// How many times a <c>repeat(auto-fill, …)</c> repeats: as often as its tracks fit beside the rest in
    /// the room the grid has, and once where that room is not known.
    /// </summary>
    private static int Repetitions(GridTemplateEntry[] template, GridTemplateEntry[] inner, float? room, float gap, LayoutContext context)
    {
        if (room is not { } space)
            return 1;

        float Track(GridTrack track)
        {
            // A track is counted at the largest it may be where that is stated, and at the smallest otherwise.
            var size = track.Max.Kind == GridSizeKind.Fixed ? track.Max : track.Min.Kind == GridSizeKind.Fixed ? track.Min : default;
            var points = size.Kind == GridSizeKind.Fixed ? Math.Max(0, size.Length.Resolve(space, context.Viewport)) : 0;
            if (track.Min.Kind == GridSizeKind.Fixed)
                points = Math.Max(points, track.Min.Length.Resolve(space, context.Viewport));

            return points;
        }

        float other = 0, repeated = 0;
        int otherCount = 0, repeatedCount = 0;
        foreach (var entry in template)
        {
            if (entry.Track is { } track)
            {
                other += Track(track);
                otherCount++;
            }
        }

        foreach (var entry in inner)
        {
            if (entry.Track is { } track)
            {
                repeated += Track(track);
                repeatedCount++;
            }
        }

        if (repeatedCount == 0)
            return 1;

        // Each repetition brings its tracks and the gaps between them and the tracks before.
        var each = repeated + (gap * repeatedCount);
        var left = space - other - (gap * Math.Max(0, otherCount - 1)) + gap;
        if (otherCount == 0)
            left = space + gap;

        if (each <= Size.Epsilon)
            return 1;

        var times = (int)Math.Floor((left + Size.Epsilon) / each);
        return Math.Clamp(times, 1, Math.Max(1, MaxLine / repeatedCount));
    }

    /// <summary>The tracks of the whole grid: those the template states, and those its items made beyond them.</summary>
    private static GridTrack[] Implicit(List<GridTrack> explicitTracks, GridTrack[] auto, int offset, int count)
    {
        var tracks = new GridTrack[count];
        for (var i = 0; i < count; i++)
        {
            var index = i - offset;
            if (index >= 0 && index < explicitTracks.Count)
            {
                tracks[i] = explicitTracks[index];
            }
            else if (index >= explicitTracks.Count)
            {
                tracks[i] = auto[(index - explicitTracks.Count) % auto.Length];
            }
            else
            {
                // Tracks before the first line are taken from the end of the list, counting backwards.
                var back = (-index - 1) % auto.Length;
                tracks[i] = auto[auto.Length - 1 - back];
            }
        }

        return tracks;
    }

    private static bool[] Collapsed((int Start, int Count, bool Fit)? repeat, int offset, int count, GridItem[] items, bool columns)
    {
        var collapsed = new bool[count];
        if (repeat is not { Fit: true } fit)
            return collapsed;

        for (var i = 0; i < fit.Count; i++)
        {
            var index = offset + fit.Start + i;
            if (index < count)
                collapsed[index] = true;
        }

        foreach (var item in items)
        {
            var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
            for (var i = start; i < start + span && i < count; i++)
                collapsed[i] = false;
        }

        return collapsed;
    }

    // ---- placing the items ----

    /// <summary>
    /// Puts every item in its place: first those that state both lines, then those tied to a row (or a
    /// column, where the grid fills columns), then the rest in the next free place, as CSS orders it.
    /// Returns how many tracks the grid grew by before its first line and how many it has in all.
    /// </summary>
    private (int RowOffset, int RowCount, int ColumnOffset, int ColumnCount) Place(
        GridItem[] items, int explicitRows, int explicitColumns, List<List<string>?> rowNames, List<List<string>?> columnNames)
    {
        // Every line is first worked out in the lines of the explicit grid, where the first line is 0 and
        // lines before it are negative; an item that is not tied to a line along an axis has none there.
        var spans = new (int? Start, int Span, int? Other, int OtherSpan)[items.Length];
        var majorExplicit = ColumnFlow ? explicitColumns : explicitRows;
        var minorExplicit = ColumnFlow ? explicitRows : explicitColumns;
        var majorNames = ColumnFlow ? columnNames : rowNames;
        var minorNames = ColumnFlow ? rowNames : columnNames;

        int minorMin = 0, minorMax = minorExplicit, majorMin = 0, majorMax = majorExplicit;
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var (rowStart, rowEnd, columnStart, columnEnd) = (item.RowStart, item.RowEnd, item.ColumnStart, item.ColumnEnd);
            var major = ColumnFlow
                ? Resolve(columnStart, columnEnd, majorNames, majorExplicit)
                : Resolve(rowStart, rowEnd, majorNames, majorExplicit);
            var minor = ColumnFlow
                ? Resolve(rowStart, rowEnd, minorNames, minorExplicit)
                : Resolve(columnStart, columnEnd, minorNames, minorExplicit);

            spans[i] = (major.Start, major.Span, minor.Start, minor.Span);
            if (minor.Start is { } m)
            {
                minorMin = Math.Min(minorMin, m);
                minorMax = Math.Max(minorMax, m + minor.Span);
            }

            if (major.Start is { } j)
            {
                majorMin = Math.Min(majorMin, j);
                majorMax = Math.Max(majorMax, j + major.Span);
            }
        }

        // An item too wide for the columns the template states widens the grid, not the other way round.
        foreach (var span in spans)
        {
            if (span.Other == null)
                minorMax = Math.Max(minorMax, minorMin + span.OtherSpan);
        }

        var minorCount = Math.Clamp(minorMax - minorMin, 1, MaxTracks);
        var majorLimit = Math.Clamp(MaxCells / minorCount, 1, MaxTracks);
        var occupied = new Occupancy(minorCount);

        int[] majorAt = new int[items.Length], minorAt = new int[items.Length];

        // 1. Items that state both lines are where they say.
        for (var i = 0; i < items.Length; i++)
        {
            if (spans[i] is { Start: { } major, Other: { } minor } span)
            {
                majorAt[i] = Math.Min(major - majorMin, majorLimit - 1);
                minorAt[i] = minor - minorMin;
                occupied.Mark(majorAt[i], minorAt[i], Math.Min(span.Span, majorLimit - majorAt[i]), span.OtherSpan);
            }
        }

        // 2. Items tied to a row find the first free place along it.
        var cursors = new Dictionary<int, int>();
        for (var i = 0; i < items.Length; i++)
        {
            if (spans[i] is not { Start: { } major, Other: null } span)
                continue;

            var row = Math.Min(major - majorMin, majorLimit - 1);
            var height = Math.Min(span.Span, majorLimit - row);
            var column = Dense ? 0 : cursors.GetValueOrDefault(row);
            while (column + span.OtherSpan <= minorCount && !occupied.Free(row, column, height, span.OtherSpan))
                column++;

            // Where the row is full the item stands at its end, over whatever is there.
            if (column + span.OtherSpan > minorCount)
                column = Math.Max(0, minorCount - span.OtherSpan);

            majorAt[i] = row;
            minorAt[i] = column;
            occupied.Mark(row, column, height, span.OtherSpan);
            cursors[row] = column + span.OtherSpan;
        }

        // 3. The rest go in the next free place, from where the last one went or, packed densely, from the start.
        // Cells are only ever taken, never given back, so a place that was no room for an item of some size
        // is no room for the next of that size either: packed densely, each search starts where the last
        // item of the same size went rather than at the very start, which is the same place found sooner.
        int cursorMajor = 0, cursorMinor = 0;
        var lastOfSize = Dense ? new Dictionary<(int Width, int Height), (int Major, int Minor)>() : null;
        for (var i = 0; i < items.Length; i++)
        {
            if (spans[i].Start != null)
                continue;

            var span = spans[i];
            if (Dense)
                (cursorMajor, cursorMinor) = (0, 0);

            var width = Math.Min(span.OtherSpan, minorCount);
            if (span.Other is { } fixedMinor)
            {
                var column = fixedMinor - minorMin;
                if (!Dense && column < cursorMinor)
                    cursorMajor++;

                while (cursorMajor < majorLimit - 1 && !occupied.Free(cursorMajor, column, Math.Min(span.Span, majorLimit - cursorMajor), width))
                    cursorMajor++;

                cursorMinor = column;
            }
            else
            {
                if (lastOfSize != null && lastOfSize.TryGetValue((width, span.Span), out var last))
                    (cursorMajor, cursorMinor) = last;

                // The search steps over what cannot hold the item: a row without a long enough run of free
                // cells, and every place that would cover a cell already taken.
                while (true)
                {
                    if (cursorMinor + width > minorCount)
                    {
                        cursorMajor++;
                        cursorMinor = 0;
                    }

                    if (cursorMajor >= majorLimit - 1)
                        break;

                    var rows = Math.Min(span.Span, majorLimit - cursorMajor);
                    if (occupied.Narrow(cursorMajor, rows, width) is var narrow and >= 0)
                    {
                        (cursorMajor, cursorMinor) = (narrow + 1, 0);
                        continue;
                    }

                    var taken = occupied.LastTaken(cursorMajor, cursorMinor, rows, width);
                    if (taken < 0)
                        break;

                    cursorMinor = taken + 1;
                }
            }

            cursorMajor = Math.Min(cursorMajor, majorLimit - 1);
            if (lastOfSize != null && span.Other == null)
                lastOfSize[(width, span.Span)] = (cursorMajor, cursorMinor);

            majorAt[i] = cursorMajor;
            minorAt[i] = cursorMinor;
            occupied.Mark(cursorMajor, cursorMinor, Math.Min(span.Span, majorLimit - cursorMajor), width);
        }

        var majorCount = Math.Max(majorMax - majorMin, 1);
        for (var i = 0; i < items.Length; i++)
        {
            var span = Math.Min(spans[i].Span, majorLimit - majorAt[i]);
            majorCount = Math.Max(majorCount, majorAt[i] + span);
        }

        majorCount = Math.Min(majorCount, majorLimit);
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var majorSpan = Math.Clamp(spans[i].Span, 1, majorCount - majorAt[i]);
            var minorSpan = Math.Clamp(spans[i].OtherSpan, 1, minorCount - minorAt[i]);
            if (ColumnFlow)
                (item.Column, item.ColumnSpan, item.Row, item.RowSpan) = (majorAt[i], majorSpan, minorAt[i], minorSpan);
            else
                (item.Row, item.RowSpan, item.Column, item.ColumnSpan) = (majorAt[i], majorSpan, minorAt[i], minorSpan);
        }

        return ColumnFlow
            ? (-minorMin, minorCount, -majorMin, majorCount)
            : (-majorMin, majorCount, -minorMin, minorCount);
    }

    /// <summary>
    /// The line an item starts at along one axis and how many tracks it spans, from the two lines it
    /// names. A start of null means it names none, and the next free place decides.
    /// </summary>
    private static (int? Start, int Span) Resolve(GridLine start, GridLine end, List<List<string>?> names, int explicitTracks)
    {
        // Of two spans only the first counts, as CSS says.
        if (start.Span && end.Span)
            end = default;

        int? from = Definite(start, names, explicitTracks, isStart: true);
        int? to = Definite(end, names, explicitTracks, isStart: false);

        if (from is { } a && to is { } b)
        {
            if (b < a)
                (a, b) = (b, a);

            return (a, Math.Clamp(Math.Max(1, b - a), 1, MaxLine));
        }

        if (from is { } first)
        {
            if (end.Span)
                return (first, SpanTo(first, end, names, explicitTracks, forward: true));

            return (first, 1);
        }

        if (to is { } last)
        {
            if (start.Span)
            {
                var span = SpanTo(last, start, names, explicitTracks, forward: false);
                return (last - span, span);
            }

            return (last - 1, 1);
        }

        // Neither end is tied to a line; a span on either says how many tracks the item covers.
        var count = start.Span ? Math.Clamp(start.Number, 1, MaxLine) : end.Span ? Math.Clamp(end.Number, 1, MaxLine) : 1;
        if ((start.Span && start.Name != null) || (end.Span && end.Name != null))
            count = 1;

        return (null, count);
    }

    /// <summary>The line a definite end stands for, or null where it is a span or nothing at all.</summary>
    private static int? Definite(GridLine line, List<List<string>?> names, int explicitTracks, bool isStart)
    {
        if (line.Span || line.IsAuto)
            return null;

        var lines = explicitTracks + 1;
        if (line.Name == null)
        {
            var number = Math.Clamp(line.Number, -MaxLine, MaxLine);
            return number > 0 ? number - 1 : lines + number;
        }

        // A name alone first means the line an area of that name begins or ends at.
        if (line.Number == 0)
        {
            var edge = line.Name + (isStart ? "-start" : "-end");
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] is { } at && at.Contains(edge))
                    return i;
            }
        }

        var nth = line.Number == 0 ? 1 : Math.Clamp(line.Number, -MaxLine, MaxLine);
        if (nth > 0)
        {
            var seen = 0;
            for (var i = 0; i < names.Count; i++)
            {
                if (names[i] is { } at && at.Contains(line.Name) && ++seen == nth)
                    return i;
            }

            // Where there are not that many lines of the name, every line past the grid is taken to bear it.
            return lines - 1 + (nth - seen);
        }
        else
        {
            var seen = 0;
            for (var i = names.Count - 1; i >= 0; i--)
            {
                if (names[i] is { } at && at.Contains(line.Name) && ++seen == -nth)
                    return i;
            }

            return -(-nth - seen);
        }
    }

    /// <summary>How many tracks a span covers from a line: a count, or as far as the n-th line of a name.</summary>
    private static int SpanTo(int from, GridLine span, List<List<string>?> names, int explicitTracks, bool forward)
    {
        var count = Math.Clamp(span.Number == 0 ? 1 : span.Number, 1, MaxLine);
        if (span.Name == null)
            return count;

        var seen = 0;
        if (forward)
        {
            for (var i = Math.Max(0, from + 1); i < names.Count; i++)
            {
                if (names[i] is { } at && at.Contains(span.Name) && ++seen == count)
                    return i - from;
            }

            return Math.Clamp(Math.Max(explicitTracks, from) + (count - seen) - from, 1, MaxLine);
        }

        for (var i = Math.Min(names.Count - 1, from - 1); i >= 0; i--)
        {
            if (names[i] is { } at && at.Contains(span.Name) && ++seen == count)
                return from - i;
        }

        return Math.Clamp(from - Math.Min(0, from) + (count - seen), 1, MaxLine);
    }

    /// <summary>Which cells of the grid are taken, a row of bits for every track along the axis the items fill.</summary>
    private sealed class Occupancy(int width)
    {
        private readonly List<ulong[]> _rows = [];
        private readonly int _words = (width + 63) / 64;

        /// <summary>The longest run of free cells in each row.</summary>
        private readonly List<int> _runs = [];

        /// <summary>The last of the rows from <paramref name="row"/> on that has no run of free cells as long as <paramref name="columns"/>, or -1.</summary>
        public int Narrow(int row, int rows, int columns)
        {
            for (var r = Math.Min(row + rows, _rows.Count) - 1; r >= row; r--)
            {
                if (_runs[r] < columns)
                    return r;
            }

            return -1;
        }

        /// <summary>The last column of the area that a cell is taken in, in any of its rows, or -1 where all of it is free.</summary>
        public int LastTaken(int row, int column, int rows, int columns)
        {
            var last = -1;
            var start = Math.Max(0, column);
            var end = Math.Min(column + columns, width);
            for (var r = row; r < row + rows && r < _rows.Count; r++)
            {
                var bits = _rows[r];
                for (var c = end - 1; c > last && c >= start; c--)
                {
                    if ((bits[c >> 6] & (1UL << (c & 63))) != 0)
                    {
                        last = c;
                        break;
                    }
                }

                if (last == end - 1)
                    break;
            }

            return last;
        }

        private int LongestRun(ulong[] bits)
        {
            int longest = 0, run = 0;
            for (var c = 0; c < width;)
            {
                var word = bits[c >> 6];
                if ((c & 63) == 0 && c + 64 <= width && (word == 0 || word == ulong.MaxValue))
                {
                    run = word == 0 ? run + 64 : 0;
                    longest = Math.Max(longest, run);
                    c += 64;
                    continue;
                }

                run = (word & (1UL << (c & 63))) == 0 ? run + 1 : 0;
                longest = Math.Max(longest, run);
                c++;
            }

            return longest;
        }

        public bool Free(int row, int column, int rows, int columns)
        {
            for (var r = row; r < row + rows && r < _rows.Count; r++)
            {
                if (Any(_rows[r], column, column + columns))
                    return false;
            }

            return true;
        }

        public void Mark(int row, int column, int rows, int columns)
        {
            column = Math.Clamp(column, 0, width);
            var end = Math.Clamp(column + columns, column, width);
            while (_rows.Count < row + rows)
            {
                _rows.Add(new ulong[_words]);
                _runs.Add(width);
            }

            for (var r = row; r < row + rows; r++)
            {
                var bits = _rows[r];
                for (var c = column; c < end;)
                {
                    var word = c >> 6;
                    var first = c & 63;
                    var last = Math.Min(64, first + (end - c));
                    var mask = (last == 64 ? ulong.MaxValue : (1UL << last) - 1) & ~((1UL << first) - 1);
                    bits[word] |= mask;
                    c += last - first;
                }

                if (end > column)
                    _runs[r] = LongestRun(bits);
            }
        }

        private static bool Any(ulong[] bits, int start, int end)
        {
            start = Math.Max(0, start);
            end = Math.Min(end, bits.Length * 64);
            for (var c = start; c < end;)
            {
                var word = c >> 6;
                var first = c & 63;
                var last = Math.Min(64, first + (end - c));
                var mask = (last == 64 ? ulong.MaxValue : (1UL << last) - 1) & ~((1UL << first) - 1);
                if ((bits[word] & mask) != 0)
                    return true;

                c += last - first;
            }

            return false;
        }
    }

    // ---- sizing the tracks ----

    /// <summary>
    /// Whether the tracks are sized for the room the grid has, or for the narrowest or the widest the grid
    /// can be, which is what a box only as wide as its content asks of it.
    /// </summary>
    private enum Constraint : byte { Definite, MinContent, MaxContent }

    /// <summary>What an item asks of the tracks it spans: the least it may be given, what it needs at its narrowest, and at its widest.</summary>
    private readonly record struct Contribution(float Minimum, float MinContent, float MaxContent);

    /// <summary>
    /// Sizes the tracks along one axis as the CSS grid layout sizes them: each starts from what it states,
    /// grows to hold the items in it — one track at a time, then the items that span several, shortest
    /// span first — then takes its share of the room left over, the flexible ones last.
    /// </summary>
    private float[] SizeTracks(GridTrack[] definitions, bool[] collapsed, GridItem[] items, bool columns, float? room, Constraint constraint,
        float gap, float width, LayoutContext context, bool stretch = false, Plan? plan = null)
    {
        var count = definitions.Length;
        var tracks = new TrackState[count];
        var viewport = context.Viewport;

        for (var i = 0; i < count; i++)
        {
            var (min, max) = (definitions[i].Min, definitions[i].Max);

            // A share of a size that is not known is no size: such a track is sized by its content.
            if (min.Kind == GridSizeKind.Fixed && min.Length.Percent != 0 && room == null)
                min = GridSize.Auto;
            if (max.Kind == GridSizeKind.Fixed && max.Length.Percent != 0 && room == null)
                max = GridSize.Auto;
            if (max.Kind == GridSizeKind.FitContent && max.Length.Percent != 0 && room == null)
                max = new GridSize(GridSizeKind.MaxContent);

            // A share of what is left cannot be the least a track is, so there it means as much as its content.
            if (min.Kind == GridSizeKind.Flex)
                min = GridSize.Auto;

            var basis = room ?? 0;
            var track = new TrackState { Min = min, Max = max };
            track.Base = min.Kind == GridSizeKind.Fixed ? Math.Max(0, min.Length.Resolve(basis, viewport)) : 0;
            track.Limit = max.Kind == GridSizeKind.Fixed ? Math.Max(0, max.Length.Resolve(basis, viewport)) : float.PositiveInfinity;
            track.FitLimit = max.Kind == GridSizeKind.FitContent ? Math.Max(0, max.Length.Resolve(basis, viewport)) : float.PositiveInfinity;
            if (track.Limit < track.Base)
                track.Limit = track.Base;

            if (collapsed[i])
                track = new TrackState { Min = new GridSize(GridSizeKind.Fixed), Max = new GridSize(GridSizeKind.Fixed), Collapsed = true };

            tracks[i] = track;
        }

        // What every item asks of the tracks along this axis.
        var contributions = new Contribution[items.Length];
        var maxSpan = 1;
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
            maxSpan = Math.Max(maxSpan, span);
            contributions[i] = Contribute(item, columns, tracks, start, span, gap, width, constraint, context, plan);
        }

        // Items in a single track that does not take a share of what is left.
        var hasLimit = new bool[count];
        var limits = new float[count];
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
            if (span != 1 || start >= count)
                continue;

            ref var track = ref tracks[start];
            if (track.Collapsed || track.Max.Kind == GridSizeKind.Flex)
                continue;

            var c = contributions[i];
            switch (track.Min.Kind)
            {
                case GridSizeKind.MinContent:
                    track.Base = Math.Max(track.Base, c.MinContent);
                    break;
                case GridSizeKind.MaxContent:
                    track.Base = Math.Max(track.Base, c.MaxContent);
                    break;
                case GridSizeKind.Auto:
                    track.Base = Math.Max(track.Base, constraint switch
                    {
                        Constraint.MinContent => c.MinContent,
                        Constraint.MaxContent => c.MaxContent,
                        _ => c.Minimum,
                    });
                    break;
                default:
                    break;
            }

            var grows = track.Max.Kind switch
            {
                GridSizeKind.MinContent => c.MinContent,
                GridSizeKind.MaxContent or GridSizeKind.Auto => c.MaxContent,
                GridSizeKind.FitContent => c.MaxContent,
                _ => float.NaN,
            };

            if (!float.IsNaN(grows))
            {
                limits[start] = hasLimit[start] ? Math.Max(limits[start], grows) : grows;
                hasLimit[start] = true;
            }
        }

        for (var i = 0; i < count; i++)
        {
            ref var track = ref tracks[i];
            if (hasLimit[i])
            {
                track.Limit = float.IsPositiveInfinity(track.Limit) ? limits[i] : Math.Max(track.Limit, limits[i]);
                if (track.Max.Kind == GridSizeKind.FitContent)
                    track.Limit = Math.Max(track.Base, Math.Min(track.Limit, track.FitLimit));
            }

            if (track.Limit < track.Base)
                track.Limit = track.Base;
        }

        // Items that span several tracks, none of which takes a share of what is left, fewest tracks first.
        if (maxSpan > 1)
        {
            var bySpan = new List<int>[Math.Min(maxSpan, MaxLine) + 1];
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
                if (span < 2 || Crosses(tracks, start, span, GridSizeKind.Flex))
                    continue;

                (bySpan[Math.Min(span, bySpan.Length - 1)] ??= []).Add(i);
            }

            foreach (var group in bySpan)
            {
                if (group == null)
                    continue;

                foreach (var phase in Phases)
                    Accommodate(tracks, items, contributions, group, columns, phase, constraint, gap, flexible: false);
            }
        }

        // Items in tracks that take a share of what is left hold those open as far as their content needs.
        List<int>? flexible = null;
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
            if (Crosses(tracks, start, span, GridSizeKind.Flex))
                (flexible ??= []).Add(i);
        }

        if (flexible != null)
        {
            foreach (var phase in (Phase[])[Phase.IntrinsicMinimum, Phase.ContentMinimum, Phase.MaxContentMinimum])
                Accommodate(tracks, items, contributions, flexible, columns, phase, constraint, gap, flexible: true);
        }

        for (var i = 0; i < count; i++)
        {
            ref var track = ref tracks[i];
            if (float.IsPositiveInfinity(track.Limit) || track.Limit < track.Base)
                track.Limit = track.Base;
        }

        // The room left over goes to the tracks that may still grow, evenly; a grid as wide as its content
        // gives every track all it may take.
        var gaps = Gaps(collapsed, gap);
        if (constraint == Constraint.MaxContent)
        {
            for (var i = 0; i < count; i++)
                tracks[i].Base = Math.Max(tracks[i].Base, tracks[i].Limit);
        }
        else if (constraint == Constraint.Definite && room is { } available)
        {
            var free = available - gaps - Sum(tracks);
            Grow(tracks, free);
        }

        // Then the tracks that take a share of what is left take it.
        if (tracks.Any(track => track.Max.Kind == GridSizeKind.Flex && !track.Collapsed))
        {
            float fraction;
            if (constraint == Constraint.Definite && room is { } space)
            {
                fraction = Fraction(tracks, 0, count, space, gap, collapsed);
            }
            else if (constraint == Constraint.MinContent)
            {
                fraction = 0;
            }
            else
            {
                // Without room to share, a share is as large as it must be for every item to fit.
                fraction = 0;
                foreach (var track in tracks)
                {
                    if (track.Max.Kind == GridSizeKind.Flex && !track.Collapsed)
                        fraction = Math.Max(fraction, track.Max.Flex > 1 ? track.Base / track.Max.Flex : track.Base);
                }

                if (flexible != null)
                {
                    foreach (var index in flexible)
                    {
                        var item = items[index];
                        var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
                        fraction = Math.Max(fraction, Fraction(tracks, start, Math.Min(count, start + span), contributions[index].MaxContent, gap, collapsed));
                    }
                }
            }

            for (var i = 0; i < count; i++)
            {
                ref var track = ref tracks[i];
                if (track.Max.Kind == GridSizeKind.Flex && !track.Collapsed)
                    track.Base = Math.Max(track.Base, fraction * track.Max.Flex);
            }
        }

        // What is still left stretches the tracks sized by their content, where nothing says otherwise.
        if (stretch && constraint == Constraint.Definite && room is { } whole)
        {
            var free = whole - gaps - Sum(tracks);
            var autos = tracks.Count(track => track.Max.Kind == GridSizeKind.Auto && !track.Collapsed);
            if (free > Size.Epsilon && autos > 0)
            {
                for (var i = 0; i < count; i++)
                {
                    if (tracks[i].Max.Kind == GridSizeKind.Auto && !tracks[i].Collapsed)
                        tracks[i].Base += free / autos;
                }
            }
        }

        var sizes = new float[count];
        for (var i = 0; i < count; i++)
            sizes[i] = tracks[i].Collapsed ? 0 : tracks[i].Base;

        return sizes;
    }

    private struct TrackState
    {
        public GridSize Min, Max;
        public float Base, Limit, FitLimit, Planned;
        public bool Collapsed, Growable;
    }

    private enum Phase : byte { IntrinsicMinimum, ContentMinimum, MaxContentMinimum, Clamp, IntrinsicMaximum, MaxContentMaximum }

    private static readonly Phase[] Phases =
        [Phase.IntrinsicMinimum, Phase.ContentMinimum, Phase.MaxContentMinimum, Phase.Clamp, Phase.IntrinsicMaximum, Phase.MaxContentMaximum];

    private static bool Crosses(TrackState[] tracks, int start, int span, GridSizeKind kind)
    {
        for (var i = start; i < start + span && i < tracks.Length; i++)
        {
            if (tracks[i].Max.Kind == kind && !tracks[i].Collapsed)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Shares out what a group of items spanning several tracks needs beyond what those tracks already
    /// are, among the tracks the phase is about: evenly up to what each may grow to, and then past that.
    /// The items of a group are weighed against the tracks as they were before the group, as CSS says.
    /// </summary>
    private static void Accommodate(TrackState[] tracks, GridItem[] items, Contribution[] contributions, List<int> group, bool columns,
        Phase phase, Constraint constraint, float gap, bool flexible)
    {
        if (phase == Phase.Clamp)
        {
            for (var i = 0; i < tracks.Length; i++)
            {
                if (tracks[i].Limit < tracks[i].Base)
                    tracks[i].Limit = tracks[i].Base;
            }

            return;
        }

        var limitPhase = phase is Phase.IntrinsicMaximum or Phase.MaxContentMaximum;
        var affected = new List<int>();

        foreach (var index in group)
        {
            var item = items[index];
            var (start, span) = columns ? (item.Column, item.ColumnSpan) : (item.Row, item.RowSpan);
            var end = Math.Min(tracks.Length, start + span);
            var c = contributions[index];

            var size = phase switch
            {
                Phase.IntrinsicMinimum => constraint switch
                {
                    Constraint.MinContent => c.MinContent,
                    Constraint.MaxContent => c.MaxContent,
                    _ => c.Minimum,
                },
                Phase.ContentMinimum or Phase.IntrinsicMaximum => c.MinContent,
                _ => c.MaxContent,
            };

            float used = 0;
            var spanned = 0;
            affected.Clear();
            for (var t = start; t < end; t++)
            {
                ref var track = ref tracks[t];
                if (track.Collapsed)
                    continue;

                spanned++;
                used += limitPhase && float.IsFinite(track.Limit) ? track.Limit : track.Base;
                if (Applies(track, phase, constraint) && (!flexible || track.Max.Kind == GridSizeKind.Flex))
                    affected.Add(t);
            }

            used += gap * Math.Max(0, spanned - 1);
            var space = size - used;
            if (space <= Size.Epsilon || affected.Count == 0)
                continue;

            var shares = new float[affected.Count];
            if (flexible)
            {
                // Tracks that take a share of what is left take what their items need in proportion to their shares.
                var total = affected.Sum(t => tracks[t].Max.Flex);
                for (var k = 0; k < affected.Count; k++)
                    shares[k] = total > 0 ? space * tracks[affected[k]].Max.Flex / total : space / affected.Count;
            }
            else
            {
                space = Share(tracks, affected, shares, space, limitPhase, capped: true);
                if (space > Size.Epsilon)
                {
                    // Past what they may grow to, the space goes to the tracks whose largest size is also their content's.
                    var beyond = new List<int>();
                    for (var k = 0; k < affected.Count; k++)
                    {
                        var track = tracks[affected[k]];
                        var takes = limitPhase || phase switch
                        {
                            Phase.MaxContentMinimum => track.Max.Kind is GridSizeKind.MaxContent or GridSizeKind.Auto,
                            _ => track.Max.Intrinsic,
                        };

                        if (takes)
                            beyond.Add(k);
                    }

                    if (beyond.Count == 0)
                        beyond.AddRange(Enumerable.Range(0, affected.Count));

                    foreach (var k in beyond)
                        shares[k] += space / beyond.Count;
                }
            }

            for (var k = 0; k < affected.Count; k++)
            {
                ref var track = ref tracks[affected[k]];
                track.Planned = Math.Max(track.Planned, shares[k]);
            }
        }

        for (var i = 0; i < tracks.Length; i++)
        {
            ref var track = ref tracks[i];
            if (track.Planned <= 0)
                continue;

            if (limitPhase)
            {
                if (float.IsPositiveInfinity(track.Limit))
                {
                    track.Limit = track.Base + track.Planned;
                    track.Growable |= phase == Phase.IntrinsicMaximum;
                }
                else
                {
                    track.Limit += track.Planned;
                }

                if (track.Max.Kind == GridSizeKind.FitContent)
                    track.Limit = Math.Max(track.Base, Math.Min(track.Limit, track.FitLimit));
            }
            else
            {
                track.Base += track.Planned;
            }

            track.Planned = 0;
        }
    }

    private static bool Applies(in TrackState track, Phase phase, Constraint constraint) => phase switch
    {
        Phase.IntrinsicMinimum => track.Min.Intrinsic,
        Phase.ContentMinimum => track.Min.Kind is GridSizeKind.MinContent or GridSizeKind.MaxContent,
        Phase.MaxContentMinimum => track.Min.Kind == GridSizeKind.MaxContent || (constraint == Constraint.MaxContent && track.Min.Kind == GridSizeKind.Auto),
        Phase.IntrinsicMaximum => track.Max.Intrinsic,
        Phase.MaxContentMaximum => track.Max.Kind is GridSizeKind.MaxContent or GridSizeKind.Auto or GridSizeKind.FitContent,
        _ => false,
    };

    /// <summary>
    /// Shares space evenly among some tracks, each only up to what it may grow to, until the space or
    /// the tracks that may still grow run out. Returns what is left over.
    /// </summary>
    private static float Share(TrackState[] tracks, List<int> affected, float[] shares, float space, bool limits, bool capped)
    {
        var frozen = new bool[affected.Count];
        var open = affected.Count;
        while (space > Size.Epsilon && open > 0)
        {
            var each = space / open;
            var given = 0f;
            for (var k = 0; k < affected.Count; k++)
            {
                if (frozen[k])
                    continue;

                var track = tracks[affected[k]];
                var current = (limits && float.IsFinite(track.Limit) ? track.Limit : track.Base) + shares[k];
                var cap = !capped ? float.PositiveInfinity
                    : limits ? (float.IsFinite(track.Limit) && !track.Growable ? track.Limit : track.FitLimit)
                    : Math.Min(track.Limit, track.FitLimit);

                var room = cap - current;
                var take = Math.Min(each, Math.Max(0, room));
                shares[k] += take;
                given += take;
                if (room - take <= Size.Epsilon)
                {
                    frozen[k] = true;
                    open--;
                }
            }

            space -= given;
            if (given <= Size.Epsilon)
                break;
        }

        return space;
    }

    /// <summary>Lets the tracks grow evenly into the room left over, up to what each may grow to.</summary>
    private static void Grow(TrackState[] tracks, float free)
    {
        if (free <= Size.Epsilon)
            return;

        var growing = new List<int>();
        for (var i = 0; i < tracks.Length; i++)
        {
            if (!tracks[i].Collapsed && tracks[i].Limit > tracks[i].Base + Size.Epsilon)
                growing.Add(i);
        }

        var shares = new float[growing.Count];
        for (var k = 0; k < growing.Count; k++)
            tracks[growing[k]].Growable = false;

        // The base of each grows up to its limit, which is what Share caps at for base sizes.
        var copy = new TrackState[tracks.Length];
        Array.Copy(tracks, copy, tracks.Length);
        for (var k = 0; k < growing.Count; k++)
            copy[growing[k]].FitLimit = float.PositiveInfinity;

        Share(copy, growing, shares, free, limits: false, capped: true);
        for (var k = 0; k < growing.Count; k++)
            tracks[growing[k]].Base += shares[k];
    }

    /// <summary>
    /// How large a share (<c>1fr</c>) is when the tracks from <paramref name="start"/> to <paramref name="end"/>
    /// fill <paramref name="space"/>. A flexible track already larger than its share would make it is
    /// taken as it is, and the rest is shared again among the others.
    /// </summary>
    private static float Fraction(TrackState[] tracks, int start, int end, float space, float gap, bool[] collapsed)
    {
        var inflexible = new bool[end - start];
        while (true)
        {
            var leftover = space;
            float flex = 0;
            var spanned = 0;
            for (var i = start; i < end; i++)
            {
                if (collapsed[i])
                    continue;

                spanned++;
                if (tracks[i].Max.Kind == GridSizeKind.Flex && !inflexible[i - start])
                    flex += tracks[i].Max.Flex;
                else
                    leftover -= tracks[i].Base;
            }

            leftover -= gap * Math.Max(0, spanned - 1);
            var fraction = leftover / Math.Max(1, flex);
            var again = false;
            for (var i = start; i < end; i++)
            {
                if (collapsed[i] || inflexible[i - start] || tracks[i].Max.Kind != GridSizeKind.Flex)
                    continue;

                if (fraction * tracks[i].Max.Flex < tracks[i].Base - Size.Epsilon)
                {
                    inflexible[i - start] = true;
                    again = true;
                }
            }

            if (!again)
                return Math.Max(0, fraction);
        }
    }

    private static float Sum(TrackState[] tracks)
    {
        float total = 0;
        foreach (var track in tracks)
        {
            if (!track.Collapsed)
                total += track.Base;
        }

        return total;
    }

    private static float Gaps(bool[] collapsed, float gap)
    {
        var open = collapsed.Count(c => !c);
        return gap * Math.Max(0, open - 1);
    }

    private static float Total(float[] sizes, bool[] collapsed, float gap) => sizes.Sum() + Gaps(collapsed, gap);

    /// <summary>
    /// What an item asks of the tracks it spans along one axis. Across, that is the narrowest it can be
    /// and its width when nothing wraps it; down, its height at the width its columns gave it.
    /// </summary>
    private Contribution Contribute(GridItem item, bool columns, TrackState[] tracks, int start, int span, float gap, float width,
        Constraint constraint, LayoutContext context, Plan? plan)
    {
        float min, max;
        if (columns)
        {
            if (float.IsNaN(item.MinContent))
            {
                item.MinContent = ContentWidth.Min(item, context);
                item.MaxContent = Math.Max(item.MinContent, ContentWidth.Max(item, context));
            }

            (min, max) = (item.MinContent, item.MaxContent);
        }
        else
        {
            min = max = ItemHeight(item, plan!, context) + Shim(item, plan!, context);
        }

        // The least an item may be given is what its content needs, where a track it spans is sized by its
        // content and no track it spans shares out what is left; it is never more than tracks of a fixed
        // largest size can give it.
        var auto = false;
        var flex = false;
        var allFixed = true;
        float fixedTotal = 0;
        var end = Math.Min(tracks.Length, start + span);
        for (var t = start; t < end; t++)
        {
            auto |= tracks[t].Min.Kind == GridSizeKind.Auto;
            flex |= tracks[t].Max.Kind == GridSizeKind.Flex;
            if (tracks[t].Max.Kind == GridSizeKind.Fixed)
                fixedTotal += tracks[t].Limit;
            else
                allFixed = false;
        }

        var minimum = auto && (span == 1 || !flex) ? min : 0;
        if (allFixed && end > start)
            minimum = Math.Min(minimum, fixedTotal + (gap * (end - start - 1)));

        return new Contribution(minimum, min, max);
    }

    /// <summary>The height an item takes at the width its columns give it.</summary>
    private float ItemHeight(GridItem item, Plan plan, LayoutContext context)
    {
        var width = ItemWidth(item, plan, context);
        var measured = item.Measure(new Size(width, ContentWidth.Unbounded), context);
        return measured.HasContent ? Math.Min(measured.Height, ContentWidth.Unbounded) : 0;
    }

    /// <summary>The width of an item's area: the columns it spans and the gaps between them.</summary>
    private static float AreaWidth(GridItem item, Plan plan)
    {
        var first = Math.Min(item.Column, plan.ColumnCount - 1);
        var last = Math.Min(item.Column + item.ColumnSpan - 1, plan.ColumnCount - 1);
        return Math.Max(0, plan.ColumnPosition[last] + plan.ColumnSize[last] - plan.ColumnPosition[first]);
    }

    /// <summary>
    /// How wide an item is drawn: as wide as its area where it is stretched across it, and otherwise as
    /// wide as what it holds, but no wider than the area.
    /// </summary>
    private float ItemWidth(GridItem item, Plan plan, LayoutContext context)
    {
        var area = AreaWidth(item, plan);
        if ((item.JustifySelf ?? JustifyItems) == GridAlign.Stretch)
            return area;

        if (float.IsNaN(item.MaxContent))
        {
            item.MinContent = ContentWidth.Min(item, context);
            item.MaxContent = Math.Max(item.MinContent, ContentWidth.Max(item, context));
        }

        return Math.Min(item.MaxContent, area);
    }

    private GridAlign AlignOf(GridItem item) => item.AlignSelf ?? AlignItems;

    /// <summary>How far an item lined up on its text is pushed down to line it up with the others of its row.</summary>
    private float Shim(GridItem item, Plan plan, LayoutContext context)
    {
        if (AlignOf(item) != GridAlign.Baseline || item.RowSpan != 1 || plan.RowBaseline.Length == 0)
            return 0;

        return plan.RowBaseline[item.Row] - Baseline(item, plan, context);
    }

    private float Baseline(GridItem item, Plan plan, LayoutContext context)
    {
        var width = ItemWidth(item, plan, context);
        var measured = item.Measure(new Size(width, ContentWidth.Unbounded), context);
        var height = measured.HasContent ? measured.Height : 0;
        return item.FirstBaseline(new Size(width, height), context) ?? height;
    }

    /// <summary>Where every track starts, once the room left over has been placed around them.</summary>
    private static float[] Positions(float[] sizes, bool[] collapsed, float gap, float room, ContentDistribution align, out float leading, out float between)
    {
        var count = sizes.Length;
        var open = collapsed.Count(c => !c);
        var used = sizes.Sum() + (gap * Math.Max(0, open - 1));
        var free = room - used;
        (leading, between) = (0, 0);

        if (free > Size.Epsilon)
        {
            (leading, between) = align switch
            {
                ContentDistribution.Center => (free / 2, 0f),
                ContentDistribution.End => (free, 0f),
                ContentDistribution.SpaceBetween when open > 1 => (0f, free / (open - 1)),
                ContentDistribution.SpaceAround when open > 0 => (free / open / 2, free / open),
                ContentDistribution.SpaceEvenly when open > 0 => (free / (open + 1), free / (open + 1)),
                _ => (0f, 0f),
            };
        }
        else if (free < -Size.Epsilon && align is ContentDistribution.Center or ContentDistribution.End)
        {
            // Tracks larger than the grid hang over both its edges when centred, or its start when at the end.
            leading = align == ContentDistribution.Center ? free / 2 : free;
        }

        var positions = new float[count];
        var at = leading;
        var seen = 0;
        for (var i = 0; i < count; i++)
        {
            positions[i] = at;
            if (collapsed[i])
                continue;

            at += sizes[i];
            if (++seen < open)
                at += gap + between;
        }

        return positions;
    }

    /// <summary>Ties together the rows that items span, which a page break may not fall between unless it must.</summary>
    private static void Bands(Plan plan)
    {
        var rows = plan.RowCount;
        var reach = new int[rows];
        var starting = new List<GridItem>?[rows];
        for (var i = 0; i < rows; i++)
            reach[i] = i;

        foreach (var item in plan.Order)
        {
            if (item.Row >= rows)
                continue;

            var last = Math.Min(rows - 1, item.Row + item.RowSpan - 1);
            reach[item.Row] = Math.Max(reach[item.Row], last);
            (starting[item.Row] ??= []).Add(item);
        }

        plan.BandStart = new int[rows];
        plan.BandEnd = new int[rows];
        var start = 0;
        var end = -1;
        for (var i = 0; i < rows; i++)
        {
            if (i > end)
                start = i;

            end = Math.Max(end, reach[i]);
            plan.BandStart[i] = start;
            if (i == end)
            {
                for (var k = start; k <= end; k++)
                    plan.BandEnd[k] = end;
            }
        }

        plan.Starting = starting;
    }

    // ---- baselines ----

    /// <summary>Works out, for every row, how deep the baseline its items line up on runs.</summary>
    private void Baselines(Plan plan, LayoutContext context)
    {
        if (AlignItems != GridAlign.Baseline && !Items.Exists(item => item.AlignSelf == GridAlign.Baseline))
            return;

        plan.RowBaseline = new float[plan.RowCount];
        foreach (var item in plan.Order)
        {
            if (AlignOf(item) == GridAlign.Baseline && item.RowSpan == 1 && item.Row < plan.RowCount)
                plan.RowBaseline[item.Row] = Math.Max(plan.RowBaseline[item.Row], Baseline(item, plan, context));
        }
    }

    // ---- pages ----

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (Items.Count == 0)
            return SpacePlan.Empty;

        var plan = Prepare(available.Width, context);
        if (_row >= plan.RowCount)
            return SpacePlan.Empty;

        var (height, kind, _, _) = Walk(plan, available, context, draw: false);
        return kind switch
        {
            SpacePlanKind.Wrap => SpacePlan.Wrap,
            SpacePlanKind.Partial => SpacePlan.Partial(Math.Min(plan.Width, available.Width), height),
            _ => SpacePlan.Full(Math.Min(plan.Width, available.Width), height),
        };
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (Items.Count == 0)
            return;

        var plan = Prepare(available.Width, context);
        if (_row >= plan.RowCount)
            return;

        _drawnWidth = Math.Min(plan.Width, available.Width);
        Walk(plan, available, context, draw: true);
    }

    private Plan Prepare(float width, LayoutContext context) => Arrange(width, context);

    /// <summary>
    /// Goes down the rows not yet drawn, a band of rows at a time, as far as the page goes. A band that does
    /// not fit is split where the page ends when what it holds can be split there; otherwise the page
    /// ends before it. Returns how tall the part on this page is and whether the grid goes on.
    /// </summary>
    private (float Height, SpacePlanKind Kind, int Row, bool Split) Walk(Plan plan, Size available, LayoutContext context, bool draw)
    {
        var shrink = context.ShrinkToFit;
        context.ShrinkToFit = false;
        try
        {
            float y = _row == 0 && !_resumed ? plan.RowOffset : 0;
            var bottom = y;
            var placed = false;
            var row = _row;

            while (row < plan.RowCount)
            {
                // The gap after the last row on a page is not carried over to the next.
                var gap = placed ? GapAfter(plan, row - 1) : 0;
                var end = plan.BandEnd[row];
                var height = Extent(plan, row, end);
                if (y + gap + height <= available.Height + Size.Epsilon && !Forced(plan, row, end, context))
                {
                    y += gap;
                    if (draw)
                        DrawBand(plan, row, end, y, float.PositiveInfinity, context);

                    y += height;
                    bottom = y;
                    placed = true;
                    row = end + 1;
                    continue;
                }

                var room = available.Height - y - gap;
                if (Splits(plan, row, end, room, context))
                {
                    if (draw)
                    {
                        DrawBand(plan, row, end, y + gap, room, context);
                        Flush(context);
                        Resume(plan, row, end, room, context);
                    }

                    return (available.Height, SpacePlanKind.Partial, row, true);
                }

                if (!placed)
                    return (0, SpacePlanKind.Wrap, row, false);

                if (draw)
                {
                    Flush(context);
                    _row = row;
                    _resumed = false;
                }

                return (bottom, SpacePlanKind.Partial, row, false);
            }

            if (draw)
            {
                Flush(context);
                _row = plan.RowCount;
                _resumed = false;
            }

            return (bottom, SpacePlanKind.Full, row, false);
        }
        finally
        {
            context.ShrinkToFit = shrink;
        }
    }

    private float GapAfter(Plan plan, int row) =>
        plan.RowCollapsed[row] ? 0 : RowGap + plan.RowExtra[row];

    /// <summary>How tall the rows from <paramref name="first"/> to <paramref name="last"/> are, with the gaps between them.</summary>
    private float Extent(Plan plan, int first, int last)
    {
        float height = 0;
        for (var r = first; r <= last; r++)
        {
            height += plan.RowSize[r];
            if (r < last)
                height += GapAfter(plan, r);
        }

        return height;
    }

    /// <summary>The tops of the rows of a band, from where the band starts on this page.</summary>
    private float[] Tops(Plan plan, int first, int last, float y)
    {
        var tops = new float[last - first + 1];
        for (var r = first; r <= last; r++)
        {
            tops[r - first] = y;
            y += plan.RowSize[r] + (r < last ? GapAfter(plan, r) : 0);
        }

        return tops;
    }

    /// <summary>The items that have a part in the rows from <paramref name="first"/> to <paramref name="last"/>, in the order they are drawn.</summary>
    private static IEnumerable<GridItem> Within(Plan plan, int first, int last)
    {
        for (var r = plan.BandStart[first]; r <= last; r++)
        {
            if (plan.Starting[r] is not { } starting)
                continue;

            foreach (var item in starting)
            {
                if (item.Row + item.RowSpan - 1 >= first)
                    yield return item;
            }
        }
    }

    /// <summary>
    /// Whether an item of a band breaks however much room it is given, because a break to a new page was
    /// asked for inside it: the band is then split where the page ends, rather than drawn whole with what
    /// follows the break left out.
    /// </summary>
    private bool Forced(Plan plan, int first, int last, LayoutContext context)
    {
        foreach (var item in Within(plan, first, last))
        {
            if (item.Measure(new Size(ItemWidth(item, plan, context), ContentWidth.Unbounded), context).Kind == SpacePlanKind.Partial)
                return true;
        }

        return false;
    }

    /// <summary>Whether a band can be split <paramref name="room"/> below its top: whether any of its items can put something there.</summary>
    private bool Splits(Plan plan, int first, int last, float room, LayoutContext context)
    {
        if (room <= Size.Epsilon)
            return false;

        var tops = Tops(plan, first, last, 0);
        foreach (var item in Within(plan, first, last))
        {
            var top = item.Row <= first ? 0 : tops[item.Row - first];
            if (top >= room - Size.Epsilon)
                continue;

            var width = ItemWidth(item, plan, context);
            var measured = item.Measure(new Size(width, room - top), context);
            if (measured.HasContent)
                return true;
        }

        return false;
    }

    /// <summary>Draws the items of a band whose top is <paramref name="y"/> down the page; only as far as <paramref name="room"/> where it is split there.</summary>
    private void DrawBand(Plan plan, int first, int last, float y, float room, LayoutContext context)
    {
        var tops = Tops(plan, first, last, y);
        var bottom = y + room;
        var split = float.IsFinite(room);

        foreach (var item in Within(plan, first, last))
        {
            var continued = _resumed && first == _row && item.Row <= first;
            var top = item.Row <= first ? tops[0] : tops[item.Row - first];
            var lastRow = Math.Min(last, item.Row + item.RowSpan - 1);
            var areaBottom = tops[lastRow - first] + plan.RowSize[lastRow];
            if (split)
            {
                if (top >= bottom - Size.Epsilon)
                    continue;

                areaBottom = Math.Min(areaBottom, bottom);
            }

            var areaHeight = Math.Max(0, areaBottom - top);
            var area = AreaWidth(item, plan);
            var width = ItemWidth(item, plan, context);
            var x = plan.ColumnPosition[Math.Min(item.Column, plan.ColumnCount - 1)] + ((item.JustifySelf ?? JustifyItems) switch
            {
                GridAlign.Center => (area - width) / 2,
                GridAlign.End => area - width,
                _ => 0,
            });

            var align = AlignOf(item);
            var height = areaHeight;
            var offset = 0f;
            if (align != GridAlign.Stretch)
            {
                var measured = item.Measure(new Size(width, areaHeight), context);
                var own = measured.HasContent ? measured.Height : 0;
                height = Math.Min(own, areaHeight);
                if (!continued && measured.Kind == SpacePlanKind.Full)
                {
                    offset = align switch
                    {
                        GridAlign.Center => (areaHeight - own) / 2,
                        GridAlign.End => areaHeight - own,
                        GridAlign.Baseline when item.RowSpan == 1 && plan.RowBaseline.Length > 0 =>
                            plan.RowBaseline[item.Row] - (item.FirstBaseline(new Size(width, own), context) ?? own),
                        _ => 0,
                    };
                }
            }

            if (RightToLeft)
                x = _drawnWidth - x - width;

            var size = new Size(width, height);
            var part = item.Measure(size, context);
            if (!part.IsWrap)
                _drawing.Add((item, x, top + offset, size, part.IsEmpty));
        }
    }

    /// <summary>Draws what a page holds of the items, in the order the markup gives them, as a browser paints them.</summary>
    private void Flush(LayoutContext context)
    {
        _drawing.Sort((a, b) => a.Item.Index.CompareTo(b.Item.Index));
        var canvas = context.Canvas;
        foreach (var (item, x, y, size, finished) in _drawing)
        {
            // An item whose content ended on a page before still shows its box beside the rest of its row.
            var previous = context.DrawEmptyDecorations;
            context.DrawEmptyDecorations = previous || finished;
            canvas.Translate(x, y);
            item.Draw(size, context);
            canvas.Translate(-x, -y);
            context.DrawEmptyDecorations = previous;
        }

        _drawing.Clear();
    }

    /// <summary>
    /// After a band was split, works out how tall what is left of it is: the row the page ended in is as
    /// tall as what is left of its items, and the rows after it keep their sizes.
    /// </summary>
    private void Resume(Plan plan, int first, int last, float room, LayoutContext context)
    {
        var tops = Tops(plan, first, last, 0);
        var row = first;
        while (row < last && tops[row - first] + plan.RowSize[row] <= room + Size.Epsilon)
            row++;

        var consumed = Math.Max(0, room - tops[row - first]);
        var track = plan.RowTracks[row];
        var size = track.Min.Kind == GridSizeKind.Fixed ? Math.Max(0, plan.RowFirst[row] - consumed) : 0;

        // The rows below the one the page ended in keep their sizes; the items that ran on from the page
        // before need what is left of them in the rows they still span.
        foreach (var item in Within(plan, row, last))
        {
            if (item.Row > row)
                continue;

            var width = ItemWidth(item, plan, context);
            var measured = item.Measure(new Size(width, ContentWidth.Unbounded), context);
            var left = measured.HasContent ? measured.Height : 0;
            var end = Math.Min(last, item.Row + item.RowSpan - 1);
            var others = end > row ? Extent(plan, row + 1, end) + GapAfter(plan, row) : 0;
            size = Math.Max(size, left - others);
        }

        plan.RowSize[row] = size;
        for (var r = row; r <= last; r++)
            plan.RowExtra[r] = 0;

        _row = row;
        _resumed = true;
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        if (Items.Count == 0)
            return null;

        var plan = Prepare(available.Width, context);
        if (_row >= plan.RowCount || plan.Starting[_row] is not { Count: > 0 } first)
            return null;

        var item = first.Find(i => AlignOf(i) == GridAlign.Baseline) ?? first[0];
        var width = ItemWidth(item, plan, context);
        var measured = item.Measure(new Size(width, ContentWidth.Unbounded), context);
        if (!measured.HasContent)
            return null;

        // The item's own baseline is asked for once: asked twice, a grid inside a grid inside a grid would be
        // asked twice as often at every level, and markup nested deep would take longer than anyone waits.
        var baseline = item.FirstBaseline(new Size(width, measured.Height), context);
        var offset = AlignOf(item) == GridAlign.Baseline && plan.RowBaseline.Length > 0
            ? plan.RowBaseline[_row] - (baseline ?? 0)
            : 0;

        return baseline + offset + (_row == 0 ? plan.RowOffset : 0);
    }

    /// <summary>
    /// The narrowest the grid can be and its width when nothing wraps it, for a box that is only as wide as
    /// what it holds — a cell of a table, an item of a flexible box.
    /// </summary>
    internal float IntrinsicWidth(bool narrowest, LayoutContext context)
    {
        if (Items.Count == 0)
            return 0;

        var shrink = context.ShrinkToFit;
        context.ShrinkToFit = false;
        try
        {
            var (columns, columnNames, _) = Expand(Columns, null, ColumnGap, context);
            var (rows, rowNames, _) = Expand(Rows, null, RowGap, context);
            AddAreas(columns, columnNames, rows, rowNames);

            var order = Items.ToArray();
            var (_, _, columnOffset, columnCount) = Place(order, rows.Count, columns.Count, rowNames, columnNames);
            var tracks = Implicit(columns, AutoColumns, columnOffset, columnCount);
            var collapsed = new bool[columnCount];
            var sizes = SizeTracks(tracks, collapsed, order, true, null, narrowest ? Constraint.MinContent : Constraint.MaxContent, ColumnGap, 0, context);
            _plan = null;
            return Total(sizes, collapsed, ColumnGap);
        }
        finally
        {
            context.ShrinkToFit = shrink;
        }
    }

    internal override void Reset()
    {
        _plan = null;
        _row = 0;
        _resumed = false;
        foreach (var item in Items)
        {
            item.Reset();
            item.MinContent = item.MaxContent = float.NaN;
        }
    }
}
