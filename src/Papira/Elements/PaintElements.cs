using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// Paints a box around its content as CSS paints one — shadows, background colour and layers, inset
/// shadows, border, and the outline over the content — and cuts the content off at the padding where it
/// is told to. A box that carries on over a page is painted as one box cut at the fold where
/// <see cref="BoxPaint.Slice"/> says so, and as a box of its own on every page otherwise.
/// </summary>
internal sealed class BoxDecorationElement(BoxPaint paint) : ContainerElement
{
    /// <summary>How tall a box is measured to be, at most, when the rest of it is measured in one go.</summary>
    private const float Unbounded = 1_000_000;

    private bool _started;

    /// <summary>How much of the box earlier pages have drawn.</summary>
    private float _consumed;

    /// <summary>How tall the whole box was reckoned to be when it began.</summary>
    private float _whole;

    /// <summary>The stated size of the box, where it has one: it knows how tall the box is when what it holds does not.</summary>
    public ConstrainedElement? Sizing { get; init; }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        var plan = Child.Measure(available, context);
        var painted = context.DrawEmptyDecorations || plan.HasContent;
        var canvas = context.Canvas;
        var (width, height) = (available.Width, available.Height);

        // Where the whole box lies, measured from the top of the part drawn on this page.
        var top = 0f;
        var whole = height;
        if (paint.Slice && painted)
        {
            var continues = plan.Kind == SpacePlanKind.Partial || Sizing is { Continues: true };
            if (!_started && continues)
                _whole = Reckon(available, context);

            if (_started || continues)
            {
                top = -_consumed;

                // Until the box ends, its bottom edge lies beyond this page, however short it was reckoned.
                whole = continues
                    ? Math.Max(_whole, _consumed + height + paint.Bottom.Width + paint.Overhang + 1)
                    : _consumed + height;
            }
        }

        var radii = paint.Radii.Any
            ? paint.Radii.Resolve(width, whole)
            : context.CornerRadius > 0 ? CornerRadii.Uniform(context.CornerRadius).Fit(width, whole) : default;
        var sliced = top < 0 || whole > height + Size.Epsilon;

        if (painted && !paint.Empty)
        {
            BeginSlice(canvas, sliced, width, height);
            BoxPainter.PaintBehind(canvas, paint, 0, top, width, whole, radii);
            EndSlice(canvas, sliced);
        }

        if (paint.ClipContent)
        {
            var inner = radii.Inset(paint.Left.Width, paint.Top.Width, paint.Right.Width, paint.Bottom.Width);
            canvas.BeginGroup();
            canvas.RectanglePath(
                paint.Left.Width,
                top + paint.Top.Width,
                width - paint.Left.Width - paint.Right.Width,
                whole - paint.Top.Width - paint.Bottom.Width,
                inner);
            canvas.ClipPath(evenOdd: false);
        }

        Child.Draw(available, context);

        if (paint.ClipContent)
            canvas.EndGroup();

        if (painted && paint.Outline.Visible)
        {
            BeginSlice(canvas, sliced, width, height);
            BoxPainter.PaintOutline(canvas, paint, 0, top, width, whole, radii);
            EndSlice(canvas, sliced);
        }

        if (paint.Slice && painted)
        {
            _started = true;
            _consumed += height;
        }
    }

    /// <summary>
    /// How tall the whole box is, reckoned where it begins by measuring what it holds as if the page had
    /// no end. Only a background that depends on the size of the box needs to know; for the rest it is
    /// enough that the end of the box lies beyond the page.
    /// </summary>
    private float Reckon(Size available, LayoutContext context)
    {
        var stated = Sizing?.Wanted ?? 0;
        if (paint.Layers.Length == 0)
            return stated;

        var rest = Child.Measure(new Size(available.Width, Unbounded), context);
        return rest.Kind == SpacePlanKind.Full && rest.Height < Unbounded / 2 ? Math.Max(stated, rest.Height) : stated;
    }

    /// <summary>
    /// Cuts what is painted off at the fold of a box that carries on over a page: everything of the box
    /// above and below the part on this page is left out, however far its shadows and outline reach sideways.
    /// </summary>
    private void BeginSlice(Canvas canvas, bool sliced, float width, float height)
    {
        if (!sliced)
            return;

        var reach = paint.Overhang + 1;
        canvas.BeginGroup();
        canvas.RectanglePath(-reach, 0, width + (2 * reach), height, default);
        canvas.ClipPath(evenOdd: false);
    }

    private static void EndSlice(Canvas canvas, bool sliced)
    {
        if (sliced)
            canvas.EndGroup();
    }

    internal override void Reset()
    {
        _started = false;
        _consumed = 0;
        _whole = 0;
        base.Reset();
    }
}

/// <summary>
/// Draws its content through a transform of the space it was given — moved, turned, scaled, slanted —
/// without changing the room it takes, which is what a CSS <c>transform</c> does.
/// </summary>
internal sealed class TransformElement(Func<Size, Matrix> transform) : ContainerElement
{
    internal override void DrawCore(Size available, LayoutContext context)
    {
        var canvas = context.Canvas;
        canvas.PushTransform();
        canvas.Concat(transform(available));
        Child.Draw(available, context);
        canvas.PopTransform();
    }
}

/// <summary>
/// Draws its content as one layer laid onto the page with an opacity and a blend mode, which is how CSS
/// composes a box with <c>opacity</c> or <c>mix-blend-mode</c>.
/// </summary>
internal sealed class LayerElement(float alpha, string? blend) : ContainerElement
{
    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (alpha >= 1 && blend == null)
        {
            Child.Draw(available, context);
            return;
        }

        var canvas = context.Canvas;
        canvas.BeginLayer(Math.Clamp(alpha, 0, 1), blend);
        Child.Draw(available, context);
        canvas.EndLayer();
    }
}

/// <summary>
/// Keeps the place of its content and draws none of it, as <c>visibility: hidden</c> asks: the content is
/// laid out page by page as ever, and what it would have drawn, linked to or tagged is thrown away.
/// </summary>
internal sealed class InvisibleElement : ContainerElement
{
    internal override void DrawCore(Size available, LayoutContext context)
    {
        var (links, fields) = (context.PageLinks.Count, context.PageFormFields.Count);
        var artifact = context.Artifact;
        context.Artifact = true;
        context.Canvas.BeginDiscard();
        try
        {
            Child.Draw(available, context);
        }
        finally
        {
            context.Canvas.EndDiscard();
            context.Artifact = artifact;
            context.PageLinks.RemoveRange(links, context.PageLinks.Count - links);
            context.PageFormFields.RemoveRange(fields, context.PageFormFields.Count - fields);
        }
    }
}
