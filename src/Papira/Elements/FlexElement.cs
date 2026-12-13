using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>Which way the items of a flexible box follow one another.</summary>
internal enum FlexDirection : byte { Row, RowReverse, Column, ColumnReverse }

/// <summary>How the space left over along the line is shared out.</summary>
internal enum FlexJustify : byte { Start, Center, End, SpaceBetween, SpaceAround, SpaceEvenly }

/// <summary>How the items sit across the line: filling it, at one end, in the middle, or lined up on their text.</summary>
internal enum FlexAlign : byte { Stretch, Start, Center, End, Baseline }

/// <summary>
/// One item of a flexible box: how eagerly it takes the space left over, how readily it gives space up,
/// the size it starts from, and how it sits across the line when that differs from its neighbours.
/// </summary>
internal sealed class FlexItem : ContainerElement
{
    public float Grow;
    public float Shrink = 1;

    /// <summary>The size the item starts from along the line; null means the size of its content.</summary>
    public CssLength? Basis;

    /// <summary>The smallest and largest the item may be along the line, whatever it starts from.</summary>
    public CssLength? MinMain, MaxMain;

    /// <summary>
    /// Whether the item may not be made smaller along the line than what it holds needs, which is what
    /// <c>min-width: auto</c> means for the item of a flexible box: a long word is not broken to make room.
    /// </summary>
    public bool AutoMinimum;

    /// <summary>The size the item states along the line, which the smallest it may be is never larger than.</summary>
    public CssLength? Stated;

    /// <summary>
    /// Whether the margins the item keeps along the line are told to take whatever room is left. Such a
    /// margin swallows the space before or after the item, which is how a single item is pushed to one
    /// end of the line.
    /// </summary>
    public bool AutoBefore, AutoAfter;

    /// <summary>
    /// The padding and the border the item draws along the line. A size it starts from counts them in, so
    /// an item that starts from nothing is still as long as what it draws — which is what makes a row of
    /// "flex: 1" items share out what is left over after their padding, as a browser does.
    /// </summary>
    public float Edges;

    /// <summary>The margins the item keeps along the line, which stand outside the size it states.</summary>
    public float Margins;

    public FlexAlign? AlignSelf;

    /// <summary>
    /// Where an item lined up on the text of its line goes, as <c>vertical-align</c> says for a box in a
    /// line of text: on the baseline raised by <see cref="InlineRaise"/>, by its middle, or level with the
    /// top or the bottom of the text or of the whole line.
    /// </summary>
    public VerticalAnchor InlineAnchor;

    /// <summary>How far an item lined up on the baseline is raised off it, in points; lowered when negative.</summary>
    public float InlineRaise;
}

/// <summary>
/// A flexible box: items follow one another along a line, take or give up space until the line is full,
/// and are lined up across it. A box whose lines run across the page breaks over pages between its
/// lines, and a line too tall for what is left of the page is split there, every item carrying on over
/// the page, as Chrome prints it. A column of blocks is built as an ordinary column where it can be.
/// </summary>
internal sealed class FlexElement : Element
{
    public readonly List<FlexItem> Items = [];

    public FlexDirection Direction;

    public bool Wrap;

    /// <summary>Whether the lines of a box that wraps follow one another from the far side, as <c>wrap-reverse</c> says.</summary>
    public bool WrapReverse;

    public FlexJustify Justify;

    public FlexAlign Align = FlexAlign.Stretch;

    /// <summary>How the lines of a box that wraps share out the room across them that they do not fill.</summary>
    public ContentDistribution AlignContent;

    public float RowGap;

    public float ColumnGap;

    /// <summary>
    /// The text a line of this box is at least as tall as. A line of text is as tall as the text it could
    /// hold even where it holds none, which is what leaves the small gap under a picture in a line of its
    /// own; a box that stands for such a line says here what text that would be.
    /// </summary>
    public TextStyle? Strut;

    /// <summary>
    /// True when the box was told how long it is along its own direction. Only then is there space left
    /// over to share out: a box as long as its content has none, which is why a column of items that was
    /// given no height ignores <c>justify-content</c>, exactly as a browser does.
    /// </summary>
    public bool MainSizeFixed;

    /// <summary>
    /// True when the box was told how thick it is across its direction. A single line then fills it, and
    /// the items are placed across that rather than across what the tallest of them happens to need.
    /// </summary>
    public bool CrossSizeFixed;

    /// <summary>
    /// The least height a row of items was given for them, where it was given one: its lines are at least
    /// that thick together, so the items stretched across them reach down to it, as a sidebar beside the
    /// content of a <c>min-height</c> row does.
    /// </summary>
    public CssLength? MinHeight;

    /// <summary>
    /// The height a row of items was given for them, where it was given one. The room the row is laid out
    /// in on a page may have the padding below it still in, which is why the height is said outright.
    /// </summary>
    public CssLength? Height;

    /// <summary>
    /// True for a column given no height that is itself stretched across the line of the row it stands in.
    /// It is measured as tall as its items, and then drawn as tall as the row made it: that height is
    /// what its items share out and are placed in, as <c>justify-content</c> and <c>flex-grow</c> say.
    /// </summary>
    public bool Stretched;

    /// <summary>
    /// True for a box whose text reads right to left. Its lines then start on the right — a row runs from
    /// the right, and the items of a column stand against the right — which is the layout worked out
    /// from the left and drawn mirrored, each item's own content the right way round.
    /// </summary>
    public bool RightToLeft;

    /// <summary>How wide the box being drawn is, which a box that reads right to left is mirrored across.</summary>
    private float _drawnWidth;

    /// <summary>
    /// The layouts worked out for the last few widths. A box inside a box is laid out at a handful of
    /// widths — as wide as its content, as narrow as it, and as wide as it ends up — and keeping each of
    /// them is what stops boxes nested deep inside each other from being laid out again at every level.
    /// </summary>
    private readonly List<(float Key, bool Shrunk, bool Filled, Layout Layout)> _layouts = [];

    private const int KeptLayouts = 4;

    /// <summary>The narrowest the box can be, which does not change once it is known.</summary>
    private float? _minContent;

    /// <summary>The first line not yet drawn in full, and whether a page before this one drew part of it.</summary>
    private int _line;

    private bool _resumed;

    private bool Horizontal => Direction is FlexDirection.Row or FlexDirection.RowReverse;

    private bool Reversed => Direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;

    /// <summary>The gap between two items along the line, and between two lines across it.</summary>
    private float MainGap => Horizontal ? ColumnGap : RowGap;

    private float CrossGap => Horizontal ? RowGap : ColumnGap;

    /// <summary>
    /// Where one item ended up: its place along the line, its place across it measured from the top of
    /// its line, and the size it was given.
    /// </summary>
    private sealed class Placement(FlexItem item, float main, float cross, float mainSize, float crossSize, bool stretched)
    {
        public FlexItem Item { get; } = item;
        public float Main { get; } = main;
        public float Cross { get; set; } = cross;
        public float MainSize { get; } = mainSize;
        public float CrossSize { get; set; } = crossSize;
        public bool Stretched { get; } = stretched;
    }

    /// <summary>One line of items: where it starts across the box, how thick it is, and the items on it.</summary>
    private sealed class Line
    {
        public readonly List<Placement> Placements = [];
        public float Offset;
        public float Cross;

        /// <summary>The room across the box left after this line and before the next one: the gap and a share of what is left over.</summary>
        public float After;
    }

    private sealed class Layout
    {
        public readonly List<Line> Lines = [];
        public float Main;
        public float Cross;
    }

    private Size Frame(float main, float cross) => Horizontal ? new Size(main, cross) : new Size(cross, main);

    private static float Main(Size size, bool horizontal) => horizontal ? size.Width : size.Height;

    private Layout Arrange(Size available, LayoutContext context, bool fill = false)
    {
        // The box is laid out against the room it has along its own direction. Across it, what is laid out
        // once is kept: the parent measures before it draws, and draws in the height the measurement gave,
        // so working it out again in that smaller height would place the items somewhere else.
        var key = Horizontal ? available.Width : MainSizeFixed || fill ? available.Height : 0;
        var shrink = context.ShrinkToFit;
        foreach (var (kept, shrunk, filled, layout) in _layouts)
        {
            if (shrunk == shrink && filled == fill && Math.Abs(kept - key) < Size.Epsilon)
                return layout;
        }

        // What the box is placed in is as wide as the box; what the box holds is not. Only the box
        // itself is measured against what it holds.
        context.ShrinkToFit = false;
        try
        {
            return Build(available, context, shrink, key, fill);
        }
        finally
        {
            context.ShrinkToFit = shrink;
        }
    }

    private Layout Build(Size available, LayoutContext context, bool shrunk, float key, bool fill)
    {
        var shrink = shrunk;
        var horizontal = Horizontal;
        var mainRoom = Main(available, horizontal);
        var crossRoom = horizontal ? available.Height : available.Width;
        if (horizontal && CrossSizeFixed && Definite(Height, context) is { } height)
            crossRoom = height;

        // A row laid out only as wide as what it holds is as wide as its items side by side, each as wide as
        // its content (or the width it states) within the smallest and largest it may be — not as wide as
        // the size it starts from, which Chrome leaves out of such a width — and never narrower than the
        // narrowest it can be. Its items then share that width out as in any other row.
        if (horizontal && shrink)
        {
            mainRoom = Math.Min(mainRoom, Math.Max(MaxContentWidth(mainRoom, crossRoom, context), MinContentWidth(item => ContentWidth.Min(item, context))));
            shrink = false;
        }

        // What each item asks for along the line: the size it states, or the size of its content — then
        // held between the smallest and the largest it may be, the smallest being, unless it says
        // otherwise, what its content needs.
        var count = Items.Count;
        var basis = new float[count];
        var minimum = new float[count];
        var maximum = new float[count];
        var hypothetical = new float[count];
        for (var i = 0; i < count; i++)
        {
            var item = Items[i];
            if (item.Basis is { } stated)
            {
                basis[i] = item.Margins + Math.Max(item.Edges, stated.Resolve(mainRoom, context.Viewport));
            }
            else
            {
                var plan = item.Measure(Frame(mainRoom, crossRoom), context);
                basis[i] = plan.HasContent ? Main(new Size(plan.Width, plan.Height), horizontal) : 0;

                // A box inside that fills the room it is given is, as an item, only as wide as its content.
                if (horizontal && basis[i] > 0)
                    basis[i] = Math.Min(basis[i], ContentWidth.Max(item, context));
            }

            (minimum[i], maximum[i]) = Limits(item, mainRoom, crossRoom, context);
            hypothetical[i] = Math.Clamp(basis[i], minimum[i], Math.Max(minimum[i], maximum[i]));
        }

        var layout = new Layout();
        var lines = Lines(hypothetical, mainRoom);
        var gap = MainGap;
        var strut = Strut is { } text && horizontal ? new ResolvedTextStyle(text.InheritFrom(context.DefaultStyle)) : null;

        foreach (var (start, end) in lines)
        {
            var gaps = gap * Math.Max(0, end - start - 1);
            var content = gaps;
            for (var i = start; i < end; i++)
                content += hypothetical[i];

            // A box as long as its content has nothing to share out, so there the line is as long as it is.
            // A column stretched by its row is drawn as long as the row made it, never shorter than it is.
            var fills = horizontal ? MainSizeFixed || !shrink : MainSizeFixed || fill;
            var lineRoom = fills ? fill ? Math.Max(mainRoom, content) : mainRoom : content;
            var sizes = Resolve(basis, hypothetical, minimum, maximum, start, end, lineRoom - gaps);
            var line = Cross(sizes, start, end, crossRoom, strut, horizontal, shrink, context);
            var positions = Positions(sizes, lineRoom, gap, start, end);

            for (var i = start; i < end; i++)
            {
                var placement = line.Placements[i - start];
                var main = positions[i - start];
                if (Reversed)
                    main = lineRoom - main - placement.MainSize;

                line.Placements[i - start] = new Placement(placement.Item, main, placement.Cross, placement.MainSize, placement.CrossSize, placement.Stretched);
            }

            layout.Lines.Add(line);
            layout.Main = Math.Max(layout.Main, lineRoom);
        }

        var least = horizontal ? Definite(MinHeight, context) ?? 0 : 0;
        Distribute(layout, crossRoom, horizontal, shrink, least);

        if (_layouts.Count >= KeptLayouts)
            _layouts.RemoveAt(0);

        _layouts.Add((key, shrunk, fill, layout));
        return layout;
    }

    /// <summary>A height the box was given, in points, where it can be known: a percentage only of a box of a known height.</summary>
    private static float? Definite(CssLength? length, LayoutContext context) =>
        length is { } value && (value.Percent == 0 || context.ContainingHeight != null)
            ? Math.Max(0, value.Resolve(context.ContainingHeight ?? 0, context.Viewport))
            : null;

    /// <summary>
    /// The smallest and the largest an item may be along the line, margins included. Unless it states a
    /// smallest size, an item is never smaller than its content at its narrowest, or than the size it
    /// states where that is smaller still.
    /// </summary>
    private (float Min, float Max) Limits(FlexItem item, float mainRoom, float crossRoom, LayoutContext context)
    {
        var viewport = context.Viewport;
        var max = item.MaxMain is { } largest ? item.Margins + Math.Max(0, largest.Resolve(mainRoom, viewport)) : float.PositiveInfinity;
        float min;
        if (item.MinMain is { } smallest)
        {
            min = item.Margins + Math.Max(0, smallest.Resolve(mainRoom, viewport));
        }
        else if (item.AutoMinimum)
        {
            if (Horizontal)
            {
                min = ContentWidth.Min(item, context);
            }
            else
            {
                var plan = item.Measure(Frame(ContentWidth.Unbounded, crossRoom), context);
                min = plan.HasContent ? Math.Min(plan.Height, ContentWidth.Unbounded) : 0;
            }

            if (item.Stated is { } stated)
                min = Math.Min(min, item.Margins + Math.Max(item.Edges, stated.Resolve(mainRoom, viewport)));

            min = Math.Min(min, max);
        }
        else
        {
            min = item.Margins + item.Edges;
        }

        return (min, Math.Max(min, max));
    }

    /// <summary>
    /// How the items are shared between lines. Without wrapping they are all on one line, however long it
    /// is; with it, an item that no longer fits starts a line of its own.
    /// </summary>
    private List<(int Start, int End)> Lines(float[] asked, float room)
    {
        var lines = new List<(int, int)>();
        if (Items.Count == 0)
            return lines;

        if (!Wrap)
        {
            lines.Add((0, Items.Count));
            return lines;
        }

        var gap = MainGap;
        var start = 0;
        float used = 0;

        for (var i = 0; i < Items.Count; i++)
        {
            var spacing = i > start ? gap : 0;
            if (i > start && used + spacing + asked[i] > room + Size.Epsilon)
            {
                lines.Add((start, i));
                start = i;
                used = asked[i];
                continue;
            }

            used += spacing + asked[i];
        }

        lines.Add((start, Items.Count));
        return lines;
    }

    /// <summary>
    /// The size of every item of one line once the space left over has been shared out, as CSS resolves
    /// flexible lengths: items that want to grow take it in proportion to how eagerly they want it, and
    /// items give space back in proportion to how readily they give it up and to how large they are. An
    /// item held at the smallest or largest it may be stops there, and the rest is shared again.
    /// </summary>
    private float[] Resolve(float[] basis, float[] hypothetical, float[] minimum, float[] maximum, int start, int end, float room)
    {
        var count = end - start;
        var sizes = new float[count];
        var frozen = new bool[count];
        float used = 0;
        for (var i = start; i < end; i++)
            used += hypothetical[i];

        var growing = used < room;
        float initialFree = room;
        for (var k = 0; k < count; k++)
        {
            var i = start + k;
            var item = Items[i];
            sizes[k] = hypothetical[i];
            var factor = growing ? item.Grow : item.Shrink;
            if (factor == 0 || (growing && basis[i] > hypothetical[i]) || (!growing && basis[i] < hypothetical[i]))
                frozen[k] = true;

            initialFree -= frozen[k] ? sizes[k] : basis[i];
        }

        for (var round = 0; round <= count; round++)
        {
            float free = room, factors = 0, scaled = 0;
            var open = false;
            for (var k = 0; k < count; k++)
            {
                var i = start + k;
                if (frozen[k])
                {
                    free -= sizes[k];
                    continue;
                }

                open = true;
                free -= basis[i];
                factors += growing ? Items[i].Grow : Items[i].Shrink;
                scaled += Items[i].Shrink * basis[i];
            }

            if (!open)
                break;

            // Items that together want less than all of the space take only that share of it.
            if (factors < 1 && Math.Abs(initialFree * factors) < Math.Abs(free))
                free = initialFree * factors;

            float violation = 0;
            var adjustments = new float[count];
            for (var k = 0; k < count; k++)
            {
                if (frozen[k])
                    continue;

                var i = start + k;
                var target = basis[i];
                if (growing && factors > 0)
                    target += free * Items[i].Grow / factors;
                else if (!growing && scaled > 0)
                    target += free * (Items[i].Shrink * basis[i]) / scaled;

                var held = Math.Clamp(target, minimum[i], Math.Max(minimum[i], maximum[i]));
                adjustments[k] = held - target;
                violation += held - target;
                sizes[k] = held;
            }

            // Where the items held at their limits pulled the total one way, those are where they stay,
            // and the rest is shared again among the others; where nothing was held, every size is final.
            var done = Math.Abs(violation) < Size.Epsilon;
            for (var k = 0; k < count; k++)
            {
                if (!frozen[k] && (done || (violation > 0 && adjustments[k] > 0) || (violation < 0 && adjustments[k] < 0)))
                    frozen[k] = true;
            }

            if (done)
                break;
        }

        return sizes;
    }

    /// <summary>
    /// Lays out one line across: every item is as thick as what it holds, and those lined up on their text
    /// are pushed down until their baselines meet. Returns the line with its items placed across it.
    /// </summary>
    private Line Cross(float[] sizes, int start, int end, float crossRoom, ResolvedTextStyle? strut, bool horizontal, bool shrink, LayoutContext context)
    {
        var count = end - start;
        var thickness = new float[count];
        var baselines = new float[count];
        float aboveBaseline = 0, belowBaseline = 0, plain = 0;
        var anchored = false;

        for (var i = start; i < end; i++)
        {
            var item = Items[i];
            var size = Frame(sizes[i - start], crossRoom);
            var plan = item.Measure(Frame(sizes[i - start], horizontal ? ContentWidth.Unbounded : crossRoom), context);
            var measured = plan.HasContent ? Math.Min(horizontal ? plan.Height : plan.Width, ContentWidth.Unbounded) : 0;

            // Across a column, an item that is not stretched, or that a box only as wide as its content
            // holds, is as wide as what it holds: a box inside that would fill all the room it is given
            // is measured by its content instead.
            if (!horizontal && measured > 0 && (shrink || (item.AlignSelf ?? Align) != FlexAlign.Stretch))
                measured = Math.Min(measured, ContentWidth.Max(item, context));

            thickness[i - start] = measured;

            if ((item.AlignSelf ?? Align) != FlexAlign.Baseline || !horizontal)
            {
                plain = Math.Max(plain, measured);
                baselines[i - start] = -1;
                continue;
            }

            // An item lined up with the top or the bottom of the line goes wherever the rest put those.
            if (item.InlineAnchor is VerticalAnchor.Top or VerticalAnchor.Bottom)
            {
                anchored = true;
                continue;
            }

            // How far below the top of the item the baseline of the line runs.
            var baseline = InlineBaseline(item, size with { Height = measured }, measured, strut, context);
            baselines[i - start] = baseline;
            aboveBaseline = Math.Max(aboveBaseline, baseline);
            belowBaseline = Math.Max(belowBaseline, measured - baseline);
        }

        // The line is at least as tall as the text it could hold, and its baseline at least as deep.
        if (strut != null)
        {
            aboveBaseline = Math.Max(aboveBaseline, strut.Above);
            belowBaseline = Math.Max(belowBaseline, strut.Below);
        }

        // Items lined up with the top or the bottom of the line only make it taller where they are
        // taller than all the rest; one at the bottom then pushes the baseline down.
        if (anchored)
        {
            for (var i = start; i < end; i++)
            {
                var item = Items[i];
                var own = thickness[i - start];
                if ((item.AlignSelf ?? Align) != FlexAlign.Baseline || own <= aboveBaseline + belowBaseline)
                    continue;

                if (item.InlineAnchor == VerticalAnchor.Top)
                    belowBaseline = own - aboveBaseline;
                else if (item.InlineAnchor == VerticalAnchor.Bottom)
                    aboveBaseline = own - belowBaseline;
            }

            for (var i = start; i < end; i++)
            {
                if (Items[i].InlineAnchor == VerticalAnchor.Top)
                    baselines[i - start] = aboveBaseline;
                else if (Items[i].InlineAnchor == VerticalAnchor.Bottom)
                    baselines[i - start] = thickness[i - start] - belowBaseline;
            }
        }

        var line = new Line { Cross = Math.Max(plain, aboveBaseline + belowBaseline) };
        for (var i = start; i < end; i++)
        {
            var item = Items[i];
            var own = thickness[i - start];
            var shift = (item.AlignSelf ?? Align) == FlexAlign.Baseline && horizontal ? Math.Max(0, aboveBaseline - baselines[i - start]) : 0;
            line.Placements.Add(new Placement(item, 0, shift, sizes[i - start], own, (item.AlignSelf ?? Align) == FlexAlign.Stretch));
        }

        return line;
    }

    /// <summary>
    /// Places the lines across the box, sharing out the room they do not fill as <c>align-content</c> says
    /// where the box wraps, and then every item across its line as it asks to be aligned.
    /// </summary>
    private void Distribute(Layout layout, float crossRoom, bool horizontal, bool shrink, float least)
    {
        var lines = layout.Lines;
        var gap = CrossGap;
        float used = gap * Math.Max(0, lines.Count - 1);
        foreach (var line in lines)
            used += line.Cross;

        // Only a box told how thick it is has room across to share out; one that stacks downwards is as
        // wide as it was offered, being a block like any other. One whose lines fall short of the least it
        // may be is as thick as that, and shares out the rest as such a box does.
        var definite = CrossSizeFixed || (!horizontal && !shrink);
        if (!definite && least > used + Size.Epsilon)
            (definite, crossRoom) = (true, least);
        float leading = 0, between = 0;
        if (!Wrap)
        {
            if (lines.Count == 1 && definite)
                lines[0].Cross = Math.Max(lines[0].Cross, crossRoom);
        }
        else if (definite && crossRoom - used > Size.Epsilon && lines.Count > 0)
        {
            var free = crossRoom - used;
            var count = lines.Count;
            switch (AlignContent)
            {
                case ContentDistribution.Normal or ContentDistribution.Stretch:
                    foreach (var line in lines)
                        line.Cross += free / count;
                    break;
                case ContentDistribution.Center:
                    leading = free / 2;
                    break;
                case ContentDistribution.End:
                    leading = free;
                    break;
                case ContentDistribution.SpaceBetween:
                    between = count > 1 ? free / (count - 1) : 0;
                    break;
                case ContentDistribution.SpaceAround:
                    leading = free / count / 2;
                    between = free / count;
                    break;
                case ContentDistribution.SpaceEvenly:
                    leading = between = free / (count + 1);
                    break;
                default:
                    break;
            }
        }

        var at = leading;
        for (var l = 0; l < lines.Count; l++)
        {
            var line = lines[l];
            line.Offset = at;
            line.After = l < lines.Count - 1 ? gap + between : 0;
            at += line.Cross + line.After;

            foreach (var placement in line.Placements)
            {
                var alignment = placement.Item.AlignSelf ?? Align;
                var own = placement.CrossSize;
                (placement.Cross, placement.CrossSize) = alignment switch
                {
                    FlexAlign.Baseline when horizontal => (placement.Cross, own),
                    FlexAlign.Center => ((line.Cross - own) / 2, own),
                    FlexAlign.End => (line.Cross - own, own),
                    FlexAlign.Start or FlexAlign.Baseline => (0f, own),
                    _ => (0f, line.Cross),
                };

                placement.Cross = Math.Max(0, placement.Cross);
            }
        }

        var extent = lines.Count > 0 ? lines[^1].Offset + lines[^1].Cross : 0;
        layout.Cross = extent;

        // With the lines following one another from the far side, so does everything across them.
        if (WrapReverse && Wrap)
        {
            var total = definite ? Math.Max(crossRoom, extent) : extent;
            for (var l = 0; l < lines.Count; l++)
            {
                var line = lines[l];
                foreach (var placement in line.Placements)
                    placement.Cross = line.Cross - placement.Cross - placement.CrossSize;

                line.Offset = total - line.Offset - line.Cross;
            }

            lines.Reverse();
            for (var l = 0; l < lines.Count; l++)
                lines[l].After = l < lines.Count - 1 ? lines[l + 1].Offset - lines[l].Offset - lines[l].Cross : 0;
        }
    }

    /// <summary>Where each item of a line starts, once the space left over has been placed around them.</summary>
    private float[] Positions(float[] sizes, float room, float gap, int start, int end)
    {
        float used = gap * Math.Max(0, sizes.Length - 1);
        foreach (var size in sizes)
            used += size;

        var free = Math.Max(0, room - used);
        var count = sizes.Length;

        // A margin told to take whatever room is left takes it before anything else is shared out, which
        // is how an item is pushed to one end of the line.
        var hungry = 0;
        for (var i = start; i < end; i++)
            hungry += (Items[i].AutoBefore ? 1 : 0) + (Items[i].AutoAfter ? 1 : 0);

        if (hungry > 0)
        {
            var share = free / hungry;
            var positions = new float[count];
            float offset = 0;
            for (var i = start; i < end; i++)
            {
                if (Items[i].AutoBefore)
                    offset += share;

                positions[i - start] = offset;
                offset += sizes[i - start] + gap;
                if (Items[i].AutoAfter)
                    offset += share;
            }

            return positions;
        }

        var (leading, between) = Justify switch
        {
            FlexJustify.Center => (free / 2, 0f),
            FlexJustify.End => (free, 0f),
            FlexJustify.SpaceBetween when count > 1 => (0f, free / (count - 1)),
            FlexJustify.SpaceAround when count > 0 => (free / count / 2, free / count),
            FlexJustify.SpaceEvenly when count > 0 => (free / (count + 1), free / (count + 1)),
            _ => (0f, 0f),
        };

        var placed = new float[count];
        var at = leading;
        for (var i = 0; i < count; i++)
        {
            placed[i] = at;
            at += sizes[i] + gap + between;
        }

        return placed;
    }

    // ---- pages ----

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (Items.Count == 0)
            return SpacePlan.Empty;

        // The items are laid out in places of their own, which the floats around the box do not reach into.
        using var hidden = context.HideFloats();
        var layout = Arrange(available, context);
        if (layout.Lines.Count == 0 || _line >= layout.Lines.Count)
            return SpacePlan.Empty;

        var width = Math.Min(layout.Main, available.Width);
        if (!Horizontal)
        {
            // A box whose lines stand side by side is laid out as one piece.
            var size = Frame(layout.Main, layout.Cross);
            if (size.Height > available.Height + Size.Epsilon)
                return SpacePlan.Wrap;

            return SpacePlan.Full(Math.Min(size.Width, available.Width), size.Height);
        }

        var (height, kind) = Walk(layout, available, context, draw: false);
        return kind switch
        {
            SpacePlanKind.Wrap => SpacePlan.Wrap,
            SpacePlanKind.Partial => SpacePlan.Partial(width, height),
            _ => SpacePlan.Full(width, height),
        };
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (Items.Count == 0)
            return;

        using var hidden = context.HideFloats();
        var layout = Arrange(available, context, fill: Stretched && !Horizontal && !MainSizeFixed && available.Height < ContentWidth.Unbounded);
        if (_line >= layout.Lines.Count)
            return;

        _drawnWidth = available.Width;
        if (Horizontal)
        {
            Walk(layout, available, context, draw: true);
            return;
        }

        foreach (var line in layout.Lines)
        {
            foreach (var placement in line.Placements)
                Place(placement, placement.Main, line.Offset + placement.Cross, Frame(placement.MainSize, placement.CrossSize), context);
        }

        _line = layout.Lines.Count;
    }

    private void Place(Placement placement, float x, float y, Size size, LayoutContext context)
    {
        if (!Horizontal)
            (x, y) = (y, x);

        if (RightToLeft)
            x = _drawnWidth - x - size.Width;

        var measured = placement.Item.Measure(size, context);
        if (measured.IsWrap)
            return;

        var canvas = context.Canvas;
        var previous = context.DrawEmptyDecorations;
        canvas.Translate(x, y);
        context.DrawEmptyDecorations = previous || measured.IsEmpty;
        placement.Item.Draw(size, context);
        context.DrawEmptyDecorations = previous;
        canvas.Translate(-x, -y);
    }

    /// <summary>
    /// Goes down the lines not yet drawn as far as the page goes. A line that does not fit is split where
    /// the page ends when its items can be split there, and otherwise waits for the next page.
    /// </summary>
    private (float Height, SpacePlanKind Kind) Walk(Layout layout, Size available, LayoutContext context, bool draw)
    {
        var lines = layout.Lines;
        float y = _line == 0 && !_resumed ? lines[0].Offset : 0;
        var bottom = y;
        var placed = false;

        for (var l = _line; l < lines.Count; l++)
        {
            var line = lines[l];
            var gap = placed ? lines[l - 1].After : 0;
            if (y + gap + line.Cross <= available.Height + Size.Epsilon && !Forced(line, context))
            {
                y += gap;
                if (draw)
                    DrawLine(line, y, float.PositiveInfinity, context);

                y += line.Cross;
                bottom = y;
                placed = true;
                continue;
            }

            var room = available.Height - y - gap;
            if (Splits(line, room, context))
            {
                if (draw)
                {
                    DrawLine(line, y + gap, room, context);
                    Resume(line, room, l, context);
                }

                return (available.Height, SpacePlanKind.Partial);
            }

            if (!placed)
                return (0, SpacePlanKind.Wrap);

            if (draw)
            {
                _line = l;
                _resumed = false;
            }

            return (bottom, SpacePlanKind.Partial);
        }

        if (draw)
        {
            _line = lines.Count;
            _resumed = false;
        }

        return (bottom, SpacePlanKind.Full);
    }

    /// <summary>
    /// Whether an item of the line breaks however much room it is given, because a break to a new page was
    /// asked for inside it: the line is then split there, as one the page ends in, rather than drawn whole
    /// with what follows the break left out.
    /// </summary>
    private static bool Forced(Line line, LayoutContext context)
    {
        foreach (var placement in line.Placements)
        {
            if (placement.Item.Measure(new Size(placement.MainSize, ContentWidth.Unbounded), context).Kind == SpacePlanKind.Partial)
                return true;
        }

        return false;
    }

    private static bool Splits(Line line, float room, LayoutContext context)
    {
        if (room <= Size.Epsilon)
            return false;

        foreach (var placement in line.Placements)
        {
            if (placement.Cross >= room - Size.Epsilon)
                continue;

            if (placement.Item.Measure(new Size(placement.MainSize, room - placement.Cross), context).HasContent)
                return true;
        }

        return false;
    }

    private void DrawLine(Line line, float y, float room, LayoutContext context)
    {
        foreach (var placement in line.Placements)
        {
            var top = placement.Cross;
            var height = placement.CrossSize;
            if (float.IsFinite(room))
            {
                if (top >= room - Size.Epsilon)
                    continue;

                height = placement.Stretched ? room - top : Math.Min(height, room - top);
            }

            Place(placement, placement.Main, y + top, new Size(placement.MainSize, height), context);
        }
    }

    /// <summary>
    /// After a line was split, works out how thick what is left of it is: as thick as what is left of the
    /// thickest of its items, each of which now starts at the top of the line.
    /// </summary>
    private void Resume(Line line, float room, int index, LayoutContext context)
    {
        float thickest = 0;
        foreach (var placement in line.Placements)
        {
            var plan = placement.Item.Measure(new Size(placement.MainSize, ContentWidth.Unbounded), context);
            var left = plan.HasContent ? Math.Min(plan.Height, ContentWidth.Unbounded) : 0;
            placement.CrossSize = placement.Stretched ? 0 : left;
            thickest = Math.Max(thickest, left);
        }

        line.Cross = thickest;
        foreach (var placement in line.Placements)
        {
            placement.Cross = 0;
            if (placement.Stretched)
                placement.CrossSize = thickest;
        }

        _line = index;
        _resumed = true;
    }

    /// <summary>
    /// How far below the top of an item lined up on the text of its line the baseline of that line runs:
    /// the item's own baseline, raised as it asks, or wherever its middle, its top or its bottom go.
    /// </summary>
    private static float InlineBaseline(FlexItem item, Size size, float measured, ResolvedTextStyle? strut, LayoutContext context)
    {
        switch (item.InlineAnchor)
        {
            case VerticalAnchor.Middle when strut != null:
                // The middle of the item sits half the height of the small letters above the baseline.
                var half = strut.Font.Font.XHeight * strut.Scale / 2;
                if (strut.ScreenMetrics)
                    half = MathF.Round(half * 4 / 3 * 64) / 64 * 0.75f;

                return (measured / 2) + half;

            case VerticalAnchor.TextTop when strut != null:
                return strut.Ascent;

            case VerticalAnchor.TextBottom when strut != null:
                return measured - strut.Descent;

            default:
                return (item.FirstBaseline(size, context) ?? measured) + item.InlineRaise;
        }
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        var layout = Arrange(available, context);
        if (_line >= layout.Lines.Count)
            return null;

        var line = layout.Lines[_line];
        foreach (var placement in line.Placements)
        {
            var size = Frame(placement.MainSize, placement.CrossSize);
            if (placement.Item.FirstBaseline(size, context) is { } baseline)
                return (Horizontal ? line.Offset + placement.Cross : placement.Main) + baseline;
        }

        return null;
    }

    /// <summary>
    /// The widest a row is when nothing wraps: its items side by side, each as wide as its content or as it
    /// states within the smallest and largest it may be, and the gaps between them.
    /// </summary>
    private float MaxContentWidth(float mainRoom, float crossRoom, LayoutContext context)
    {
        var total = ColumnGap * Math.Max(0, Items.Count - 1);
        foreach (var item in Items)
        {
            var (min, max) = Limits(item, mainRoom, crossRoom, context);
            var own = item.Stated is { IsAbsolute: true } stated
                ? item.Margins + Math.Max(item.Edges, stated.Points)
                : ContentWidth.Max(item, context);
            total += Math.Clamp(own, min, Math.Max(min, max));
        }

        return total;
    }

    /// <summary>
    /// The narrowest the box can be: its items side by side where they stay on one line, and the
    /// narrowest of them where they may wrap or stack.
    /// </summary>
    internal float MinContentWidth(Func<Element, float> narrowest) =>
        _minContent ??= Narrowest(narrowest);

    private float Narrowest(Func<Element, float> narrowest)
    {
        if (Items.Count == 0)
            return 0;

        if (Horizontal && !Wrap)
        {
            var total = ColumnGap * (Items.Count - 1);
            foreach (var item in Items)
                total += item.Margins + Math.Max(item.Edges, narrowest(item) - item.Margins);

            return total;
        }

        float widest = 0;
        foreach (var item in Items)
            widest = Math.Max(widest, narrowest(item));

        return widest;
    }

    internal override void Reset()
    {
        _layouts.Clear();
        _minContent = null;
        _line = 0;
        _resumed = false;
        foreach (var item in Items)
            item.Reset();
    }
}
