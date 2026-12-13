using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// A box that other elements are placed against. What it holds is laid out as usual and decides how much
/// room the box takes; the elements placed against it are drawn over that, each where its own offsets put
/// it, and take no room of their own. This is what a style sheet asks for with <c>position: relative</c>
/// around <c>position: absolute</c>.
/// </summary>
internal sealed class AnchoredElement : ContainerElement
{
    public readonly List<AnchoredChild> Children = [];

    /// <summary>What is drawn under everything the box holds, before it: the page's elements fixed beneath the content.</summary>
    public Element? Underlay;

    /// <summary>
    /// The border of the box. What is placed against it is placed against the inside of its border — its
    /// padding box, which CSS measures the offsets from — while the box itself is drawn border and all.
    /// </summary>
    public float BorderLeft, BorderTop, BorderRight, BorderBottom;

    private AnchoredChild[]? _order;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        // The elements placed against the box are drawn in the order of their z-index, the ones of the same
        // z-index in the order they were written: below zero under what the box holds, the rest over it.
        _order ??= AnchoredChild.InPaintOrder(Children);
        Underlay?.Draw(available, context);
        DrawPlaced(available, context, below: true);
        Child.Draw(available, context);
        DrawPlaced(available, context, below: false);
    }

    private void DrawPlaced(Size available, LayoutContext context, bool below)
    {
        var inside = new Size(
            Math.Max(0, available.Width - BorderLeft - BorderRight),
            Math.Max(0, available.Height - BorderTop - BorderBottom));
        var canvas = context.Canvas;
        canvas.Translate(BorderLeft, BorderTop);
        foreach (var child in _order!)
        {
            if (child.Layer < 0 == below)
                child.DrawAgainst(inside, context);
        }

        canvas.Translate(-BorderLeft, -BorderTop);
    }

    internal override void Reset()
    {
        base.Reset();
        foreach (var child in Children)
            child.Reset();
    }
}

/// <summary>
/// An element placed against the box around it. Each offset it states is measured from that edge of the
/// box; held against both edges of an axis it spans the distance between them, and held against one it is
/// as large as what it holds. The offsets may be negative, which puts it outside the box, as CSS allows.
/// </summary>
internal sealed class AnchoredChild : ContainerElement
{
    public CssLength? Left, Top, Right, Bottom;

    /// <summary>The <c>z-index</c> of the element: 0 where it says <c>auto</c>.</summary>
    public int Layer;

    /// <summary>
    /// True where the box it is placed against reads right to left. Held to neither side, the element then
    /// stands against the right, where its text starts, rather than the left.
    /// </summary>
    public bool RightToLeft;

    private bool _drawn;

    /// <summary>The elements in the order they are painted in: by layer, and within a layer as they were written.</summary>
    public static AnchoredChild[] InPaintOrder(List<AnchoredChild> children)
    {
        var order = children.ToArray();
        var layered = false;
        foreach (var child in order)
            layered |= child.Layer != 0;

        // Array.Sort is not stable, so the place each was written in settles a tie.
        if (layered)
        {
            var written = new int[order.Length];
            for (var i = 0; i < written.Length; i++)
                written[i] = i;

            Array.Sort(written, (a, b) => order[a].Layer != order[b].Layer ? order[a].Layer.CompareTo(order[b].Layer) : a.CompareTo(b));
            order = Array.ConvertAll(written, i => children[i]);
        }

        return order;
    }

    public void DrawAgainst(Size box, LayoutContext context)
    {
        // Such an element belongs to the box it is placed against, and is drawn with it once; where that
        // box carries on over a page it is not drawn again.
        if (_drawn)
            return;

        _drawn = true;

        // A box placed against its container is out of the flow, and lays out what it holds clear of
        // the floats around it.
        using var hidden = context.HideFloats();
        var viewport = context.Viewport;
        var left = Left?.Resolve(box.Width, viewport);
        var right = Right?.Resolve(box.Width, viewport);
        var top = Top?.Resolve(box.Height, viewport);
        var bottom = Bottom?.Resolve(box.Height, viewport);

        var spanned = left != null && right != null;
        var stacked = top != null && bottom != null;
        var width = spanned ? Math.Max(0, box.Width - left!.Value - right!.Value) : box.Width;

        // Nothing holds the element to the bottom of the box, so it may be as tall as it needs to be.
        var height = stacked
            ? Math.Max(0, box.Height - top!.Value - bottom!.Value)
            : Math.Max(box.Height, context.BodyHeight);

        // Held to one side only, the element is as wide as what it holds; held to both, it spans the
        // distance between them. This is the shrink-to-fit of CSS.
        var previous = context.ShrinkToFit;
        context.ShrinkToFit = !spanned;
        var plan = Child.Measure(new Size(width, height), context);
        if (!plan.HasContent)
        {
            context.ShrinkToFit = previous;
            return;
        }

        var size = new Size(spanned ? width : plan.Width, stacked ? height : plan.Height);
        var x = left ?? (right is { } fromRight ? box.Width - fromRight - size.Width : RightToLeft ? box.Width - size.Width : 0);
        var y = top ?? (bottom is { } fromBottom ? box.Height - fromBottom - size.Height : 0);

        var canvas = context.Canvas;
        canvas.Translate(x, y);
        Child.Draw(size, context);
        canvas.Translate(-x, -y);
        context.ShrinkToFit = previous;
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
    }

    internal override void Reset()
    {
        _drawn = false;
        base.Reset();
    }
}
