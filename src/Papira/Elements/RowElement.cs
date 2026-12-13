using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

internal enum RowItemKind : byte { Constant, Relative, Auto }

internal sealed class RowItem(RowItemKind kind, float value) : ContainerElement
{
    public RowItemKind Kind => kind;
    public float Value => value;
}

/// <summary>Places items side by side. Items are laid out together, so the row spans pages as a unit.</summary>
internal sealed class RowElement : Element
{
    public readonly List<RowItem> Items = [];
    public float Spacing;

    private float[] _widths = [];

    /// <summary>
    /// How each item that takes the width of its content measured while the widths were worked out. The
    /// row reuses it rather than measuring the item again at the width it was just given, which is the
    /// same measure: nested rows of such items cost twice as much with every level otherwise.
    /// </summary>
    private SpacePlan[] _autoPlans = [];

    private float[] ComputeWidths(Size available, LayoutContext context)
    {
        if (_widths.Length != Items.Count)
        {
            _widths = new float[Items.Count];
            _autoPlans = new SpacePlan[Items.Count];
        }

        var fixedWidth = Spacing * Math.Max(0, Items.Count - 1);
        float relativeTotal = 0;

        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            switch (item.Kind)
            {
                case RowItemKind.Constant:
                    _widths[i] = item.Value;
                    fixedWidth += item.Value;
                    break;
                case RowItemKind.Relative:
                    relativeTotal += item.Value;
                    break;
            }
        }

        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].Kind != RowItemKind.Auto)
                continue;

            // Where the item stands is not known until every width is: it is measured clear of the floats.
            using var hidden = context.HideFloats();
            var plan = Items[i].Measure(new Size(Math.Max(0, available.Width - fixedWidth), available.Height), context);
            _autoPlans[i] = plan;
            _widths[i] = plan.HasContent ? plan.Width : 0;
            fixedWidth += _widths[i];
        }

        var perUnit = relativeTotal > 0 ? Math.Max(0, available.Width - fixedWidth) / relativeTotal : 0;
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].Kind == RowItemKind.Relative)
                _widths[i] = Items[i].Value * perUnit;
        }

        return _widths;
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        var widths = ComputeWidths(available, context);
        float totalWidth = Spacing * Math.Max(0, Items.Count - 1), height = 0;
        bool anyContent = false, anyPartial = false;

        float x = 0;
        for (var i = 0; i < Items.Count; i++)
        {
            totalWidth += widths[i];
            var plan = Items[i].Kind == RowItemKind.Auto
                ? _autoPlans[i]
                : MeasureAt(Items[i], new Size(widths[i], available.Height), x, context);
            x += widths[i] + Spacing;
            if (plan.IsWrap)
                return SpacePlan.Wrap;
            if (plan.IsEmpty)
                continue;

            anyContent = true;
            anyPartial |= plan.Kind == SpacePlanKind.Partial;
            height = Math.Max(height, plan.Height);
        }

        if (!anyContent)
            return SpacePlan.Empty;

        if (totalWidth > available.Width + Size.Epsilon)
            return SpacePlan.Wrap;

        return anyPartial ? SpacePlan.Partial(totalWidth, height) : SpacePlan.Full(totalWidth, height);
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        var plan = Measure(available, context);
        if (!plan.HasContent)
            return;

        var widths = ComputeWidths(available, context);
        var canvas = context.Canvas;
        float x = 0;

        for (var i = 0; i < Items.Count; i++)
        {
            var size = new Size(widths[i], plan.Height);
            var item = Items[i];
            using var offset = context.Offset(x, 0);
            var finished = !item.Measure(size, context).HasContent;

            var previous = context.DrawEmptyDecorations;
            canvas.Translate(x, 0);
            context.DrawEmptyDecorations = previous || finished;
            item.Draw(size, context);
            context.DrawEmptyDecorations = previous;
            canvas.Translate(-x, 0);

            x += widths[i] + Spacing;
        }
    }

    /// <summary>Measures an item where it stands in the row, which is where the floats around it are.</summary>
    private static SpacePlan MeasureAt(Element item, Size size, float x, LayoutContext context)
    {
        if (context.Floats is null)
            return item.Measure(size, context);

        using var offset = context.Offset(x, 0);
        return item.Measure(size, context);
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        var widths = ComputeWidths(available, context);
        float? deepest = null;
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].FirstBaseline(new Size(widths[i], available.Height), context) is { } baseline)
                deepest = Math.Max(deepest ?? 0, baseline);
        }

        return deepest;
    }

    internal override void Reset()
    {
        foreach (var item in Items)
            item.Reset();
    }
}
