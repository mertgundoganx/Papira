using System.Runtime.InteropServices;
using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>Which edge a float is taken to: <c>float: left</c> or <c>float: right</c>.</summary>
internal enum FloatSide : byte { Left, Right }

/// <summary>Which floats a box is moved below: <c>clear: left</c>, <c>right</c> or <c>both</c>.</summary>
[Flags]
internal enum ClearSides : byte { None = 0, Left = 1, Right = 2, Both = Left | Right }

/// <summary>
/// The floats of one formatting context on one page, or in one column: where each was put, and how much
/// room they leave the lines and the boxes beside them. Everything is measured from the top left of the
/// box the context belongs to.
/// </summary>
/// <remarks>
/// Elements are measured more than once before they are drawn, and a float is put in its place each time
/// it is measured. Put in its place again, a float takes the place of the one it was and of every float
/// that came after it, which are then put in their places again as the layout reaches them; so however
/// often a part of the page is measured, the floats end up where one pass from the top puts them. Every
/// float, and everything that asks about them, carries its place in the document, so that a float met
/// on an earlier measure of something further down is not taken for one above it.
/// </remarks>
internal sealed class FloatSpace
{
    /// <summary>However many floats a document has, no more than this are laid out in one context on one page.</summary>
    public const int MaxFloats = 10_000;

    internal struct Placed
    {
        public FloatElement Float;

        /// <summary>The box the float takes, its margins included, on this page.</summary>
        public float X, Y, Width, Height;

        /// <summary>The width of the box the float was laid out in, which a width it was given in percent is of.</summary>
        public float Room;

        /// <summary>The float did not fit below the place it was to go, and goes on the next page.</summary>
        public bool Pushed;

        /// <summary>The float is cut at the foot of the page and carries on at the top of the next.</summary>
        public bool Continues;

        /// <summary>The text style the float was laid out in, which it is drawn in too.</summary>
        public TextStyle Style;

        public readonly float Bottom => Y + Height;

        /// <summary>When the float was put in its place, as <see cref="Mark"/> counts.</summary>
        public int Stamp;
    }

    private int _stamp;

    private readonly List<Placed> _placed = [];

    /// <summary>How far down the page, or the column, the context reaches.</summary>
    public float Limit { get; private set; }

    public int Count => _placed.Count;

    public ReadOnlySpan<Placed> All => CollectionsMarshal.AsSpan(_placed);

    /// <summary>
    /// The place in the document of the first float that went on to the next page, which every float after
    /// it follows there; <see cref="int.MaxValue"/> where none has.
    /// </summary>
    private int _firstPushed = int.MaxValue;

    public void Start(float limit)
    {
        _placed.Clear();
        _firstPushed = int.MaxValue;
        Limit = limit;
    }

    /// <summary>Takes away the floats put in their places since there were <paramref name="count"/>.</summary>
    public void Truncate(int count)
    {
        if (count >= _placed.Count)
            return;

        _placed.RemoveRange(count, _placed.Count - count);
        _firstPushed = int.MaxValue;
        foreach (ref readonly var placed in All)
        {
            if (placed.Pushed)
                _firstPushed = Math.Min(_firstPushed, placed.Float.Order);
        }
    }

    /// <summary>The moment before the next float is put in its place, for <see cref="Undo"/>.</summary>
    public int Mark() => _stamp;

    /// <summary>
    /// Takes away the floats put in their places since <paramref name="mark"/>: they were written in content
    /// that was measured and then moved to the next page whole, and go there with it.
    /// </summary>
    public void Undo(int mark)
    {
        for (var i = 0; i < _placed.Count; i++)
        {
            if (_placed[i].Stamp > mark)
            {
                Truncate(i);
                return;
            }
        }
    }

    /// <summary>The bottom of the lowest float on this page, or zero where there is none.</summary>
    public float Bottom
    {
        get
        {
            float bottom = 0;
            foreach (ref readonly var placed in All)
            {
                if (!placed.Pushed)
                    bottom = Math.Max(bottom, placed.Bottom);
            }

            return bottom;
        }
    }

    /// <summary>
    /// The room the floats that came before <paramref name="order"/> leave between <paramref name="left"/>
    /// and <paramref name="right"/>, over the band from <paramref name="top"/> down by <paramref name="height"/>.
    /// </summary>
    public (float Left, float Right) Band(float top, float height, float left, float right, int order)
    {
        var bottom = Reach(top, height);
        foreach (ref readonly var placed in All)
        {
            if (placed.Pushed || placed.Float.Order >= order || placed.Width <= 0 ||
                placed.Y >= bottom || placed.Bottom <= top + Size.Epsilon)
            {
                continue;
            }

            if (placed.Float.Side == FloatSide.Left)
                left = Math.Max(left, placed.X + placed.Width);
            else
                right = Math.Min(right, placed.X);
        }

        return (left, right);
    }

    /// <summary>
    /// Where the first of the floats narrowing the band ends below <paramref name="top"/>: the next place a
    /// line or a box that did not fit beside them may try. Null where no float narrows the band.
    /// </summary>
    public float? Below(float top, float height, float left, float right, int order)
    {
        var bottom = Reach(top, height);
        float? next = null;
        foreach (ref readonly var placed in All)
        {
            if (placed.Pushed || placed.Float.Order >= order || placed.Width <= 0 ||
                placed.Y >= bottom || placed.Bottom <= top + Size.Epsilon)
            {
                continue;
            }

            var intrudes = placed.Float.Side == FloatSide.Left ? placed.X + placed.Width > left : placed.X < right;
            if (intrudes)
                next = Math.Min(next ?? float.PositiveInfinity, placed.Bottom);
        }

        return next;
    }

    /// <summary>
    /// How far down a band reaches, for telling the floats that start in it: one that starts where the band
    /// ends is below it, and one that starts where a band of no height starts is in it.
    /// </summary>
    private static float Reach(float top, float height) => top + Math.Max(height - Size.Epsilon, Size.Epsilon / 2);

    /// <summary>Whether any float that came before <paramref name="order"/> reaches into the box below <paramref name="top"/>.</summary>
    public bool Intrudes(float top, float left, float right, int order)
    {
        foreach (ref readonly var placed in All)
        {
            if (placed.Pushed || placed.Float.Order >= order || placed.Width <= 0 || placed.Bottom <= top + Size.Epsilon)
                continue;

            if (placed.Float.Side == FloatSide.Left ? placed.X + placed.Width > left + Size.Epsilon : placed.X < right - Size.Epsilon)
                return true;
        }

        return false;
    }

    /// <summary>
    /// How far down a box has to go to be below the floats on the given sides that came before it. A float
    /// that has gone on to the next page, or carries on there, takes the box with it.
    /// </summary>
    public float Clearance(ClearSides sides, int order)
    {
        float bottom = 0;
        foreach (ref readonly var placed in All)
        {
            if (placed.Float.Order >= order || (sides & (placed.Float.Side == FloatSide.Left ? ClearSides.Left : ClearSides.Right)) == 0)
                continue;

            bottom = placed.Pushed || placed.Continues ? float.PositiveInfinity : Math.Max(bottom, placed.Bottom);
        }

        return bottom;
    }

    /// <summary>
    /// Puts a float in its place, as CSS places one: no higher than the line it stands in and than any
    /// float before it, as far to its side as the floats already there allow, and further down where it
    /// does not fit beside them. A float that does not fit on the page at all goes on the next.
    /// </summary>
    public void Place(FloatElement element, float top, float left, float right, LayoutContext context)
    {
        if (element.Space == this && element.Index < _placed.Count && ReferenceEquals(_placed[element.Index].Float, element))
            Truncate(element.Index);

        // After a float that went on to the next page, every float goes there too: a page of thousands of
        // them that do not fit must not look at all the others for each one.
        var entry = new Placed { Float = element, Style = context.DefaultStyle };
        if (_firstPushed < element.Order || _placed.Count >= MaxFloats)
        {
            Add(element, entry with { Pushed = true });
            return;
        }

        // A float is never put above one that came before it.
        foreach (ref readonly var placed in All)
        {
            if (placed.Float.Order < element.Order && !placed.Pushed)
                top = Math.Max(top, placed.Y);
        }

        if (element.Clear != ClearSides.None)
            top = Math.Max(top, Clearance(element.Clear, element.Order));

        if (!(top <= Limit + Size.Epsilon))
        {
            Add(element, entry with { Pushed = true });
            return;
        }

        var width = Math.Max(0, right - left);
        for (var attempt = 0; ; attempt++)
        {
            // A float that has been moved down past this many others goes below all of them, where
            // nothing is in its way: a page of thousands of floats must not take their square to lay out.
            if (attempt == MaxAttempts)
                top = Math.Max(top, Lowest(element.Order));

            var plan = element.MeasureContent(new Size(width, Math.Max(0, Limit - top)), context);
            if (plan.IsWrap || (element.Whole && plan.Kind == SpacePlanKind.Partial && top > Size.Epsilon))
            {
                Add(element, entry with { Pushed = true });
                return;
            }

            var size = plan.HasContent ? new Size(plan.Width, plan.Height) : default;
            var (from, to) = Band(top, size.Height, left, right, element.Order);
            var fits = to - from >= size.Width - Size.Epsilon || (from <= left + Size.Epsilon && to >= right - Size.Epsilon);
            if (!fits && attempt < MaxAttempts && Below(top, size.Height, left, right, element.Order) is { } below && below <= Limit + Size.Epsilon)
            {
                top = below;
                continue;
            }

            if (!fits && from > left + Size.Epsilon && to < right - Size.Epsilon)
            {
                // Nothing below to wait for on this page: the float goes on the next one.
                Add(element, entry with { Pushed = true });
                return;
            }

            var x = element.Side == FloatSide.Left ? from : to - size.Width;
            Add(element, entry with
            {
                X = x,
                Y = top,
                Width = size.Width,
                Height = size.Height,
                Room = width,
                Continues = plan.Kind == SpacePlanKind.Partial,
            });
            return;
        }
    }

    /// <summary>How many times a float is moved further down before it is put below all the floats before it.</summary>
    private const int MaxAttempts = 64;

    /// <summary>The foot of the lowest float before <paramref name="order"/> on this page.</summary>
    private float Lowest(int order)
    {
        float bottom = 0;
        foreach (ref readonly var placed in All)
        {
            if (!placed.Pushed && placed.Float.Order < order)
                bottom = Math.Max(bottom, placed.Bottom);
        }

        return bottom;
    }

    private void Add(FloatElement element, in Placed placed)
    {
        if (placed.Pushed)
            _firstPushed = Math.Min(_firstPushed, element.Order);

        element.Space = this;
        element.Index = _placed.Count;
        _placed.Add(placed with { Stamp = ++_stamp });
    }
}

/// <summary>
/// A box taken out of the flow and put at the left or the right edge, which the lines and the boxes after
/// it flow around. It takes no room where it is written: the box that holds the floats of its formatting
/// context puts it in its place when it is reached, and draws it there over what flows around it.
/// </summary>
internal sealed class FloatElement : ContainerElement
{
    public FloatSide Side;

    public ClearSides Clear;

    /// <summary>Where the float stands in the document, among everything else that asks about floats.</summary>
    public int Order;

    /// <summary>
    /// Whether the float is a picture, which is not cut in two: one that does not fit in the room left on
    /// the page goes on to the next, unless it already stands at the top of one.
    /// </summary>
    public bool Whole;

    /// <summary>
    /// Whether the float was told its width. Such a float is drawn in the room it was laid out in, so that
    /// a width in percent comes to the same; any other is drawn as wide as what it holds.
    /// </summary>
    public bool FixedWidth;

    /// <summary>Where the float was last put in its place, to find it again when it is measured once more.</summary>
    internal FloatSpace? Space;

    internal int Index;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        // With no floats around — a float is only ever made inside a box that holds them, so this is
        // the fluent use of the element — it is laid out where it stands.
        if (context.Floats is not { } space)
            return Child.Measure(available, context);

        space.Place(this, context.FloatY, context.FloatX, context.FloatX + available.Width, context);
        return SpacePlan.Empty;
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (context.Floats is null)
        {
            _measured.Clear();
            Child.Draw(available, context);
        }
    }

    /// <summary>
    /// How the float measures where it is put: as wide as what it holds, as CSS sizes a float it was not
    /// told the width of, and in a formatting context of its own.
    /// </summary>
    internal SpacePlan MeasureContent(Size available, LayoutContext context)
    {
        // A float is measured again each time what holds it is, and what it holds is measured again each
        // time it is: floats inside floats would take as many measures as the product of the two. What it
        // holds lays itself out on its own, out of reach of the floats around it, so until it is drawn the
        // same room gives the same answer.
        foreach (var (size, measured) in _measured)
        {
            if (size == available)
                return measured;
        }

        using var hidden = context.HideFloats();
        var shrink = context.ShrinkToFit;
        context.ShrinkToFit = true;
        try
        {
            var plan = Child.Measure(available, context);
            if (_measured.Count == MeasuresKept)
                _measured.RemoveAt(0);

            _measured.Add((available, plan));
            return plan;
        }
        finally
        {
            context.ShrinkToFit = shrink;
        }
    }

    /// <summary>How many of the sizes the float was last measured in are remembered, with what they came to.</summary>
    private const int MeasuresKept = 4;

    private readonly List<(Size Available, SpacePlan Plan)> _measured = new(MeasuresKept);

    internal void DrawContent(Size size, LayoutContext context)
    {
        _measured.Clear();
        using var hidden = context.HideFloats();
        var shrink = context.ShrinkToFit;
        context.ShrinkToFit = true;
        try
        {
            Child.Draw(size, context);
        }
        finally
        {
            context.ShrinkToFit = shrink;
        }
    }

    internal override void Reset()
    {
        Space = null;
        _measured.Clear();
        base.Reset();
    }
}

/// <summary>
/// A box that holds the floats inside it — a block formatting context, in the words of CSS. What it holds
/// flows around them, it is as tall as the lowest of them, and it draws them over that content once the
/// content is drawn, which is the order a browser paints them in. A float cut at the foot of the page, or
/// one with no room left on it, carries on at the top of the next.
/// </summary>
internal sealed class FloatAreaElement : ContainerElement
{
    /// <summary>Whether a float was written inside the box. Without one the box only keeps the floats around it out.</summary>
    public bool HasFloats;

    private readonly FloatSpace _space = new();

    /// <summary>The floats this box carries over to the next page, in the order they were written.</summary>
    private readonly List<FloatElement> _carried = [];

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (!HasFloats)
        {
            using var hidden = context.HideFloats();
            return Child.Measure(available, context);
        }

        var (plan, previous) = Enter(available, context);
        try
        {
            return Combine(plan, available);
        }
        finally
        {
            Leave(previous, context);
        }
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (!HasFloats)
        {
            using var hidden = context.HideFloats();
            Child.Draw(available, context);
            return;
        }

        var (plan, previous) = Enter(available, context);
        try
        {
            if (plan.HasContent)
                Child.Draw(new Size(available.Width, available.Height), context);

            // What the box holds is drawn; the floats go over it, as a browser paints them over the
            // backgrounds of the boxes they float beside.
            _carried.Clear();
            var canvas = context.Canvas;
            foreach (ref readonly var placed in _space.All)
            {
                if (placed.Pushed || placed.Continues)
                    _carried.Add(placed.Float);

                if (placed.Pushed)
                    continue;

                var style = context.DefaultStyle;
                context.DefaultStyle = placed.Style;
                canvas.Translate(placed.X, placed.Y);
                var width = placed.Float.FixedWidth ? Math.Max(placed.Width, placed.Room) : placed.Width;
                placed.Float.DrawContent(new Size(width, placed.Height), context);
                canvas.Translate(-placed.X, -placed.Y);
                context.DefaultStyle = style;
            }
        }
        finally
        {
            Leave(previous, context);
        }
    }

    /// <summary>Starts this page of the box: the floats carried over first, at the top, then what it holds.</summary>
    private (SpacePlan Plan, (FloatSpace? Floats, float X, float Y) Previous) Enter(Size available, LayoutContext context)
    {
        var previous = (context.Floats, context.FloatX, context.FloatY);
        _space.Start(available.Height);
        context.Floats = _space;
        context.FloatX = 0;
        context.FloatY = 0;

        foreach (var carried in _carried)
            _space.Place(carried, 0, 0, available.Width, context);

        return (Child.Measure(available, context), previous);
    }

    private static void Leave((FloatSpace? Floats, float X, float Y) previous, LayoutContext context) =>
        (context.Floats, context.FloatX, context.FloatY) = previous;

    /// <summary>
    /// How much room the box takes on this page: as much as what it holds, or down to the foot of its
    /// lowest float, and as wide as the floats beside what it holds.
    /// </summary>
    private SpacePlan Combine(SpacePlan plan, Size available)
    {
        float left = 0, right = 0, bottom = 0;
        var pending = false;
        foreach (ref readonly var placed in _space.All)
        {
            pending |= placed.Pushed || placed.Continues;
            if (placed.Pushed)
                continue;

            bottom = Math.Max(bottom, placed.Bottom);
            if (placed.Float.Side == FloatSide.Left)
                left = Math.Max(left, placed.X + placed.Width);
            else
                right = Math.Max(right, available.Width - placed.X);
        }

        var drawn = bottom > 0;
        if (!drawn && (plan.IsWrap || plan.IsEmpty))
        {
            // Floats that did not fit where they were written go on to the next page; floats carried
            // over that do not fit at the top of this one fit nowhere, and are content that does not fit.
            if (!pending)
                return plan;

            return _carried.Count == 0 && !plan.IsWrap ? SpacePlan.Partial(0, 0) : SpacePlan.Wrap;
        }

        if (plan.IsWrap)
            return SpacePlan.Partial(Math.Min(available.Width, left + right), bottom);

        var width = plan.HasContent ? plan.Width : 0;
        width = Math.Min(available.Width, Math.Max(width, left) + right);
        var height = Math.Max(plan.HasContent ? plan.Height : 0, bottom);
        return plan.Kind == SpacePlanKind.Partial || pending ? SpacePlan.Partial(width, height) : SpacePlan.Full(width, height);
    }

    internal override void Reset()
    {
        _carried.Clear();
        base.Reset();
    }
}

/// <summary>
/// A box that keeps clear of the floats around it rather than letting its lines flow around them — a
/// table, a box that hides its overflow, a flexible box: whatever lays out its content in a formatting
/// context of its own. It stands beside the floats where it fits between them, and below them where it
/// does not.
/// </summary>
internal sealed class BesideFloatsElement : ContainerElement
{
    /// <summary>Where the box stands in the document, among everything else that asks about floats.</summary>
    public int Order;

    /// <summary>
    /// Whether the box was told its width. Such a box keeps it — a percentage is of the whole width, not
    /// of the room beside the floats — and goes below them where it does not fit beside them; any other
    /// box is made as narrow as the room it is given.
    /// </summary>
    public bool FixedWidth;

    /// <summary>Where the box began, kept for the pages it carries on over: a box stays as wide as it began.</summary>
    private (float X, float Width)? _started;

    private readonly record struct Fit(float X, float Y, float Width, SpacePlan Plan);

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (context.Floats is null)
            return Child.Measure(available, context);

        var fit = Place(available, context);
        if (!fit.Plan.HasContent)
            return fit.Plan;

        return fit.Plan with { Width = Math.Min(available.Width, fit.X + fit.Plan.Width), Height = fit.Y + fit.Plan.Height };
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (context.Floats is null)
        {
            Child.Draw(available, context);
            return;
        }

        var fit = Place(available, context);
        _started ??= (fit.X, fit.Width);
        using var hidden = context.HideFloats();
        DrawChildAt(fit.X, fit.Y, new Size(fit.Width, Math.Max(0, available.Height - fit.Y)), context);
    }

    private Fit Place(Size available, LayoutContext context)
    {
        var space = context.Floats!;
        var (originX, originY) = (context.FloatX, context.FloatY);
        using var hidden = context.HideFloats();

        if (_started is { } started)
            return new Fit(started.X, 0, started.Width, Child.Measure(new Size(started.Width, available.Height), context));

        var natural = FixedWidth ? Child.Measure(new Size(available.Width, available.Height), context) : default;
        var y = 0f;
        for (var attempt = 0; attempt <= space.Count + 1; attempt++)
        {
            var (left, right) = space.Band(originY + y, 0, originX, originX + available.Width, Order);
            left -= originX;
            right -= originX;
            var full = left <= Size.Epsilon && right >= available.Width - Size.Epsilon;
            if (full)
                break;

            var room = Math.Max(0, right - left);
            var size = FixedWidth ? new Size(available.Width, available.Height - y) : new Size(room, available.Height - y);
            var plan = Child.Measure(size, context);
            var width = FixedWidth && natural.HasContent ? natural.Width : plan.HasContent ? plan.Width : 0;
            if (plan.IsEmpty)
                return new Fit(0, 0, available.Width, plan);

            if (width <= room + Size.Epsilon && !plan.IsWrap)
            {
                // The box has to fit beside the floats all the way down, not only where it begins.
                var (lower, upper) = space.Band(originY + y, plan.Height, originX, originX + available.Width, Order);
                if (lower - originX <= left + Size.Epsilon && upper - originX >= right - Size.Epsilon)
                    return new Fit(left, y, FixedWidth ? available.Width - left : room, plan);
            }

            if (space.Below(originY + y, Math.Max(plan.HasContent ? plan.Height : 0, Size.Epsilon), originX, originX + available.Width, Order) is not { } below)
                break;

            y = below - originY;
            if (y > available.Height + Size.Epsilon)
                return new Fit(0, y, available.Width, SpacePlan.Wrap);
        }

        return new Fit(0, y, available.Width, Child.Measure(new Size(available.Width, Math.Max(0, available.Height - y)), context));
    }

    internal override void Reset()
    {
        _started = null;
        base.Reset();
    }
}

/// <summary>
/// A box that goes below the floats on one side or both before it begins, as <c>clear</c> asks. The space
/// it leaves above itself is room of its own, which is why a box that clears the floats inside it — the
/// "clearfix" templates end a row of floats with — makes that box as tall as they are.
/// </summary>
internal sealed class ClearanceElement : ContainerElement
{
    public ClearSides Sides;

    /// <summary>Where the box stands in the document: it clears only the floats written before it.</summary>
    public int Order;

    private float Gap(LayoutContext context) =>
        context.Floats is { } space && space.Count > 0 ? Math.Max(0, space.Clearance(Sides, Order) - context.FloatY) : 0;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        var gap = Gap(context);
        if (gap <= Size.Epsilon)
            return Child.Measure(available, context);

        if (gap > available.Height + Size.Epsilon)
            return SpacePlan.Wrap;

        using var offset = context.Offset(0, gap);
        var plan = Child.Measure(new Size(available.Width, available.Height - gap), context);
        return plan.Kind switch
        {
            SpacePlanKind.Wrap => plan,
            SpacePlanKind.Empty => SpacePlan.Full(0, gap),
            _ => plan with { Height = plan.Height + gap },
        };
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        var gap = Gap(context);
        if (gap <= Size.Epsilon)
        {
            Child.Draw(available, context);
            return;
        }

        using var offset = context.Offset(0, gap);
        DrawChildAt(0, gap, new Size(available.Width, Math.Max(0, available.Height - gap)), context);
    }
}
