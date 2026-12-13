using System.Globalization;
using Papira.Elements;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// The flexible box, where the items share out the space along a line, and the boxes that stand in a
/// line of text. The grid is in <c>HtmlGridLayout.cs</c>.
/// </summary>
internal sealed partial class HtmlComposer
{
    // ---- flexible boxes ----

    /// <summary>The item being composed that its row or its grid stretches to the height of its line, if any.</summary>
    private HtmlNode? _stretched;

    /// <summary>The table being composed that fills the width its flexible box or its grid gives it, if any.</summary>
    private HtmlNode? _filled;

    private void Flex(IContainer container, HtmlNode node, HtmlStyle style, Dictionary<string, string> declarations, in HtmlBox box)
    {
        var stretched = _stretched == node;
        _stretched = null;
        var (direction, wrap, wrapReverse) = Direction(declarations);
        var justify = Justify(declarations.GetValueOrDefault("justify-content"), direction, style.RightToLeft);
        var align = Align(declarations.GetValueOrDefault("align-items")) ?? FlexAlign.Stretch;
        var (rowGap, columnGap) = Gaps(declarations, style.FontSize);
        var groups = Cells(node);
        if (groups.Count == 0)
            return;

        // The items are laid out in the order they ask for, those that ask for none as they were written.
        if (groups.Exists(group => group.Block != null))
        {
            var orders = groups.Select(group => group.Block is { } block ? Order(StyleOf(block)) : 0).ToArray();
            if (orders.Any(order => order != 0))
                groups = [.. groups.Select((group, index) => (group, index)).OrderBy(pair => orders[pair.index]).Select(pair => pair.group)];
        }

        // A column of items given no height has no room to share out, so it only stacks them, each placed
        // across as it asks. Laid out as an ordinary column of blocks it goes on breaking over pages, which
        // a flexible box whose lines stand side by side — laid out as one piece — cannot.
        // A column stretched by the row it stands in is as tall as the row, though, and has room to share
        // out where its items ask for some; such a column is laid out as a flexible box, in one piece.
        var shares = stretched &&
            (justify != FlexJustify.Start || groups.Exists(group => group.Block is { } block && Grows(StyleOf(block), style.FontSize)));
        if (direction is FlexDirection.Column or FlexDirection.ColumnReverse && !wrap && box.Height == null && !shares)
        {
            if (direction == FlexDirection.ColumnReverse)
                groups.Reverse();

            container.Column(column =>
            {
                column.Spacing(rowGap);
                foreach (var group in groups)
                {
                    // The margins of the items of a flexible box do not collapse into one another.
                    if (group.Block is { } block)
                        Through(group, style, inner => Stacked(column, block, inner, align));
                    else
                        Through(group, style, inner => Paragraph(Across(column.Item(), align, style.RightToLeft), group.Inline!, inner, heading: 0));
                }
            });

            return;
        }

        var horizontal = direction is FlexDirection.Row or FlexDirection.RowReverse;
        var element = new FlexElement
        {
            Direction = direction,
            Wrap = wrap,
            WrapReverse = wrapReverse,
            Justify = justify,
            Align = align,
            AlignContent = ContentAlign(declarations.GetValueOrDefault("align-content") ?? Pair(declarations, "place-content", "align-content", "justify-content").First),
            RowGap = rowGap,
            ColumnGap = columnGap,

            // A box that stands in a line of text is as wide as its items, not as wide as the line.
            MainSizeFixed = horizontal ? declarations.GetValueOrDefault("display") != "inline-flex" || box.Width != null : box.Height != null,
            CrossSizeFixed = horizontal ? box.Height != null : box.Width != null,
            Stretched = shares,
            RightToLeft = style.RightToLeft,
        };

        // A row given a height, or a least height, lays its lines out in it: in what is left of it once the
        // padding and the border above and below are taken away.
        var inset = new CssLength(box.Padding.Top + box.Padding.Bottom + box.Border.Top + box.Border.Bottom);
        if (horizontal)
            (element.Height, element.MinHeight) = (box.Height - inset, box.MinHeight - inset);

        foreach (var group in groups)
        {
            if (group.Block is { } block)
                Through(group, style, inner => Item(element, block, inner, horizontal));
            else
            {
                // Loose text is an item laid out in one piece, where no float can be put in its place.
                _floatless++;
                try
                {
                    Through(group, style, inner => Paragraph(Add(element, new FlexItem { AutoMinimum = true }), group.Inline!, inner, heading: 0));
                }
                finally
                {
                    _floatless--;
                }
            }
        }

        container.Assign(element);
    }

    /// <summary>
    /// Where an item of a column that only stacks is placed across it, as it asks or as the column says. The
    /// start of the column is the side its text starts on: the right, where it reads right to left.
    /// </summary>
    private static IContainer Across(IContainer container, FlexAlign? align, bool rightToLeft) => align switch
    {
        FlexAlign.Center => container.AlignCenter(),
        FlexAlign.End => rightToLeft ? container.AlignLeft() : container.AlignRight(),
        FlexAlign.Start or FlexAlign.Baseline => rightToLeft ? container.AlignRight() : container.AlignLeft(),
        _ => container,
    };

    /// <summary>One item of a column of items given no height: a block, placed across the column as it asks.</summary>
    private void Stacked(ColumnDescriptor column, HtmlNode node, HtmlStyle parent, FlexAlign align)
    {
        Push(node);
        try
        {
            var declarations = Declarations(node);
            var style = Inherit(parent, declarations, node);
            var box = Box(declarations, style, node);
            if (box.Hidden)
                return;

            if (box.Absolute && _anchors.Count > 0)
            {
                var anchored = Anchored(box, parent);
                _anchors[^1].Children.Add(anchored);
                Fill(anchored, node, style, box, declarations, root: true);
                return;
            }

            var self = Align(declarations.GetValueOrDefault("align-self")) ?? align;

            // Margins told to take what is left across push the item to the other side, or centre it. A
            // margin on the left pushes it right, which is the start of a column that reads right to left.
            var auto = HtmlValues.AutoMargins(declarations);
            if (auto.Left || auto.Right)
                self = auto.Left && auto.Right ? FlexAlign.Center : auto.Left != parent.RightToLeft ? FlexAlign.End : FlexAlign.Start;

            // An item with a width of its own is not stretched across the column, and so stands at its start.
            if (self == FlexAlign.Stretch && box.Width != null)
                self = FlexAlign.Start;

            // A table stretched across the column fills it, as any other block does.
            if (self == FlexAlign.Stretch && box.Width == null && node.Tag == "table")
                _filled = node;

            // One that is not stretched is as wide as its content, within the room there is, as CSS sizes it:
            // a box inside that would fill whatever room it is given is measured by what it holds.
            var slot = Across(column.Item(), self, parent.RightToLeft);
            if (self != FlexAlign.Stretch && box.Width == null && box.Fit == null)
                slot = slot.Assign(new FitElement(ContentSizing.FitContent));

            Fill(slot, node, style, box with { Align = null }, declarations, root: true);
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>
    /// What a flexible box or a grid puts in its places. Every element of such a container is a place of
    /// its own, whether it would otherwise flow with the text or not — that is what CSS means by saying
    /// that the items of a flexible box are made into blocks. Only loose text is gathered into a place.
    /// An element that is displayed as its contents gives up its place to what it holds.
    /// </summary>
    private List<Flow> Cells(HtmlNode node)
    {
        var groups = new List<Flow>();
        Cells(node, groups, [], 0);
        return groups;
    }

    /// <summary>How deep elements displayed as their contents are looked through.</summary>
    private const int MaxContentsDepth = 32;

    private void Cells(HtmlNode node, List<Flow> groups, List<HtmlNode> through, int depth)
    {
        List<HtmlNode>? run = null;

        foreach (var child in node.Children)
        {
            if (child.Tag is "head" or "script" or "style" or "title" or "meta" or "link" or "col" or "colgroup")
                continue;

            // A line break is part of the loose text around it, as a browser keeps it: "VERIFIED<br>2026"
            // is one item of two lines, not three items side by side.
            if (child.Tag is "br" or "wbr" && run != null)
            {
                run.Add(child);
                continue;
            }

            if (!child.IsText)
            {
                if (run != null)
                {
                    groups.Add(new Flow(null, run, Path(through)));
                    run = null;
                }

                if (depth < MaxContentsDepth && Display(child) == "contents")
                {
                    Push(child);
                    through.Add(child);
                    try
                    {
                        Cells(child, groups, through, depth + 1);
                    }
                    finally
                    {
                        through.RemoveAt(through.Count - 1);
                        Pop();
                    }

                    continue;
                }

                groups.Add(new Flow(child, null, Path(through)));
                continue;
            }

            // The spaces and line breaks that markup is indented with are not items of their own.
            if (child.Text.AsSpan().Trim().IsEmpty)
                continue;

            run ??= [];
            run.Add(child);
        }

        if (run != null)
            groups.Add(new Flow(null, run, Path(through)));

        static HtmlNode[]? Path(List<HtmlNode> through) => through.Count > 0 ? [.. through] : null;
    }

    /// <summary>
    /// Lays out a place of a flexible box or a grid inside the elements it was found through — those
    /// displayed as their contents, which still pass their style down and still count for the rules.
    /// </summary>
    private void Through(Flow group, HtmlStyle style, Action<HtmlStyle> compose)
    {
        if (group.Through is not { } nodes)
        {
            compose(style);
            return;
        }

        var pushed = 0;
        try
        {
            foreach (var node in nodes)
            {
                Push(node);
                pushed++;
                style = Inherit(style, Declarations(node), node);
            }

            compose(style);
        }
        finally
        {
            for (var i = 0; i < pushed; i++)
                Pop();
        }
    }

    /// <summary>One item of a flexible box, with what it says about taking and giving up space.</summary>
    private void Item(FlexElement element, HtmlNode node, HtmlStyle parent, bool horizontal)
    {
        Push(node);
        try
        {
            var declarations = Declarations(node);
            var style = Inherit(parent, declarations, node);
            var box = Box(declarations, style, node);
            if (box.Hidden)
                return;

            // An item placed against its container is taken out of the line altogether.
            if (box.Absolute && _anchors.Count > 0)
            {
                var anchored = Anchored(box, parent);
                _anchors[^1].Children.Add(anchored);
                Fill(anchored, node, style, box, declarations, root: true);
                return;
            }

            var (grow, shrink, basis) = Flexibility(declarations, style.FontSize);

            // Without a basis of its own an item starts from the size it was given along the line, and that
            // size is then the flexible box's to change — so it is taken off the box around the item.
            var stated = horizontal ? box.Width : box.Height;
            var auto = HtmlValues.AutoMargins(declarations);

            // The margins before and after the item along the line are those on the side the line starts
            // from and the side it ends on: the right comes first in a row that reads right to left, and a
            // reversed line starts from the far side.
            var (before, after) = horizontal
                ? (element.Direction == FlexDirection.RowReverse) != parent.RightToLeft ? (auto.Right, auto.Left) : (auto.Left, auto.Right)
                : element.Direction == FlexDirection.ColumnReverse ? (auto.Bottom, auto.Top) : (auto.Top, auto.Bottom);

            var item = new FlexItem
            {
                Grow = grow,
                Shrink = shrink,
                Basis = basis ?? stated,
                Stated = stated,

                // Unless it says otherwise, an item is never smaller than its content needs; one that hides
                // what overflows it has no such need.
                AutoMinimum = !IsScroller(declarations),
                MinMain = horizontal ? box.MinWidth : box.MinHeight,
                MaxMain = horizontal ? box.MaxWidth : box.MaxHeight,
                AutoBefore = before,
                AutoAfter = after,
                Edges = horizontal
                    ? box.Padding.Left + box.Padding.Right + box.Border.Left + box.Border.Right
                    : box.Padding.Top + box.Padding.Bottom + box.Border.Top + box.Border.Bottom,
                Margins = horizontal ? box.Margin.Left + box.Margin.Right : box.Margin.Top + box.Margin.Bottom,
            };

            if (Align(declarations.GetValueOrDefault("align-self")) is { } self)
                item.AlignSelf = self;

            // Margins told to take what is left across the line push the item to its far side, or centre it.
            // Across a column the line starts on the side its text starts on.
            var (top, bottom) = horizontal ? (auto.Top, auto.Bottom) : parent.RightToLeft ? (auto.Right, auto.Left) : (auto.Left, auto.Right);
            if (top || bottom)
                item.AlignSelf = top && bottom ? FlexAlign.Center : top ? FlexAlign.End : FlexAlign.Start;

            // An item stretched across a row is as tall as the row makes it, which a column inside it can share out.
            if (horizontal && box.Height == null && (item.AlignSelf ?? element.Align) == FlexAlign.Stretch)
                _stretched = node;

            // A table is only as wide as its columns where it stands on its own, but as an item it fills the
            // width the row gives it, or the column stretches it across, as Chrome sizes the box a table is
            // wrapped in.
            if (node.Tag == "table" && (horizontal || (box.Width == null && (item.AlignSelf ?? element.Align) == FlexAlign.Stretch)))
                _filled = node;

            // The automatic margins of an item are the flexible box's to place it with, not the item's own.
            var inner = horizontal ? box with { Width = null, Align = null } : box with { Height = null, Align = null };
            FillItem(Add(element, item), node, style, inner, declarations);
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>Whether an item of a column takes a share of the room the column has left, by growing or by an automatic margin.</summary>
    private static bool Grows(Dictionary<string, string> declarations, float fontSize)
    {
        if (Flexibility(declarations, fontSize).Grow > 0)
            return true;

        var auto = HtmlValues.AutoMargins(declarations);
        return auto.Top || auto.Bottom;
    }

    private static FlexItem Add(FlexElement element, FlexItem item)
    {
        element.Items.Add(item);
        return item;
    }

    /// <summary>Whether a box hides what overflows it, which takes away the smallest size its content would give it.</summary>
    private static bool IsScroller(Dictionary<string, string> declarations)
    {
        foreach (var property in (string[])["overflow", "overflow-x", "overflow-y"])
        {
            if (declarations.GetValueOrDefault(property) is { } value &&
                !value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word => word.Equals("visible", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The direction and the wrapping, which <c>flex-flow</c> may state together.</summary>
    private static (FlexDirection Direction, bool Wrap, bool Reverse) Direction(Dictionary<string, string> declarations)
    {
        var direction = FlexDirection.Row;
        var wrap = false;
        var reverse = false;

        foreach (var property in (string[])["flex-flow", "flex-direction", "flex-wrap"])
        {
            if (!declarations.TryGetValue(property, out var value))
                continue;

            foreach (var word in value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (word.ToLowerInvariant())
                {
                    case "column":
                        direction = FlexDirection.Column;
                        break;
                    case "column-reverse":
                        direction = FlexDirection.ColumnReverse;
                        break;
                    case "row":
                        direction = FlexDirection.Row;
                        break;
                    case "row-reverse":
                        direction = FlexDirection.RowReverse;
                        break;
                    case "wrap":
                        (wrap, reverse) = (true, false);
                        break;
                    case "wrap-reverse":
                        (wrap, reverse) = (true, true);
                        break;
                    case "nowrap":
                        (wrap, reverse) = (false, false);
                        break;
                    default:
                        break;
                }
            }
        }

        return (direction, wrap, reverse);
    }

    /// <summary>
    /// How the items are put along the line. <c>flex-start</c> and <c>flex-end</c> are the ends the line runs
    /// from and to; <c>start</c> and <c>end</c> are those of the text, which a reversed row runs against; and
    /// <c>left</c> and <c>right</c> are what they say across a row, and the start in a column.
    /// </summary>
    private static FlexJustify Justify(string? value, FlexDirection direction, bool rightToLeft)
    {
        var reversed = direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        var row = direction is FlexDirection.Row or FlexDirection.RowReverse;
        var startsLeft = reversed == rightToLeft;
        return value?.Trim().ToLowerInvariant() switch
        {
            "center" => FlexJustify.Center,
            "flex-end" => FlexJustify.End,
            "end" => reversed ? FlexJustify.Start : FlexJustify.End,
            "start" => reversed ? FlexJustify.End : FlexJustify.Start,
            "left" when row => startsLeft ? FlexJustify.Start : FlexJustify.End,
            "right" when row => startsLeft ? FlexJustify.End : FlexJustify.Start,
            "space-between" => FlexJustify.SpaceBetween,
            "space-around" => FlexJustify.SpaceAround,
            "space-evenly" => FlexJustify.SpaceEvenly,
            _ => FlexJustify.Start,
        };
    }

    private static FlexAlign? Align(string? value) => value?.ToLowerInvariant() switch
    {
        "center" => FlexAlign.Center,
        "flex-start" or "start" or "self-start" => FlexAlign.Start,
        "flex-end" or "end" or "self-end" => FlexAlign.End,
        "baseline" or "first baseline" or "last baseline" => FlexAlign.Baseline,
        "stretch" or "normal" => FlexAlign.Stretch,
        _ => null,
    };

    /// <summary>
    /// How eagerly an item takes the space left over, how readily it gives space up, and the size it
    /// starts from. The <c>flex</c> shorthand states all three; "flex: 1" starts from nothing, which is
    /// why such items share the line equally however much each of them holds.
    /// </summary>
    private static (float Grow, float Shrink, CssLength? Basis) Flexibility(Dictionary<string, string> declarations, float fontSize)
    {
        float grow = 0, shrink = 1;
        CssLength? basis = null;

        if (declarations.TryGetValue("flex", out var shorthand))
        {
            var words = shorthand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words is ["none"])
            {
                (grow, shrink) = (0, 0);
            }
            else if (words is ["auto"])
            {
                (grow, shrink) = (1, 1);
            }
            else if (words is ["initial"])
            {
                (grow, shrink) = (0, 1);
            }
            else
            {
                var numbers = 0;
                foreach (var word in words)
                {
                    if (numbers < 2 && float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    {
                        if (numbers == 0)
                            grow = Math.Max(0, number);
                        else
                            shrink = Math.Max(0, number);

                        numbers++;
                        continue;
                    }

                    // The third value is the size to start from; "flex: 1" leaves it out and means zero.
                    basis = word.Equals("auto", StringComparison.OrdinalIgnoreCase) ? null : HtmlValues.Measure(word, fontSize);
                }

                basis ??= numbers > 0 && !words.Contains("auto", StringComparer.OrdinalIgnoreCase) ? new CssLength(0) : null;
            }
        }

        if (declarations.TryGetValue("flex-grow", out var growText) &&
            float.TryParse(growText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedGrow))
        {
            grow = Math.Max(0, parsedGrow);
        }

        if (declarations.TryGetValue("flex-shrink", out var shrinkText) &&
            float.TryParse(shrinkText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedShrink))
        {
            shrink = Math.Max(0, parsedShrink);
        }

        if (declarations.TryGetValue("flex-basis", out var basisText))
            basis = HtmlValues.Measure(basisText, fontSize);

        return (grow, shrink, basis);
    }

    /// <summary>The gaps between rows and between columns, which one declaration may state together.</summary>
    private static (float Row, float Column) Gaps(Dictionary<string, string> declarations, float fontSize)
    {
        float row = 0, column = 0;

        foreach (var property in (string[])["gap", "grid-gap"])
        {
            if (!declarations.TryGetValue(property, out var value))
                continue;

            var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            row = HtmlValues.Length(parts.ElementAtOrDefault(0), fontSize) ?? row;
            column = HtmlValues.Length(parts.ElementAtOrDefault(1) ?? parts.ElementAtOrDefault(0), fontSize) ?? column;
        }

        foreach (var property in (string[])["row-gap", "grid-row-gap"])
            row = HtmlValues.Length(declarations.GetValueOrDefault(property), fontSize) ?? row;

        foreach (var property in (string[])["column-gap", "grid-column-gap"])
            column = HtmlValues.Length(declarations.GetValueOrDefault(property), fontSize) ?? column;

        return (Math.Max(0, row), Math.Max(0, column));
    }
}
