using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// Base of the layout tree. Elements are stateful to support pagination:
/// <see cref="Measure"/> is side-effect free and reports how much of the remaining content fits;
/// <see cref="Draw"/> renders that part and advances the element's state to the rest.
/// </summary>
internal abstract class Element
{
    /// <summary>
    /// How much of the element fits in <paramref name="available"/>. A layout goes as deep as its content
    /// nests, and each element of it goes deeper still; once the stack of the thread runs low, the rest is
    /// measured on a stack of its own rather than overflowing this one, which would end the process.
    /// </summary>
    internal SpacePlan Measure(Size available, LayoutContext context) =>
        FreshStack.Needed ? MeasureOnFreshStack(available, context) : MeasureCore(available, context);

    /// <summary>Draws what fits in <paramref name="available"/>, on a stack of its own where this one runs low, as <see cref="Measure"/> does.</summary>
    internal void Draw(Size available, LayoutContext context)
    {
        if (FreshStack.Needed)
            DrawOnFreshStack(available, context);
        else
            DrawCore(available, context);
    }

    // Apart from the calls above, so that what the work takes along is only gathered up where it is needed.
    private SpacePlan MeasureOnFreshStack(Size available, LayoutContext context) => FreshStack.Run(() => MeasureCore(available, context));

    private void DrawOnFreshStack(Size available, LayoutContext context) => FreshStack.Run(() => DrawCore(available, context));

    /// <summary>What <see cref="Measure"/> finds, with the stack known to have room.</summary>
    internal abstract SpacePlan MeasureCore(Size available, LayoutContext context);

    /// <summary>What <see cref="Draw"/> does, with the stack known to have room.</summary>
    internal abstract void DrawCore(Size available, LayoutContext context);

    /// <summary>Restores the initial state so the element can be laid out again (repeated headers, second pass).</summary>
    internal virtual void Reset()
    {
    }

    /// <summary>
    /// How far below the top of the element the baseline of its first line of text sits, or null when it
    /// has no text to line up on. This is what <c>align-items: baseline</c> lines items up on.
    /// </summary>
    internal virtual float? FirstBaseline(Size available, LayoutContext context) => null;

    /// <summary>
    /// How far below the top of the element the baseline of its last line of text sits, or null when it has
    /// no text. An inline-block lines up on this; where an element has no rule of its own, it is the first.
    /// </summary>
    internal virtual float? LastBaseline(Size available, LayoutContext context) => FirstBaseline(available, context);
}

internal sealed class EmptyElement : Element
{
    public static readonly EmptyElement Instance = new();

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
    }
}

/// <summary>An element with a single child slot that user code fills through <see cref="IContainer"/>.</summary>
internal abstract class ContainerElement : Element, IContainer
{
    private Element _child = EmptyElement.Instance;

    internal Element Child
    {
        get => _child;
        set
        {
            if (!ReferenceEquals(_child, EmptyElement.Instance))
                throw new DocumentComposeException("This container already has content. Each container accepts exactly one child; use Column or Row to combine several elements.");
            _child = value;
        }
    }

    /// <summary>
    /// Puts <paramref name="wrapper"/> between this element and the child it already has. What a block
    /// asks of the page break after it may only be known once the block after it has been read.
    /// </summary>
    internal void Wrap(ContainerElement wrapper)
    {
        wrapper.Child = _child;
        _child = wrapper;
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => Child.Measure(available, context);

    internal override void DrawCore(Size available, LayoutContext context) => Child.Draw(available, context);

    internal override void Reset() => Child.Reset();

    internal override float? FirstBaseline(Size available, LayoutContext context) => Child.FirstBaseline(available, context);

    internal override float? LastBaseline(Size available, LayoutContext context) => Child.LastBaseline(available, context);

    /// <summary>Draws the child translated by the given offset.</summary>
    protected void DrawChildAt(float x, float y, Size size, LayoutContext context)
    {
        context.Canvas.Translate(x, y);
        Child.Draw(size, context);
        context.Canvas.Translate(-x, -y);
    }
}

/// <summary>Pass-through slot, e.g. a column item or page section.</summary>
internal sealed class Slot : ContainerElement;
