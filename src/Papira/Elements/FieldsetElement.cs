using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// The box of a &lt;fieldset&gt; with its legend set into the top border, as a browser draws it: the legend
/// stands over the border, which is left out behind it, the box comes down as far as the middle of the
/// legend, and what the box holds starts below the legend.
/// </summary>
internal sealed class FieldsetElement : ContainerElement
{
    /// <summary>The legend, laid out apart from what the box holds.</summary>
    public Element Legend { get; set; } = new EmptyElement();

    /// <summary>
    /// The room the legend leaves at the top of what the box holds, where the legend stood in the markup:
    /// how much further than its border the legend reaches into the box.
    /// </summary>
    public LegendSpace Space { get; } = new();

    /// <summary>The width of the top border, whose middle the legend's middle is lined up with.</summary>
    public float BorderTop { get; init; }

    /// <summary>The border and padding on either side, which the legend stands inside as the content does.</summary>
    public float InsetLeft { get; init; }

    public float InsetRight { get; init; }

    private bool _started;

    /// <summary>How far down the box starts, how tall the legend is and how wide, on the page the box begins on.</summary>
    private (float Shift, float Height, float Width) Place(Size available, LayoutContext context)
    {
        if (_started)
            return default;

        var room = Math.Max(0, available.Width - InsetLeft - InsetRight);
        var width = Math.Min(room, ContentWidth.Max(Legend, context));
        var plan = Legend.Measure(new Size(width, ContentWidth.Unbounded), context);
        if (!plan.HasContent)
            return default;

        var height = Math.Min(plan.Height, ContentWidth.Unbounded);
        return (Math.Max(0, (height - BorderTop) / 2), height, width);
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        var (shift, _, _) = Place(available, context);
        Space.Height = shift;
        var plan = Child.Measure(new Size(available.Width, Math.Max(0, available.Height - shift)), context);
        if (plan.IsWrap || shift == 0)
            return plan;

        return plan with { Height = plan.Height + shift };
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        var (shift, height, width) = Place(available, context);
        Space.Height = shift;
        _started = true;

        var canvas = context.Canvas;
        canvas.Translate(0, shift);
        if (height > 0)
        {
            // The border is not drawn behind the legend: everything of the box is cut away there.
            const float Reach = 10_000;
            canvas.BeginGroup();
            canvas.RectanglePath(-Reach, -Reach, available.Width + (2 * Reach), available.Height + (2 * Reach), default);
            canvas.RectanglePath(InsetLeft, 0, width, BorderTop, default);
            canvas.ClipPath(evenOdd: true);
            Child.Draw(new Size(available.Width, Math.Max(0, available.Height - shift)), context);
            canvas.EndGroup();
        }
        else
        {
            Child.Draw(new Size(available.Width, Math.Max(0, available.Height - shift)), context);
        }

        canvas.Translate(0, -shift);

        if (height > 0)
        {
            // A legend shorter than the border is lined up with its middle all the same.
            var top = shift > 0 ? 0 : (BorderTop - height) / 2;
            canvas.Translate(InsetLeft, top);
            Legend.Draw(new Size(width, height), context);
            canvas.Translate(-InsetLeft, -top);
        }
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        var (shift, _, _) = Place(available, context);
        Space.Height = shift;
        return Child.FirstBaseline(new Size(available.Width, Math.Max(0, available.Height - shift)), context) + shift;
    }

    internal override void Reset()
    {
        _started = false;
        Space.Height = 0;
        Legend.Reset();
        base.Reset();
    }
}

/// <summary>Where a legend stood among what its fieldset holds: as tall as the legend reaches past the border.</summary>
internal sealed class LegendSpace : Element
{
    public float Height { get; set; }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) =>
        Height > 0 ? Height <= available.Height + Size.Epsilon ? SpacePlan.Full(0, Height) : SpacePlan.Wrap : SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
    }
}
