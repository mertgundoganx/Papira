using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>The widths CSS names by what a box holds rather than by a length.</summary>
internal enum ContentSizing : byte
{
    /// <summary>As narrow as what it holds can be: its longest word, its widest picture.</summary>
    MinContent,

    /// <summary>As wide as what it holds is when nothing wraps.</summary>
    MaxContent,

    /// <summary>As wide as what it holds when nothing wraps, but no wider than the room there is, unless it cannot be narrower.</summary>
    FitContent,
}

/// <summary>
/// A box as wide as what it holds, which is what <c>width: min-content</c>, <c>max-content</c> and
/// <c>fit-content</c> ask for. The width is worked out once, from everything the box holds, so that the
/// box keeps it on every page it runs over.
/// </summary>
internal sealed class FitElement(ContentSizing sizing) : ContainerElement
{
    private float? _min, _max;

    private float Width(Size available, LayoutContext context)
    {
        _max ??= ContentWidth.Max(Child, context);
        if (sizing == ContentSizing.MaxContent)
            return _max.Value;

        _min ??= ContentWidth.Min(Child, context);
        return sizing == ContentSizing.MinContent
            ? _min.Value
            : Math.Min(_max.Value, Math.Max(_min.Value, available.Width));
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        var width = Width(available, context);
        var plan = Child.Measure(new Size(width, available.Height), context);
        return plan.HasContent ? plan with { Width = width } : plan;
    }

    internal override void DrawCore(Size available, LayoutContext context) =>
        Child.Draw(new Size(Width(available, context), available.Height), context);

    internal override float? FirstBaseline(Size available, LayoutContext context) =>
        Child.FirstBaseline(new Size(Width(available, context), available.Height), context);

    internal override float? LastBaseline(Size available, LayoutContext context) =>
        Child.LastBaseline(new Size(Width(available, context), available.Height), context);
}
