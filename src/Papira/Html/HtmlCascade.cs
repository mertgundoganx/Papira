using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// How the declarations of an element are settled: the defaults of its tag, the attributes that carry
/// presentation, the rules of the style sheets and its own style attribute, weighed as CSS weighs them;
/// then the custom properties it inherits and sets, the <c>var()</c> that use them, and the keywords
/// <c>inherit</c>, <c>initial</c>, <c>unset</c> and <c>revert</c>.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>
    /// The properties Papira reads from a declaration, which is what <c>@supports (property: value)</c> is
    /// answered with. A property added to the layout is added here, beside where the others are read.
    /// </summary>
    private static readonly HashSet<string> Properties = new(StringComparer.Ordinal)
    {
        "align-items", "align-self", "background", "background-color", "border", "border-bottom", "border-color",
        "border-left", "border-radius", "border-right", "border-style", "border-top", "border-width", "bottom",
        "box-shadow", "box-sizing", "break-after", "break-before", "break-inside", "color", "column-gap", "content",
        "display", "flex", "flex-basis", "flex-direction", "flex-flow", "flex-grow", "flex-shrink", "flex-wrap", "font",
        "font-family", "font-feature-settings", "font-size", "font-style", "font-variant", "font-variant-caps",
        "font-variant-ligatures", "font-variant-numeric", "font-weight", "gap", "grid-column-gap", "grid-gap", "grid-row-gap",
        "grid-template-columns", "height", "justify-content", "left", "letter-spacing", "line-height",
        "list-style-type", "margin", "margin-bottom", "margin-left", "margin-right", "margin-top", "max-height",
        "max-width", "min-height", "min-width", "object-fit", "orphans", "padding", "padding-bottom", "padding-left",
        "padding-right", "padding-top", "page", "page-break-after", "page-break-before", "page-break-inside", "position",
        "right", "row-gap", "string-set", "text-align", "text-decoration", "text-decoration-line", "text-transform", "top",
        "transform", "visibility", "white-space", "widows", "width", "direction", "unicode-bidi",
        "margin-inline-start", "margin-inline-end", "margin-block-start", "margin-block-end", "margin-inline", "margin-block",
        "padding-inline-start", "padding-inline-end", "padding-block-start", "padding-block-end", "padding-inline", "padding-block",
        "border-inline-start", "border-inline-end", "border-block-start", "border-block-end", "inset-inline-start", "inset-inline-end",
        "inline-size", "block-size",
    };

    /// <summary>
    /// The properties CSS passes from an element to the elements inside it. Those Papira keeps in
    /// <see cref="HtmlStyle"/> are inherited there; <c>inherit</c> on one of them only has to step aside.
    /// <c>text-decoration</c> is not inherited in CSS, but its line is drawn under everything inside, which
    /// is how Papira passes it on.
    /// </summary>
    private static readonly HashSet<string> InheritedProperties = new(StringComparer.Ordinal)
    {
        "color", "font", "font-family", "font-size", "font-style", "font-weight", "font-variant", "font-variant-caps",
        "font-variant-ligatures", "font-variant-numeric", "font-variant-east-asian", "font-variant-alternates",
        "font-variant-position", "font-variant-emoji", "font-feature-settings", "font-variation-settings", "font-kerning",
        "font-stretch", "font-size-adjust", "font-language-override", "font-optical-sizing", "line-height", "letter-spacing", "word-spacing",
        "text-align", "text-indent", "text-transform", "white-space", "list-style", "list-style-type",
        "list-style-position", "visibility", "direction", "quotes", "orphans", "widows", "text-shadow", "hyphens",
        "word-break", "overflow-wrap", "word-wrap", "tab-size", "caption-side", "border-collapse", "border-spacing",
        "empty-cells", "text-decoration", "text-decoration-line",
    };

    /// <summary>
    /// What the inherited properties are where nothing says otherwise, as values <see cref="Inherit"/>
    /// reads. <c>initial</c> has to say it, because the value would otherwise come from the parent.
    /// </summary>
    private static readonly Dictionary<string, string> InitialValues = new(StringComparer.Ordinal)
    {
        ["color"] = "#000000",
        ["font-size"] = "medium",
        ["font-style"] = "normal",
        ["font-weight"] = "normal",
        ["font-variant"] = "normal",
        ["font-variant-caps"] = "normal",
        ["font-variant-ligatures"] = "normal",
        ["font-variant-numeric"] = "normal",
        ["font-feature-settings"] = "normal",
        ["font-kerning"] = "auto",
        ["font-stretch"] = "normal",
        ["line-height"] = "normal",
        ["letter-spacing"] = "normal",
        ["text-align"] = "start",
        ["direction"] = "ltr",
        ["text-transform"] = "none",
        ["white-space"] = "normal",
        ["list-style-type"] = "disc",
        ["visibility"] = "visible",
        ["text-decoration"] = "none",
        ["text-decoration-line"] = "none",
        ["display"] = "inline",
    };

    /// <summary>The value <c>font-family: initial</c> is passed on as, which sends the family back to where the document started.</summary>
    private const string InitialFamily = "initial";

    /// <summary>
    /// How much text the <c>var()</c> of one document may write in all. A template writes a few thousand
    /// characters this way; properties built from properties built from properties could write billions.
    /// </summary>
    private const long MaxSubstitution = 64L * 1024 * 1024;

    private long _substitutionBudget = MaxSubstitution;

    /// <summary>What has been settled for an element: its declarations and the custom properties it has.</summary>
    internal sealed class Computed(Dictionary<string, string> declarations, CustomProperties? custom, bool ownsCustom)
    {
        public Dictionary<string, string> Declarations { get; } = declarations;

        /// <summary>
        /// True where settling the element wrote custom properties or <c>var()</c>, which spends what the
        /// document may write that way: such an element is settled once and kept, so that the budget is not
        /// spent again each time the layout asks for it.
        /// </summary>
        public bool Substitutes { get; init; }

        /// <summary>Whether the element reads right to left, which says which sides its logical properties stand for.</summary>
        public bool RightToLeft { get; set; }

        /// <summary>The custom properties of the element, which it shares with its parent where it sets none.</summary>
        public CustomProperties? Custom { get; } = custom;

        /// <summary>True where <see cref="Custom"/> holds what the element sets itself, rather than what it shares.</summary>
        public bool OwnsCustom { get; } = ownsCustom;
    }

    /// <summary>
    /// The custom properties an element sets, resolved, and those of its parent behind them. A value of
    /// null is one that is invalid where it was set — a cycle, or a <c>var()</c> with nothing to stand for.
    /// </summary>
    internal sealed class CustomProperties(Dictionary<string, string?> own, CustomProperties? parent)
    {
        public Dictionary<string, string?> Own { get; } = own;

        public string? Find(string name)
        {
            for (var level = this; level != null; level = level.Parent)
            {
                if (level.Own.TryGetValue(name, out var value))
                    return value;
            }

            return null;
        }

        private CustomProperties? Parent { get; } = parent;
    }

    /// <summary>
    /// Everything that applies to an element: the defaults of its tag, the attributes that carry
    /// presentation, the rules of the style sheets and finally its own style attribute.
    /// </summary>
    private Dictionary<string, string> Declarations(HtmlNode node)
    {
        return Compute(node).Declarations;
    }

    /// <summary>
    /// The elements settled last that hold others, each inside the one before: the ancestors of the
    /// element being laid out, which are what it inherits from. The document is laid out from the top
    /// down, so the parent asked for is nearly always the last of them.
    /// </summary>
    /// <remarks>
    /// What was settled is kept here rather than on the elements: written into an element that has lived
    /// through a collection of garbage, it would have every following collection look at that element
    /// again, and a long table would make each of them slower. An element asked for again after the
    /// document has moved past it is settled again, as it always was — unless settling it spent some of
    /// what <c>var()</c> may write, in which case it is kept on the element after all.
    /// </remarks>
    private readonly List<(HtmlNode Node, Computed Computed)> _ancestors = [];

    private Computed Compute(HtmlNode node)
    {
        if (node.Computed is { } kept)
            return kept;

        if (node.HasElements && Settled(node) is { } known)
            return known;

        // The parent is settled first: custom properties and "inherit" are answered from it. Settling it
        // leaves it last among the ancestors.
        Computed? parent;
        if (((IStyledElement)node).ParentElement is HtmlNode above)
        {
            parent = Compute(above);
        }
        else
        {
            parent = null;
            _ancestors.Clear();
        }

        var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node.PseudoDeclarations is { } pseudo)
        {
            // The box a rule puts before or after an element is styled by that rule and inherits the rest.
            foreach (var (property, value) in pseudo)
                declarations[property] = value;
        }
        else
        {
            foreach (var (property, value) in HtmlDefaults.For(node))
                declarations[property] = value;

            if (options.Quirks)
            {
                foreach (var (property, value) in HtmlDefaults.QuirksFor(node.Tag))
                    declarations[property] = value;
            }

            Presentation(node, declarations);
            Directionality(node, declarations);
            var inline = node.Attribute("style") is { Length: > 0 } style ? StyleSheet.ParseBlock(style) : null;
            _sheet.Apply(node, declarations, inline: inline);
        }

        var computed = Resolve(node, declarations, parent);
        LowerKeywords(declarations);
        computed.RightToLeft = ReadsRightToLeft(declarations, parent);
        Logical(node, declarations, computed.RightToLeft);
        if (computed.Substitutes)
            node.Computed = computed;
        else if (node.HasElements)
            _ancestors.Add((node, computed));

        return computed;
    }

    /// <summary>
    /// The properties whose values are only keywords, which CSS reads whatever their case: <c>display: BLOCK</c>
    /// is <c>display: block</c>. They are written in lower case once, where they are settled, so that the
    /// layout can compare them as they are. Values that hold names or text — a family, <c>content</c> — keep theirs.
    /// </summary>
    private static readonly HashSet<string> KeywordProperties = new(StringComparer.Ordinal)
    {
        "display", "position", "float", "clear", "visibility", "overflow", "overflow-x", "overflow-y",
        "text-align", "text-align-last", "text-transform", "white-space", "font-style", "box-sizing",
        "flex-direction", "flex-wrap", "flex-flow", "justify-content", "justify-items", "justify-self", "align-items",
        "align-self", "align-content", "break-before", "break-after", "break-inside", "page-break-before",
        "page-break-after", "page-break-inside", "table-layout", "border-collapse", "caption-side", "empty-cells",
        "vertical-align", "direction", "unicode-bidi", "word-break", "overflow-wrap", "word-wrap", "hyphens",
        "object-fit", "list-style-position", "text-decoration-style", "column-span", "column-fill", "writing-mode",
        "border-style", "border-top-style", "border-right-style", "border-bottom-style", "border-left-style",
        "font-variant", "font-variant-caps", "font-kerning", "line-break", "font-stretch",
    };

    /// <summary>Writes the values of <see cref="KeywordProperties"/> in lower case, where any is not.</summary>
    private static void LowerKeywords(Dictionary<string, string> declarations)
    {
        List<string>? upper = null;
        foreach (var (name, value) in declarations)
        {
            if (value.AsSpan().ContainsAnyInRange('A', 'Z') && KeywordProperties.Contains(name))
                (upper ??= []).Add(name);
        }

        if (upper == null)
            return;

        foreach (var name in upper)
            declarations[name] = declarations[name].ToLowerInvariant();
    }

    /// <summary>
    /// What was settled for an element still among the ancestors, which are cut back to it: those after
    /// it belong to a part of the document that has been laid out. The parser nests a document at most 64
    /// levels deep, so there are never many to look through.
    /// </summary>
    private Computed? Settled(HtmlNode node)
    {
        for (var i = _ancestors.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_ancestors[i].Node, node))
            {
                _ancestors.RemoveRange(i + 1, _ancestors.Count - i - 1);
                return _ancestors[i].Computed;
            }
        }

        return null;
    }

    /// <summary>
    /// Settles the custom properties the declarations set, replaces the <c>var()</c> of the others, and
    /// answers the keywords every property accepts. <paramref name="parent"/> is what the element inherits from.
    /// </summary>
    private Computed Resolve(HtmlNode node, Dictionary<string, string> declarations, Computed? parent)
    {
        Dictionary<string, string>? own = null;
        var keywords = false;
        foreach (var (name, value) in declarations)
        {
            if (name.StartsWith("--", StringComparison.Ordinal))
                (own ??= new(StringComparer.Ordinal))[name] = value;
            else
                keywords |= CssText.HasVariable(value) || IsKeyword(value);
        }

        var custom = parent?.Custom;
        var owns = false;
        if (own != null)
        {
            foreach (var name in own.Keys)
                declarations.Remove(name);

            custom = new CustomProperties(Custom(own, parent), parent?.Custom);
            owns = true;
        }

        var computed = new Computed(declarations, custom, owns) { Substitutes = owns || keywords };
        if (keywords)
            SettleValues(node, computed, parent);

        return computed;
    }

    /// <summary>Replaces the <c>var()</c> and the keywords in what an element declares.</summary>
    private void SettleValues(HtmlNode node, Computed computed, Computed? parent)
    {
        var declarations = computed.Declarations;
        List<(string Name, string? Value)>? changes = null;

        // The longhands of one font shorthand share its value, which is read once for all of them.
        (string Value, string[]? Longhands)? font = null;
        foreach (var (name, value) in declarations)
        {
            var settled = value;
            if (CssFont.IsPending(value))
            {
                if (!ReferenceEquals(font?.Value, value))
                    font = (value, Shorthand(computed, value));

                settled = CssFont.Settle(name, font.Value.Longhands);
            }
            else if (CssText.HasVariable(settled))
            {
                settled = CssText.Substitute(settled, variable => Variable(computed, variable), ref _substitutionBudget)?.Trim();
            }

            // A var() with nothing to stand for makes the declaration invalid where it is used, which CSS
            // treats as "unset"; a keyword says the same in so many words.
            var keyword = settled == null ? "unset" : IsKeyword(settled) ? settled.Trim().ToLowerInvariant() : null;
            if (keyword != null)
                settled = Keyword(node, name, keyword, parent);

            if (!ReferenceEquals(settled, value))
                (changes ??= []).Add((name, settled));
        }

        if (changes != null)
        {
            foreach (var (name, value) in changes)
            {
                if (value == null)
                    declarations.Remove(name);
                else
                    declarations[name] = value;
            }
        }
    }

    /// <summary>
    /// The longhands of a font shorthand that holds a <c>var()</c>, read with it replaced; null where the
    /// shorthand is then one CSS does not accept, which leaves each of them unset, as in a browser.
    /// </summary>
    private string[]? Shorthand(Computed? element, string pending) =>
        Substitute(element, CssFont.PendingShorthand(pending)) is { } text ? CssFont.Read(text) : null;

    /// <summary>True for a value that is one of the keywords every property takes.</summary>
    private static bool IsKeyword(string value)
    {
        if (value.Length is < 5 or > 16)
            return false;

        var word = value.AsSpan().Trim();
        return word.Equals("inherit", StringComparison.OrdinalIgnoreCase) || word.Equals("initial", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("unset", StringComparison.OrdinalIgnoreCase) || word.Equals("revert", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("revert-layer", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What a property set to a keyword stands for: a value, or null where the property is better left
    /// unsaid — an inherited one Papira passes down by itself, or one whose absence is its initial value.
    /// </summary>
    private string? Keyword(HtmlNode node, string name, string keyword, Computed? parent)
    {
        var inherited = InheritedProperties.Contains(name);

        // "revert" goes back to what the browser's own style sheet gives the element; "revert-layer" goes back
        // to the layer before, which for a sheet with one author is the same.
        if (keyword is "revert" or "revert-layer")
        {
            foreach (var (property, value) in HtmlDefaults.For(node.Tag))
            {
                if (property == name)
                    return value;
            }

            keyword = "unset";
        }

        if (keyword == "unset")
            keyword = inherited ? "inherit" : "initial";

        if (keyword == "inherit")
        {
            if (inherited)
                return null;

            if (parent?.Declarations.GetValueOrDefault(name) is { } value)
                return value;

            // A parent that says nothing of how it is displayed is displayed as its tag is.
            return name == "display" && parent != null && ((IStyledElement)node).ParentElement is HtmlNode above
                ? BlockTags.Contains(above.Tag) ? "block" : "inline"
                : null;
        }

        if (name == "font-family")
            return options.FontFamily ?? InitialFamily;

        return InitialValues.GetValueOrDefault(name);
    }

    /// <summary>Settles the custom properties an element sets, each from what the others and its parent's say.</summary>
    private Dictionary<string, string?> Custom(Dictionary<string, string> own, Computed? parent)
    {
        var resolved = new Dictionary<string, string?>(StringComparer.Ordinal);
        var open = new List<string>();
        var cyclic = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in own.Keys)
            Settle(name);

        return resolved;

        string? Settle(string name)
        {
            if (resolved.TryGetValue(name, out var done))
                return done;

            var at = open.IndexOf(name);
            if (at >= 0)
            {
                // A property that leads back to itself is invalid, and so is every one on the way round.
                for (var i = at; i < open.Count; i++)
                    cyclic.Add(open[i]);

                return null;
            }

            open.Add(name);
            var raw = own[name];
            string? value = raw.Trim().ToLowerInvariant() switch
            {
                "inherit" or "unset" or "revert" or "revert-layer" => Inherited(parent, name),
                "initial" => _sheet.RegisteredProperties.GetValueOrDefault(name)?.InitialValue,
                _ => CssText.Substitute(raw, variable => own.ContainsKey(variable) ? Settle(variable) : Inherited(parent, variable), ref _substitutionBudget),
            };

            open.RemoveAt(open.Count - 1);
            if (cyclic.Contains(name))
                value = null;

            resolved[name] = value;
            return value;
        }
    }

    /// <summary>What a custom property is at an element: its own value, or what it inherits, or what it was registered with.</summary>
    private string? Variable(Computed? element, string name)
    {
        if (_sheet.RegisteredProperties.TryGetValue(name, out var registered) && !registered.Inherits)
        {
            return element is { OwnsCustom: true, Custom: { } custom } && custom.Own.TryGetValue(name, out var value)
                ? value
                : registered.InitialValue;
        }

        return element?.Custom?.Find(name) ?? registered?.InitialValue;
    }

    /// <summary>
    /// A value with its <c>var()</c> replaced by the custom properties settled for <paramref name="element"/>,
    /// or null where one has nothing to stand for.
    /// </summary>
    internal string? Substitute(Computed? element, string value) =>
        CssText.Substitute(value, variable => Variable(element, variable), ref _substitutionBudget)?.Trim();

    /// <summary>
    /// The value of <paramref name="property"/> with its <c>var()</c> replaced, where it may be a longhand
    /// of a font shorthand that was waiting for them.
    /// </summary>
    internal string? Substitute(Computed? element, string property, string value) =>
        CssFont.IsPending(value) ? CssFont.Settle(property, Shorthand(element, value)) : Substitute(element, value);

    /// <summary>What a custom property is where the parent stands, which an element inherits unless it was registered not to be.</summary>
    private string? Inherited(Computed? parent, string name) =>
        _sheet.RegisteredProperties.TryGetValue(name, out var registered) && !registered.Inherits
            ? registered.InitialValue
            : Variable(parent, name);

    // ---- @import ----

    /// <summary>How many rounds of fetching the sheets a document imports over the network may take, one for each level.</summary>
    private const int MaxImportRounds = 16;

    /// <summary>How many sheets one document may fetch for its imports.</summary>
    private const int MaxFetchedImports = 256;

    /// <summary>Reads the sheet an <c>@import</c> names, relative to where the sheet that imports it was read.</summary>
    /// <summary>The sheets imported so far, by where they were read from.</summary>
    private readonly HashSet<string> _imported = new(StringComparer.Ordinal);

    private string? Import(string href, string? baseLocation, out string? location)
    {
        location = ResolveStyleSheet(href, baseLocation);
        var text = location == null ? null : options.LoadStyleSheet(location);

        // A sheet imported many times is kept once: what is kept is only looked through for what it names.
        if (text != null && _imported.Add(location!))
            Note(text);

        return text;
    }

    /// <summary>
    /// Where a sheet named by <paramref name="href"/> is, read from a sheet at <paramref name="baseLocation"/>
    /// (null for the document itself): an address on the network, a data URI, or a path inside the folder of
    /// the markup, which <see cref="HtmlOptions.LoadStyleSheet"/> still checks before reading anything.
    /// </summary>
    internal static string? ResolveStyleSheet(string href, string? baseLocation)
    {
        href = href.Trim();
        if (href.Length == 0)
            return null;

        if (href.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || RemoteImages.IsRemote(href))
            return href;

        if (baseLocation != null && RemoteImages.IsRemote(baseLocation))
        {
            return Uri.TryCreate(baseLocation, UriKind.Absolute, out var origin) && Uri.TryCreate(origin, href, out var address) &&
                (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps)
                ? address.AbsoluteUri
                : null;
        }

        // A sheet given as data has no place of its own for a relative address to start from.
        if (baseLocation != null && baseLocation.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return null;

        // A file has no query and no fragment; an address that carries them names the file without them.
        var end = href.IndexOfAny(['?', '#']);
        var path = end >= 0 ? href[..end] : href;
        if (path.Length == 0)
            return null;

        if (baseLocation != null && !path.Contains(':', StringComparison.Ordinal) && path[0] is not ('/' or '\\'))
        {
            var folder = baseLocation.LastIndexOfAny(['/', '\\']);
            if (folder >= 0)
                path = baseLocation[..(folder + 1)] + path;
        }

        return path;
    }

    /// <summary>
    /// Fetches the sheets the document's sheets import over the network, a level at a time, so that a
    /// chain of imports costs one round of waiting for each level rather than one for each sheet.
    /// </summary>
    private void FetchImports(HtmlNode root, RemoteImages remote)
    {
        if (remote.Styles == null)
            return;

        var sheets = new List<(string Text, string? Location)>();
        foreach (var css in options.StyleSheets)
            sheets.Add((css, null));

        Collect(root);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var round = 0; round < MaxImportRounds && sheets.Count > 0 && seen.Count < MaxFetchedImports; round++)
        {
            var wanted = new List<string>();
            foreach (var (text, location) in sheets)
            {
                foreach (var href in _sheet.ImportsOf(text))
                {
                    if (ResolveStyleSheet(href, location) is { } resolved && seen.Count < MaxFetchedImports && seen.Add(resolved))
                        wanted.Add(resolved);
                }
            }

            remote.Fetch([], wanted);
            sheets = [];
            foreach (var location in wanted)
            {
                if (options.LoadStyleSheet(location) is { } text)
                    sheets.Add((text, location));
            }
        }

        void Collect(HtmlNode node)
        {
            if (node.Tag == "style")
            {
                foreach (var child in node.Children)
                {
                    if (child.IsText)
                        sheets.Add((child.Text, null));
                }

                return;
            }

            if (IsStyleSheet(node) && ResolveStyleSheet(node.Attribute("href") ?? string.Empty, null) is { } location &&
                options.LoadStyleSheet(location) is { } linked)
            {
                sheets.Add((linked, location));
            }

            foreach (var child in node.Children)
                Collect(child);
        }
    }
}
