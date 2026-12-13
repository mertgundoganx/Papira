using Papira.Infrastructure;
using Papira.Pdf;
using Papira.Rendering;

namespace Papira.Elements;

/// <summary>
/// Lays out what it holds in columns side by side, as newspapers and the <c>columns</c> of CSS do: the
/// content fills the first column, carries on at the top of the next, and on the next page after the
/// last. Where the content ends on a page the columns are balanced — made as short as they can be while
/// the content still fits in them — which is what a browser does with the last part of a multi-column box.
/// </summary>
/// <remarks>
/// To know where its columns end the box lays the content out ahead of drawing it, column after column,
/// and then sets the content back to where the page began. Elements can only be set back to their very
/// beginning, so the columns of earlier pages are laid out again each time: this is why balancing is
/// left off where a box has already run over very many columns, and why boxes nested deeper than a few
/// levels are not balanced at all.
/// </remarks>
internal sealed class MultiColumnElement : Element
{
    /// <summary>How many columns a box has at most, however many it asks for.</summary>
    public const int MaxColumns = 1000;

    /// <summary>
    /// How many columns a box may have run over on earlier pages and still be balanced on its last: each
    /// trial of a height lays all of them out again.
    /// </summary>
    private const int MaxReplayed = 256;

    /// <summary>How many boxes deep columns are balanced; inside more, they are filled one after the other.</summary>
    private const int MaxBalancedDepth = 2;

    /// <summary>How many boxes deep columns are made at all; inside more, the content is one column.</summary>
    private const int MaxDepth = 8;

    /// <summary>How many heights are tried at most to balance the columns.</summary>
    private const int MaxTrials = 24;

    /// <summary>
    /// How many columns the boxes of one document may lay out ahead of drawing them, all together. A box
    /// inside another is laid out again for every height its outer box tries, and its earlier columns with
    /// it, so boxes nested a few deep in a long document multiply each other's work. Past this the boxes are
    /// filled one column after the other, as a box that has run over very many columns is. A document of a
    /// few hundred pages of columns stays well below it.
    /// </summary>
    private const long MaxRehearsed = 500_000;

    /// <summary>What flows through the columns.</summary>
    public readonly Slot Content = new();

    /// <summary>How many columns there are, or null to fit as many of <see cref="Width"/> as there is room for.</summary>
    public int? Count;

    /// <summary>How wide a column is at least, or null to divide the room by <see cref="Count"/>.</summary>
    public float? Width;

    /// <summary>The space between two columns, in points.</summary>
    public float Gap = 12;

    /// <summary>Whether the columns where the content ends are balanced, or each filled before the next.</summary>
    public bool Balance = true;

    /// <summary>The line drawn down the middle of the space between two columns that both hold something.</summary>
    public BorderSide Rule;

    /// <summary>True where the text reads right to left, and the columns follow one another from the right.</summary>
    public bool RightToLeft;

    /// <summary>The size of every column drawn so far, to lay them out again from the beginning.</summary>
    private readonly List<Size> _drawn = [];

    private (Size Available, int Drawn, Layout Layout)? _cached;

    private readonly record struct Layout(SpacePlanKind Kind, float Height, int Count, float ColumnWidth);

    /// <summary>How many columns of what width the room holds, as CSS works them out.</summary>
    private (int Count, float Width) Columns(float room, LayoutContext context)
    {
        if (context.ColumnDepth >= MaxDepth)
            return (1, room);

        var gap = Math.Max(0, Gap);
        var count = Math.Clamp(Count ?? MaxColumns, 1, MaxColumns);
        if (Width is { } least && least > 0)
            count = Math.Clamp((int)Math.Min(count, Math.Floor((room + gap) / (least + gap))), 1, MaxColumns);

        // A column narrower than a point holds nothing; fewer columns are made instead.
        while (count > 1 && (room - ((count - 1) * gap)) / count < 1)
            count--;

        return (count, Math.Max(0, (room - ((count - 1) * gap)) / count));
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        var layout = Plan(available, context);
        return layout.Kind switch
        {
            SpacePlanKind.Empty => SpacePlan.Empty,
            SpacePlanKind.Wrap => SpacePlan.Wrap,
            _ => new SpacePlan(layout.Kind, available.Width, layout.Height),
        };
    }

    /// <summary>Where something that stands <paramref name="x"/> from the start of the columns is drawn.</summary>
    private float Across(float x, float width, float room) => RightToLeft ? room - x - width : x;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        var layout = Plan(available, context);
        if (layout.Kind is SpacePlanKind.Empty or SpacePlanKind.Wrap)
            return;

        using var hidden = context.HideFloats();
        var afterBreak = context.AfterBreak;
        context.ColumnDepth++;
        try
        {
            var canvas = context.Canvas;
            var column = new Size(layout.ColumnWidth, layout.Height);
            var used = 0;
            for (var i = 0; i < layout.Count; i++)
            {
                context.AfterBreak = _drawn.Count > 0;
                var plan = Content.Measure(column, context);
                if (!plan.HasContent)
                    break;

                var x = Across(i * (layout.ColumnWidth + Gap), layout.ColumnWidth, available.Width);
                canvas.Translate(x, 0);
                Content.Draw(column, context);
                canvas.Translate(-x, 0);
                _drawn.Add(column);
                used++;

                if (plan.Kind == SpacePlanKind.Full)
                    break;
            }

            if (Rule.Visible)
            {
                var paint = new BoxPaint { Left = Rule };
                for (var i = 1; i < used; i++)
                {
                    var x = Across((i * (layout.ColumnWidth + Gap)) - (Gap / 2) - (Rule.Width / 2), Rule.Width, available.Width);
                    BoxPainter.PaintBehind(canvas, paint, x, 0, Rule.Width, layout.Height, default);
                }
            }
        }
        finally
        {
            context.ColumnDepth--;
            context.AfterBreak = afterBreak;
            _cached = null;
        }
    }

    /// <summary>
    /// How the columns of this page are laid out: as tall as the page has room for where the content
    /// goes on past them, and as short as they can be where it ends in them and they are balanced.
    /// </summary>
    private Layout Plan(Size available, LayoutContext context)
    {
        if (_cached is { } cached && cached.Drawn == _drawn.Count && cached.Available == available)
            return cached.Layout;

        using var hidden = context.HideFloats();
        var afterBreak = context.AfterBreak;
        context.ColumnDepth++;
        try
        {
            // The first column of a page the content ran on to starts after a break, as every column
            // after the first does.
            context.AfterBreak = _drawn.Count > 0;
            var layout = Work(available, context);
            _cached = (available, _drawn.Count, layout);
            return layout;
        }
        finally
        {
            context.ColumnDepth--;
            context.AfterBreak = afterBreak;
        }
    }

    private Layout Work(Size available, LayoutContext context)
    {
        var (count, width) = Columns(available.Width, context);
        var height = available.Height;
        var first = Content.Measure(new Size(width, height), context);
        if (first.Kind is SpacePlanKind.Empty or SpacePlanKind.Wrap)
            return new Layout(first.Kind, 0, count, width);

        if (count == 1 || first.Kind == SpacePlanKind.Full && !Balance)
            return new Layout(first.Kind, first.Height, 1, width);

        // Past very many columns, finding out whether the rest fits on this page would mean laying all of
        // them out again: the columns are filled one after the other, and a page they end on keeps the room
        // below them empty.
        if (_drawn.Count > MaxReplayed || context.ColumnRehearsals.Count > MaxRehearsed)
        {
            return first.Kind == SpacePlanKind.Full
                ? new Layout(SpacePlanKind.Full, first.Height, 1, width)
                : new Layout(SpacePlanKind.Partial, height, count, width);
        }

        // Content that does not fit in the columns of this page as tall as they can be fills them and goes
        // on to the next; content that does is balanced.
        var tall = Rehearse(width, height, count, context);
        if (!tall.Fits)
            return new Layout(SpacePlanKind.Partial, height, count, width);

        if (!Balance || context.ColumnDepth > MaxBalancedDepth)
            return new Layout(SpacePlanKind.Full, tall.Used, count, width);

        // The columns are first made as tall as the content shared out evenly between them, as a browser
        // first tries them. Where the content does not fit in columns that short, they are made taller,
        // to the least height it fits in, found by halving: a height it fits in gives the tallest column
        // it then fills as the next to try below, one it does not fit in the least.
        var guess = Math.Min(Even(width, count, context), tall.Used);
        if (guess > 0 && Rehearse(width, guess, count, context).Fits)
            return new Layout(SpacePlanKind.Full, guess, count, width);

        float low = guess, high = tall.Used;
        for (var trial = 0; trial < MaxTrials && high - low > 0.01f; trial++)
        {
            var middle = (low + high) / 2;
            var attempt = Rehearse(width, middle, count, context);
            if (attempt.Fits)
                high = Math.Max(low, Math.Min(middle, attempt.Used));
            else
                low = middle;
        }

        return new Layout(SpacePlanKind.Full, high, count, width);
    }

    /// <summary>How tall a column is with no end to it, for sharing the content out between the columns.</summary>
    private const float Unbounded = 1e7f;

    /// <summary>
    /// How tall the columns are with the content shared out evenly between them. Each column a break that
    /// was asked for starts holds a run of the content of its own; the columns left over go, one at a
    /// time, to the run that is then the tallest for the columns it has.
    /// </summary>
    private float Even(float width, int count, LayoutContext context)
    {
        _runs.Clear();
        Rehearse(width, Unbounded, count, context, _runs);
        if (_runs.Count == 0)
            return 0;

        Span<int> shares = _runs.Count <= 64 ? stackalloc int[_runs.Count] : new int[_runs.Count];
        shares.Fill(1);
        for (var spare = count - _runs.Count; spare > 0; spare--)
        {
            var tallest = 0;
            for (var i = 1; i < _runs.Count; i++)
            {
                if (_runs[i] / shares[i] > _runs[tallest] / shares[tallest])
                    tallest = i;
            }

            shares[tallest]++;
        }

        float height = 0;
        for (var i = 0; i < _runs.Count; i++)
            height = Math.Max(height, _runs[i] / shares[i]);

        return height;
    }

    /// <summary>How tall each run of the content between two breaks that were asked for is.</summary>
    private readonly List<float> _runs = [];

    /// <summary>
    /// Lays the rest of the content out in the columns of the given height, without drawing it, and says
    /// whether it all fits and how tall the tallest column it fills is. The content is then set back to
    /// where it stood.
    /// </summary>
    private (bool Fits, float Used) Rehearse(float width, float height, int count, LayoutContext context, List<float>? heights = null)
    {
        using var scratch = new ByteBuffer(1024);
        var rehearsal = context.Rehearsal(scratch);
        var column = new Size(width, height);
        var fits = false;
        float used = 0;
        try
        {
            for (var i = 0; i < count; i++)
            {
                rehearsal.AfterBreak = i > 0 || _drawn.Count > 0;
                context.ColumnRehearsals.Count++;
                var plan = Content.Measure(column, rehearsal);
                if (plan.IsEmpty)
                {
                    fits = true;
                    break;
                }

                if (plan.IsWrap)
                    break;

                used = Math.Max(used, plan.Height);
                heights?.Add(plan.Height);
                if (plan.Kind == SpacePlanKind.Full)
                {
                    fits = true;
                    break;
                }

                if (i == count - 1)
                    break;

                Content.Draw(column, rehearsal);
                scratch.Clear();
            }
        }
        finally
        {
            // Back to where this page began: the content from its beginning, and every column of the
            // pages before laid out again.
            Content.Reset();
            for (var i = 0; i < _drawn.Count; i++)
            {
                rehearsal.AfterBreak = i > 0;
                context.ColumnRehearsals.Count++;
                Content.Draw(_drawn[i], rehearsal);
                scratch.Clear();
            }
        }

        return (fits, used);
    }

    internal override void Reset()
    {
        _drawn.Clear();
        _cached = null;
        Content.Reset();
    }
}

/// <summary>How many columns multi-column boxes have laid out ahead of drawing them; shared by a context and its rehearsals.</summary>
internal sealed class ColumnRehearsals
{
    public long Count { get; set; }
}
