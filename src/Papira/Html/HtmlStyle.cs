using System.Globalization;
using Papira.Elements;
using Papira.Infrastructure;
using Papira.Svg;

namespace Papira.Html;

/// <summary>The four sides of a box, in points.</summary>
internal readonly record struct Edges(float Left, float Top, float Right, float Bottom)
{
    public bool Any => Left != 0 || Top != 0 || Right != 0 || Bottom != 0;

}

/// <summary>
/// The properties an element passes down to the elements inside it. Everything here is inherited, as
/// CSS inherits it; the box properties of an element are computed separately, where it is laid out.
/// </summary>
internal sealed class HtmlStyle
{
    public float FontSize { get; set; } = 12;

    /// <summary>Whether the size was actually stated; when it was not, the surrounding document decides.</summary>
    public bool FontSizeSet { get; set; }

    public string? Family { get; set; }

    /// <summary>The families named after <see cref="Family"/>, tried in order where it is not found.</summary>
    public string[]? Substitutes { get; set; }

    public FontWeight? Weight { get; set; }

    public bool? Italic { get; set; }

    public bool? Underline { get; set; }

    public bool? Strikethrough { get; set; }

    public Color? Color { get; set; }

    /// <summary>The line height as a factor of the font size, which is how a number without a unit inherits.</summary>
    public float? LineHeight { get; set; }

    /// <summary>The line height as a length, which is how a length or a percentage inherits: unchanged, whatever the size of the text.</summary>
    public float? LineHeightPoints { get; set; }

    public float? LetterSpacing { get; set; }

    public TextAlignment? Align { get; set; }

    /// <summary>
    /// Where the blocks inside stand in a line wider than they are, as <c>text-align: -webkit-center</c> and
    /// <c>-webkit-right</c> say: the alignment the <c>align</c> attribute of older markup and &lt;center&gt;
    /// give, which places the blocks as well as the text. Null where blocks stand at the start, as usual.
    /// </summary>
    public HorizontalAlignment? BlockAlign { get; set; }

    /// <summary>
    /// Whether <see cref="Align"/> was written as <c>start</c> or <c>end</c>, which stand for the left and the
    /// right of a paragraph that reads left to right and for the other way round in one that does not. Each
    /// paragraph works them out against its own direction, which is why the keyword is what is passed down.
    /// </summary>
    public bool AlignLogical { get; set; }

    /// <summary>The direction the element's text reads in and its boxes follow one another in, from <c>direction</c> and <c>dir</c>.</summary>
    public bool RightToLeft { get; set; }

    /// <summary>
    /// What <c>unicode-bidi</c> says about the element. Unlike the rest it is not passed down: each element
    /// says it for itself.
    /// </summary>
    public UnicodeBidi Bidi { get; set; }

    /// <summary>What <c>white-space</c> says: whether spaces and line breaks are kept, and whether lines wrap.</summary>
    public WhiteSpace WhiteSpace { get; set; }

    /// <summary>Inside a &lt;pre&gt;, spaces and line breaks are kept as they are written.</summary>
    public bool Preformatted => WhiteSpace is WhiteSpace.Pre or WhiteSpace.PreWrap or WhiteSpace.BreakSpaces;

    /// <summary>Whether a line may break between any two letters, as <c>word-break: break-all</c> says.</summary>
    public bool BreakAll { get; set; }

    /// <summary>Whether soft hyphens are ignored, as <c>hyphens: none</c> says.</summary>
    public bool NoHyphens { get; set; }

    /// <summary>How many spaces wide a tab is in text that keeps its spaces.</summary>
    public int TabSize { get; set; } = 8;

    /// <summary>
    /// How many lines of a paragraph a page must hold at least where it breaks it: at its foot
    /// (<c>orphans</c>) and at the head of the next (<c>widows</c>). Two, as a browser starts from.
    /// </summary>
    public int Orphans { get; set; } = 2;

    public int Widows { get; set; } = 2;

    public bool? Overline { get; set; }

    public Color? DecorationColor { get; set; }

    public TextDecorationStyle? DecorationStyle { get; set; }

    public float? DecorationThickness { get; set; }

    public float? UnderlineOffset { get; set; }

    /// <summary>How far the element that declared the decoration lines is raised; see <see cref="TextStyle.LineRaise"/>.</summary>
    public float? DecorationRaise { get; set; }

    public float? WordSpacing { get; set; }

    /// <summary>How far the text is raised off the baseline of the line, from the <c>vertical-align</c> of it and of the elements around it.</summary>
    public float Raise { get; set; }

    /// <summary>A raise that is a share of the text's own line height, which is only known once its font is.</summary>
    public float? RaiseLineHeights { get; set; }

    /// <summary>What the text is lined up with where that is not its baseline.</summary>
    public VerticalAnchor Anchor { get; set; }

    /// <summary>The style of the text around text lined up with its middle, its top or its bottom.</summary>
    public TextStyle? AnchorParent { get; set; }

    public TextShadow[]? Shadows { get; set; }

    public bool NoKerning { get; set; }

    /// <summary>Whether the text is kept from the ligatures a browser forms by default: <c>font-variant-ligatures: none</c>.</summary>
    public bool NoLigatures { get; set; }

    /// <summary>How far the first line of a paragraph is indented: so many points and a share of its width.</summary>
    public (float Points, float Share) Indent { get; set; }

    public TextAlignment? AlignLast { get; set; }

    /// <summary>Whether <see cref="AlignLast"/> was written as <c>start</c> or <c>end</c>; see <see cref="AlignLogical"/>.</summary>
    public bool AlignLastLogical { get; set; }

    /// <summary>Whether a line that runs past the edge of the box ends in an ellipsis. Unlike the rest, each element says this for itself.</summary>
    public bool Ellipsis { get; set; }

    /// <summary>The quotation marks a &lt;q&gt; is set in, outer pair first; null for those of the language.</summary>
    public string[]? Quotes { get; set; }

    /// <summary>How deeply the &lt;q&gt; the text stands in are nested, which picks the pair of quotation marks.</summary>
    public int QuoteDepth { get; set; }

    /// <summary>The features the text asks the font for, by their four-letter OpenType names.</summary>
    public string? Features { get; set; }

    /// <summary>
    /// The features each property that asks for them asks for: <c>font-variant</c>, <c>font-variant-numeric</c>,
    /// <c>font-variant-caps</c> and <c>font-feature-settings</c>. <see cref="Features"/> is all of them together.
    /// </summary>
    public (string? Variant, string? Numeric, string? Caps, string? Settings) FeatureParts { get; set; }

    /// <summary>Whether the text is drawn in capital letters, in small ones, or as it was written.</summary>
    public string? Transform { get; set; }

    /// <summary>
    /// The language the text is written in, from the <c>lang</c> of the markup. Capital letters depend on
    /// it: the capital of a Turkish "i" is "İ", and of an English one "I".
    /// </summary>
    public System.Globalization.CultureInfo? Language { get; set; }

    public string? LinkUri { get; set; }

    public string? LinkSection { get; set; }

    public HtmlStyle Clone() => (HtmlStyle)MemberwiseClone();

    /// <summary>The text style a span of this text is drawn with.</summary>
    public TextStyle ToTextStyle()
    {
        var wrap = (WhiteSpace is WhiteSpace.NoWrap or WhiteSpace.Pre ? WrapRules.NoWrap : WrapRules.None) |
            (BreakAll ? WrapRules.BreakAll : WrapRules.None) |
            (WhiteSpace == WhiteSpace.BreakSpaces ? WrapRules.BreakSpaces : WrapRules.None);

        // Every piece of text gets a style of its own, so it is made in one go rather than a property at a
        // time. Markup is laid out as a browser lays it out, down to how it measures a line.
        return new TextStyle
        {
            ScreenMetrics = true,
            Size = FontSizeSet && float.IsFinite(FontSize) && FontSize > 0 ? FontSize : null,
            Family = Family,
            Substitutes = Substitutes,
            Weight = Weight,
            IsItalic = Italic,
            IsUnderline = Underline,
            IsStrikethrough = Strikethrough,
            TextColor = Color,
            LineHeightFactor = LineHeight ?? (LineHeightPoints is { } points && FontSize > 0 ? points / FontSize : null),
            Spacing = LetterSpacing,
            Features = Features,
            IsOverline = Overline,
            LineColor = DecorationColor,
            LineStyle = DecorationStyle,
            LineThickness = DecorationThickness is { } thickness && float.IsFinite(thickness) && thickness > 0 ? thickness : null,
            LineOffset = UnderlineOffset is { } offset && float.IsFinite(offset) ? offset : null,
            LineRaise = DecorationRaise is { } decorationRaise && decorationRaise != Raise ? decorationRaise : null,
            WordGap = WordSpacing is { } wordSpacing && float.IsFinite(wordSpacing) ? wordSpacing : null,
            Raise = Raise != 0 ? Raise : null,
            RaiseLineHeights = RaiseLineHeights,
            Anchor = Anchor != VerticalAnchor.Baseline ? Anchor : null,
            AnchorParent = AnchorParent,
            Wrap = wrap != WrapRules.None ? wrap : null,
            Shadows = Shadows,
            NoKerning = NoKerning ? true : null,
            Ligatures = !NoLigatures,
            TabSize = Preformatted ? TabSize : null,
        };
    }
}

/// <summary>
/// What <c>unicode-bidi</c> says: whether the element's text is set apart from the text around it as an
/// embedding or an isolate, read in the element's direction whatever its letters are (an override), or
/// taken paragraph by paragraph from its first letter (<c>plaintext</c>).
/// </summary>
internal enum UnicodeBidi : byte { Normal, Embed, Isolate, Override, IsolateOverride, Plaintext }

/// <summary>What <c>white-space</c> says about the spaces and the line breaks of the markup, and about wrapping.</summary>
internal enum WhiteSpace : byte { Normal, NoWrap, Pre, PreWrap, PreLine, BreakSpaces }

/// <summary>What an element draws around its content: margins, borders, padding, a background, a size.</summary>
internal readonly record struct HtmlBox
{
    public Edges Margin { get; init; }

    public Edges Padding { get; init; }

    public Edges Border { get; init; }

    public Color BorderColor { get; init; }

    public Color? Background { get; init; }

    public CssLength? Width { get; init; }

    public CssLength? Height { get; init; }

    public CssLength? MinWidth { get; init; }

    public CssLength? MaxWidth { get; init; }

    public CssLength? MinHeight { get; init; }

    public CssLength? MaxHeight { get; init; }

    /// <summary>What the box paints around its content, or null where it paints nothing.</summary>
    public Papira.Rendering.BoxPaint? Paint { get; init; }

    /// <summary>The transform the box is drawn with, which moves what is drawn and not the room it takes.</summary>
    public CssTransform? Transform { get; init; }

    /// <summary>How opaque the box and everything in it is drawn, from 0 to 1.</summary>
    public float Opacity { get; init; }

    /// <summary>The PDF blend mode the box is laid onto what is beneath it with, or null for the normal one.</summary>
    public string? Blend { get; init; }

    /// <summary>True where the box keeps its place but is not seen (<c>visibility: hidden</c>).</summary>
    public bool Invisible { get; init; }

    /// <summary>True when the element is taken out of the flow and placed against its container.</summary>
    public bool Absolute { get; init; }

    /// <summary>True when the element is what the elements placed inside it are placed against.</summary>
    public bool Positioned { get; init; }

    public CssLength? Left { get; init; }

    public CssLength? Top { get; init; }

    public CssLength? Right { get; init; }

    public CssLength? Bottom { get; init; }

    public bool Hidden { get; init; }

    public bool BreakBefore { get; init; }

    public bool BreakAfter { get; init; }

    public bool KeepTogether { get; init; }

    public HorizontalAlignment? Align { get; init; }

    /// <summary>The edge the box floats to, or null where it stays in the flow.</summary>
    public FloatSide? Float { get; init; }

    /// <summary>The floats the box goes below, as <c>clear</c> says.</summary>
    public ClearSides Clear { get; init; }

    /// <summary>
    /// True where the box lays out what it holds in a formatting context of its own: it keeps its floats
    /// inside it and does not let the floats around it into its lines.
    /// </summary>
    public bool Root { get; init; }

    /// <summary>True where what follows the box is to start a new column, as <c>break-before: column</c> asks.</summary>
    public bool ColumnBreakBefore { get; init; }

    /// <summary>How wide the box is where its width is named by what it holds (<c>min-content</c>, <c>max-content</c>, <c>fit-content</c>).</summary>
    public Papira.Elements.ContentSizing? Fit { get; init; }

    /// <summary>
    /// The width of the box over its height (<c>aspect-ratio</c>), which settles the height where none is
    /// stated, and the padding and border across and down that the ratio leaves out of it.
    /// </summary>
    public (float Ratio, float Across, float Down)? Aspect { get; init; }
}

/// <summary>Reads the values of the CSS properties Papira understands.</summary>
internal static class HtmlValues
{
    /// <summary>
    /// The font size of the root of the document being composed, which <c>rem</c> is a share of, or zero
    /// outside any. A length is read in a hundred places, most of which know only the size of their own
    /// text; the composer says once, for the thread it composes on, what the root's is.
    /// </summary>
    [ThreadStatic]
    private static float t_rootFontSize;

    /// <summary>What one <c>rem</c> is: the size of the root's text, 16 pixels where nothing set it.</summary>
    public static float RootFontSize => t_rootFontSize > 0 ? t_rootFontSize : 12;

    /// <summary>Makes <paramref name="size"/> what <c>rem</c> refers to, and returns what it referred to before.</summary>
    public static float EnterRoot(float size)
    {
        var before = t_rootFontSize;
        t_rootFontSize = float.IsFinite(size) && size > 0 ? size : 12;
        return before;
    }

    /// <summary>Puts back what <c>rem</c> referred to before <see cref="EnterRoot"/>.</summary>
    public static void LeaveRoot(float before) => t_rootFontSize = before;

    /// <summary>
    /// A length in points, for the places that need a number while the document is being composed. A value
    /// that depends on the space around it — a percentage, a viewport unit — is worked out against
    /// <paramref name="percentBasis"/> and against nothing at all; use <see cref="Measure"/> where the
    /// space is only known once the element is laid out.
    /// </summary>
    public static float? Length(string? text, float fontSize, float percentBasis = 0) =>
        Measure(text, fontSize)?.Resolve(percentBasis, default);

    /// <summary>
    /// A length as it is written: so many points, plus a share of the space around it, plus a share of the
    /// page. CSS pixels are the 96 dpi kind, so one of them is three quarters of a point.
    /// </summary>
    public static CssLength? Measure(string? text, float fontSize)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = text.Trim();
        if (text.Equals("auto", StringComparison.OrdinalIgnoreCase) || text.Equals("normal", StringComparison.OrdinalIgnoreCase))
            return null;

        if (text.StartsWith("calc(", StringComparison.OrdinalIgnoreCase) || text.StartsWith("-webkit-calc(", StringComparison.OrdinalIgnoreCase))
        {
            var inner = text[(text.IndexOf('(', StringComparison.Ordinal) + 1)..].TrimEnd();
            if (inner.EndsWith(')'))
                inner = inner[..^1];

            var position = 0;
            var result = Calculation.Sum(inner, ref position, fontSize);
            Calculation.SkipSpace(inner, ref position);

            // A sum Papira cannot read through to the end is not guessed at: the property is left unset.
            return position == inner.Length ? result?.Length : null;
        }

        return Term(text, fontSize);
    }

    /// <summary>One length with its unit, as it stands in the markup.</summary>
    private static CssLength? Term(string text, float fontSize)
    {
        var scanner = new SvgScanner(text);
        if (!scanner.TryReadNumber(out var value))
            return null;

        return Unit(text) switch
        {
            "%" => new CssLength(0, value),
            "vh" => new CssLength(0, 0, 0, value),
            "vw" => new CssLength(0, 0, value),
            "vmin" => new CssLength(0, 0, 0, 0, value),
            "vmax" => new CssLength(0, 0, 0, 0, 0, value),
            "pt" => new CssLength(value),
            "pc" => new CssLength(value * 12),
            "in" => new CssLength(value * 72),
            "cm" => new CssLength(value * 72 / 2.54f),
            "mm" => new CssLength(value * 72 / 25.4f),
            "q" => new CssLength(value * 72 / 101.6f),
            "em" => new CssLength(value * fontSize),
            "rem" => new CssLength(value * RootFontSize),
            "ex" => new CssLength(value * fontSize / 2),
            _ => new CssLength(value * 0.75f),
        };
    }

    /// <summary>
    /// The sums a <c>calc()</c> is written as. A length can be added to a length and multiplied by a plain
    /// number, which is why each piece remembers whether it was a number or a length.
    /// </summary>
    private static class Calculation
    {
        /// <summary>A piece of a sum: a length, or a plain number that a length may be multiplied by.</summary>
        public readonly record struct Value(CssLength Length, float? Number)
        {
            public CssLength Scaled(float factor) => Number is { } number ? new CssLength(number * factor) : Length * factor;
        }

        /// <summary>How deeply the brackets of a sum may be nested.</summary>
        private const int MaxDepth = 32;

        public static Value? Sum(string text, ref int position, float fontSize, int depth = 0)
        {
            if (Product(text, ref position, fontSize, depth) is not { } total)
                return null;

            while (true)
            {
                SkipSpace(text, ref position);
                if (position >= text.Length || (text[position] != '+' && text[position] != '-'))
                    return total;

                var plus = text[position++] == '+';
                if (Product(text, ref position, fontSize, depth) is not { } next)
                    return null;

                // A number and a length cannot be added; such a sum means nothing and is left unread.
                if (total.Number.HasValue != next.Number.HasValue)
                    return null;

                total = total.Number is { } left && next.Number is { } right
                    ? new Value(default, plus ? left + right : left - right)
                    : new Value(plus ? total.Length + next.Length : total.Length - next.Length, null);
            }
        }

        private static Value? Product(string text, ref int position, float fontSize, int depth)
        {
            if (Factor(text, ref position, fontSize, depth) is not { } total)
                return null;

            while (true)
            {
                SkipSpace(text, ref position);
                if (position >= text.Length || (text[position] != '*' && text[position] != '/'))
                    return total;

                var times = text[position++] == '*';
                if (Factor(text, ref position, fontSize, depth) is not { } next)
                    return null;

                if (times)
                {
                    // One side of a multiplication has to be a plain number, as CSS requires.
                    if (next.Number is { } factor)
                        total = new Value(total.Scaled(factor), total.Number is { } value ? value * factor : null);
                    else if (total.Number is { } scale)
                        total = new Value(next.Scaled(scale), null);
                    else
                        return null;
                }
                else
                {
                    if (next.Number is not { } divisor || divisor == 0)
                        return null;

                    total = total.Number is { } value ? new Value(default, value / divisor) : new Value(total.Length / divisor, null);
                }
            }
        }

        private static Value? Factor(string text, ref int position, float fontSize, int depth)
        {
            SkipSpace(text, ref position);
            if (position >= text.Length)
                return null;

            if (text[position] == '(')
            {
                // Each bracket is a call deeper, and a stack overflow cannot be caught: it ends the process.
                // No sum a person writes is nested this deep.
                if (depth >= MaxDepth)
                    return null;

                position++;
                var inner = Sum(text, ref position, fontSize, depth + 1);
                SkipSpace(text, ref position);
                if (inner == null || position >= text.Length || text[position] != ')')
                    return null;

                position++;
                return inner;
            }

            var start = position;
            while (position < text.Length && (char.IsAsciiDigit(text[position]) || text[position] is '.' or '-' or '+' or 'e' or 'E'))
                position++;

            // The unit sits straight after the number, e.g. the "px" of "10px".
            var number = position;
            while (position < text.Length && (char.IsAsciiLetter(text[position]) || text[position] == '%'))
                position++;

            if (position == start)
                return null;

            var piece = text[start..position];
            if (position == number)
            {
                return float.TryParse(piece, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain)
                    ? new Value(default, plain)
                    : null;
            }

            return Term(piece, fontSize) is { } length ? new Value(length, null) : null;
        }

        public static void SkipSpace(string text, ref int position)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position]))
                position++;
        }
    }

    private static string Unit(string text)
    {
        var end = text.Length;
        while (end > 0 && char.IsWhiteSpace(text[end - 1]))
            end--;

        var start = end;
        while (start > 0 && (char.IsAsciiLetter(text[start - 1]) || text[start - 1] == '%'))
            start--;

        return text[start..end].ToLowerInvariant();
    }

    public static Color? Color(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = text.Trim();
        if (text.Equals("transparent", StringComparison.OrdinalIgnoreCase) || text.Equals("none", StringComparison.OrdinalIgnoreCase))
            return null;

        return SvgValues.TryColor(text, out var color) ? color : (Color?)null;
    }

    /// <summary>
    /// The one to four lengths of a shorthand such as "margin: 1em 0 2em". Sides that the shorthand
    /// leaves out take the value of the side opposite them, as CSS says.
    /// </summary>
    public static Edges Sides(string text, float fontSize, Edges fallback)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return fallback;

        var values = new float[4];
        for (var i = 0; i < parts.Length && i < 4; i++)
            values[i] = Length(parts[i], fontSize) ?? 0;

        return parts.Length switch
        {
            1 => new Edges(values[0], values[0], values[0], values[0]),
            2 => new Edges(values[1], values[0], values[1], values[0]),
            3 => new Edges(values[1], values[0], values[1], values[2]),
            _ => new Edges(values[3], values[0], values[1], values[2]),
        };
    }

    /// <summary>The width and the colour of a border shorthand such as "1px solid #ccc".</summary>
    public static (float Width, Color? Color, bool None) Border(string text, float fontSize)
    {
        float? width = null;
        Color? color = null;
        var none = false;

        foreach (var part in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "none" or "hidden":
                    none = true;
                    break;
                case "thin":
                    width = 0.75f;
                    break;
                case "medium":
                    width = 1.5f;
                    break;
                case "thick":
                    width = 3.75f;
                    break;
                case "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge" or "inset" or "outset":
                    break;
                default:
                    if (Color(part) is { } parsed)
                        color = parsed;
                    else
                        width ??= Length(part, fontSize);

                    break;
            }
        }

        return (width ?? (none ? 0 : 0.75f), color, none);
    }

    /// <summary>
    /// Which of the margins are told to take whatever room is left. They may be written out one at a
    /// time or stand in the shorthand, where the sides a list of one to four values stands for are the
    /// ones CSS says.
    /// </summary>
    public static (bool Left, bool Top, bool Right, bool Bottom) AutoMargins(Dictionary<string, string> declarations)
    {
        bool?[] sides = [Side("margin-left"), Side("margin-top"), Side("margin-right"), Side("margin-bottom")];
        if (declarations.TryGetValue("margin", out var shorthand))
        {
            var parts = shorthand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string?[] fromShorthand = parts.Length switch
            {
                1 => [parts[0], parts[0], parts[0], parts[0]],
                2 => [parts[1], parts[0], parts[1], parts[0]],
                3 => [parts[1], parts[0], parts[1], parts[2]],
                >= 4 => [parts[3], parts[0], parts[1], parts[2]],
                _ => [null, null, null, null],
            };

            for (var i = 0; i < 4; i++)
                sides[i] ??= Auto(fromShorthand[i]);
        }

        return (sides[0] == true, sides[1] == true, sides[2] == true, sides[3] == true);

        bool? Side(string property) => declarations.TryGetValue(property, out var value) ? Auto(value) : null;

        static bool? Auto(string? value) =>
            value == null ? null : value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Splits a list on the commas that are not inside brackets, e.g. between two shadows.</summary>
    internal static List<string> SplitList(string text)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(':
                    depth++;
                    break;
                case ')' when depth > 0:
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(text[start..i]);
                    start = i + 1;
                    break;
                default:
                    break;
            }
        }

        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>Splits a value on the spaces that are not inside brackets, e.g. "0 2px 6px rgba(0,0,0,.2)".</summary>
    internal static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            var end = i == text.Length;
            var c = end ? ' ' : text[i];
            if (c == '(')
                depth++;
            else if (c == ')' && depth > 0)
                depth--;

            if ((char.IsWhiteSpace(c) && depth == 0) || end)
            {
                if (i > start)
                    words.Add(text[start..i]);

                start = i + 1;
            }
        }

        return words;
    }

    public static FontWeight? Weight(string text) => text.ToLowerInvariant() switch
    {
        "bold" or "bolder" => FontWeight.Bold,
        "normal" or "lighter" => FontWeight.Normal,
        _ => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value switch
            {
                <= 150 => FontWeight.Thin,
                <= 250 => FontWeight.ExtraLight,
                <= 350 => FontWeight.Light,
                <= 450 => FontWeight.Normal,
                <= 550 => FontWeight.Medium,
                <= 650 => FontWeight.SemiBold,
                <= 750 => FontWeight.Bold,
                <= 850 => FontWeight.ExtraBold,
                _ => FontWeight.Black,
            }
            : null,
    };

    /// <summary>
    /// The four-letter names of the features a <c>font-variant</c> asks for in words: figures of equal
    /// width, a slashed zero, small capitals and the rest.
    /// </summary>
    public static string? Variants(string text)
    {
        var tags = new List<string>(2);
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var tag = word.ToLowerInvariant() switch
            {
                "tabular-nums" => "tnum",
                "proportional-nums" => "pnum",
                "lining-nums" => "lnum",
                "oldstyle-nums" => "onum",
                "slashed-zero" => "zero",
                "ordinal" => "ordn",
                "diagonal-fractions" => "frac",
                "stacked-fractions" => "afrc",
                "small-caps" => "smcp",
                "all-small-caps" => "smcp c2sc",
                "petite-caps" => "pcap",
                "all-petite-caps" => "pcap c2pc",
                "unicase" => "unic",
                "titling-caps" => "titl",
                _ => null,
            };

            if (tag != null)
                tags.Add(tag);
        }

        return tags.Count > 0 ? string.Join(' ', tags) : null;
    }

    /// <summary>
    /// Whether a <c>font-variant</c> or <c>font-variant-ligatures</c> value lets the font form its common
    /// ligatures; null where the value does not say.
    /// </summary>
    public static bool? Ligatures(string text)
    {
        bool? result = null;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            result = word.ToLowerInvariant() switch
            {
                "none" or "no-common-ligatures" => false,
                "normal" or "common-ligatures" => true,
                _ => result,
            };
        }

        return result;
    }

    /// <summary>
    /// Whether <c>font-feature-settings</c> turns the font's ligatures (<c>liga</c>) on or off; null where it
    /// does not name them. A tag with no value after it is turned on.
    /// </summary>
    public static bool? LigatureFeature(string text)
    {
        bool? result = null;
        foreach (var setting in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = setting.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts[0].Trim('"', '\'') != "liga")
                continue;

            result = parts.Length < 2 || parts[1].ToLowerInvariant() is not ("0" or "off");
        }

        return result;
    }

    public static TextAlignment? Align(string text) => text.ToLowerInvariant() switch
    {
        "left" or "start" or "-webkit-left" => TextAlignment.Left,
        "center" or "-webkit-center" or "-internal-center" => TextAlignment.Center,
        "right" or "end" or "-webkit-right" => TextAlignment.Right,
        "justify" => TextAlignment.Justify,
        _ => null,
    };

    /// <summary>Where a <c>text-align</c> of the <c>-webkit-</c> kind places the blocks inside, and null for any other.</summary>
    public static HorizontalAlignment? BlockAlign(string text) => text.ToLowerInvariant() switch
    {
        "-webkit-left" => HorizontalAlignment.Left,
        "-webkit-center" => HorizontalAlignment.Center,
        "-webkit-right" => HorizontalAlignment.Right,
        _ => null,
    };

    /// <summary>
    /// The families a font-family list names, in the order they are to be tried, or null where it names none.
    /// A generic name after them ends the list, since a browser always has a font for it; Papira's is the
    /// default font, which text is set in where none of the families is found. A generic name ahead of them
    /// is passed over, so that the font the author asked for by name is the one used. Monospaced text is set
    /// in Courier New.
    /// </summary>
    public static string[]? Families(string text)
    {
        List<string>? families = null;
        foreach (var part in text.Split(','))
        {
            var family = part.Trim().Trim('"', '\'');
            if (family.Length == 0)
                continue;

            if (family is "monospace" or "ui-monospace")
            {
                (families ??= []).Add("Courier New");
                break;
            }

            if (family is "serif" or "sans-serif" or "cursive" or "fantasy" or "system-ui" or "ui-sans-serif" or "ui-serif")
            {
                if (families != null)
                    break;

                continue;
            }

            (families ??= []).Add(family);
            if (families.Count == MaxFamilies)
                break;
        }

        return families?.ToArray();
    }

    /// <summary>How many families of a list are tried. Style sheets name up to a dozen.</summary>
    private const int MaxFamilies = 32;
}
