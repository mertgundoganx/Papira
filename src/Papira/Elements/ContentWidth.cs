using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// The two widths a browser sizes the columns of a table from: the narrowest an element can be laid out
/// without breaking a word (its min-content width), and the width it takes when nothing wraps it (its
/// max-content width).
/// </summary>
internal static class ContentWidth
{
    /// <summary>Large enough for any page; an element measured in this much room is as wide as it wants to be.</summary>
    public const float Unbounded = 1_000_000;

    /// <summary>
    /// How deep the narrowest width is worked out through the tree. Markup nested deeper than this is
    /// measured as a whole, which is never narrower than it can be and stops a hostile document from
    /// walking the tree once for every level of it.
    /// </summary>
    private const int MaxDepth = 64;

    public static float Max(Element element, LayoutContext context)
    {
        // Measured as only as wide as what it holds, a flexible box or a grid inside is as wide as its
        // items rather than as wide as all the room there is.
        var shrink = context.ShrinkToFit;
        context.ShrinkToFit = true;
        try
        {
            var plan = element.Measure(new Size(Unbounded, Unbounded), context);
            return plan.HasContent ? Math.Min(plan.Width, Unbounded) : 0;
        }
        finally
        {
            context.ShrinkToFit = shrink;
        }
    }

    public static float Min(Element element, LayoutContext context) => Min(element, context, 0);

    internal static float Min(Element element, LayoutContext context, int depth)
    {
        if (depth > MaxDepth)
            return Max(element, context);

        // The narrowest width is worked out as deep as the tree goes, as a measure is: where the stack runs
        // low, the rest goes on on a stack of its own.
        if (FreshStack.Needed)
            return MinOnFreshStack(element, context, depth);

        depth++;
        switch (element)
        {
            case EmptyElement:
                return 0;

            case TextElement text:
            {
                // A float written in the text is no narrower than it can be either.
                var narrowest = text.MinContentWidth(context, depth);
                foreach (var span in text.Spans)
                {
                    if (span.Float is { } written)
                        narrowest = Math.Max(narrowest, Min(written, context, depth));
                }

                return narrowest;
            }

            case TableElement table:
                return table.MinContentWidth(context);

            case PaddingElement padding:
                return Min(padding.Child, context, depth) + padding.Left + padding.Right;

            case ConstrainedElement constrained:
                return Constrained(constrained, context, depth);

            case ColumnElement column:
            {
                float widest = 0;
                foreach (var item in column.Items)
                    widest = Math.Max(widest, Min(item, context, depth));

                return widest;
            }

            case RowElement row:
            {
                var total = row.Spacing * Math.Max(0, row.Items.Count - 1);
                foreach (var item in row.Items)
                    total += item.Kind == RowItemKind.Constant ? item.Value : Min(item.Child, context, depth);

                return total;
            }

            case LineElement:
                return 0;

            case GridElement grid:
                return grid.IntrinsicWidth(narrowest: true, context);

            case FlexElement flex:
                return FlexMin(flex, context, depth);

            case MarkerElement marker:
                marker.Prepare(context);
                return Min(marker.Child, context, depth);

            case ContainerElement container:
                return Min(container.Child, context, depth);

            default:
            {
                // Anything else is measured as narrow as it will go: a picture shrinks to nothing that way,
                // which is why a picture with a size of its own is held to it by the box around it.
                var plan = element.Measure(new Size(0, Unbounded), context);
                return plan.HasContent ? Math.Min(plan.Width, Unbounded) : 0;
            }
        }
    }

    // Kept out of Min: a lambda there would have every call of Min allocate what it captures, flexible box or not.
    private static float MinOnFreshStack(Element element, LayoutContext context, int depth) => FreshStack.Run(() => Min(element, context, depth));

    private static float FlexMin(FlexElement flex, LayoutContext context, int depth) =>
        flex.MinContentWidth(item => Min(item, context, depth));

    /// <summary>A box told how wide it is, or how wide it may be at most or at least, holds its content to that.</summary>
    private static float Constrained(ConstrainedElement constrained, LayoutContext context, int depth)
    {
        static float? Absolute(CssLength? length) => length is { IsAbsolute: true } value ? value.Points : null;

        var min = Absolute(constrained.MinWidth) ?? 0;
        var max = Absolute(constrained.MaxWidth) ?? float.PositiveInfinity;
        if (Absolute(constrained.Width) is { } width)
            return Math.Clamp(width, min, Math.Max(min, max));

        // A picture without a size of its own is held to the size it was made at, which is how wide it is
        // drawn wherever there is room for it.
        var content = constrained.Child is FittedElement && float.IsFinite(max) ? max : Min(constrained.Child, context, depth);
        return Math.Clamp(content, min, Math.Max(min, max));
    }
}
