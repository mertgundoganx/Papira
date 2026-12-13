using Papira.Elements;

namespace Papira.Html;

/// <summary>
/// Margins that meet with nothing between them, collapsed into one as CSS collapses them: the largest of
/// the positive ones and the most negative of the negative ones, which add up to the space they leave.
/// </summary>
internal readonly record struct CollapsedMargins(float Positive, float Negative)
{
    public static CollapsedMargins Of(float margin) =>
        !float.IsFinite(margin) ? default : margin >= 0 ? new(margin, 0) : new(0, margin);

    public CollapsedMargins With(CollapsedMargins other) =>
        new(Math.Max(Positive, other.Positive), Math.Min(Negative, other.Negative));

    public float Value => Positive + Negative;
}

/// <summary>
/// The margins met since the last thing laid out in the flow. Part of them may already stand below the
/// block before (<see cref="Emitted"/>, in the margin of <see cref="EmittedIn"/>): a float that follows that
/// block goes below its own margin, and no further. What is left of them goes where the next thing in the
/// flow begins — into <see cref="Slot"/>, the top margin of the box they collapse through, where there is
/// one, so that it stands above that box and its background. <see cref="Clean"/> says that nothing has ended
/// them since the box they were met in began, which is what makes an empty box one they collapse through.
/// </summary>
/// <remarks>
/// In quirks mode the margins the browser gives a paragraph, a heading or a list are dropped at the top and the
/// bottom of a body or a table cell: <see cref="QuirkyStart"/> says the run is still at the top of one, and
/// <see cref="Plain"/> is what the margins come to without those, for when it turns out to be at the bottom.
/// </remarks>
internal readonly record struct MarginRun(
    CollapsedMargins Set,
    PaddingElement? Slot,
    float Emitted,
    PaddingElement? EmittedIn,
    bool Clean)
{
    public CollapsedMargins Plain { get; init; }

    public bool QuirkyStart { get; init; }

    /// <summary>The run with one more margin met; a quirky one counts towards <see cref="Set"/> alone.</summary>
    public MarginRun Add(CollapsedMargins margin, bool quirky) =>
        this with { Set = Set.With(margin), Plain = quirky ? Plain : Plain.With(margin) };
}

internal sealed partial class HtmlComposer
{
    /// <summary>
    /// The margins the next <see cref="Blocks"/> of this element starts from: those of a box whose top margin
    /// collapses with the top margin of its first child. Any other element starts from none.
    /// </summary>
    private (HtmlNode Node, MarginRun Run)? _inherited;

    /// <summary>The margins <see cref="Blocks"/> ended with for the element it was handed them for.</summary>
    private (HtmlNode Node, MarginRun Run)? _leftover;

    /// <summary>
    /// Lays out what is left of the margins that have met: something that does not collapse with them comes
    /// next — a line of text, a box with a border or padding on top — so they end here. It goes into the top
    /// margin of the box they collapse through, or of the box that comes next (<paramref name="own"/>), or
    /// below the block before them. Returns false where there was nowhere to put it.
    /// </summary>
    private static bool Settle(in MarginRun run, PaddingElement? own = null)
    {
        var rest = run.Set.Value - run.Emitted;
        if (rest == 0)
            return true;

        if (run.Slot != null)
            run.Slot.Top += rest;
        else if (own != null)
            own.Top += rest;
        else if (run.EmittedIn != null)
            run.EmittedIn.Bottom += rest;
        else
            return false;

        return true;
    }

    /// <summary>A body or a table cell in quirks mode, at whose top and bottom the margins browsers give tags are dropped.</summary>
    private bool QuirkyContainer(HtmlNode node) => options.Quirks && node.Tag is "body" or "td" or "th";

    /// <summary>
    /// Whether what the element holds is stacked as blocks by <see cref="Blocks"/>, which is the only place
    /// the margins of its children can meet its own. The others — a table, a picture, a line of text —
    /// begin with content of their own.
    /// </summary>
    private bool Stacks(HtmlNode node, Dictionary<string, string> declarations)
    {
        if (declarations.GetValueOrDefault("display") is "flex" or "inline-flex" or "grid" or "inline-grid" || IsMultiColumn(declarations))
            return false;

        if (Counter(node) != null && !node.Children.Exists(HasText))
            return false;

        return node.Tag switch
        {
            "table" or "img" or "hr" => false,
            "svg" => node.Raw is not { Length: > 0 },
            "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => node.Children.Exists(IsBlock),
            _ => true,
        };
    }

    /// <summary>
    /// The margins of a block in the flow, as one padding around the box whose top and bottom are worked out
    /// with the margins they collapse with. Returns the margins its first child starts from: those that meet
    /// its own top margin where nothing stands between them, or none.
    /// </summary>
    /// <remarks>
    /// A box that is the root of a formatting context of its own, has a border or padding on top, clears
    /// floats or does not stack its children keeps its children's margins inside. A break that was asked
    /// for ends the margins before it and keeps the top margin after it, as Chrome keeps it; any other break
    /// cuts the margins that meet it, which the padding does where it lands at the edge of a page.
    /// </remarks>
    private (PaddingElement Margins, MarginRun Inner, bool Opens, bool Stacks) OpenMargins(
        HtmlNode node, in HtmlBox box, Dictionary<string, string> declarations, MarginRun run, bool forced)
    {
        var margins = new PaddingElement { Left = box.Margin.Left, Right = box.Margin.Right, AtTheEnds = true, Truncates = !forced };
        // The first child of a box that already stands after the break is after it too, but the margins it
        // meets are those of that box, which the break has not ended.
        if (forced && !run.Clean)
        {
            Settle(run);
            run = default;
        }

        // At the top of a body or a table cell in quirks mode, the margin the browser gives the tag is not there.
        var quirky = options.Quirks && HtmlDefaults.QuirkyMargin(node.Tag, declarations, "margin-top");
        var top = run.QuirkyStart && quirky ? default : CollapsedMargins.Of(box.Margin.Top);
        var stacks = !box.Root && Stacks(node, declarations);
        var opens = stacks && box.Border.Top + box.Padding.Top <= 0 && box.Clear == ClearSides.None &&
            (!_floats || node.ClearsBefore == ClearSides.None);

        if (opens)
            return (margins, run.Add(top, quirky) with { Slot = run.Slot ?? margins, Clean = true }, true, true);

        Settle(run.Add(top, quirky), margins);
        return (margins, default, false, stacks);
    }

    /// <summary>
    /// Ends the margins of a block in the flow, once what it holds has been laid out, and returns those that
    /// meet whatever comes after it. Its bottom margin collapses with the margins its last child left behind
    /// where nothing stands between them; an empty box lets the margins above it through as well.
    /// </summary>
    private MarginRun CloseMargins(
        HtmlNode node, in HtmlBox box, Dictionary<string, string> declarations, PaddingElement margins, MarginRun run, MarginRun inner, bool stacks)
    {
        var leftover = _leftover is { } left && left.Node == node ? left.Run : inner;
        _leftover = null;

        // The bottom of a body in quirks mode drops the margins the browser gave the blocks that end it.
        if (QuirkyContainer(node))
            leftover = leftover with { Set = leftover.Plain };

        var bottom = CollapsedMargins.Of(box.Margin.Bottom);
        var quirky = options.Quirks && HtmlDefaults.QuirkyMargin(node.Tag, declarations, "margin-bottom");
        // A box as tall as it was told to be keeps the margins of its children inside; one only told how tall
        // it is at least lets them out below, as Chrome does, but takes room of its own even when empty.
        var closes = stacks && box.Border.Bottom + box.Padding.Bottom <= 0 && box.Height == null && box.Aspect == null &&
            (!_floats || node.ClearsAfter == ClearSides.None);
        var empty = box.MinHeight is not { } least || (least.IsAbsolute && least.Points <= 0);

        if (!closes || (leftover.Clean && !empty))
        {
            // What the last child left behind stays inside the box, above its bottom edge.
            Settle(leftover);
            margins.Bottom = bottom.Value;
            return new MarginRun(bottom, null, margins.Bottom, margins, Clean: false) { Plain = quirky ? default : bottom };
        }

        // Nothing in the box ended the margins that came into it: they go through it, and on. An empty box
        // takes no room, and its own margin none with it, so what is left of them goes where it would have
        // gone without the box. Where a break was asked for before it, that is the next box's top margin.
        if (leftover.Clean)
        {
            var incoming = margins.Truncates || run.Clean ? run : default;
            return leftover.Add(bottom, quirky) with { Slot = incoming.Slot, Clean = incoming.Clean };
        }

        // The margin below the last child is taken out of the box, to stand below it with the box's own.
        leftover.EmittedIn?.Bottom -= leftover.Emitted;
        var through = leftover.Add(bottom, quirky);
        margins.Bottom = through.Set.Value;
        return new MarginRun(through.Set, null, margins.Bottom, margins, Clean: false) { Plain = through.Plain };
    }
}
