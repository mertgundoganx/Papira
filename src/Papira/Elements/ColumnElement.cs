using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>Stacks items vertically; continues on the next page where an item no longer fits.</summary>
internal sealed class ColumnElement : Element
{
    public readonly List<Element> Items = [];
    public float Spacing;

    private int _current;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        float height = 0, width = 0;
        var placed = 0;

        for (var i = _current; i < Items.Count; i++)
        {
            var spacing = placed > 0 ? Spacing : 0;
            var remaining = available.Height - height - spacing;
            if (remaining < -Size.Epsilon)
                return SpacePlan.Partial(width, height);

            var plan = MeasureAt(Items[i], new Size(available.Width, Math.Max(0, remaining)), height + spacing, context);
            switch (plan.Kind)
            {
                case SpacePlanKind.Empty:
                    continue;
                case SpacePlanKind.Wrap:
                    return placed == 0 ? SpacePlan.Wrap : SpacePlan.Partial(width, height);
            }

            placed++;
            height += spacing + plan.Height;
            width = Math.Max(width, plan.Width);

            if (plan.Kind == SpacePlanKind.Partial)
                return SpacePlan.Partial(width, height);
        }

        return placed == 0 ? SpacePlan.Empty : SpacePlan.Full(width, height);
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        var canvas = context.Canvas;
        float y = 0;
        var placed = 0;

        while (_current < Items.Count)
        {
            var item = Items[_current];
            var spacing = placed > 0 ? Spacing : 0;
            var remaining = available.Height - y - spacing;
            if (remaining < -Size.Epsilon)
                return;

            var plan = MeasureAt(item, new Size(available.Width, Math.Max(0, remaining)), y + spacing, context);
            if (plan.Kind == SpacePlanKind.Empty)
            {
                _current++;
                continue;
            }

            if (plan.Kind == SpacePlanKind.Wrap)
                return;

            y += spacing;
            canvas.Translate(0, y);
            DrawAt(item, new Size(available.Width, plan.Height), y, context);

            canvas.Translate(0, -y);
            y += plan.Height;
            placed++;

            if (plan.Kind == SpacePlanKind.Partial)
                return;

            _current++;
        }
    }

    /// <summary>Measures an item where it stands in the column, which is where the floats around it are.</summary>
    private static SpacePlan MeasureAt(Element item, Size size, float y, LayoutContext context)
    {
        // Below the first item, nothing in the column stands at the top of a column any more.
        if (context.AfterBreak && y > 0)
        {
            context.AfterBreak = false;
            try
            {
                return MeasureAt(item, size, y, context);
            }
            finally
            {
                context.AfterBreak = true;
            }
        }

        if (context.Floats is null)
            return item.Measure(size, context);

        using var offset = context.Offset(0, y);
        return item.Measure(size, context);
    }

    private static void DrawAt(Element item, Size size, float y, LayoutContext context)
    {
        if (context.AfterBreak && y > 0)
        {
            context.AfterBreak = false;
            try
            {
                DrawAt(item, size, y, context);
                return;
            }
            finally
            {
                context.AfterBreak = true;
            }
        }

        using var offset = context.Offset(0, y);
        item.Draw(size, context);
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        for (var i = _current; i < Items.Count; i++)
        {
            var size = new Size(available.Width, available.Height);
            if (!Items[i].Measure(size, context).IsEmpty)
                return Items[i].FirstBaseline(size, context);
        }

        return null;
    }

    internal override float? LastBaseline(Size available, LayoutContext context)
    {
        // The last item that has a line of text gives it, where the items above it leave it.
        float y = 0;
        float? last = null;
        var placed = 0;
        for (var i = _current; i < Items.Count; i++)
        {
            var spacing = placed > 0 ? Spacing : 0;
            var plan = Items[i].Measure(new Size(available.Width, Math.Max(0, available.Height - y - spacing)), context);
            if (plan.Kind == SpacePlanKind.Empty)
                continue;
            if (plan.Kind == SpacePlanKind.Wrap)
                break;

            y += spacing;
            if (Items[i].LastBaseline(new Size(available.Width, plan.Height), context) is { } baseline)
                last = y + baseline;

            y += plan.Height;
            placed++;
            if (plan.Kind == SpacePlanKind.Partial)
                break;
        }

        return last;
    }

    internal override void Reset()
    {
        _current = 0;
        foreach (var item in Items)
            item.Reset();
    }
}
