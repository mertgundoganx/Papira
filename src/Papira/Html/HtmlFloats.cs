using Papira.Elements;

namespace Papira.Html;

/// <summary>
/// Floats: boxes taken out of the flow and put at the left or the right edge, which the text and the
/// boxes after them flow around, and the boxes that keep clear of them.
/// </summary>
/// <remarks>
/// A document that floats nothing is laid out exactly as it would be were there no floats at all: none of
/// the elements that place floats, or keep clear of them, is made for it.
/// </remarks>
internal sealed partial class HtmlComposer
{
    /// <summary>Whether the document floats anything at all.</summary>
    private bool _floats;

    /// <summary>The boxes that hold the floats written inside them, innermost last.</summary>
    private readonly List<FloatAreaElement> _areas = [];

    /// <summary>
    /// How many of the elements that take part in placing floats have been made so far, which is the place
    /// in the document of the next one.
    /// </summary>
    private int _order;

    /// <summary>
    /// Set while text is written where no float can be put in its place — inside a line of boxes, where
    /// the line is laid out as a whole. A float met there is written as it would be were it not a float.
    /// </summary>
    private int _floatless;

    /// <summary>
    /// Whether anything in the document may float: a style sheet or a style attribute that mentions floats,
    /// or a picture or a table aligned to one side, which floats it in older markup.
    /// </summary>
    private bool UsesFloats(HtmlNode root)
    {
        foreach (var sheet in _sheetTexts)
        {
            if (sheet.Contains("float", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // The style attributes and the align attributes are looked through in one pass over the document.
        var pending = new Stack<HtmlNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.Attribute("style") is { Length: > 0 } inline && inline.Contains("float", StringComparison.OrdinalIgnoreCase))
                return true;

            if (node.Tag is "img" or "table" && FloatAlign(node.Attribute("align")) != null)
                return true;

            foreach (var child in node.Children)
            {
                if (!child.IsText)
                    pending.Push(child);
            }
        }

        return false;
    }

    /// <summary>The side an <c>align</c> attribute floats a picture or a table to, where it floats it.</summary>
    private static string? FloatAlign(string? align) =>
        align?.Trim().ToLowerInvariant() is { } side && side is "left" or "right" ? side : null;

    /// <summary>
    /// The side the element floats to, or null where it stays in the flow. An element placed against its
    /// container does not float, whatever it says, as CSS has it.
    /// </summary>
    private static FloatSide? FloatOf(Dictionary<string, string> declarations)
    {
        if (declarations.GetValueOrDefault("position") is "absolute" or "fixed")
            return null;

        return declarations.GetValueOrDefault("float")?.Trim().ToLowerInvariant() switch
        {
            "left" or "inline-start" => FloatSide.Left,
            "right" or "inline-end" => FloatSide.Right,
            _ => null,
        };
    }

    private static ClearSides ClearOf(Dictionary<string, string> declarations) =>
        declarations.GetValueOrDefault("clear")?.Trim().ToLowerInvariant() switch
        {
            "left" or "inline-start" => ClearSides.Left,
            "right" or "inline-end" => ClearSides.Right,
            "both" => ClearSides.Both,
            _ => ClearSides.None,
        };

    /// <summary>
    /// Whether the element lays out what it holds in a formatting context of its own — which keeps its
    /// floats inside it and the floats around it out of its lines. These are the boxes CSS lists: one that
    /// hides or scrolls what overflows it, <c>display: flow-root</c>, a table, a flexible box, a grid, an
    /// inline block, a multi-column box and a box that is a picture.
    /// </summary>
    private static readonly string[] OverflowProperties = ["overflow", "overflow-x", "overflow-y"];

    private static bool RootOf(Dictionary<string, string> declarations, HtmlNode node)
    {
        foreach (var property in OverflowProperties)
        {
            if (declarations.GetValueOrDefault(property) is { } overflow)
            {
                foreach (var word in HtmlValues.SplitWords(overflow))
                {
                    if (word.ToLowerInvariant() is "hidden" or "auto" or "scroll")
                        return true;
                }
            }
        }

        if (declarations.GetValueOrDefault("display")?.Trim().ToLowerInvariant() is
            "flow-root" or "inline-block" or "table" or "inline-table" or "flex" or "inline-flex" or "grid" or
            "inline-grid" or "table-cell" or "table-caption")
        {
            return true;
        }

        if (declarations.GetValueOrDefault("contain") is { } contain &&
            HtmlValues.SplitWords(contain).Exists(word => word.ToLowerInvariant() is "layout" or "content" or "paint" or "strict"))
        {
            return true;
        }

        if (IsMultiColumn(declarations) || declarations.GetValueOrDefault("column-span")?.Trim() == "all")
            return true;

        return node.Tag is "table" or "img" or "svg" or "hr" or "fieldset";
    }

    /// <summary>Whether the element is a float, in a document that has floats.</summary>
    private bool IsFloated(HtmlNode node) => _floats && !node.IsText && FloatOf(StyleOf(node)) != null;

    /// <summary>
    /// A float written between blocks: put in its place where the block before it ends, with what it
    /// holds laid out in a box of its own as wide as that content or as it was told to be.
    /// </summary>
    private void FloatBlock(IContainer slot, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        var element = slot.Assign(NewFloat(box));
        element.Whole = node.Tag is "img" or "svg";
        Fill(element, node, style, box with { Align = null, Clear = ClearSides.None }, declarations, root: true);
    }

    private FloatElement NewFloat(in HtmlBox box)
    {
        // The box the float is written in holds it, and puts it in its place.
        if (_areas.Count > 0)
            _areas[^1].HasFloats = true;

        return new FloatElement
        {
            Side = box.Float ?? FloatSide.Left,
            Clear = box.Clear,
            Order = ++_order,
            FixedWidth = box.Width != null,
        };
    }

    /// <summary>
    /// Makes the content of a box a formatting context of its own, which holds the floats written inside
    /// it; <see cref="CloseArea"/> ends it once the content has been laid out.
    /// </summary>
    private FloatAreaElement? OpenArea(ref IContainer container)
    {
        if (!_floats)
            return null;

        var area = container.Assign(new FloatAreaElement());
        _areas.Add(area);
        container = area;
        return area;
    }

    private void CloseArea(FloatAreaElement? area)
    {
        if (area != null)
            _areas.RemoveAt(_areas.Count - 1);
    }

    /// <summary>A box that goes below the floats written before it, or null where it need not.</summary>
    private ClearanceElement? Clearance(ClearSides sides) =>
        _floats && sides != ClearSides.None ? new ClearanceElement { Sides = sides, Order = ++_order } : null;

    /// <summary>
    /// Adds a run of text to the blocks of an element. A run that holds nothing but floats is no line of
    /// its own: each float is put in its place where the block before it ends.
    /// </summary>
    private void AddRun(List<Flow> groups, List<HtmlNode> run, HtmlNode[]? path)
    {
        if (_floats && run.Exists(IsFloated) && run.TrueForAll(node => IsFloated(node) || !Shows(node)))
        {
            foreach (var node in run)
            {
                if (!node.IsText && IsFloated(node))
                    groups.Add(new Flow(node, null, path));
            }

            return;
        }

        groups.Add(new Flow(null, run, path));
    }

    /// <summary>
    /// True for a node that puts something on a line beside the floats: words or a picture, but not an
    /// element that is not displayed, which would otherwise leave a paragraph with nothing in it but floats.
    /// </summary>
    private bool Shows(HtmlNode node) =>
        node.IsText ? HasText(node) : Display(node) != "none" && (node.Tag is "br" or "img" or "svg" || node.Children.Exists(Shows));

    /// <summary>
    /// Notes what the boxes a rule puts before and after an element clear, which is the one thing an empty
    /// one of them does: the "clearfix" that makes a box as tall as the floats inside it.
    /// </summary>
    private void Clears(HtmlNode node, string pseudo, Dictionary<string, string> declarations)
    {
        if (!_floats || ClearOf(declarations) is var sides && sides == ClearSides.None)
            return;

        if (declarations.GetValueOrDefault("content")?.Trim().ToLowerInvariant() is null or "" or "none" or "normal" ||
            declarations.GetValueOrDefault("display")?.Trim() == "none")
        {
            return;
        }

        if (pseudo == "before")
            node.ClearsBefore |= sides;
        else
            node.ClearsAfter |= sides;
    }
}
