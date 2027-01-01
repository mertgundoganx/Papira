namespace Papira;

/// <summary>How heavy the letters are, from the lightest face of a family to the heaviest.</summary>
public enum FontWeight
{
    Thin = 100,
    ExtraLight = 200,
    Light = 300,
    Normal = 400,
    Medium = 500,
    SemiBold = 600,
    Bold = 700,
    ExtraBold = 800,
    Black = 900,
}

/// <summary>How the lines a text is decorated with — underline, overline, line-through — are drawn.</summary>
public enum TextDecorationStyle
{
    /// <summary>One unbroken line.</summary>
    Solid,

    /// <summary>Two thin lines, one beside the other.</summary>
    Doubled,

    /// <summary>A row of dots.</summary>
    Dotted,

    /// <summary>A row of short dashes.</summary>
    Dashed,

    /// <summary>A wave, as spelling checkers draw under a word.</summary>
    Wavy,
}

/// <summary>Where text that is raised or lowered off its line stands; see <see cref="TextStyle.Subscript"/>.</summary>
internal enum ScriptPosition : byte { Baseline, Subscript, Superscript }

/// <summary>
/// What a piece of text is lined up with when it is not lined up on its baseline: the middle, the top or
/// the bottom of the text around it, or the top or the bottom of the whole line. These are the values of
/// <c>vertical-align</c> that depend on more than the text itself.
/// </summary>
internal enum VerticalAnchor : byte { Baseline, Middle, TextTop, TextBottom, Top, Bottom }

/// <summary>Which of the rules about where a line may break apply to a piece of text.</summary>
[Flags]
internal enum WrapRules : byte
{
    None = 0,

    /// <summary>The text is not broken between lines at all: <c>white-space: nowrap</c> and <c>pre</c>.</summary>
    NoWrap = 1,

    /// <summary>A line may break between any two letters: <c>word-break: break-all</c>.</summary>
    BreakAll = 2,

    /// <summary>Spaces take room at the end of a line and wrap like letters: <c>white-space: break-spaces</c>.</summary>
    BreakSpaces = 4,
}

/// <summary>A copy of text drawn behind it, moved by an offset and in a colour of its own.</summary>
internal readonly record struct TextShadow(float X, float Y, Color Color, float Alpha);

/// <summary>
/// Immutable text style. Unset properties are inherited from the enclosing default style
/// (span → text block → container → page → document → built-in defaults).
/// </summary>
public sealed record TextStyle
{
    internal string? Family { get; init; }

    /// <summary>
    /// Families that stand in for <see cref="Family"/>, in order, where it is not found, as the rest of a
    /// <c>font-family</c> list does. They belong to the family and are inherited together with it.
    /// </summary>
    internal IReadOnlyList<string>? Substitutes { get; init; }
    internal IReadOnlyList<string>? FallbackFamilies { get; init; }
    internal float? Size { get; init; }
    internal FontWeight? Weight { get; init; }
    internal bool? IsItalic { get; init; }
    internal Color? TextColor { get; init; }
    internal float? LineHeightFactor { get; init; }
    internal float? Spacing { get; init; }
    internal bool? IsUnderline { get; init; }
    internal bool? IsStrikethrough { get; init; }
    internal string? Features { get; init; }
    internal bool? ScreenMetrics { get; init; }
    internal bool? IsOverline { get; init; }
    internal Color? LineColor { get; init; }
    internal TextDecorationStyle? LineStyle { get; init; }
    internal float? LineThickness { get; init; }
    internal float? LineOffset { get; init; }

    /// <summary>
    /// How far the box the decoration lines belong to is raised. Text raised further inside it — a
    /// subscript in an underlined sentence — is still underlined where the sentence is.
    /// </summary>
    internal float? LineRaise { get; init; }
    internal float? WordGap { get; init; }

    /// <summary>How far the text is raised off the baseline of its line, in points; lowered when negative.</summary>
    internal float? Raise { get; init; }

    /// <summary>How far the text is raised, as a share of its own line height: <c>vertical-align: 50%</c>.</summary>
    internal float? RaiseLineHeights { get; init; }

    internal ScriptPosition? Position { get; init; }
    internal VerticalAnchor? Anchor { get; init; }

    /// <summary>The style of the text around an anchored piece, which its middle or its top is measured from.</summary>
    internal TextStyle? AnchorParent { get; init; }

    internal WrapRules? Wrap { get; init; }

    /// <summary>How many spaces apart the tab stops are; unset, a tab is drawn as a single space.</summary>
    internal int? TabSize { get; init; }
    internal bool? NoKerning { get; init; }

    /// <summary>
    /// Whether the font joins letters such as f and i into the ligatures it offers of its own accord. True
    /// asks for them in all text, as a browser does; false leaves them out even where the text is shaped for
    /// other reasons; unset forms them only in text that is shaped anyway.
    /// </summary>
    internal bool? Ligatures { get; init; }
    internal TextShadow[]? Shadows { get; init; }

    /// <summary>
    /// The fonts of the markup this text belongs to (<see cref="HtmlOptions.Font(string, byte[])"/>), looked up
    /// before any other.
    /// </summary>
    internal Papira.Fonts.FontScope? MarkupFonts { get; init; }

    /// <summary>
    /// The fonts of the document being written (<see cref="Document.WithFont(byte[])"/>), looked up after those
    /// of the markup and before the ones registered with <see cref="FontManager"/>.
    /// </summary>
    internal Papira.Fonts.FontScope? DocumentFonts { get; init; }

    /// <summary>A style with nothing set; everything is inherited.</summary>
    public static TextStyle Default { get; } = new();

    internal static TextStyle BuiltIn { get; } = new()
    {
        Family = FontManager.DefaultFontFamily,
        Size = 12,
        Weight = Papira.FontWeight.Normal,
        IsItalic = false,
        TextColor = Colors.Black,
        LineHeightFactor = null,
        Spacing = 0,
        IsUnderline = false,
        IsStrikethrough = false,
    };

    /// <summary>
    /// Sets the font family. Characters missing from it are taken from <paramref name="fallbacks"/> in order,
    /// then from <see cref="FontManager.FallbackFontFamilies"/> and finally from any other registered font.
    /// </summary>
    public TextStyle FontFamily(string family, params string[] fallbacks) =>
        this with { Family = family, Substitutes = null, FallbackFamilies = fallbacks.Length > 0 ? fallbacks.ToArray() : FallbackFamilies };
    public TextStyle FontSize(float size) => this with { Size = float.IsFinite(size) && size > 0 ? size : throw new ArgumentOutOfRangeException(nameof(size), size, "A font size is a finite number of points greater than zero.") };
    public TextStyle FontWeight(FontWeight weight) => this with { Weight = weight };
    public TextStyle Thin() => FontWeight(Papira.FontWeight.Thin);
    public TextStyle Light() => FontWeight(Papira.FontWeight.Light);
    public TextStyle NormalWeight() => FontWeight(Papira.FontWeight.Normal);
    public TextStyle Medium() => FontWeight(Papira.FontWeight.Medium);
    public TextStyle SemiBold() => FontWeight(Papira.FontWeight.SemiBold);
    public TextStyle Bold() => FontWeight(Papira.FontWeight.Bold);
    public TextStyle Black() => FontWeight(Papira.FontWeight.Black);
    public TextStyle Italic(bool value = true) => this with { IsItalic = value };
    public TextStyle FontColor(Color color) => this with { TextColor = color };

    /// <summary>Line height as a multiple of the font size. When unset, the font's natural line spacing is used.</summary>
    public TextStyle LineHeight(float factor) => this with { LineHeightFactor = factor };

    /// <summary>
    /// Asks the font for the features named, by their four-letter OpenType names, separated by spaces or
    /// commas: <c>"tnum"</c> for figures of equal width, <c>"zero"</c> for a slashed zero, <c>"smcp"</c>
    /// for small capitals. A font that does not offer one simply does not apply it.
    /// </summary>
    public TextStyle FontFeatures(string? features) => this with { Features = features };

    /// <summary>
    /// Measures the text the way a browser measures it: what the font says about its letters is rounded
    /// to whole screen pixels before a line is laid out. A page is not a screen, so Papira does not do
    /// this of its own accord — but a document laid out from markup is measured that way, so that it
    /// breaks over its pages where a browser would break it.
    /// </summary>
    internal TextStyle MeasuredLikeAScreen() => this with { ScreenMetrics = true };

    /// <summary>Additional space between characters, in points.</summary>
    public TextStyle LetterSpacing(float points) => this with { Spacing = points };

    public TextStyle Underline(bool value = true) => this with { IsUnderline = value };
    public TextStyle Strikethrough(bool value = true) => this with { IsStrikethrough = value };

    /// <summary>Draws a line over the text, along the top of its tallest letters.</summary>
    public TextStyle Overline(bool value = true) => this with { IsOverline = value };

    /// <summary>The colour of the underline, the overline and the line through the text; by default the text's own.</summary>
    public TextStyle DecorationColor(Color color) => this with { LineColor = color };

    /// <summary>How the underline, the overline and the line through the text are drawn: solid, doubled, dotted, dashed or wavy.</summary>
    public TextStyle DecorationStyle(TextDecorationStyle style) => this with { LineStyle = style };

    /// <summary>How thick the underline, the overline and the line through the text are, in points; by default what the font says.</summary>
    public TextStyle DecorationThickness(float points) =>
        this with { LineThickness = float.IsFinite(points) && points > 0 ? points : throw new ArgumentOutOfRangeException(nameof(points), points, "A thickness is a finite number of points greater than zero.") };

    /// <summary>
    /// How far below the baseline the underline starts, in points. By default the font says where its
    /// underline goes.
    /// </summary>
    public TextStyle UnderlineOffset(float points) =>
        this with { LineOffset = float.IsFinite(points) ? points : throw new ArgumentOutOfRangeException(nameof(points), points, "An offset is a finite number of points.") };

    /// <summary>Additional space after every space between words, in points; may be negative.</summary>
    public TextStyle WordSpacing(float points) =>
        this with { WordGap = float.IsFinite(points) ? points : throw new ArgumentOutOfRangeException(nameof(points), points, "A spacing is a finite number of points.") };

    /// <summary>
    /// Draws the text as a subscript: smaller, and below the baseline. The size and the drop are the
    /// ones the font states for its subscripts, which is how a typesetter sets them; a font that states
    /// none gets two thirds of the size, dropped by a seventh of it. A browser sets &lt;sub&gt; its own
    /// way, and the markup this library reads is set that way.
    /// </summary>
    public TextStyle Subscript() => this with { Position = ScriptPosition.Subscript };

    /// <summary>
    /// Draws the text as a superscript: smaller, and above the baseline, by the size and the rise the
    /// font states for its superscripts; see <see cref="Subscript"/>.
    /// </summary>
    public TextStyle Superscript() => this with { Position = ScriptPosition.Superscript };

    /// <summary>
    /// Raises the text off the baseline of its line by <paramref name="points"/>, or lowers it when the
    /// number is negative, without changing its size. A line makes room for text raised above it.
    /// </summary>
    public TextStyle BaselineShift(float points) =>
        this with { Raise = float.IsFinite(points) ? points : throw new ArgumentOutOfRangeException(nameof(points), points, "A shift is a finite number of points.") };

    /// <summary>Fills unset properties of this style from <paramref name="parent"/>.</summary>
    internal TextStyle InheritFrom(TextStyle parent)
    {
        if (ReferenceEquals(this, Default))
            return parent;

        // A style that sets everything its parent sets takes nothing from it — a parent that sets nothing
        // least of all: it stands as it is, and as it cannot change, it is handed on rather than copied.
        if (ReferenceEquals(parent, Default) || Covers(parent))
            return this;

        return new TextStyle
        {
            Family = Family ?? parent.Family,
            Substitutes = Family != null ? Substitutes : parent.Substitutes,
            FallbackFamilies = FallbackFamilies ?? parent.FallbackFamilies,
            Size = Size ?? parent.Size,
            Weight = Weight ?? parent.Weight,
            IsItalic = IsItalic ?? parent.IsItalic,
            TextColor = TextColor ?? parent.TextColor,
            LineHeightFactor = LineHeightFactor ?? parent.LineHeightFactor,
            Spacing = Spacing ?? parent.Spacing,
            IsUnderline = IsUnderline ?? parent.IsUnderline,
            IsStrikethrough = IsStrikethrough ?? parent.IsStrikethrough,
            Features = Features ?? parent.Features,
            ScreenMetrics = ScreenMetrics ?? parent.ScreenMetrics,
            MarkupFonts = MarkupFonts ?? parent.MarkupFonts,
            DocumentFonts = DocumentFonts ?? parent.DocumentFonts,
            IsOverline = IsOverline ?? parent.IsOverline,
            LineColor = LineColor ?? parent.LineColor,
            LineStyle = LineStyle ?? parent.LineStyle,
            LineThickness = LineThickness ?? parent.LineThickness,
            LineOffset = LineOffset ?? parent.LineOffset,
            LineRaise = LineRaise ?? parent.LineRaise,
            WordGap = WordGap ?? parent.WordGap,
            Raise = Raise ?? parent.Raise,
            RaiseLineHeights = RaiseLineHeights ?? parent.RaiseLineHeights,
            Position = Position ?? parent.Position,
            Anchor = Anchor ?? parent.Anchor,
            AnchorParent = AnchorParent ?? parent.AnchorParent,
            Wrap = Wrap ?? parent.Wrap,
            TabSize = TabSize ?? parent.TabSize,
            NoKerning = NoKerning ?? parent.NoKerning,
            Ligatures = Ligatures ?? parent.Ligatures,
            Shadows = Shadows ?? parent.Shadows,
        };
    }

    /// <summary>Whether the style sets every property <paramref name="parent"/> sets, so that inheriting from it changes nothing.</summary>
    private bool Covers(TextStyle parent) =>
        (Family != null || parent.Family == null) && (FallbackFamilies != null || parent.FallbackFamilies == null) &&
        (Size != null || parent.Size == null) && (Weight != null || parent.Weight == null) &&
        (IsItalic != null || parent.IsItalic == null) && (TextColor != null || parent.TextColor == null) &&
        (LineHeightFactor != null || parent.LineHeightFactor == null) && (Spacing != null || parent.Spacing == null) &&
        (IsUnderline != null || parent.IsUnderline == null) &&
        (IsStrikethrough != null || parent.IsStrikethrough == null) && (Features != null || parent.Features == null) &&
        (ScreenMetrics != null || parent.ScreenMetrics == null) &&
        (MarkupFonts != null || parent.MarkupFonts == null) &&
        (DocumentFonts != null || parent.DocumentFonts == null) && (IsOverline != null || parent.IsOverline == null) &&
        (LineColor != null || parent.LineColor == null) && (LineStyle != null || parent.LineStyle == null) &&
        (LineThickness != null || parent.LineThickness == null) && (LineOffset != null || parent.LineOffset == null) &&
        (LineRaise != null || parent.LineRaise == null) && (WordGap != null || parent.WordGap == null) &&
        (Raise != null || parent.Raise == null) && (RaiseLineHeights != null || parent.RaiseLineHeights == null) &&
        (Position != null || parent.Position == null) && (Anchor != null || parent.Anchor == null) &&
        (AnchorParent != null || parent.AnchorParent == null) && (Wrap != null || parent.Wrap == null) &&
        (TabSize != null || parent.TabSize == null) && (NoKerning != null || parent.NoKerning == null) &&
        (Ligatures != null || parent.Ligatures == null) && (Shadows != null || parent.Shadows == null);
}
