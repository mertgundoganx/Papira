namespace Papira.Html;

/// <summary>
/// What each element looks like before any style sheet says otherwise: the part of a browser's own
/// style sheet that a printed document needs. Sizes are in em, so they follow the text around them.
/// </summary>
internal static class HtmlDefaults
{
    private static readonly Dictionary<string, (string Property, string Value)[]> Rules = new(StringComparer.Ordinal)
    {
        ["body"] = [("margin", "8px")],
        ["h1"] = [("font-size", "2em"), ("font-weight", "bold"), ("margin", "0.67em 0")],
        ["h2"] = [("font-size", "1.5em"), ("font-weight", "bold"), ("margin", "0.83em 0")],
        ["h3"] = [("font-size", "1.17em"), ("font-weight", "bold"), ("margin", "1em 0")],
        ["h4"] = [("font-weight", "bold"), ("margin", "1.33em 0")],
        ["h5"] = [("font-size", "0.83em"), ("font-weight", "bold"), ("margin", "1.67em 0")],
        ["h6"] = [("font-size", "0.67em"), ("font-weight", "bold"), ("margin", "2.33em 0")],
        ["p"] = [("margin", "1em 0")],
        ["blockquote"] = [("margin", "1em 40px")],
        ["figure"] = [("margin", "1em 40px")],
        ["dl"] = [("margin", "1em 0")],
        // Written as the shorthand, as the indent of a list is, so that a style sheet's "margin: 0" takes it away.
        ["dd"] = [("margin", "0 0 0 40px")],
        // The indent of a list is written as the shorthand, so that a style sheet's "padding: 0" takes it
        // away, as it does in a browser, rather than losing to a longhand it never wrote.
        ["ul"] = [("margin", "1em 0"), ("padding", "0 0 0 40px")],
        ["ol"] = [("margin", "1em 0"), ("padding", "0 0 0 40px")],
        ["menu"] = [("margin", "1em 0"), ("padding", "0 0 0 40px")],
        ["dir"] = [("margin", "1em 0"), ("padding", "0 0 0 40px")],
        ["li"] = [("display", "list-item")],
        ["pre"] = [("margin", "1em 0"), ("font-family", "monospace"), ("white-space", "pre")],
        ["hr"] = [("margin", "0.5em auto")],
        ["fieldset"] = [("margin", "0 2px"), ("padding", "0.35em 0.75em 0.625em"), ("border", "2px groove #efefef")],
        ["legend"] = [("padding", "0 2px")],
        ["b"] = [("font-weight", "bold")],
        ["strong"] = [("font-weight", "bold")],
        // A header cell is centred unless the row around it is aligned, which Chrome writes as a value of its own.
        ["th"] = [("font-weight", "bold"), ("text-align", "-internal-center")],
        ["table"] = [("box-sizing", "border-box")],
        ["i"] = [("font-style", "italic")],
        ["em"] = [("font-style", "italic")],
        ["cite"] = [("font-style", "italic")],
        ["var"] = [("font-style", "italic")],
        ["dfn"] = [("font-style", "italic")],
        ["address"] = [("font-style", "italic")],
        ["u"] = [("text-decoration", "underline")],
        ["ins"] = [("text-decoration", "underline")],
        ["s"] = [("text-decoration", "line-through")],
        ["strike"] = [("text-decoration", "line-through")],
        ["del"] = [("text-decoration", "line-through")],
        ["small"] = [("font-size", "smaller")],
        ["big"] = [("font-size", "larger")],
        ["sub"] = [("font-size", "smaller"), ("vertical-align", "sub")],
        ["sup"] = [("font-size", "smaller"), ("vertical-align", "super")],
        ["code"] = [("font-family", "monospace")],
        ["kbd"] = [("font-family", "monospace")],
        ["samp"] = [("font-family", "monospace")],
        ["tt"] = [("font-family", "monospace")],
        ["mark"] = [("background-color", "#ffff00"), ("color", "#000000")],
        ["nobr"] = [("white-space", "nowrap")],
        ["center"] = [("text-align", "-webkit-center")],
        ["a"] = [("color", "#0000ee"), ("text-decoration", "underline")],
    };

    public static (string Property, string Value)[] For(string tag) => Rules.GetValueOrDefault(tag, []);

    /// <summary>
    /// What the browser's style sheet gives the element, attributes and all: only a link that leads
    /// somewhere looks like one, and an abbreviation with a title is underlined with dots.
    /// </summary>
    public static (string Property, string Value)[] For(HtmlNode node) => node.Tag switch
    {
        "a" when node.Attribute("href") == null => [],
        "abbr" or "acronym" when node.Attribute("title") != null => Abbreviation,
        _ => For(node.Tag),
    };

    private static readonly (string Property, string Value)[] Abbreviation = [("text-decoration", "underline dotted")];

    /// <summary>
    /// What a browser's style sheet adds in quirks mode: a table does not inherit the font, the alignment and
    /// the spacing of the text around it, as tables did not in the browsers that mode keeps alive.
    /// </summary>
    public static (string Property, string Value)[] QuirksFor(string tag) => tag == "table" ? QuirkyTable : [];

    private static readonly (string Property, string Value)[] QuirkyTable =
    [
        ("font-size", "medium"), ("line-height", "normal"), ("font-weight", "normal"), ("font-style", "normal"),
        ("font-variant", "normal"), ("text-align", "start"), ("white-space", "normal"),
    ];

    /// <summary>
    /// Whether the element's margin on one side is the one the browser gives its tag, rather than one a style
    /// sheet wrote — the margins quirks mode drops at the top and the bottom of a body or a table cell.
    /// </summary>
    public static bool QuirkyMargin(string tag, Dictionary<string, string> declarations, string side) =>
        tag is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "blockquote" or "figure" or "dl" or "ul" or "ol" or
            "menu" or "dir" or "pre" &&
        DefaultMargin(tag, declarations, side);

    /// <summary>Whether the element's margin on one side is the one the browser gives its tag, rather than one a style sheet wrote.</summary>
    public static bool DefaultMargin(string tag, Dictionary<string, string> declarations, string side) =>
        !declarations.ContainsKey(side) &&
        declarations.TryGetValue("margin", out var margin) &&
        Array.Find(For(tag), rule => rule.Property == "margin").Value is { } given &&
        ReferenceEquals(margin, given);
}
