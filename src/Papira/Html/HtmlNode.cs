using Papira.Elements;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// One node of a parsed document: an element with its attributes and children, or a piece of text.
/// </summary>
internal sealed class HtmlNode : IStyledElement
{
    /// <summary>The tag name in lower case; empty for a piece of text.</summary>
    public required string Tag
    {
        get => _tag;
        init
        {
            _tag = value;
            IsDocument = value == "#document";
        }
    }

    private readonly string _tag = string.Empty;

    public string Text { get; init; } = string.Empty;

    public Dictionary<string, string>? Attributes { get; set; }

    public List<HtmlNode> Children { get; } = [];

    /// <summary>
    /// The element as it was written, for the elements Papira does not read as markup — a drawing, whose
    /// own language tells capital letters from small ones where markup does not.
    /// </summary>
    public string? Raw { get; set; }

    /// <summary>The element this one stands in, so that a rule can ask where among the others it stands.</summary>
    public HtmlNode? Parent { get; set; }

    /// <summary>
    /// True for text a style rule put before or after what an element holds. It is drawn like the rest,
    /// but it is not part of the document: an element that holds only such text is still empty.
    /// </summary>
    public bool Generated { get; init; }

    /// <summary>
    /// For the box a <c>::before</c>, <c>::after</c> or inside <c>::marker</c> rule makes, what the rule
    /// says of it: it is styled by that alone, as no selector reaches it.
    /// </summary>
    public Dictionary<string, string>? PseudoDeclarations { get; init; }

    /// <summary>What the cascade settled for the element, where settling it again would cost more than keeping it.</summary>
    public HtmlComposer.Computed? Computed { get; set; }

    /// <summary>
    /// The floats the boxes a style sheet puts before and after what the element holds go below — the
    /// empty <c>::after</c> that clears the floats above it, which is how templates make a box as tall as
    /// the floats inside it.
    /// </summary>
    public ClearSides ClearsBefore { get; set; }

    public ClearSides ClearsAfter { get; set; }

    /// <summary>Adds a child and remembers where it was added, which a selector may ask about.</summary>
    public void Add(HtmlNode child)
    {
        child.Parent = this;
        Children.Add(child);
        if (child.IsText)
            return;

        // An element is linked to its neighbours, and its classes are split, as it is read — the parser
        // adds it once its attributes are known — while everything around it is new. Done later, when
        // the document is laid out, each element would be an old object told about a new one, which every
        // collection of garbage from then on has to look at again: a long table measurably slower.
        child._previous = _lastElement;
        if (_lastElement != null)
            _lastElement._next = child;
        else
            _firstElement = child;

        _lastElement = child;
        child._index = ++_elementCount;
        _ = child.ClassList;
    }

    public bool IsText => Tag.Length == 0;

    /// <summary>True where the node holds an element, not only text.</summary>
    public bool HasElements => _firstElement != null;

    /// <summary>True for the node the parser puts above everything the markup holds.</summary>
    public bool IsDocument { get; private init; }

    public static HtmlNode Element(string tag) => new() { Tag = tag };

    public static HtmlNode TextNode(string text) => new() { Tag = string.Empty, Text = text };

    public string? Attribute(string name) =>
        Attributes != null && Attributes.TryGetValue(name, out var value) ? value : null;

    /// <summary>The classes of the element, for matching style rules.</summary>
    public string[] Classes => ClassList;

    // ---- the element as a selector sees it ----

    private string[]? _classes;
    private HtmlNode? _previous;
    private HtmlNode? _next;
    private HtmlNode? _firstElement;
    private HtmlNode? _lastElement;
    private int _index;
    private int _elementCount;
    private int _typeIndex;
    private int _typeCount;
    private bool _typesCounted;
    private bool? _standsForRoot;

    /// <summary>
    /// Numbers the elements among the children by their names, the first time anyone asks: which of its
    /// name each one is, counting from one, and how many of that name there are.
    /// </summary>
    private void CountTypes()
    {
        if (_typesCounted)
            return;

        _typesCounted = true;

        // A table of names is only worth building where there are enough elements to count.
        Dictionary<string, int>? byName = _elementCount > 8 ? new(StringComparer.Ordinal) : null;
        for (var element = _firstElement; element != null; element = element._next)
        {
            if (byName != null)
            {
                byName[element.Tag] = element._typeIndex = byName.GetValueOrDefault(element.Tag) + 1;
                continue;
            }

            element._typeIndex = 1;
            for (var other = _firstElement; other != element; other = other!._next)
            {
                if (other!.Tag == element.Tag)
                    element._typeIndex++;
            }
        }

        for (var element = _firstElement; element != null; element = element._next)
        {
            if (byName != null)
            {
                element._typeCount = byName[element.Tag];
                continue;
            }

            element._typeCount = 0;
            for (var other = _firstElement; other != null; other = other._next)
            {
                if (other.Tag == element.Tag)
                    element._typeCount++;
            }
        }
    }

    /// <summary>
    /// True for the node above a fragment that has no &lt;html&gt; of its own. A browser gives every page
    /// one, which the rules for <c>html</c> and <c>:root</c> — the custom properties a template defines
    /// first of all — apply to; the node above the fragment takes its place here.
    /// </summary>
    private bool StandsForRoot =>
        _standsForRoot ??= IsDocument && !Children.Exists(child => child.Tag == "html");

    private HtmlNode? ParentElement
    {
        get
        {
            if (Parent is not { } parent)
                return null;

            return parent.IsDocument && !parent.StandsForRoot ? null : parent;
        }
    }

    string IStyledElement.Tag => IsDocument ? "html" : Tag;

    string? IStyledElement.Id => Attribute("id");

    public string[] ClassList => _classes ??= SplitClasses(Attribute("class"));

    /// <summary>The names of a class attribute, each once.</summary>
    private static string[] SplitClasses(string? list)
    {
        if (string.IsNullOrWhiteSpace(list))
            return [];

        var names = list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (names.Length < 2)
            return names;

        // A name written twice is rare, and the few names of an element are quicker compared than hashed.
        var kept = 1;
        for (var i = 1; i < names.Length; i++)
        {
            if (Array.IndexOf(names, names[i], 0, kept) < 0)
                names[kept++] = names[i];
        }

        return kept == names.Length ? names : names[..kept];
    }

    bool IStyledElement.HasClass(string name) => Array.IndexOf(ClassList, name) >= 0;

    IStyledElement? IStyledElement.ParentElement => ParentElement;

    IStyledElement? IStyledElement.PreviousElement => _previous;

    IStyledElement? IStyledElement.NextElement => _next;

    IStyledElement? IStyledElement.FirstChildElement => _firstElement;

    int IStyledElement.ElementIndex => Parent != null ? _index : 1;

    int IStyledElement.ElementCount => Parent is { } parent ? parent._elementCount : 1;

    int IStyledElement.TypeIndex
    {
        get
        {
            if (Parent is not { } parent)
                return 1;

            parent.CountTypes();
            return _typeIndex;
        }
    }

    int IStyledElement.TypeCount
    {
        get
        {
            if (Parent is not { } parent)
                return 1;

            parent.CountTypes();
            return _typeCount;
        }
    }

    bool IStyledElement.IsEmpty => Raw == null && Children.TrueForAll(child => child.Generated);

    bool IStyledElement.IsRoot => IsDocument ? StandsForRoot : Tag == "html" && Parent is { IsDocument: true };

    bool IStyledElement.IsHtml => true;
}
