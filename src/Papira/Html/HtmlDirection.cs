using Papira.Elements;
using Papira.Text;

namespace Papira.Html;

/// <summary>
/// The direction text reads in and boxes follow one another in: <c>direction</c>, the <c>dir</c> attribute and
/// <c>unicode-bidi</c>, and the logical properties — <c>margin-inline-start</c> and the like — that name the
/// sides of a box by that direction rather than by left and right. Lines run across the page, as they do
/// in <c>horizontal-tb</c>, so the block sides are always the top and the bottom.
/// </summary>
internal sealed partial class HtmlComposer
{
    // ---- the cascade ----

    /// <summary>
    /// What the <c>dir</c> attribute, &lt;bdi&gt; and &lt;bdo&gt; say about the direction, as the browser's own
    /// style sheet says it: below every rule of the document, which may say otherwise.
    /// </summary>
    private static void Directionality(HtmlNode node, Dictionary<string, string> declarations)
    {
        var dir = node.Attribute("dir")?.Trim();
        if (dir != null && (dir.Equals("ltr", StringComparison.OrdinalIgnoreCase) || dir.Equals("rtl", StringComparison.OrdinalIgnoreCase)))
        {
            declarations["direction"] = dir.ToLowerInvariant();
            declarations["unicode-bidi"] = node.Tag == "bdo" ? "isolate-override" : "isolate";
            return;
        }

        // "auto" reads the way the first letter of the element that has a direction of its own does; a
        // block of text kept as written takes each of its paragraphs that way instead.
        var auto = dir != null && dir.Equals("auto", StringComparison.OrdinalIgnoreCase);
        if (auto || node.Tag == "bdi")
        {
            declarations["direction"] = FirstStrong(node) ? "rtl" : "ltr";
            declarations["unicode-bidi"] = auto && node.Tag is "pre" or "textarea" ? "plaintext" : "isolate";
            return;
        }

        if (node.Tag == "bdo")
            declarations["unicode-bidi"] = "isolate-override";
    }

    /// <summary>How many characters <c>dir="auto"</c> looks through for a letter that has a direction.</summary>
    private const int MaxDirectionScan = 16 * 1024;

    /// <summary>
    /// Whether the first letter of the element that reads in a direction of its own reads right to left. What
    /// an element with a <c>dir</c> of its own holds, or a &lt;bdi&gt;, does not count, as the HTML standard says.
    /// </summary>
    private static bool FirstStrong(HtmlNode node)
    {
        var budget = MaxDirectionScan;
        return FirstStrong(node, 0, ref budget) == true;
    }

    private static bool? FirstStrong(HtmlNode node, int depth, ref int budget)
    {
        foreach (var child in node.Children)
        {
            if (budget <= 0)
                return null;

            if (child.IsText)
            {
                foreach (var rune in child.Text.EnumerateRunes())
                {
                    if (--budget < 0)
                        return null;

                    switch (Bidi.ClassOf(rune.Value))
                    {
                        case BidiClass.L:
                            return false;
                        case BidiClass.R or BidiClass.AL:
                            return true;
                        default:
                            break;
                    }
                }

                continue;
            }

            budget--;
            if (depth >= MaxContentsDepth || child.Tag is "bdi" or "script" or "style" or "textarea" || child.Attribute("dir") != null)
                continue;

            if (FirstStrong(child, depth + 1, ref budget) is { } found)
                return found;
        }

        return null;
    }

    /// <summary>Whether the element reads right to left: what it says, or else what its parent does.</summary>
    private static bool ReadsRightToLeft(Dictionary<string, string> declarations, Computed? parent) =>
        declarations.GetValueOrDefault("direction") switch
        {
            "rtl" => true,
            "ltr" => false,
            _ => parent?.RightToLeft == true,
        };

    /// <summary>The logical properties Papira reads, each by the name it is written in.</summary>
    private static readonly HashSet<string> LogicalProperties = new(StringComparer.Ordinal)
    {
        "margin-inline-start", "margin-inline-end", "margin-block-start", "margin-block-end", "margin-inline", "margin-block",
        "padding-inline-start", "padding-inline-end", "padding-block-start", "padding-block-end", "padding-inline", "padding-block",
        "border-inline-start", "border-inline-end", "border-block-start", "border-block-end", "border-inline", "border-block",
        "border-inline-start-width", "border-inline-end-width", "border-block-start-width", "border-block-end-width",
        "border-inline-start-style", "border-inline-end-style", "border-block-start-style", "border-block-end-style",
        "border-inline-start-color", "border-inline-end-color", "border-block-start-color", "border-block-end-color",
        "border-inline-width", "border-block-width", "border-inline-style", "border-block-style", "border-inline-color", "border-block-color",
        "border-start-start-radius", "border-start-end-radius", "border-end-start-radius", "border-end-end-radius",
        "inset-inline-start", "inset-inline-end", "inset-block-start", "inset-block-end", "inset-inline", "inset-block", "inset",
        "inline-size", "block-size", "min-inline-size", "min-block-size", "max-inline-size", "max-block-size",
    };

    /// <summary>
    /// Writes the logical properties of an element as the physical ones the layout reads, by the element's
    /// own direction; turns the sides of a float and a clear named by it into left and right; and, for an
    /// element that reads right to left, puts the indent the browser gives a list on its right, as its
    /// own style sheet does with <c>padding-inline-start</c>.
    /// </summary>
    /// <remarks>
    /// A logical property and the physical one it stands for are one property in CSS, and whichever was
    /// written last counts. Papira keeps declarations in the order they were first written, which is what
    /// decides here; a shorthand written after the logical property puts it back as well.
    /// </remarks>
    private static void Logical(HtmlNode node, Dictionary<string, string> declarations, bool rightToLeft)
    {
        if (rightToLeft)
        {
            FlipSide(declarations, "float");
            FlipSide(declarations, "clear");
            MirrorDefaults(node, declarations);
        }

        List<string>? found = null;
        foreach (var name in declarations.Keys)
        {
            if (LogicalProperties.Contains(name))
                (found ??= []).Add(name);
        }

        if (found == null)
            return;

        var order = new Dictionary<string, int>(declarations.Count, StringComparer.Ordinal);
        foreach (var name in declarations.Keys)
            order[name] = order.Count;

        var (start, end) = rightToLeft ? ("right", "left") : ("left", "right");
        var writes = new List<(string Property, string Value)>();
        foreach (var name in found)
        {
            var value = declarations[name];
            var at = order[name];
            writes.Clear();
            Physical(name, value, start, end, writes);
            foreach (var (property, written) in writes)
            {
                if (!WrittenAfter(property, at, order))
                    declarations[property] = written;
            }
        }
    }

    /// <summary>The physical properties a logical one stands for, with their values.</summary>
    private static void Physical(string name, string value, string start, string end, List<(string Property, string Value)> writes)
    {
        switch (name)
        {
            case "inset":
                var sides = HtmlValues.SplitWords(value);
                if (sides.Count is >= 1 and <= 4)
                {
                    writes.Add(("top", sides[0]));
                    writes.Add(("right", sides.Count > 1 ? sides[1] : sides[0]));
                    writes.Add(("bottom", sides.Count > 2 ? sides[2] : sides[0]));
                    writes.Add(("left", sides.Count > 3 ? sides[3] : sides.Count > 1 ? sides[1] : sides[0]));
                }

                return;

            case "inline-size" or "block-size" or "min-inline-size" or "min-block-size" or "max-inline-size" or "max-block-size":
                writes.Add((name.Replace("inline-size", "width", StringComparison.Ordinal).Replace("block-size", "height", StringComparison.Ordinal), value));
                return;

            case "border-start-start-radius":
                writes.Add(($"border-top-{start}-radius", value));
                return;
            case "border-start-end-radius":
                writes.Add(($"border-top-{end}-radius", value));
                return;
            case "border-end-start-radius":
                writes.Add(($"border-bottom-{start}-radius", value));
                return;
            case "border-end-end-radius":
                writes.Add(($"border-bottom-{end}-radius", value));
                return;

            default:
                break;
        }

        // The rest are named "<box>-<axis>[-<side>][-<part>]": margin-inline-start, border-block-end-color,
        // inset-inline, border-inline-width. The pair of an axis takes one value for both sides or two.
        var inline = name.Contains("-inline", StringComparison.Ordinal);
        var axis = inline ? "-inline" : "-block";
        var cut = name.IndexOf(axis, StringComparison.Ordinal);
        var box = name[..cut];
        var rest = name[(cut + axis.Length)..];
        var (first, second) = inline ? (start, end) : ("top", "bottom");

        string? side = null;
        if (rest.StartsWith("-start", StringComparison.Ordinal))
            (side, rest) = (first, rest[6..]);
        else if (rest.StartsWith("-end", StringComparison.Ordinal))
            (side, rest) = (second, rest[4..]);

        // inset-inline-start is "left" or "right" itself; the other boxes put the side after their name.
        string Name(string physical) => box == "inset" ? physical : $"{box}-{physical}{rest}";

        if (side != null)
        {
            writes.Add((Name(side), value));
            return;
        }

        // A border's pair takes one border for both sides; the others may give each side its own.
        var values = box == "border" && rest.Length == 0 ? [value] : HtmlValues.SplitWords(value);
        if (values.Count is < 1 or > 2)
            return;

        writes.Add((Name(first), values[0]));
        writes.Add((Name(second), values.Count > 1 ? values[1] : values[0]));
    }

    /// <summary>
    /// Whether a physical property, or a shorthand that sets it, was written after the logical property at
    /// <paramref name="at"/> — in which case it is what counts.
    /// </summary>
    private static bool WrittenAfter(string property, int at, Dictionary<string, int> order)
    {
        if (Later(property))
            return true;

        switch (property)
        {
            case "top" or "right" or "bottom" or "left":
                return Later("inset");
            case "width" or "height" or "min-width" or "max-width" or "min-height" or "max-height":
                return false;
            default:
                break;
        }

        var parts = property.Split('-');
        if (parts[0] is "margin" or "padding")
            return Later(parts[0]);

        if (parts[0] != "border")
            return false;

        // border-top-left-radius, border-left, border-left-width.
        if (parts[^1] == "radius")
            return Later("border-radius");

        return Later("border") || (parts.Length == 3 && (Later($"border-{parts[1]}") || Later($"border-{parts[2]}")));

        bool Later(string name) => order.TryGetValue(name, out var position) && position > at;
    }

    private static void FlipSide(Dictionary<string, string> declarations, string property)
    {
        if (declarations.TryGetValue(property, out var value))
        {
            var side = value.Trim();
            if (side == "inline-start")
                declarations[property] = "right";
            else if (side == "inline-end")
                declarations[property] = "left";
        }
    }

    /// <summary>
    /// Mirrors what the browser's own style sheet gives an element on one side only — the indent of a list,
    /// the margin of a &lt;dd&gt; — which it gives the side the text starts on. A value a style sheet wrote is
    /// a different string, however alike, and is left as it is.
    /// </summary>
    private static void MirrorDefaults(HtmlNode node, Dictionary<string, string> declarations)
    {
        foreach (var (property, value) in HtmlDefaults.For(node.Tag))
        {
            if (!declarations.TryGetValue(property, out var current) || !ReferenceEquals(current, value))
                continue;

            switch (property)
            {
                case "margin" or "padding":
                    var parts = HtmlValues.SplitWords(value);
                    if (parts.Count == 4 && parts[1] != parts[3])
                        declarations[property] = $"{parts[0]} {parts[3]} {parts[2]} {parts[1]}";

                    break;

                case "margin-left" or "padding-left" or "margin-right" or "padding-right":
                    var mirrored = property.EndsWith("-left", StringComparison.Ordinal)
                        ? property[..^4] + "right"
                        : property[..^5] + "left";

                    declarations.Remove(property);
                    declarations.TryAdd(mirrored, value);
                    break;

                default:
                    break;
            }
        }
    }

    // ---- the style passed down ----

    /// <summary>The direction an element passes down, what it says of <c>unicode-bidi</c>, and how its alignment keywords were written.</summary>
    private static void Directions(HtmlStyle style, Dictionary<string, string> declarations)
    {
        switch (declarations.GetValueOrDefault("direction")?.Trim())
        {
            case "rtl":
                style.RightToLeft = true;
                break;
            case "ltr":
                style.RightToLeft = false;
                break;
            default:
                break;
        }

        style.Bidi = declarations.GetValueOrDefault("unicode-bidi")?.Trim() switch
        {
            "embed" => UnicodeBidi.Embed,
            "isolate" or "-webkit-isolate" => UnicodeBidi.Isolate,
            "bidi-override" => UnicodeBidi.Override,
            "isolate-override" or "-webkit-isolate-override" => UnicodeBidi.IsolateOverride,
            "plaintext" or "-webkit-plaintext" => UnicodeBidi.Plaintext,
            _ => UnicodeBidi.Normal,
        };

        if (declarations.TryGetValue("text-align-last", out var last))
        {
            var word = last.Trim();
            if (word == "auto")
                style.AlignLastLogical = false;
            else if (HtmlValues.Align(word) != null)
                style.AlignLastLogical = IsLogical(word);
        }
    }

    private static bool IsLogical(string align) => align.Trim() is "start" or "end";

    /// <summary>The direction a paragraph of the element's text is laid out in.</summary>
    private static TextDirection ParagraphDirection(HtmlStyle style) =>
        style.Bidi == UnicodeBidi.Plaintext ? TextDirection.Auto : style.RightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight;

    /// <summary>
    /// An alignment as a paragraph reading in <paramref name="direction"/> draws it: <c>start</c> and <c>end</c>
    /// are its right and left where it reads right to left. Where each paragraph finds its own direction,
    /// <c>start</c> is left to the paragraph, which aligns to wherever its first letter says.
    /// </summary>
    private static TextAlignment? Resolved(TextAlignment? alignment, bool logical, TextDirection direction)
    {
        if (!logical || alignment is not { } given)
            return alignment;

        return direction switch
        {
            TextDirection.RightToLeft => given == TextAlignment.Left ? TextAlignment.Right : TextAlignment.Left,
            TextDirection.Auto when given == TextAlignment.Left => null,
            _ => given,
        };
    }

    // ---- embeddings and isolates ----

    // The marks of the Unicode bidirectional algorithm that set a stretch of text apart, and those that end it.
    private const string LeftToRightEmbedding = "\u202A";
    private const string RightToLeftEmbedding = "\u202B";
    private const string PopDirectionalFormatting = "\u202C";
    private const string LeftToRightOverride = "\u202D";
    private const string RightToLeftOverride = "\u202E";
    private const string LeftToRightIsolate = "\u2066";
    private const string RightToLeftIsolate = "\u2067";
    private const string FirstStrongIsolate = "\u2068";
    private const string PopDirectionalIsolate = "\u2069";

    /// <summary>
    /// The marks an inline element's text is written between, as its <c>unicode-bidi</c> and its direction
    /// ask; null where it is part of the text around it.
    /// </summary>
    private static (string Open, string Close)? Isolation(HtmlStyle style)
    {
        var rtl = style.RightToLeft;
        return style.Bidi switch
        {
            UnicodeBidi.Embed => (rtl ? RightToLeftEmbedding : LeftToRightEmbedding, PopDirectionalFormatting),
            UnicodeBidi.Isolate => (rtl ? RightToLeftIsolate : LeftToRightIsolate, PopDirectionalIsolate),
            UnicodeBidi.Override => (rtl ? RightToLeftOverride : LeftToRightOverride, PopDirectionalFormatting),
            UnicodeBidi.IsolateOverride => rtl
                ? (RightToLeftIsolate + RightToLeftOverride, PopDirectionalFormatting + PopDirectionalIsolate)
                : (LeftToRightIsolate + LeftToRightOverride, PopDirectionalFormatting + PopDirectionalIsolate),
            UnicodeBidi.Plaintext => (FirstStrongIsolate, PopDirectionalIsolate),
            _ => null,
        };
    }

    /// <summary>
    /// The marks the text of a block is written between where the block overrides the direction of its
    /// letters: everything in it then reads the block's way. Embeddings and isolates set a block apart from
    /// nothing, as its paragraphs already start afresh.
    /// </summary>
    private static (string Open, string Close)? BlockOverride(HtmlStyle style) =>
        style.Bidi is UnicodeBidi.Override or UnicodeBidi.IsolateOverride
            ? (style.RightToLeft ? RightToLeftOverride : LeftToRightOverride, PopDirectionalFormatting)
            : null;

    // ---- boxes ----

    /// <summary>
    /// An alignment across a box as its start and end: where the box reads right to left, its left is its
    /// end and its right its start, which is how a box laid out from its start and drawn mirrored reads them.
    /// </summary>
    private static string? Sided(string? value, bool rightToLeft)
    {
        if (!rightToLeft || value == null)
            return value;

        var words = HtmlValues.SplitWords(value.ToLowerInvariant());
        for (var i = 0; i < words.Count; i++)
            words[i] = words[i] switch { "left" => "right", "right" => "left", _ => words[i] };

        return string.Join(' ', words);
    }

    /// <summary>
    /// An element placed against its container. Where neither of its sides is stated it stays where it would
    /// have stood, which in a box that reads right to left is against the right. Where both are, and its
    /// width as well, one of them has to give way: the right one where the text reads left to right, which
    /// the element's width already sees to, and the left one where it reads right to left.
    /// </summary>
    private static AnchoredChild Anchored(in HtmlBox box, HtmlStyle parent)
    {
        var overConstrained = box.Left != null && box.Right != null && box.Width != null;
        return new AnchoredChild
        {
            Left = parent.RightToLeft && overConstrained ? null : box.Left,
            Top = box.Top,
            Right = box.Right,
            Bottom = box.Bottom,
            RightToLeft = parent.RightToLeft,
        };
    }

    /// <summary>
    /// Where a block narrower than the box it stands in goes. A margin that takes whatever room is left
    /// pushes it to the other side; with none, it stands at the side its container's text starts on, which
    /// is the right in one that reads right to left: there it is the left margin that gives way, as CSS
    /// says of a box that is too narrow for its margins to add up.
    /// </summary>
    private static HtmlBox PlacedByDirection(HtmlBox box, Dictionary<string, string> declarations, HtmlNode node, HtmlStyle parent)
    {
        if (box.Align != null || box.Absolute || box.Float != null || node.Attribute("align") != null)
            return box;

        var narrow = box.Width != null || box.MaxWidth != null || box.Fit != null || node.Tag == "table" ||
            declarations.GetValueOrDefault("display") == "table";
        if (!narrow)
            return box;

        // Margins that both take what is left centre the box, which is settled where its frame is.
        var auto = HtmlValues.AutoMargins(declarations);
        if (auto.Left && auto.Right)
            return box;

        var right = parent.RightToLeft ? !auto.Right : auto.Left;
        return right ? box with { Align = HorizontalAlignment.Right } : box;
    }
}
