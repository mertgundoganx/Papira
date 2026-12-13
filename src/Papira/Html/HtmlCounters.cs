using System.Globalization;
using System.Text;
using Papira.Elements;

namespace Papira.Html;

/// <summary>
/// Counters and the markers of list items. A counter's value at an element depends on every element
/// before it in the document, so they are all counted in one pass, in document order, before anything is
/// laid out; what a rule puts before or after an element is written out in the same pass, since it may
/// show a counter.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>How many counters one declaration may name; a longer list is a document trying its luck.</summary>
    private const int MaxCountersPerDeclaration = 64;

    /// <summary>How long the text one rule gives an element may grow, however many counters it shows.</summary>
    private const int MaxGeneratedLength = 10_000;

    /// <summary>The markers that hang outside their list items, by the item.</summary>
    private readonly Dictionary<HtmlNode, ListMarker> _markers = [];

    /// <summary>Whether a style sheet of the document speaks of counters or of list items.</summary>
    private bool _countersMentioned;

    /// <summary>
    /// The marker of a list item: its text, or the shape drawn in its place, what <c>::marker</c> says of it,
    /// and whether it stands inside the item.
    /// </summary>
    private readonly record struct ListMarker(string? Text, MarkerShape Shape, Dictionary<string, string>? Declarations, bool Inside = false);

    /// <summary>The item whose shape stands inside it and which waits for its first paragraph to make room for it.</summary>
    private MarkerElement? _pendingMarker;

    /// <summary>
    /// What an element passes down about lists: the kind of marker its items have, whether the marker
    /// stands inside them, how many lists it is inside, and whether its items count down.
    /// </summary>
    private readonly record struct ListStyle(string Type, bool Inside, int Lists, int Step);

    /// <summary>
    /// Keeps the text of a style sheet that was read — given in the options, written in the markup, linked
    /// or imported — and notes whether it has anything to say that only the counting pass can honour.
    /// </summary>
    private void Note(string css)
    {
        _sheetTexts.Add(css);
        _countersMentioned |= css.Contains("counter", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("list-item", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("list-style", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The text of every style sheet that was read, in the order it was read.</summary>
    private readonly List<string> _sheetTexts = [];

    /// <summary>
    /// Counts every counter of the document in order, gives each list item its marker and writes out what
    /// the rules put before and after each element. A document with no list, no counter and no such rule
    /// is passed over, so that it costs nothing.
    /// </summary>
    private void Count(HtmlNode root, HtmlNode? document, HtmlNode body)
    {
        if (!_sheet.HasPseudoElements && !_countersMentioned && !Mentions(root))
            return;

        var counters = new CounterScopes();
        _quoteDepth = 0;
        var list = new ListStyle("disc", false, 0, 1);
        if (document != null && IsWithin(body, document))
        {
            Visit(document, 0, list, counters);
            return;
        }

        if (document != null)
            Push(document);

        Visit(body, 1, list, counters);

        if (document != null)
            Pop();
    }

    private static bool IsWithin(HtmlNode node, HtmlNode ancestor)
    {
        for (var current = node; current != null; current = current.Parent)
        {
            if (current == ancestor)
                return true;
        }

        return false;
    }

    /// <summary>Whether the markup holds a list, or an element whose own style speaks of counters or lists.</summary>
    private static bool Mentions(HtmlNode node)
    {
        if (node.IsText)
            return false;

        if (node.Tag is "li" or "ol" or "ul" or "menu" or "dir")
            return true;

        if (node.Attribute("style") is { Length: > 0 } inline &&
            (inline.Contains("counter", StringComparison.OrdinalIgnoreCase) || inline.Contains("list-", StringComparison.OrdinalIgnoreCase)))
            return true;

        return node.Children.Exists(Mentions);
    }

    private void Visit(HtmlNode node, int depth, ListStyle inherited, CounterScopes counters)
    {
        Push(node);
        try
        {
            var declarations = Declarations(node);
            var display = declarations.GetValueOrDefault("display")?.Trim().ToLowerInvariant();

            // An element that is not displayed counts nothing, and neither does anything inside it.
            if (display == "none")
                return;

            var list = Lists(node, declarations, inherited);
            var first = _generated.Add(node);

            // A list starts its items from the number it says, or counts them down from how many there are.
            var resets = Counters(declarations.GetValueOrDefault("counter-reset"), 0) ?? [];
            if (node.Tag is "ol" or "ul" or "menu" or "dir" && !resets.Exists(reset => reset.Name == "list-item"))
                resets.Add(("list-item", ListStart(node)));

            foreach (var (name, value) in resets)
                counters.Reset(name, value, depth);

            var increments = Counters(declarations.GetValueOrDefault("counter-increment"), 1) ?? [];
            if (display == "list-item" && !increments.Exists(increment => increment.Name == "list-item"))
                increments.Add(("list-item", list.Step));

            foreach (var (name, by) in increments)
                counters.Increment(name, by, depth);

            var sets = Counters(declarations.GetValueOrDefault("counter-set"), 0) ?? [];
            if (display == "list-item" && Integer(node.Attribute("value")) is { } stated && !sets.Exists(set => set.Name == "list-item"))
                sets.Add(("list-item", stated));

            foreach (var (name, value) in sets)
                counters.Set(name, value, depth);

            if (display == "list-item" && first)
                Mark(node, list, counters, depth);

            // What is written before the element is its first child, and what is written after it its last:
            // their counters belong among the element's children, and the one after sees all of them.
            if (first && Pseudo(node, "before", depth + 1, counters) is { } before)
            {
                Insert(node, list.Inside && display == "list-item" && _insideMarkers.Contains(node) ? 1 : 0, "::before", before.Text, before.Declarations);
                _pseudoTexts[node] = (before.Text, null);
            }

            foreach (var child in node.Children.ToArray())
            {
                if (!child.IsText && !child.Generated && child.Tag is not ("head" or "script" or "style" or "title" or "meta" or "link"))
                    Visit(child, depth + 1, list, counters);
            }

            if (first && Pseudo(node, "after", depth + 1, counters) is { } after)
            {
                Insert(node, node.Children.Count, "::after", after.Text, after.Declarations);
                _pseudoTexts[node] = (_pseudoTexts.GetValueOrDefault(node).Before, after.Text);
            }

            counters.Leave(depth);
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>The list items whose marker was written into them as text, because it stands inside them.</summary>
    private readonly HashSet<HtmlNode> _insideMarkers = [];

    /// <summary>
    /// What the rules put before and after each element, as the counting pass wrote it: <c>string-set</c>
    /// repeats it with <c>content(before)</c>, and the counters in it have the values they had there.
    /// </summary>
    private readonly Dictionary<HtmlNode, (string? Before, string? After)> _pseudoTexts = [];

    /// <summary>
    /// Puts the box a rule makes before or after what an element holds among its children, as a browser
    /// does: an element of its own, styled by the rule, which holds the text. Selectors never reach it, and
    /// neither do the counters, which counted it already.
    /// </summary>
    private static void Insert(HtmlNode node, int index, string pseudo, string text, Dictionary<string, string> declarations)
    {
        var box = new HtmlNode { Tag = pseudo, Generated = true, PseudoDeclarations = declarations };
        box.Parent = node;
        if (text.Length > 0)
        {
            var generated = new HtmlNode { Tag = string.Empty, Text = text, Generated = true };
            generated.Parent = box;
            box.Children.Add(generated);
        }

        node.Children.Insert(Math.Min(index, node.Children.Count), box);
    }

    /// <summary>
    /// The properties a <c>::marker</c> may set, which are those of its text: CSS lets it change nothing
    /// about the box it stands in.
    /// </summary>
    private static bool MarkerProperty(string property) =>
        property is "color" or "direction" or "unicode-bidi" or "white-space" or "line-height" or "letter-spacing" or "word-spacing"
            or "text-transform" or "text-shadow" || property.StartsWith("font", StringComparison.Ordinal) || property.StartsWith("--", StringComparison.Ordinal);

    /// <summary>
    /// The text a rule puts before or after the element. It only counts where it puts something there,
    /// as a browser only makes a box for it then.
    /// </summary>
    private (string Text, Dictionary<string, string> Declarations)? Pseudo(HtmlNode node, string pseudo, int depth, CounterScopes counters)
    {
        if (!_sheet.HasPseudoElements)
            return null;

        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        _sheet.Apply(node, declarations, pseudo);
        if (declarations.Count == 0)
            return null;

        // What is put before or after an element inherits the element's custom properties, and may set its own.
        Resolve(node, declarations, Compute(node));
        Clears(node, pseudo, declarations);
        if (!declarations.TryGetValue("content", out var content) || IsNone(content))
            return null;

        foreach (var (name, value) in Counters(declarations.GetValueOrDefault("counter-reset"), 0) ?? [])
            counters.Reset(name, value, depth);

        foreach (var (name, by) in Counters(declarations.GetValueOrDefault("counter-increment"), 1) ?? [])
            counters.Increment(name, by, depth);

        foreach (var (name, value) in Counters(declarations.GetValueOrDefault("counter-set"), 0) ?? [])
            counters.Set(name, value, depth);

        var text = Content(content, node, counters, depth, declarations);

        // The rule's own words are spent: the box keeps how it looks, not what it puts there or counts.
        foreach (var spent in (string[])["content", "counter-reset", "counter-increment", "counter-set", "string-set", "bookmark-label", "bookmark-level"])
            declarations.Remove(spent);

        // Empty text still makes a box, which may be drawn — a rule under a heading, a square of colour.
        return (text ?? string.Empty, declarations);
    }

    private static bool IsNone(string content) =>
        content.Trim() is var trimmed &&
        (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("normal", StringComparison.OrdinalIgnoreCase));

    /// <summary>Gives a list item its marker: written into it where it stands inside, kept for the layout where it hangs outside.</summary>
    private void Mark(HtmlNode node, ListStyle list, CounterScopes counters, int depth)
    {
        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_sheet.HasPseudoElements)
        {
            _sheet.Apply(node, declarations, "marker");
            if (declarations.Count > 0)
                Resolve(node, declarations, Compute(node));
        }

        string? text;
        var shape = MarkerShape.None;
        if (declarations.TryGetValue("content", out var content) && !content.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase))
        {
            // A rule may say what the marker is in so many words, or that there is none.
            text = IsNone(content) ? null : Content(content, node, counters, depth);
        }
        else
        {
            (text, shape) = MarkerText(counters.Value("list-item", depth), list.Type);
        }

        if (text is not { Length: > 0 } && shape == MarkerShape.None)
            return;

        // A marker of text inside the item is the start of its text; a shape is drawn where that would be.
        if (list.Inside && shape == MarkerShape.None)
        {
            var own = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (property, value) in declarations)
            {
                if (MarkerProperty(property))
                    own[property] = value;
            }

            Insert(node, 0, "::marker", text!, own);
            _insideMarkers.Add(node);
            return;
        }

        _markers[node] = new ListMarker(text, shape, declarations.Count > 0 ? declarations : null, list.Inside);
    }

    /// <summary>
    /// What a list or a list item adds around what it holds: the structure a reader for the blind finds a
    /// list by, and the marker that hangs outside an item.
    /// </summary>
    private IContainer Listed(IContainer container, HtmlNode node, HtmlStyle style)
    {
        if (node.Tag is "ul" or "ol")
            return container.Assign(new TaggedElement("L"));

        var item = new MarkerElement { RightToLeft = style.RightToLeft };
        if (_markers.TryGetValue(node, out var marker))
        {
            var own = marker.Declarations is { } declarations ? Inherit(style, declarations) : style;
            item.Shape = marker.Shape;
            item.Style = own.ToTextStyle();
            if (marker.Text is { Length: > 0 } text)
            {
                // The marker is written as it is, space and all: it ends where the item's text begins, and
                // reads the way the item does.
                item.Text = new TextElement { Role = "Lbl", KeepTrailingSpace = true, Direction = ParagraphDirection(own) };
                item.Text.Spans.Add(new TextSpan { Text = text, Style = own.ToTextStyle() });
            }

            if (marker.Inside)
                _pendingMarker = item;
        }
        else if (node.Tag != "li" && !_insideMarkers.Contains(node))
        {
            return container;
        }

        return container.Assign(item);
    }

    /// <summary>
    /// The number a list's items count on from: one before the first item's number, or, for a list that
    /// counts down, one past it — which, unless the list says where it starts, is its number of items.
    /// </summary>
    private static int ListStart(HtmlNode node)
    {
        if (node.Tag != "ol")
            return 0;

        var reversed = node.Attribute("reversed") != null;
        var start = Integer(node.Attribute("start")) ?? (reversed ? node.Children.Count(child => child.Tag == "li") : 1);
        return reversed ? Add(start, 1) : Add(start, -1);
    }

    private static int? Integer(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>A sum that stops at the ends of the range of a whole number rather than wrapping round.</summary>
    private static int Add(int value, int by) => (int)Math.Clamp((long)value + by, int.MinValue, int.MaxValue);

    /// <summary>The list style an element passes down, from the browser's own sheet, older attributes and the style sheets.</summary>
    private static ListStyle Lists(HtmlNode node, Dictionary<string, string> declarations, ListStyle parent)
    {
        var (type, inside, lists, step) = parent;
        if (node.Tag is "ul" or "ol" or "menu" or "dir")
        {
            // A list inside another list has hollow bullets, and one inside that square ones.
            type = node.Tag == "ol" ? "decimal" : lists switch { 0 => "disc", 1 => "circle", _ => "square" };
            lists++;
            step = node.Tag == "ol" && node.Attribute("reversed") != null ? -1 : 1;
        }

        if (node.Tag is "ol" or "ul" or "li" && node.Attribute("type") is { Length: > 0 } attribute && TypeAttribute(attribute) is { } typed)
            type = typed;

        if (declarations.TryGetValue("list-style", out var shorthand))
        {
            string? stated = null;
            bool? position = null;
            var none = false;
            var valid = true;
            foreach (var token in Words(shorthand))
            {
                var word = token.ToLowerInvariant();
                if (word is "inside" or "outside")
                    position = word == "inside";
                else if (word == "none")
                    none = true;
                else if (word.StartsWith("url(", StringComparison.Ordinal))
                    continue; // a picture as the marker is not drawn; the marker it would replace is
                else if (StyleType(token) is { } named && stated == null)
                    stated = named;
                else
                    valid = false;
            }

            if (valid)
            {
                type = stated ?? (none ? "none" : "disc");
                inside = position ?? false;
            }
        }

        if (declarations.TryGetValue("list-style-type", out var longhand))
        {
            if (longhand.Trim().Equals("inherit", StringComparison.OrdinalIgnoreCase))
                type = parent.Type;
            else if (StyleType(longhand) is { } named)
                type = named;
        }

        if (declarations.TryGetValue("list-style-position", out var place) && place.Trim().ToLowerInvariant() is "inside" or "outside")
            inside = place.Trim().Equals("inside", StringComparison.OrdinalIgnoreCase);

        return new ListStyle(type, inside, lists, step);
    }

    /// <summary>The list style an older <c>type</c> attribute names: "1", "a", "A", "i", "I", or a bullet.</summary>
    private static string? TypeAttribute(string type) => type switch
    {
        "1" => "decimal",
        "a" => "lower-alpha",
        "A" => "upper-alpha",
        "i" => "lower-roman",
        "I" => "upper-roman",
        _ => type.ToLowerInvariant() is "disc" or "circle" or "square" or "none" ? type.ToLowerInvariant() : null,
    };

    /// <summary>
    /// A list style type as it is kept: a keyword, or a quoted string whose text is the marker itself.
    /// A name Papira has no counter style for counts in decimal, as CSS says an unknown one does.
    /// </summary>
    private static string? StyleType(string value)
    {
        var text = value.Trim();
        if (text.Length >= 2 && text[0] is '"' or '\'' && text[^1] == text[0])
            return text;

        if (text.Length == 0 || !text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || char.IsAsciiDigit(text[0]))
            return null;

        var word = text.ToLowerInvariant();
        return word is "inherit" or "initial" or "unset" or "revert" ? null : word;
    }

    /// <summary>The words of a value, where a quoted string or a function such as <c>url(...)</c> is one word.</summary>
    private static IEnumerable<string> Words(string value)
    {
        var start = -1;
        var depth = 0;
        char quote = default;
        for (var i = 0; i <= value.Length; i++)
        {
            var c = i < value.Length ? value[i] : ' ';
            if (quote != default)
            {
                if (c == quote && i < value.Length)
                    quote = default;

                if (i < value.Length)
                    continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                if (start < 0)
                    start = i;
                continue;
            }

            if (c == '(')
                depth++;
            else if (c == ')' && depth > 0)
                depth--;

            if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0)
                    yield return value[start..i];

                start = -1;
            }
            else if (start < 0)
            {
                start = i;
            }
        }
    }

    /// <summary>
    /// The counters a <c>counter-reset</c>, <c>counter-increment</c> or <c>counter-set</c> names, each with
    /// the number it gives; null where the declaration is not one CSS would accept, which then does nothing.
    /// </summary>
    private static List<(string Name, int Value)>? Counters(string? value, int fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var parts = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts is [var single] && single.Equals("none", StringComparison.OrdinalIgnoreCase))
            return [];

        var counters = new List<(string Name, int Value)>();
        var numbered = true;
        foreach (var part in parts)
        {
            // A number too large to hold is clamped, as a browser clamps it, rather than spoiling the list.
            if (part.Length > 0 && (char.IsAsciiDigit(part[0]) || (part.Length > 1 && part[0] is '-' or '+' && char.IsAsciiDigit(part[1]))))
            {
                if (numbered || !part[1..].All(char.IsAsciiDigit))
                    return null;

                var number = long.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : part[0] == '-' ? long.MinValue : long.MaxValue;

                counters[^1] = (counters[^1].Name, (int)Math.Clamp(number, int.MinValue, int.MaxValue));
                numbered = true;
                continue;
            }

            if (StyleType(part) is not { } name || name[0] is '"' or '\'' || name == "none" || counters.Count >= MaxCountersPerDeclaration)
                return null;

            // A name keeps its case, as CSS compares counter names exactly; only list-item is a keyword.
            counters.Add((name == "list-item" ? name : part, fallback));
            numbered = false;
        }

        return counters;
    }

    /// <summary>
    /// The text a <c>content</c> declaration stands for: strings, an attribute's value, counters and quotes,
    /// one after the other. Null where it is not text CSS would accept, so that nothing is written.
    /// </summary>
    private string? Content(string content, HtmlNode node, CounterScopes counters, int depth, Dictionary<string, string>? own = null)
    {
        var text = new StringBuilder();
        var quotes = _quoteDepth;
        var at = 0;
        content = content.Trim();
        while (at < content.Length)
        {
            var c = content[at];
            if (char.IsWhiteSpace(c))
            {
                at++;
                continue;
            }

            if (c is '"' or '\'')
            {
                if (Quoted(content, ref at) is not { } piece)
                    return null;

                text.Append(piece);
            }
            else if (char.IsAsciiLetter(c) || c == '-')
            {
                var start = at;
                while (at < content.Length && (char.IsAsciiLetterOrDigit(content[at]) || content[at] is '-' or '_'))
                    at++;

                var name = content[start..at].ToLowerInvariant();
                if (at < content.Length && content[at] == '(')
                {
                    var close = Close(content, at);
                    if (close < 0)
                        return null;

                    var arguments = content[(at + 1)..close];
                    at = close + 1;
                    if (Function(name, arguments, node, counters, depth) is not { } piece)
                        return null;

                    text.Append(piece);
                }
                else
                {
                    switch (name)
                    {
                        case "open-quote":
                            text.Append(QuoteMark(node, own, quotes++, open: true));
                            break;
                        case "close-quote":
                            quotes = Math.Max(0, quotes - 1);
                            text.Append(QuoteMark(node, own, quotes, open: false));
                            break;
                        case "no-open-quote":
                            quotes++;
                            break;
                        case "no-close-quote":
                            quotes = Math.Max(0, quotes - 1);
                            break;
                        default:
                            return null;
                    }
                }
            }
            else
            {
                return null;
            }

            if (text.Length > MaxGeneratedLength)
            {
                _quoteDepth = Math.Min(quotes, MaxQuoteDepth);
                return text.ToString(0, MaxGeneratedLength);
            }
        }

        _quoteDepth = Math.Min(quotes, MaxQuoteDepth);
        return text.ToString();
    }

    /// <summary>How deep quotations are counted: past this every quotation is as deep, and has the innermost marks.</summary>
    private const int MaxQuoteDepth = 1000;

    /// <summary>
    /// How many quotations <c>open-quote</c> has opened and <c>close-quote</c> not yet closed, in the order
    /// of the document: a quotation inside another takes the second pair of marks, as in a browser.
    /// </summary>
    private int _quoteDepth;

    /// <summary>
    /// The mark <c>open-quote</c> or <c>close-quote</c> writes at a depth: from the <c>quotes</c> the rule
    /// says, or the element or the nearest element around it says, or else those of its language.
    /// </summary>
    private string QuoteMark(HtmlNode node, Dictionary<string, string>? own, int depth, bool open)
    {
        var marks = own?.GetValueOrDefault("quotes") is { } stated ? Quotes(stated) : null;
        string? language = null;
        for (var element = node; element is { IsDocument: false }; element = element.Parent)
        {
            if (marks == null && Declarations(element).GetValueOrDefault("quotes") is { } inherited)
                marks = Quotes(inherited);

            language ??= element.Attribute("lang") is { Length: > 0 } lang ? lang : null;
            if (marks != null)
                break;
        }

        marks ??= LanguageQuotes(language != null ? Culture(language) : null);
        if (marks.Length < 2)
            return "";

        var pair = Math.Min(depth, (marks.Length / 2) - 1);
        return marks[(pair * 2) + (open ? 0 : 1)];
    }

    private static string? Function(string name, string arguments, HtmlNode node, CounterScopes counters, int depth)
    {
        var parts = Arguments(arguments);
        switch (name)
        {
            case "attr" when parts.Count >= 1:
                return node.Attribute(parts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0].ToLowerInvariant()) ?? string.Empty;

            case "counter" when parts.Count is 1 or 2 && CounterName(parts[0]) is { } counter:
            {
                var style = parts.Count == 2 ? StyleType(parts[1]) ?? "decimal" : "decimal";
                return Format(counters.Value(counter, depth), style);
            }

            case "counters" when parts.Count is 2 or 3 && CounterName(parts[0]) is { } counter:
            {
                var at = 0;
                var separator = Quoted(parts[1], ref at);
                if (separator == null)
                    return null;

                var style = parts.Count == 3 ? StyleType(parts[2]) ?? "decimal" : "decimal";
                var values = counters.Values(counter, depth);
                var text = new StringBuilder();
                foreach (var value in values)
                {
                    if (text.Length > 0)
                        text.Append(separator);

                    text.Append(Format(value, style));
                    if (text.Length > MaxGeneratedLength)
                        break;
                }

                return text.ToString();
            }

            default:
                return null;
        }
    }

    private static string? CounterName(string text)
    {
        var name = text.Trim();
        return name.Length > 0 && StyleType(name) is { } valid && valid[0] is not ('"' or '\'') && valid != "none"
            ? (valid == "list-item" ? valid : name)
            : null;
    }

    /// <summary>Where the bracket opened at <paramref name="open"/> closes, minding quotes and brackets inside it.</summary>
    private static int Close(string text, int open)
    {
        var depth = 0;
        char quote = default;
        for (var i = open; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != default)
            {
                if (c == '\\')
                    i++;
                else if (c == quote)
                    quote = default;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')' && --depth == 0)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The arguments of a function, split at the commas that are not inside a string.</summary>
    private static List<string> Arguments(string text)
    {
        var parts = new List<string>();
        var start = 0;
        char quote = default;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != default)
            {
                if (c == '\\')
                    i++;
                else if (c == quote)
                    quote = default;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == ',')
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(text[start..].Trim());
        return parts;
    }

    /// <summary>A quoted CSS string starting at <paramref name="at"/>, with its escapes resolved; null where it does not close.</summary>
    private static string? Quoted(string text, ref int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
            at++;

        if (at >= text.Length || text[at] is not ('"' or '\''))
            return null;

        var quote = text[at++];
        var value = new StringBuilder();
        while (at < text.Length)
        {
            var c = text[at++];
            if (c == quote)
                return value.ToString();

            if (c != '\\' || at >= text.Length)
            {
                value.Append(c);
                continue;
            }

            // An escape is up to six hexadecimal digits naming a character, and the one space after them
            // is part of it; any other character after a backslash stands for itself.
            var start = at;
            while (at < text.Length && at - start < 6 && char.IsAsciiHexDigit(text[at]))
                at++;

            if (at == start)
            {
                value.Append(text[at++]);
                continue;
            }

            var code = int.Parse(text.AsSpan(start, at - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (at < text.Length && text[at] == ' ')
                at++;

            if (code == 0xA)
                value.Append('\n');
            else if (code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
                value.Append(char.ConvertFromUtf32(code));
            else
                value.Append('�');
        }

        return null;
    }

    // ---- counter styles ----

    private static readonly (int Weight, string Symbol)[] UpperArmenian =
    [
        (9000, "Ք"), (8000, "Փ"), (7000, "Ւ"), (6000, "Ց"), (5000, "Ր"), (4000, "Տ"), (3000, "Վ"), (2000, "Ս"), (1000, "Ռ"),
        (900, "Ջ"), (800, "Պ"), (700, "Չ"), (600, "Ո"), (500, "Շ"), (400, "Ն"), (300, "Յ"), (200, "Մ"), (100, "Ճ"),
        (90, "Ղ"), (80, "Ձ"), (70, "Հ"), (60, "Կ"), (50, "Ծ"), (40, "Խ"), (30, "Լ"), (20, "Ի"), (10, "Ժ"),
        (9, "Թ"), (8, "Ը"), (7, "Է"), (6, "Զ"), (5, "Ե"), (4, "Դ"), (3, "Գ"), (2, "Բ"), (1, "Ա"),
    ];

    private static readonly (int Weight, string Symbol)[] Georgian =
    [
        (10000, "ჵ"), (9000, "ჰ"), (8000, "ჯ"), (7000, "ჴ"), (6000, "ხ"), (5000, "ჭ"), (4000, "წ"), (3000, "ძ"), (2000, "ც"), (1000, "ჩ"),
        (900, "შ"), (800, "ყ"), (700, "ღ"), (600, "ქ"), (500, "ფ"), (400, "ჳ"), (300, "ტ"), (200, "ს"), (100, "რ"),
        (90, "ჟ"), (80, "პ"), (70, "ო"), (60, "ჲ"), (50, "ნ"), (40, "მ"), (30, "ლ"), (20, "კ"), (10, "ი"),
        (9, "თ"), (8, "ჱ"), (7, "ზ"), (6, "ვ"), (5, "ე"), (4, "დ"), (3, "გ"), (2, "ბ"), (1, "ა"),
    ];

    private static readonly (int Weight, string Symbol)[] Hebrew =
    [
        (10000, "י׳"), (9000, "ט׳"), (8000, "ח׳"), (7000, "ז׳"), (6000, "ו׳"), (5000, "ה׳"), (4000, "ד׳"), (3000, "ג׳"), (2000, "ב׳"), (1000, "א׳"),
        (400, "ת"), (300, "ש"), (200, "ר"), (100, "ק"), (90, "צ"), (80, "פ"), (70, "ע"), (60, "ס"), (50, "נ"), (40, "מ"), (30, "ל"), (20, "כ"),
        (19, "יט"), (18, "יח"), (17, "יז"), (16, "טז"), (15, "טו"), (10, "י"),
        (9, "ט"), (8, "ח"), (7, "ז"), (6, "ו"), (5, "ה"), (4, "ד"), (3, "ג"), (2, "ב"), (1, "א"),
    ];

    private const string Greek = "αβγδεζηθικλμνξοπρστυφχψω";
    private const string Hiragana = "あいうえおかきくけこさしすせそたちつてとなにぬねのはひふへほまみむめもやゆよらりるれろわゐゑをん";
    private const string Katakana = "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヰヱヲン";
    private const string CjkDigits = "〇一二三四五六七八九";

    /// <summary>The digit zero of the scripts whose numbers are written as decimals with digits of their own.</summary>
    private static readonly Dictionary<string, int> Digits = new(StringComparer.Ordinal)
    {
        ["arabic-indic"] = 0x0660,
        ["persian"] = 0x06F0,
        ["devanagari"] = 0x0966,
        ["bengali"] = 0x09E6,
        ["gurmukhi"] = 0x0A66,
        ["gujarati"] = 0x0AE6,
        ["oriya"] = 0x0B66,
        ["tamil"] = 0x0BE6,
        ["telugu"] = 0x0C66,
        ["kannada"] = 0x0CE6,
        ["malayalam"] = 0x0D66,
        ["thai"] = 0x0E50,
        ["lao"] = 0x0ED0,
        ["tibetan"] = 0x0F20,
        ["myanmar"] = 0x1040,
        ["khmer"] = 0x17E0,
        ["mongolian"] = 0x1810,
    };

    /// <summary>The text of a list item's marker, with what follows the number, or the shape drawn in its place.</summary>
    private static (string? Text, MarkerShape Shape) MarkerText(int value, string type)
    {
        switch (type)
        {
            case "none":
                return (null, MarkerShape.None);
            case "disc":
                return (null, MarkerShape.Disc);
            case "circle":
                return (null, MarkerShape.Circle);
            case "square":
                return (null, MarkerShape.Square);
            case "disclosure-open":
                return ("▾ ", MarkerShape.None);
            case "disclosure-closed":
                return ("▸ ", MarkerShape.None);
            default:
                break;
        }

        // A string is the marker itself, with nothing added.
        if (type[0] is '"' or '\'')
        {
            var at = 0;
            return (Quoted(type, ref at), MarkerShape.None);
        }

        var suffix = type is "cjk-decimal" or "hiragana" or "katakana" ? "、" : ". ";
        return (Format(value, type) + suffix, MarkerShape.None);
    }

    /// <summary>A number written in a counter style. Outside the range a style can write, it is written in decimal, as CSS says.</summary>
    private static string Format(int value, string style)
    {
        switch (style)
        {
            case "none":
                return string.Empty;
            case "disc":
                return "•";
            case "circle":
                return "◦";
            case "square":
                return "▪";
            case "decimal-leading-zero" when value is > -10 and < 10:
                return (value < 0 ? "-0" : "0") + Math.Abs(value).ToString(CultureInfo.InvariantCulture);
            case "lower-roman" when value is >= 1 and <= 3999:
                return Roman(value).ToLowerInvariant();
            case "upper-roman" when value is >= 1 and <= 3999:
                return Roman(value);
            case "lower-alpha" or "lower-latin" when value >= 1:
                return Alphabetic(value, "abcdefghijklmnopqrstuvwxyz");
            case "upper-alpha" or "upper-latin" when value >= 1:
                return Alphabetic(value, "ABCDEFGHIJKLMNOPQRSTUVWXYZ");
            case "lower-greek" when value >= 1:
                return Alphabetic(value, Greek);
            case "hiragana" when value >= 1:
                return Alphabetic(value, Hiragana);
            case "katakana" when value >= 1:
                return Alphabetic(value, Katakana);
            case "armenian" or "upper-armenian" when value is >= 1 and <= 9999:
                return Additive(value, UpperArmenian);
            case "lower-armenian" when value is >= 1 and <= 9999:
                return Additive(value, UpperArmenian).ToLowerInvariant();
            case "georgian" when value is >= 1 and <= 19999:
                return Additive(value, Georgian);
            case "hebrew" when value is >= 1 and <= 10999:
                return Additive(value, Hebrew);
            case "cjk-decimal":
                return Numeric(value, digit => CjkDigits[digit].ToString());
            default:
                if (Digits.TryGetValue(style, out var zero))
                    return Numeric(value, digit => char.ConvertFromUtf32(zero + digit));

                return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static string Numeric(int value, Func<int, string> digit)
    {
        var text = new StringBuilder();
        foreach (var c in Math.Abs((long)value).ToString(CultureInfo.InvariantCulture))
            text.Append(digit(c - '0'));

        return value < 0 ? "-" + text : text.ToString();
    }

    private static string Alphabetic(int number, string letters)
    {
        var text = new StringBuilder();
        while (number > 0)
        {
            number--;
            text.Insert(0, letters[number % letters.Length]);
            number /= letters.Length;
        }

        return text.ToString();
    }

    private static string Additive(int number, (int Weight, string Symbol)[] symbols)
    {
        var text = new StringBuilder();
        foreach (var (weight, symbol) in symbols)
        {
            while (number >= weight)
            {
                text.Append(symbol);
                number -= weight;
            }
        }

        return text.ToString();
    }

    private static string Roman(int number)
    {
        int[] values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] letters = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var builder = new StringBuilder();
        for (var i = 0; i < values.Length; i++)
        {
            while (number >= values[i])
            {
                builder.Append(letters[i]);
                number -= values[i];
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// The counters in scope as the document is read. A counter an element creates is seen by the element,
    /// the elements after it in the same parent and everything inside those; it ends with that parent.
    /// </summary>
    private sealed class CounterScopes
    {
        private readonly Dictionary<string, List<(int Value, int Depth)>> _counters = new(StringComparer.Ordinal);

        /// <summary>The counters in the order they were created, which is also the order they end in, reversed.</summary>
        private readonly List<(string Name, int Depth)> _created = [];

        public void Reset(string name, int value, int depth)
        {
            // An element after another in the same parent that creates the same counter replaces it.
            if (_counters.TryGetValue(name, out var stack) && stack.Count > 0 && stack[^1].Depth == depth)
            {
                stack[^1] = (value, depth);
                return;
            }

            Create(name, value, depth);
        }

        public void Increment(string name, int by, int depth)
        {
            var stack = Find(name, depth);
            stack[^1] = (Add(stack[^1].Value, by), stack[^1].Depth);
        }

        public void Set(string name, int value, int depth)
        {
            var stack = Find(name, depth);
            stack[^1] = (value, stack[^1].Depth);
        }

        /// <summary>The value of the innermost counter of the name; an element that shows a counter there is none of creates it.</summary>
        public int Value(string name, int depth) => Find(name, depth)[^1].Value;

        /// <summary>The values of every counter of the name in scope, outermost first, as <c>counters()</c> shows them.</summary>
        public List<int> Values(string name, int depth) => [.. Find(name, depth).Select(counter => counter.Value)];

        /// <summary>Ends the counters created inside the element at <paramref name="depth"/>, as the element ends.</summary>
        public void Leave(int depth)
        {
            while (_created.Count > 0 && _created[^1].Depth > depth)
            {
                var stack = _counters[_created[^1].Name];
                stack.RemoveAt(stack.Count - 1);
                _created.RemoveAt(_created.Count - 1);
            }
        }

        private List<(int Value, int Depth)> Find(string name, int depth) =>
            _counters.TryGetValue(name, out var stack) && stack.Count > 0 ? stack : Create(name, 0, depth);

        private List<(int Value, int Depth)> Create(string name, int value, int depth)
        {
            if (!_counters.TryGetValue(name, out var stack))
                _counters[name] = stack = [];

            stack.Add((value, depth));
            _created.Add((name, depth));
            return stack;
        }
    }
}
