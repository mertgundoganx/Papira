using System.Globalization;
using Papira.Elements;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// What CSS says about text inside a line: how its spaces and line breaks are kept, where its lines may
/// break, the lines drawn over, under and through it, its shadows, how far it is raised off the baseline,
/// and the quotation marks a &lt;q&gt; is set in.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>The properties of text an element declares, read onto the style it passes on.</summary>
    private static void Text(HtmlStyle style, Dictionary<string, string> declarations)
    {
        Decorations(style, declarations);
        Fragments(style, declarations);

        if (declarations.TryGetValue("white-space", out var whiteSpace))
        {
            style.WhiteSpace = whiteSpace.Trim().ToLowerInvariant() switch
            {
                "nowrap" => WhiteSpace.NoWrap,
                "pre" => WhiteSpace.Pre,
                "pre-wrap" => WhiteSpace.PreWrap,
                "pre-line" => WhiteSpace.PreLine,
                "break-spaces" => WhiteSpace.BreakSpaces,
                "normal" => WhiteSpace.Normal,
                _ => style.WhiteSpace,
            };
        }

        // Papira breaks a word too long for its line where it reaches the edge, whatever overflow-wrap
        // says; only breaking anywhere at all is something to be asked for.
        if (declarations.TryGetValue("word-break", out var wordBreak))
            style.BreakAll = wordBreak.Trim().Equals("break-all", StringComparison.OrdinalIgnoreCase);

        foreach (var property in HyphensProperties)
        {
            if (declarations.TryGetValue(property, out var hyphens))
                style.NoHyphens = hyphens.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);
        }

        foreach (var property in TabSizeProperties)
        {
            if (declarations.TryGetValue(property, out var tabSize) &&
                int.TryParse(tabSize.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var spaces) && spaces >= 0)
            {
                style.TabSize = Math.Min(spaces, MaxTabSize);
            }
        }

        if (declarations.TryGetValue("word-spacing", out var wordSpacing))
        {
            style.WordSpacing = wordSpacing.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase)
                ? 0
                : Finite(HtmlValues.Length(wordSpacing, style.FontSize)) ?? style.WordSpacing;
        }

        if (declarations.TryGetValue("text-indent", out var indent))
        {
            // Of the keywords that may follow the length, Papira reads none: the length stands on its own.
            var length = HtmlValues.Measure(indent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), style.FontSize);
            if (length is { } value && float.IsFinite(value.Points) && float.IsFinite(value.Percent))
                style.Indent = (value.Points, value.Percent / 100);
        }

        if (declarations.TryGetValue("text-align-last", out var alignLast))
            style.AlignLast = alignLast.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase) ? null : HtmlValues.Align(alignLast.Trim()) ?? style.AlignLast;

        if (declarations.TryGetValue("text-shadow", out var shadow))
        {
            var shadows = HtmlPaint.Shadows(shadow, style.FontSize, style.Color ?? Colors.Black).Outer;
            style.Shadows = shadows.Length == 0
                ? null
                : [.. shadows.Take(MaxTextShadows).Select(cast => new TextShadow(cast.OffsetX, cast.OffsetY, cast.Color, cast.Alpha))];
        }

        if (declarations.TryGetValue("font-kerning", out var kerning))
            style.NoKerning = kerning.Trim().Equals("none", StringComparison.OrdinalIgnoreCase);

        if (declarations.TryGetValue("quotes", out var quotes))
            style.Quotes = Quotes(quotes);

        // A line that runs past the edge of a box that hides what overflows it ends in an ellipsis. Neither
        // property is inherited: each box says it for its own lines.
        style.Ellipsis =
            declarations.GetValueOrDefault("text-overflow")?.Trim().Equals("ellipsis", StringComparison.OrdinalIgnoreCase) == true &&
            declarations.GetValueOrDefault("overflow")?.Trim().ToLowerInvariant() is "hidden" or "clip" or "auto" or "scroll";
    }

    private static readonly string[] HyphensProperties = ["hyphens", "-webkit-hyphens"];
    private static readonly string[] TabSizeProperties = ["tab-size", "-moz-tab-size"];

    /// <summary>However many spaces a style sheet asks a tab to be, it is no wider than this.</summary>
    private const int MaxTabSize = 64;

    /// <summary>However many shadows a style sheet gives text, no more than this are drawn: each draws the text again.</summary>
    private const int MaxTextShadows = 8;

    private static float? Finite(float? value) => value is { } number && float.IsFinite(number) ? number : null;

    /// <summary>
    /// The lines an element draws over, under and through its text. In CSS they are not inherited but drawn
    /// across everything the element holds, in the colour and the style the element gives them, and text
    /// inside cannot take them away; an element inside may only add lines of its own.
    /// </summary>
    private static void Decorations(HtmlStyle style, Dictionary<string, string> declarations)
    {
        if (declarations.TryGetValue("text-underline-offset", out var offset))
        {
            style.UnderlineOffset = offset.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? null
                : Finite(HtmlValues.Length(offset, style.FontSize, style.FontSize)) ?? style.UnderlineOffset;
        }

        bool? underline = null, overline = null, through = null;
        Color? color = null;
        TextDecorationStyle? kind = null;
        float? thickness = null;

        if (declarations.TryGetValue("text-decoration", out var shorthand))
        {
            foreach (var word in shorthand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Line(word) && !Kind(word) && !Thickness(word) && HtmlValues.Color(word) is { } parsed)
                    color = parsed;
            }
        }

        if (declarations.TryGetValue("text-decoration-line", out var lines))
        {
            (underline, overline, through) = (null, null, null);
            foreach (var word in lines.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                Line(word);
        }

        if (declarations.TryGetValue("text-decoration-style", out var styleText))
            Kind(styleText.Trim());

        if (declarations.TryGetValue("text-decoration-color", out var colorText) && HtmlValues.Color(colorText) is { } stated)
            color = stated;

        if (declarations.TryGetValue("text-decoration-thickness", out var thicknessText))
            Thickness(thicknessText.Trim());

        if (underline != true && overline != true && through != true)
            return;

        style.Underline = style.Underline == true || underline == true;
        style.Overline = style.Overline == true || overline == true;
        style.Strikethrough = style.Strikethrough == true || through == true;
        style.DecorationColor = color ?? style.Color;
        style.DecorationStyle = kind ?? TextDecorationStyle.Solid;
        style.DecorationThickness = thickness;
        style.DecorationRaise = style.Raise;

        bool Line(string word)
        {
            switch (word.ToLowerInvariant())
            {
                case "underline":
                    underline = true;
                    return true;
                case "overline":
                    overline = true;
                    return true;
                case "line-through":
                    through = true;
                    return true;
                case "none":
                    (underline, overline, through) = (false, false, false);
                    return true;
                case "blink":
                    return true;
                default:
                    return false;
            }
        }

        bool Kind(string word)
        {
            TextDecorationStyle? parsed = word.ToLowerInvariant() switch
            {
                "solid" => TextDecorationStyle.Solid,
                "double" => TextDecorationStyle.Doubled,
                "dotted" => TextDecorationStyle.Dotted,
                "dashed" => TextDecorationStyle.Dashed,
                "wavy" => TextDecorationStyle.Wavy,
                _ => null,
            };

            kind = parsed ?? kind;
            return parsed != null;
        }

        bool Thickness(string word)
        {
            if (word.Equals("auto", StringComparison.OrdinalIgnoreCase) || word.Equals("from-font", StringComparison.OrdinalIgnoreCase))
            {
                thickness = null;
                return true;
            }

            // A percentage of the thickness is a share of the size of the text.
            if (char.IsAsciiDigit(word[0]) || word[0] == '.' || word.StartsWith("calc(", StringComparison.OrdinalIgnoreCase))
            {
                if (Finite(HtmlValues.Length(word, style.FontSize, style.FontSize)) is { } length && length > 0)
                    thickness = length;

                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Raises or lowers text off the baseline of its line, as <c>vertical-align</c> says. The raise adds up
    /// through the elements text stands in, because each is raised from the baseline of the one around it.
    /// A subscript and a superscript go as far as a browser sends them: a fifth of the size of the text
    /// around them and a pixel down, a third and a pixel up.
    /// </summary>
    private static void VerticalAlign(HtmlStyle style, HtmlStyle parent, Dictionary<string, string> declarations)
    {
        if (!declarations.TryGetValue("vertical-align", out var value))
            return;

        VerticalShift(style, parent, value.Trim().ToLowerInvariant());

        // Lines the element draws itself are drawn where it is raised to.
        if (DeclaresLines(declarations))
            style.DecorationRaise = style.Raise;
    }

    /// <summary>Whether an element draws decoration lines of its own.</summary>
    private static bool DeclaresLines(Dictionary<string, string> declarations)
    {
        foreach (var property in (string[])["text-decoration", "text-decoration-line"])
        {
            if (declarations.TryGetValue(property, out var value) &&
                (value.Contains("underline", StringComparison.OrdinalIgnoreCase) ||
                 value.Contains("overline", StringComparison.OrdinalIgnoreCase) ||
                 value.Contains("line-through", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static void VerticalShift(HtmlStyle style, HtmlStyle parent, string value)
    {
        switch (value)
        {
            case "baseline":
                return;
            case "sub":
                style.Raise -= LayoutUnits(parent.FontSize / 5 + 0.75f);
                return;
            case "super":
                style.Raise += LayoutUnits(parent.FontSize / 3 + 0.75f);
                return;
            case "middle" or "text-top" or "text-bottom" or "top" or "bottom":
                style.Anchor = value switch
                {
                    "middle" => VerticalAnchor.Middle,
                    "text-top" => VerticalAnchor.TextTop,
                    "text-bottom" => VerticalAnchor.TextBottom,
                    "top" => VerticalAnchor.Top,
                    _ => VerticalAnchor.Bottom,
                };
                style.AnchorParent = parent.ToTextStyle();
                return;
            default:
                break;
        }

        if (HtmlValues.Measure(value, style.FontSize) is not { } length || !float.IsFinite(length.Points) || !float.IsFinite(length.Percent))
            return;

        // A percentage is a share of the element's own line height, which is only known here where it was
        // stated; a line height the font decides is worked out once the font is.
        style.Raise += length.Points;
        if (length.Percent != 0)
        {
            var share = length.Percent / 100;
            if (style.LineHeightPoints is { } points)
                style.Raise += share * points;
            else if (style.LineHeight is { } factor)
                style.Raise += share * factor * style.FontSize;
            else
                style.RaiseLineHeights = (style.RaiseLineHeights ?? 0) + share;
        }
    }

    /// <summary>A length in points cut down to the sixty-fourths of a pixel a browser lays a line out in.</summary>
    private static float LayoutUnits(float points) => MathF.Truncate(points * 4 / 3 * 64) / 64 * 0.75f;

    /// <summary>
    /// How a box that stands in a line of text — a picture, an inline-block — is lined up in it, from its
    /// <c>vertical-align</c>: on its baseline, raised by so much, or by its middle, its top or its bottom.
    /// </summary>
    private static (VerticalAnchor Anchor, float Raise) BoxAlign(Dictionary<string, string> declarations, HtmlStyle style, HtmlStyle parent)
    {
        if (!declarations.TryGetValue("vertical-align", out var value))
            return (VerticalAnchor.Baseline, 0);

        value = value.Trim().ToLowerInvariant();
        switch (value)
        {
            case "sub":
                return (VerticalAnchor.Baseline, -LayoutUnits(parent.FontSize / 5 + 0.75f));
            case "super":
                return (VerticalAnchor.Baseline, LayoutUnits(parent.FontSize / 3 + 0.75f));
            case "middle":
                return (VerticalAnchor.Middle, 0);
            case "text-top":
                return (VerticalAnchor.TextTop, 0);
            case "text-bottom":
                return (VerticalAnchor.TextBottom, 0);
            case "top":
                return (VerticalAnchor.Top, 0);
            case "bottom":
                return (VerticalAnchor.Bottom, 0);
            default:
                break;
        }

        if (HtmlValues.Measure(value, style.FontSize) is not { } length || !float.IsFinite(length.Points) || !float.IsFinite(length.Percent))
            return (VerticalAnchor.Baseline, 0);

        var raise = length.Points;
        if (length.Percent != 0)
        {
            var lineHeight = style.LineHeightPoints ??
                (style.LineHeight is { } factor ? factor * style.FontSize : new ResolvedTextStyle(style.ToTextStyle()).LineHeight);
            raise += length.Percent / 100 * lineHeight;
        }

        return (VerticalAnchor.Baseline, raise);
    }

    /// <summary>The quotation marks a <c>quotes</c> declaration states, in pairs; null for those of the language.</summary>
    private static string[]? Quotes(string text)
    {
        text = text.Trim();
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase))
            return [];

        var marks = new List<string>(4);
        for (var i = 0; i < text.Length && marks.Count < MaxQuotes;)
        {
            var quote = text[i];
            if (quote is not ('"' or '\''))
            {
                i++;
                continue;
            }

            var end = text.IndexOf(quote, i + 1);
            if (end < 0)
                break;

            marks.Add(Unescape(text[(i + 1)..end]));
            i = end + 1;
        }

        return marks.Count >= 2 ? [.. marks.Take(marks.Count & ~1)] : null;
    }

    /// <summary>However many pairs of quotation marks a style sheet lists, no more than this many marks are read.</summary>
    private const int MaxQuotes = 32;

    /// <summary>A CSS string with its escapes written out: "\201C" is the character U+201C.</summary>
    private static string Unescape(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal))
            return text;

        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\\' || i + 1 >= text.Length)
            {
                builder.Append(text[i]);
                continue;
            }

            var digits = 0;
            while (digits < 6 && i + 1 + digits < text.Length && char.IsAsciiHexDigit(text[i + 1 + digits]))
                digits++;

            if (digits == 0)
            {
                builder.Append(text[++i]);
                continue;
            }

            var codepoint = int.Parse(text.AsSpan(i + 1, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (codepoint is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
                builder.Append(char.ConvertFromUtf32(codepoint));

            i += digits;

            // A single space after the digits only ends the escape.
            if (i + 1 < text.Length && text[i + 1] == ' ')
                i++;
        }

        return builder.ToString();
    }

    /// <summary>
    /// The quotation marks of a language, outer pair and inner pair: the ones a browser sets a &lt;q&gt; in
    /// when the style sheet does not say.
    /// </summary>
    private static string[] LanguageQuotes(CultureInfo? culture)
    {
        var name = culture?.Name.ToLowerInvariant() ?? "";
        if (LanguageMarks.TryGetValue(name, out var marks))
            return marks;

        var dash = name.IndexOf('-', StringComparison.Ordinal);
        return LanguageMarks.TryGetValue(dash > 0 ? name[..dash] : name, out marks) ? marks : EnglishQuotes;
    }

    private static readonly string[] EnglishQuotes = ["“", "”", "‘", "’"];

    private static readonly Dictionary<string, string[]> LanguageMarks = new(StringComparer.Ordinal)
    {
        ["de"] = ["„", "“", "‚", "‘"],
        ["cs"] = ["„", "“", "‚", "‘"],
        ["hr"] = ["„", "“", "‚", "‘"],
        ["sk"] = ["„", "“", "‚", "‘"],
        ["sl"] = ["„", "“", "‚", "‘"],
        ["et"] = ["„", "“", "‚", "‘"],
        ["bg"] = ["„", "“", "„", "“"],
        ["lt"] = ["„", "“", "„", "“"],
        ["fr"] = ["«", "»", "«", "»"],
        ["fr-ch"] = ["«", "»", "‹", "›"],
        ["it"] = ["«", "»", "“", "”"],
        ["el"] = ["«", "»", "“", "”"],
        ["ca"] = ["«", "»", "“", "”"],
        ["pt-pt"] = ["«", "»", "“", "”"],
        ["ru"] = ["«", "»", "„", "“"],
        ["uk"] = ["«", "»", "„", "“"],
        ["nb"] = ["«", "»", "‘", "’"],
        ["pl"] = ["„", "”", "«", "»"],
        ["ro"] = ["„", "”", "«", "»"],
        ["hu"] = ["„", "”", "»", "«"],
        ["nl"] = ["‘", "’", "‘", "’"],
        ["sv"] = ["”", "”", "’", "’"],
        ["fi"] = ["”", "”", "’", "’"],
        ["he"] = ["”", "”", "’", "’"],
        ["ar"] = ["”", "“", "’", "‘"],
        ["ja"] = ["「", "」", "『", "』"],
    };

    /// <summary>
    /// The quotation mark a &lt;q&gt; opens or closes with at the depth it stands at. Its marks are those of
    /// the language around it rather than a language the quotation itself is in: a German quotation in
    /// English text is quoted the English way, as Chrome quotes it.
    /// </summary>
    private static string Quote(HtmlStyle style, HtmlStyle parent, bool open)
    {
        var depth = parent.QuoteDepth;
        var marks = style.Quotes ?? LanguageQuotes(parent.Language);
        if (marks.Length < 2)
            return "";

        var pair = Math.Min(depth, (marks.Length / 2) - 1);
        return marks[(pair * 2) + (open ? 0 : 1)];
    }
}
