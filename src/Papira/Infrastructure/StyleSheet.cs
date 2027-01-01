using System.Runtime.CompilerServices;

namespace Papira.Infrastructure;

/// <summary>
/// An element of a drawing as a style sheet sees it: its tag name, its id, its classes and attributes,
/// and where it stands among the elements beside it. An index of zero means that is not known, and a
/// rule that asks about it then does not apply.
/// </summary>
internal readonly record struct StyleTarget(
    string Tag, string? Id, string[] Classes, int Index = 0, int Count = 0, IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>
/// Reads the style sheet an <c>@import</c> names, from where the sheet that imports it was read. Returns
/// the text, and where it was read from for the imports it makes in turn; null where there is none.
/// </summary>
internal delegate string? CssImportLoader(string href, string? baseLocation, out string? location);

/// <summary>The declarations of a rule, apart by whether they were marked <c>!important</c>.</summary>
internal sealed class CssDeclarations(KeyValuePair<string, string>[] normal, KeyValuePair<string, string>[] important)
{
    public static readonly CssDeclarations Empty = new([], []);

    public KeyValuePair<string, string>[] Normal { get; } = normal;

    public KeyValuePair<string, string>[] Important { get; } = important;

    public bool IsEmpty => Normal.Length == 0 && Important.Length == 0;

    /// <summary>All of them as one dictionary, the important ones winning over the rest.</summary>
    public Dictionary<string, string> ToDictionary()
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in Normal)
            all[name] = value;

        foreach (var (name, value) in Important)
            all[name] = value;

        return all;
    }
}

/// <summary>An <c>@font-face</c> rule: its descriptors as written, <c>src</c> included, and where the sheet that holds it was read from.</summary>
internal sealed class CssFontFace(IReadOnlyDictionary<string, string> declarations, string? location)
{
    public IReadOnlyDictionary<string, string> Declarations { get; } = declarations;

    /// <summary>Where the sheet was read from, which the addresses in <c>src</c> are relative to; null for the document's own.</summary>
    public string? Location { get; } = location;
}

/// <summary>
/// An <c>@page</c> rule, one for each selector of its list: the name of the pages it is for, if it names
/// them, the pseudo classes it asks for (<c>first</c>, <c>left</c>, <c>right</c>, <c>blank</c>), its
/// declarations, and those of the boxes in its margins, by their names (<c>top-left</c>, …).
/// </summary>
internal sealed class CssPageRule
{
    public string? Name { get; init; }

    public IReadOnlyList<string> PseudoClasses { get; init; } = [];

    /// <summary>
    /// The specificity of the page selector packed as the style rules pack theirs: the name counts as an
    /// id, <c>:first</c> and <c>:blank</c> as classes, <c>:left</c> and <c>:right</c> as type names.
    /// </summary>
    public int Specificity { get; init; }

    /// <summary>Where the rule stands among the page rules, which settles ties.</summary>
    public int Order { get; init; }

    public required IReadOnlyDictionary<string, string> Declarations { get; init; }

    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> MarginBoxes { get; init; }

    /// <summary>Where the sheet was read from; null for the document's own.</summary>
    public string? Location { get; init; }
}

/// <summary>A custom property registered with <c>@property</c>: whether it is inherited, and its value where none is given.</summary>
internal sealed record CssRegisteredProperty(string Name, bool Inherits, string? InitialValue);

/// <summary>
/// The rules of a &lt;style&gt; element or a style sheet passed alongside a document. Selectors are
/// matched as a browser matches them — types, classes, ids, attributes, the four combinators and the
/// pseudo classes a printed page can answer — and the rules are weighed as CSS weighs them: by cascade
/// layer, by specificity, by order, with <c>!important</c> turning the order of the layers around. Rules
/// that only make sense on a screen are skipped rather than guessed at, so a rule either applies as CSS
/// says or not at all.
/// </summary>
/// <remarks>
/// The at-rules a page needs are read: <c>@media</c> and <c>@supports</c> say when their rules apply,
/// <c>@layer</c> orders its rules as CSS orders layers, and <c>@import</c> brings in another sheet through
/// <see cref="Loader"/>. <c>@font-face</c>, <c>@page</c> and <c>@property</c> are read and kept for the
/// parts of Papira that act on them. <c>@keyframes</c>, <c>@counter-style</c>, <c>@container</c> and the
/// rest bring nothing a printed page shows, and are stepped over.
/// </remarks>
internal sealed class StyleSheet
{
    /// <summary>How many style rules a document may have; each selector of a list is a rule of its own.</summary>
    private const int MaxRules = 32_768;

    /// <summary>How deeply at-rules may be nested inside one another.</summary>
    private const int MaxNesting = 16;

    /// <summary>How long a chain of sheets importing one another may be.</summary>
    private const int MaxImportDepth = 16;

    /// <summary>How many sheets may be imported in all, and how much text they may hold together.</summary>
    private const int MaxImports = 256;

    private const long MaxImportedLength = 32L * 1024 * 1024;

    private const int MaxFontFaces = 1024;
    private const int MaxPageRules = 1024;

    private readonly List<Rule> _rules = [];
    private readonly List<CssFontFace> _fontFaces = [];
    private readonly List<CssPageRule> _pageRules = [];
    private readonly Dictionary<string, CssRegisteredProperty> _properties = new(StringComparer.Ordinal);
    private readonly CssMatchContext _context = new();
    private readonly Layer _unlayered = new(null, null);
    private readonly List<int> _matched = [];
    private int _imports;
    private long _importedLength;

    /// <summary>The rules sorted and filed for matching; built the first time it is needed after a sheet is added.</summary>
    private Index? _index;

    public bool IsEmpty => _rules.Count == 0;

    /// <summary>True where a rule gives the element something before or after what it holds itself.</summary>
    public bool HasPseudoElements { get; private set; }

    /// <summary>
    /// The width of the page the rules are read for, in CSS pixels. A style sheet may say that some of
    /// its rules only apply to a page of a certain width, and a page 595 points across is 794 of them.
    /// </summary>
    public float MediaWidth { get; set; } = 794;

    /// <summary>The height of the page in CSS pixels, where it is known; a query about the height applies nowhere otherwise.</summary>
    public float? MediaHeight { get; set; }

    /// <summary>Whether a property is one the reader of the sheet uses, which is what <c>@supports</c> asks.</summary>
    public Func<string, bool>? SupportsProperty { get; set; }

    /// <summary>Reads what <c>@import</c> names; without it, imports are skipped.</summary>
    public CssImportLoader? Loader { get; set; }

    /// <summary>
    /// Where an address a sheet read from a place names leads, from that place: the address and the place,
    /// to where it then is, or null where it leads nowhere. Without it, every address is left as written.
    /// </summary>
    public Func<string, string, string?>? ResolveAddress { get; set; }

    /// <summary>
    /// Every declaration of the style rules and the <c>@page</c> rules read so far, with the addresses in
    /// them already resolved from the sheet each was written in; a block shared by several selectors once.
    /// </summary>
    public IEnumerable<KeyValuePair<string, string>> Declarations()
    {
        CssDeclarations? last = null;
        foreach (var rule in _rules)
        {
            if (ReferenceEquals(rule.Declarations, last))
                continue;

            last = rule.Declarations;
            foreach (var declaration in last.Normal.Concat(last.Important))
                yield return declaration;
        }

        foreach (var page in _pageRules)
        {
            foreach (var declaration in page.Declarations.Concat(page.MarginBoxes.Values.SelectMany(box => box)))
                yield return declaration;
        }
    }

    /// <summary>The <c>@font-face</c> rules of every sheet, in the order they were written.</summary>
    public IReadOnlyList<CssFontFace> FontFaces => _fontFaces;

    /// <summary>The <c>@page</c> rules of every sheet, in the order they were written.</summary>
    public IReadOnlyList<CssPageRule> PageRules => _pageRules;

    /// <summary>The custom properties registered with <c>@property</c>, by name; a later rule replaces an earlier one.</summary>
    public IReadOnlyDictionary<string, CssRegisteredProperty> RegisteredProperties => _properties;

    public void Add(string css) => Add(css, location: null);

    /// <summary>Adds a sheet read from <paramref name="location"/>, which its imports are resolved against.</summary>
    public void Add(string css, string? location)
    {
        var chain = new List<string>();
        if (location != null)
            chain.Add(location);

        Sheet(css, new Scope(location, _unlayered, 0, chain));
    }

    /// <summary>
    /// The addresses a sheet imports, as they are written, where their conditions hold — so that what
    /// lies on the network can be fetched all at once before the sheet is read.
    /// </summary>
    public List<string> ImportsOf(string css)
    {
        var imports = new List<string>();
        var text = CssText.StripComments(css);
        var i = 0;
        while (i < text.Length)
        {
            SkipSpaceAndMarkers(text, ref i);
            if (i >= text.Length || text[i] != '@')
                break;

            i++;
            var name = CssText.ReadName(text, ref i).ToLowerInvariant();
            var (prelude, blockStart, blockEnd) = AtRule(text, ref i, text.Length);
            if (blockStart >= 0 || name is not ("import" or "charset" or "layer"))
                break;

            if (name == "import" && Import(prelude) is { } import && Holds(import))
                imports.Add(import.Href);
        }

        return imports;
    }

    // ---- reading ----

    /// <summary>Where a sheet was read from, which layer its rules go into, and the sheets that imported it.</summary>
    private sealed record Scope(string? Location, Layer Layer, int Depth, List<string> Chain);

    private void Sheet(string css, Scope scope)
    {
        var text = CssText.StripComments(css);
        Rules(text, 0, text.Length, scope, nesting: 0, topLevel: true);
    }

    private void Rules(string text, int start, int end, Scope scope, int nesting, bool topLevel)
    {
        // @import must come before every other rule of its sheet but @charset and the @layer statements.
        var importsAllowed = topLevel;
        var i = start;
        while (i < end && _rules.Count < MaxRules)
        {
            // The markers of an HTML comment are allowed around a sheet, from when sheets were hidden that way.
            if (topLevel)
                SkipSpaceAndMarkers(text, ref i);
            else
                CssText.SkipSpace(text, ref i);

            if (i >= end)
                break;

            if (text[i] == '@')
            {
                i++;
                var name = CssText.ReadName(text, ref i).ToLowerInvariant();
                var (prelude, blockStart, blockEnd) = AtRule(text, ref i, end);
                if (blockStart < 0)
                {
                    if (name == "import" && importsAllowed)
                        ImportSheet(prelude, scope);
                    else if (name == "layer")
                        DeclareLayers(prelude, scope.Layer);
                    else if (name == "namespace")
                        importsAllowed = false;

                    continue;
                }

                importsAllowed = false;
                if (nesting < MaxNesting)
                    Block(name, prelude, text, blockStart, blockEnd, scope, nesting);

                continue;
            }

            var open = OpenOfRule(text, i, end);
            if (open < 0)
                break;

            var close = CssText.BlockEnd(text, open, end);
            if (StyleRule(text[i..open], text, open + 1, close, scope))
                importsAllowed = false;

            i = close + 1;
        }
    }

    private static void SkipSpaceAndMarkers(string text, ref int i)
    {
        while (true)
        {
            CssText.SkipSpace(text, ref i);
            if (text.AsSpan(i).StartsWith("<!--", StringComparison.Ordinal))
                i += 4;
            else if (text.AsSpan(i).StartsWith("-->", StringComparison.Ordinal))
                i += 3;
            else
                return;
        }
    }

    /// <summary>
    /// Reads an at-rule from after its name: its prelude, and its block where it has one (-1 where it ends
    /// at a semicolon instead). <paramref name="i"/> is left after the rule.
    /// </summary>
    private static (string Prelude, int BlockStart, int BlockEnd) AtRule(string text, ref int i, int end)
    {
        var start = i;
        for (var at = i; at < end; at++)
        {
            switch (text[at])
            {
                case '"' or '\'':
                    at = CssText.StringEnd(text, at) - 1;
                    break;
                case '\\':
                    at++;
                    break;
                case '(' or '[':
                    at = CssText.BlockEnd(text, at, end);
                    break;
                case ';':
                    i = at + 1;
                    return (text[start..at], -1, -1);
                case '{':
                    var close = CssText.BlockEnd(text, at, end);
                    i = Math.Min(close + 1, end);
                    return (text[start..at], at + 1, Math.Min(close, end));
                default:
                    break;
            }
        }

        i = end;
        return (text[start..end], -1, -1);
    }

    /// <summary>Where the block of the style rule that starts at <paramref name="start"/> opens, or -1.</summary>
    private static int OpenOfRule(string text, int start, int end)
    {
        for (var at = start; at < end; at++)
        {
            switch (text[at])
            {
                case '"' or '\'':
                    at = CssText.StringEnd(text, at) - 1;
                    break;
                case '\\':
                    at++;
                    break;
                case '(' or '[':
                    at = CssText.BlockEnd(text, at, end);
                    break;
                case '{':
                    return at;
                default:
                    break;
            }
        }

        return -1;
    }

    private void Block(string name, string prelude, string text, int start, int end, Scope scope, int nesting)
    {
        switch (name)
        {
            case "media":
                if (CssConditions.MediaMatches(prelude, MediaWidth, MediaHeight))
                    Rules(text, start, end, scope, nesting + 1, topLevel: false);
                break;

            case "supports":
                if (CssConditions.Supports(prelude.Trim(), SupportsProperty))
                    Rules(text, start, end, scope, nesting + 1, topLevel: false);
                break;

            case "layer":
            {
                // A block with no name is a layer of its own that nothing else can add to.
                var named = prelude.Trim();
                Layer? layer;
                if (named.Length == 0)
                    layer = scope.Layer.Anonymous();
                else if (named.Contains(',', StringComparison.Ordinal) || (layer = scope.Layer.Find(named)) == null)
                    break;

                Rules(text, start, end, scope with { Layer = layer }, nesting + 1, topLevel: false);
                break;
            }

            case "font-face":
                if (prelude.Trim().Length == 0 && _fontFaces.Count < MaxFontFaces)
                    _fontFaces.Add(new CssFontFace(ParseBlock(text[start..end], shorthands: false).ToDictionary(), scope.Location));
                break;

            case "page":
                Page(prelude, text[start..end], scope.Location);
                break;

            case "property":
                Property(prelude.Trim(), text[start..end]);
                break;

            default:
                // @keyframes, @counter-style, @font-feature-values, @container, @scope, @starting-style and
                // what CSS may yet add: nothing in them changes how a printed page looks here.
                break;
        }
    }

    /// <summary>
    /// A style rule. True where its selector could be read, which ends the place where @import may stand
    /// even if the rule holds no declarations.
    /// </summary>
    private bool StyleRule(string prelude, string text, int start, int end, Scope scope)
    {
        var selectors = new List<CssSelector>();
        if (!CssSelector.TryParseList(prelude.Trim(), selectors, MaxRules - _rules.Count) || selectors.Count == 0)
            return false;

        var declarations = Relocate(ParseBlock(text[start..end]), scope.Location);
        if (declarations.IsEmpty)
            return true;

        foreach (var selector in selectors)
        {
            if (selector.Never || _rules.Count >= MaxRules)
                continue;

            _rules.Add(new Rule(selector, declarations, scope.Layer, _rules.Count));
            HasPseudoElements |= selector.PseudoElement != null;
        }

        _index = null;
        return true;
    }

    // ---- @import ----

    private readonly record struct ImportRule(string Href, string? Layer, bool Layered, string? Supports, string Media);

    /// <summary>
    /// Reads what follows <c>@import</c>: an address, written as <c>url(…)</c> or as a string, then the
    /// layer it goes into, the condition of <c>supports()</c> and a list of media queries, each optional.
    /// </summary>
    private static ImportRule? Import(string prelude)
    {
        var text = prelude.Trim();
        var at = 0;
        string href;
        if (at < text.Length && text[at] is '"' or '\'')
        {
            href = CssText.ReadString(text, ref at);
        }
        else if (text.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            var close = CssText.BlockEnd(text, 3, text.Length);
            if (close >= text.Length)
                return null;

            var inner = text[4..close].Trim();
            var position = 0;
            href = inner.Length > 0 && inner[0] is '"' or '\'' ? CssText.ReadString(inner, ref position) : inner;
            at = close + 1;
        }
        else
        {
            return null;
        }

        CssText.SkipSpace(text, ref at);
        string? layer = null;
        var layered = false;
        if (text.AsSpan(at).StartsWith("layer", StringComparison.OrdinalIgnoreCase) &&
            (at + 5 == text.Length || text[at + 5] == '(' || CssText.IsSpace(text[at + 5])))
        {
            layered = true;
            at += 5;
            if (at < text.Length && text[at] == '(')
            {
                var close = CssText.BlockEnd(text, at, text.Length);
                if (close >= text.Length)
                    return null;

                layer = text[(at + 1)..close].Trim();
                if (layer.Length == 0)
                    return null;

                at = close + 1;
            }

            CssText.SkipSpace(text, ref at);
        }

        string? supports = null;
        if (text.AsSpan(at).StartsWith("supports(", StringComparison.OrdinalIgnoreCase))
        {
            var close = CssText.BlockEnd(text, at + 8, text.Length);
            if (close >= text.Length)
                return null;

            supports = text[(at + 9)..close].Trim();
            at = close + 1;
        }

        return new ImportRule(href.Trim(), layer, layered, supports, text[at..].Trim());
    }

    /// <summary>Whether the conditions an import is written with hold.</summary>
    private bool Holds(ImportRule import)
    {
        // supports() takes a condition, or a declaration on its own without brackets around it.
        if (import.Supports is { } supports &&
            !CssConditions.Supports(supports, SupportsProperty) && !CssConditions.Supports("(" + supports + ")", SupportsProperty))
        {
            return false;
        }

        return CssConditions.MediaMatches(import.Media, MediaWidth, MediaHeight);
    }

    private void ImportSheet(string prelude, Scope scope)
    {
        if (Loader == null || Import(prelude) is not { } import || import.Href.Length == 0 || !Holds(import))
            return;

        if (scope.Depth >= MaxImportDepth || _imports >= MaxImports)
            return;

        // Every import tried counts, whether or not it leads anywhere: a sheet of thousands of imports of
        // what is not there, or of itself, is otherwise looked up thousands of times.
        _imports++;
        var text = Loader(import.Href, scope.Location, out var location);
        if (text == null)
            return;

        // A sheet that imports itself, directly or through others, would never end; that import is skipped,
        // as a browser skips it. The same sheet imported twice side by side is read twice, as it is there.
        if (location != null && scope.Chain.Contains(location, StringComparer.Ordinal))
            return;

        _importedLength += text.Length;
        if (_importedLength > MaxImportedLength)
            return;

        var layer = scope.Layer;
        if (import.Layered)
        {
            var named = import.Layer is { } name ? layer.Find(name) : layer.Anonymous();
            if (named == null)
                return;

            layer = named;
        }

        var chain = new List<string>(scope.Chain);
        if (location != null)
            chain.Add(location);

        Sheet(text, new Scope(location, layer, scope.Depth + 1, chain));
    }

    // ---- @layer ----

    /// <summary>
    /// A cascade layer. Layers are ordered by where they are first named, a layer's own layers before the
    /// rules it holds itself, and the rules in no layer at all after every layer — so that for ordinary
    /// declarations an unlayered rule wins over any layered one, and for important ones the other way round.
    /// </summary>
    private sealed class Layer(Layer? parent, string? name)
    {
        private readonly List<Layer> _children = [];

        /// <summary>How many layers the sheet has named so far; the layers of one sheet share the count.</summary>
        private readonly StrongBox<int> _count = parent?._count ?? new StrongBox<int>();

        public Layer? Parent { get; } = parent;

        public string? Name { get; } = name;

        public int Rank { get; set; }

        /// <summary>The layer a dotted name such as "framework.base" stands for, named here for the first time if need be.</summary>
        public Layer? Find(string dotted)
        {
            var layer = this;
            foreach (var part in dotted.Split('.'))
            {
                var name = part.Trim();
                var at = 0;
                if (!CssText.StartsName(name, at) || CssText.ReadName(name, ref at).Length != name.Length || _count.Value >= MaxLayers)
                    return null;

                layer = layer.Child(name);
            }

            return layer;
        }

        public Layer Anonymous()
        {
            var layer = new Layer(this, null);
            _children.Add(layer);
            _count.Value++;
            return layer;
        }

        private Layer Child(string name)
        {
            foreach (var child in _children)
            {
                if (child.Name == name)
                    return child;
            }

            var layer = new Layer(this, name);
            _children.Add(layer);
            _count.Value++;
            return layer;
        }

        /// <summary>Numbers this layer and those inside it in the order they weigh in, from <paramref name="next"/> on.</summary>
        public int Number(int next)
        {
            foreach (var child in _children)
                next = child.Number(next);

            Rank = next;
            return next + 1;
        }
    }

    /// <summary>How many layers a document may name, which keeps a list of a million names from growing without end.</summary>
    private const int MaxLayers = 4096;

    private static void DeclareLayers(string prelude, Layer parent)
    {
        foreach (var name in prelude.Split(','))
        {
            if (name.Trim().Length > 0)
                parent.Find(name.Trim());
        }
    }

    // ---- @page and @property ----

    /// <summary>The boxes in the margins of a page that <c>@page</c> may give content to.</summary>
    private static readonly HashSet<string> MarginBoxes = new(StringComparer.Ordinal)
    {
        "top-left-corner", "top-left", "top-center", "top-right", "top-right-corner",
        "bottom-left-corner", "bottom-left", "bottom-center", "bottom-right", "bottom-right-corner",
        "left-top", "left-middle", "left-bottom", "right-top", "right-middle", "right-bottom",
    };

    private void Page(string prelude, string block, string? location)
    {
        var selectors = new List<(string? Name, string[] Pseudos)>();
        foreach (var part in CssText.SplitTopLevel(prelude, ','))
        {
            if (PageSelector(part.Trim()) is not { } selector)
                return; // one selector the reader cannot read drops the rule, as for style rules

            selectors.Add(selector);
        }

        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        var important = new HashSet<string>(StringComparer.Ordinal);
        var boxes = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var i = 0;
        while (i < block.Length)
        {
            CssText.SkipSpace(block, ref i);
            if (i >= block.Length)
                break;

            if (block[i] == '@')
            {
                i++;
                var name = CssText.ReadName(block, ref i).ToLowerInvariant();
                var (_, start, end) = AtRule(block, ref i, block.Length);
                if (start >= 0 && MarginBoxes.Contains(name))
                    boxes[name] = Relocate(ParseBlock(block[start..end]), location).ToDictionary();

                continue;
            }

            var stop = DeclarationEnd(block, i, out var nested);
            if (!nested)
                Declaration(block[i..stop], declarations, important, shorthands: true);

            i = stop + 1;
        }

        if (location != null)
        {
            foreach (var (property, value) in declarations.ToArray())
                declarations[property] = Relocate(value, location);
        }

        foreach (var (name, pseudos) in selectors)
        {
            if (_pageRules.Count >= MaxPageRules)
                break;

            var specificity = (name != null ? CssSelector.IdWeight : 0) +
                (pseudos.Count(p => p is "first" or "blank") * CssSelector.ClassWeight) +
                pseudos.Count(p => p is "left" or "right");

            _pageRules.Add(new CssPageRule
            {
                Name = name,
                PseudoClasses = pseudos,
                Specificity = specificity,
                Order = _pageRules.Count,
                Declarations = declarations,
                MarginBoxes = boxes,
                Location = location,
            });
        }
    }

    /// <summary>A page selector: an optional name, then any of <c>:first</c>, <c>:left</c>, <c>:right</c> and <c>:blank</c>.</summary>
    private static (string? Name, string[] Pseudos)? PageSelector(string text)
    {
        var at = 0;
        string? name = null;
        if (CssText.StartsName(text, at))
            name = CssText.ReadName(text, ref at);

        var pseudos = new List<string>();
        while (at < text.Length)
        {
            if (text[at] != ':' || !CssText.StartsName(text, at + 1))
                return null;

            at++;
            var pseudo = CssText.ReadName(text, ref at).ToLowerInvariant();
            if (pseudo is not ("first" or "left" or "right" or "blank"))
                return null;

            pseudos.Add(pseudo);
        }

        return (name, [.. pseudos]);
    }

    private void Property(string name, string block)
    {
        if (!name.StartsWith("--", StringComparison.Ordinal) || name.Length < 3 || name.AsSpan().ContainsAny(" \t\n\r\f"))
            return;

        var descriptors = ParseBlock(block, shorthands: false).ToDictionary();

        // A registration must say what the value looks like and whether it is inherited, and give a value
        // to start from unless anything at all may be written; one that does not is no registration.
        if (!descriptors.TryGetValue("syntax", out var syntax) || !descriptors.TryGetValue("inherits", out var inherits))
            return;

        var any = syntax.Trim().Trim('"', '\'').Trim() == "*";
        var initial = descriptors.GetValueOrDefault("initial-value");
        if (!any && initial == null)
            return;

        var inherited = inherits.Trim().ToLowerInvariant();
        if (inherited is not ("true" or "false"))
            return;

        _properties[name] = new CssRegisteredProperty(name, inherited == "true", initial);
    }

    // ---- declarations ----

    /// <summary>The declarations of a block as one dictionary, the important ones winning over the rest.</summary>
    public static Dictionary<string, string> ParseDeclarations(string text) => ParseBlock(text).ToDictionary();

    // ---- addresses ----

    /// <summary>
    /// The declarations of a sheet read from <paramref name="location"/> with every <c>url()</c> in them
    /// resolved from there, as CSS resolves an address against the sheet it is written in rather than the
    /// document: a picture beside a linked sheet is found beside it, and one a sheet on the network names
    /// relatively is on the network too.
    /// </summary>
    private CssDeclarations Relocate(CssDeclarations declarations, string? location)
    {
        if (location == null || ResolveAddress == null || declarations.IsEmpty)
            return declarations;

        return new CssDeclarations(Relocate(declarations.Normal, location), Relocate(declarations.Important, location));
    }

    private KeyValuePair<string, string>[] Relocate(KeyValuePair<string, string>[] declarations, string location)
    {
        KeyValuePair<string, string>[]? changed = null;
        for (var i = 0; i < declarations.Length; i++)
        {
            var value = Relocate(declarations[i].Value, location);
            if (!ReferenceEquals(value, declarations[i].Value))
            {
                changed ??= [.. declarations];
                changed[i] = new(declarations[i].Key, value);
            }
        }

        return changed ?? declarations;
    }

    /// <summary>
    /// A value with each <c>url()</c> in it resolved from <paramref name="location"/>, written in quotes; one
    /// that leads nowhere from there becomes an empty one. An address of a fragment alone names something in
    /// the document, wherever it is written, and is left as it is, as is data, which is where it is already.
    /// </summary>
    private string Relocate(string value, string location)
    {
        var at = value.IndexOf("url(", StringComparison.OrdinalIgnoreCase);
        if (at < 0 || ResolveAddress == null)
            return value;

        var result = new System.Text.StringBuilder();
        var from = 0;
        while (at >= 0)
        {
            var close = CssText.BlockEnd(value, at + 3, value.Length);
            var inner = value[(at + 4)..Math.Min(close, value.Length)].Trim().Trim('"', '\'').Trim();
            var named = at == 0 || !(char.IsLetterOrDigit(value[at - 1]) || value[at - 1] is '-' or '_');
            var address = named && inner.Length > 0 && inner[0] != '#' && !inner.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                ? ResolveAddress(inner, location) ?? string.Empty
                : inner;
            if (!string.Equals(address, inner, StringComparison.Ordinal))
            {
                result.Append(value, from, at - from).Append("url(\"").Append(address.Replace("\"", "%22", StringComparison.Ordinal)).Append("\")");
                from = Math.Min(close + 1, value.Length);
            }

            at = value.IndexOf("url(", Math.Min(close + 1, value.Length), StringComparison.OrdinalIgnoreCase);
        }

        return from == 0 ? value : result.Append(value, from, value.Length - from).ToString();
    }

    /// <summary>
    /// Reads the declarations of a block or a style attribute. A declaration CSS would not accept — with no
    /// name, a value of nothing, or a "!" that is not "!important" — is dropped, as a browser drops it,
    /// and so is a rule nested inside the block. <paramref name="shorthands"/> is false for the descriptors
    /// of an at-rule, where a <c>font</c> is no shorthand: <c>@font-face</c> has a <c>font-family</c> of its own.
    /// </summary>
    public static CssDeclarations ParseBlock(string text, bool shorthands = true)
    {
        if (text.Contains("/*", StringComparison.Ordinal))
            text = CssText.StripComments(text);

        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        var important = new HashSet<string>(StringComparer.Ordinal);
        var i = 0;
        while (i < text.Length)
        {
            var stop = DeclarationEnd(text, i, out var nested);
            if (!nested)
                Declaration(text[i..stop], declarations, important, shorthands);

            i = stop + 1;
        }

        if (declarations.Count == 0)
            return CssDeclarations.Empty;

        if (important.Count == 0)
            return new CssDeclarations([.. declarations], []);

        return new CssDeclarations(
            [.. declarations.Where(d => !important.Contains(d.Key))],
            [.. declarations.Where(d => important.Contains(d.Key))]);
    }

    /// <summary>
    /// Where the declaration that starts at <paramref name="start"/> ends: at a semicolon outside strings
    /// and brackets, or at the end of a block nested in its place, which is then no declaration at all.
    /// </summary>
    private static int DeclarationEnd(string text, int start, out bool nested)
    {
        nested = false;
        for (var at = start; at < text.Length; at++)
        {
            switch (text[at])
            {
                case '"' or '\'':
                    at = CssText.StringEnd(text, at) - 1;
                    break;
                case '\\':
                    at++;
                    break;
                case '(' or '[':
                    at = CssText.BlockEnd(text, at, text.Length);
                    break;
                case '{':
                    nested = true;
                    return CssText.BlockEnd(text, at, text.Length);
                case ';':
                    return at;
                default:
                    break;
            }
        }

        return text.Length;
    }

    private static void Declaration(string part, Dictionary<string, string> into, HashSet<string> important, bool shorthands)
    {
        var colon = CssText.IndexOfTopLevel(part, ':', 0, part.Length);
        if (colon <= 0)
            return;

        var name = part[..colon].Trim();
        var value = part[(colon + 1)..].Trim();
        var custom = name.StartsWith("--", StringComparison.Ordinal);
        if (!custom)
        {
            var at = 0;
            if (!CssText.StartsName(name, at) || CssText.ReadName(name, ref at).Length == 0 || at != name.Length)
                return;

            name = name.ToLowerInvariant();
        }
        else if (name.Length < 3 || name.AsSpan().ContainsAny(" \t\n\r\f"))
        {
            return;
        }

        var bang = LastTopLevelBang(value);
        var isImportant = false;
        if (bang >= 0 && value.AsSpan(bang + 1).Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
        {
            isImportant = true;
            value = value[..bang].TrimEnd();
            bang = LastTopLevelBang(value);
        }

        // Any other "!" makes the declaration invalid, as the "!ie" of old hacks did, except in a custom
        // property, which may hold anything at all.
        if ((bang >= 0 && !custom) || (value.Length == 0 && !custom))
            return;

        // The font shorthand is written out as its longhands where it is read, so that each is weighed against
        // the longhands other declarations and rules write, by importance, specificity and order, as CSS weighs it.
        if (name == "font" && shorthands)
        {
            if (CssFont.Expand(value) is { } longhands)
            {
                for (var i = 0; i < longhands.Length; i++)
                    Set(CssFont.Longhands[i], longhands[i], isImportant, into, important);
            }

            return;
        }

        Set(name, value, isImportant, into, important);
    }

    private static void Set(string name, string value, bool isImportant, Dictionary<string, string> into, HashSet<string> important)
    {
        // An important declaration is not undone by an ordinary one later in the same block.
        if (!isImportant && important.Contains(name))
            return;

        // A declaration written again later is the one that counts, and it takes its place at the end.
        into.Remove(name);
        into[name] = value;
        if (isImportant)
            important.Add(name);
    }

    private static int LastTopLevelBang(string value)
    {
        var last = -1;
        var at = 0;
        while (true)
        {
            var next = CssText.IndexOfTopLevel(value, '!', at, value.Length);
            if (next < 0)
                return last;

            last = next;
            at = next + 1;
        }
    }

    // ---- matching ----

    private sealed class Rule(CssSelector selector, CssDeclarations declarations, Layer layer, int order)
    {
        public CssSelector Selector { get; } = selector;

        public CssDeclarations Declarations { get; } = declarations;

        public Layer Layer { get; } = layer;

        public int Order { get; } = order;

        /// <summary>Where the rule stands among the important ones, which weigh their layers the other way round.</summary>
        public int ImportantRank { get; set; }
    }

    /// <summary>
    /// The rules in the order their ordinary declarations are applied, weakest first, and filed by what
    /// the element they apply to must be: its id, one of its classes, or its tag. An element is matched
    /// only against the rules that could apply to it, which keeps a large sheet cheap on a large document.
    /// </summary>
    private sealed class Index
    {
        public required Rule[] Sorted { get; init; }

        public Dictionary<string, List<int>> ById { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, List<int>> ByClass { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, List<int>> ByTag { get; } = new(StringComparer.Ordinal);

        public List<int> Universal { get; } = [];

        public List<int> Pseudo { get; } = [];
    }

    private Index Prepare()
    {
        if (_index != null)
            return _index;

        _unlayered.Number(0);
        var sorted = _rules
            .OrderBy(r => r.Layer.Rank)
            .ThenBy(r => r.Selector.Specificity)
            .ThenBy(r => r.Order)
            .ToArray();

        var important = sorted
            .Where(r => r.Declarations.Important.Length > 0)
            .OrderByDescending(r => r.Layer.Rank)
            .ThenBy(r => r.Selector.Specificity)
            .ThenBy(r => r.Order);
        var rank = 0;
        foreach (var rule in important)
            rule.ImportantRank = rank++;

        var index = new Index { Sorted = sorted };
        for (var i = 0; i < sorted.Length; i++)
        {
            var selector = sorted[i].Selector;
            if (selector.PseudoElement != null)
            {
                index.Pseudo.Add(i);
                continue;
            }

            var subject = selector.Subject;
            if (subject.Id != null)
                File(index.ById, subject.Id, i);
            else if (subject.Classes.Length > 0)
                File(index.ByClass, subject.Classes[0], i);
            else if (subject.Tag != null)
                File(index.ByTag, subject.Tag, i);
            else
                index.Universal.Add(i);
        }

        return _index = index;

        static void File(Dictionary<string, List<int>> into, string key, int rule)
        {
            if (!into.TryGetValue(key, out var list))
                into[key] = list = [];

            list.Add(rule);
        }
    }

    /// <summary>Collects the declarations that apply to a single element of a drawing, weakest rule first.</summary>
    public void Apply(StyleTarget target, Dictionary<string, string> into) => Apply([target], into);

    /// <summary>
    /// Collects the declarations that apply to the last element of <paramref name="path"/>, which runs
    /// from the root of a drawing to the element itself so that combinators can be matched.
    /// </summary>
    public void Apply(IReadOnlyList<StyleTarget> path, Dictionary<string, string> into, string? pseudo = null)
    {
        if (_rules.Count == 0 || path.Count == 0)
            return;

        TargetElement? element = null;
        foreach (var target in path)
            element = new TargetElement(target, element);

        Apply(element!, into, pseudo);
    }

    /// <summary>
    /// Collects the declarations that apply to an element, or to what <paramref name="pseudo"/> gives it
    /// before or after its content, in the order CSS weighs them: ordinary declarations by layer,
    /// specificity and order, then those of the style attribute, then the important ones, and last the
    /// important ones of the style attribute.
    /// </summary>
    public void Apply(IStyledElement element, Dictionary<string, string> into, string? pseudo = null, CssDeclarations? inline = null)
    {
        if (_rules.Count == 0)
        {
            if (inline != null)
            {
                Write(into, inline.Normal);
                Write(into, inline.Important);
            }

            return;
        }

        var index = Prepare();
        var matched = _matched;
        matched.Clear();
        if (pseudo != null)
        {
            foreach (var i in index.Pseudo)
            {
                var selector = index.Sorted[i].Selector;
                if (selector.PseudoElement == pseudo && selector.Matches(element, _context))
                    matched.Add(i);
            }
        }
        else
        {
            if (element.Id is { } id && index.ById.TryGetValue(id, out var byId))
                Match(index, byId, element);

            if (index.ByClass.Count > 0)
            {
                foreach (var name in element.ClassList)
                {
                    if (index.ByClass.TryGetValue(name, out var byClass))
                        Match(index, byClass, element);
                }
            }

            if (index.ByTag.TryGetValue(element.Tag, out var byTag))
                Match(index, byTag, element);

            Match(index, index.Universal, element);

            // The lists are each in order, but not with one another.
            matched.Sort();
        }

        var important = 0;
        foreach (var i in matched)
        {
            var declarations = index.Sorted[i].Declarations;
            Write(into, declarations.Normal);
            if (declarations.Important.Length > 0)
                important++;
        }

        if (inline != null)
            Write(into, inline.Normal);

        if (important > 0)
        {
            // Important declarations weigh their layers the other way round, so they are put in their own
            // order; an element meets few of them, and they are few enough to sort where they are.
            var rules = new Rule[important];
            var at = 0;
            foreach (var i in matched)
            {
                if (index.Sorted[i].Declarations.Important.Length > 0)
                    rules[at++] = index.Sorted[i];
            }

            Array.Sort(rules, static (a, b) => a.ImportantRank.CompareTo(b.ImportantRank));
            foreach (var rule in rules)
                Write(into, rule.Declarations.Important);
        }

        if (inline != null)
            Write(into, inline.Important);
    }

    /// <summary>Notes which of the candidate rules match the element.</summary>
    private void Match(Index index, List<int> candidates, IStyledElement element)
    {
        foreach (var i in candidates)
        {
            if (index.Sorted[i].Selector.Matches(element, _context))
                _matched.Add(i);
        }
    }

    private static void Write(Dictionary<string, string> into, KeyValuePair<string, string>[] declarations)
    {
        foreach (var (name, value) in declarations)
            Write(into, name, value);
    }

    /// <summary>
    /// Writes a declaration over those of weaker rules. A shorthand sets every property it stands for, so
    /// what they said of one side is gone: after <c>border-bottom: 1px solid</c>, a later <c>border: none</c>
    /// leaves no line below either.
    /// </summary>
    internal static void Write(Dictionary<string, string> into, string name, string value)
    {
        if (name is "margin" or "padding" or "border" or "border-top" or "border-right" or "border-bottom" or "border-left" or
            "border-width" or "border-style" or "border-color" or "border-radius")
        {
            var replaces = false;
            foreach (var earlier in into.Keys)
            {
                if (Replaces(name, earlier))
                {
                    replaces = true;
                    break;
                }
            }

            if (replaces)
            {
                // The order the properties were written in counts where logical ones are settled, and a
                // dictionary gives the place of a removed entry to the next one added, so it is filled anew.
                var kept = new KeyValuePair<string, string>[into.Count];
                var count = 0;
                foreach (var entry in into)
                {
                    if (entry.Key != name && !Replaces(name, entry.Key))
                        kept[count++] = entry;
                }

                into.Clear();
                foreach (var entry in kept.AsSpan(0, count))
                    into.Add(entry.Key, entry.Value);
            }
        }

        into[name] = value;
    }

    /// <summary>Whether a shorthand sets a property, and so takes the place of what was said of it before.</summary>
    private static bool Replaces(string shorthand, string property)
    {
        if (property.Length <= shorthand.Length && shorthand is not ("border-width" or "border-style" or "border-color" or "border-radius"))
            return false;

        if (shorthand is "margin" or "padding")
            return property[shorthand.Length] == '-' && property.StartsWith(shorthand, StringComparison.Ordinal);

        if (property == shorthand || !property.StartsWith("border-", StringComparison.Ordinal) ||
            property.StartsWith("border-image", StringComparison.Ordinal))
            return false;

        var radius = property.EndsWith("-radius", StringComparison.Ordinal);
        return shorthand switch
        {
            "border" => !radius && property is not ("border-collapse" or "border-spacing"),
            "border-radius" => radius,
            "border-width" => property.EndsWith("-width", StringComparison.Ordinal),
            "border-style" => property.EndsWith("-style", StringComparison.Ordinal),
            "border-color" => property.EndsWith("-color", StringComparison.Ordinal),
            _ => !radius && property[shorthand.Length] == '-' && property.StartsWith(shorthand, StringComparison.Ordinal),
        };
    }

    /// <summary>
    /// An element of a drawing, which knows its ancestors from the path it was reached by but nothing of
    /// its siblings: a rule that asks about them does not apply to it.
    /// </summary>
    private sealed class TargetElement(StyleTarget target, TargetElement? parent) : IStyledElement
    {
        public string Tag => target.Tag;

        public string? Id => target.Id;

        public string[] ClassList => target.Classes;

        public bool HasClass(string name) => Array.IndexOf(target.Classes, name) >= 0;

        public string? Attribute(string name) => target.Attributes?.GetValueOrDefault(name);

        public IStyledElement? ParentElement => parent;

        public IStyledElement? PreviousElement => null;

        public IStyledElement? NextElement => null;

        public IStyledElement? FirstChildElement => null;

        public int ElementIndex => target.Index;

        public int ElementCount => target.Count;

        public int TypeIndex => 0;

        public int TypeCount => 0;

        public bool IsEmpty => false;

        public bool IsRoot => false;

        public bool IsHtml => false;
    }
}
