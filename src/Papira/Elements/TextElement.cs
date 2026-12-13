using System.Text;
using Papira.Fonts;
using Papira.Infrastructure;
using Papira.Rendering;
using Papira.Text;

namespace Papira.Elements;

/// <summary>A text style resolved to a concrete font face and point-based metrics.</summary>
internal sealed class ResolvedTextStyle
{
    public ResolvedTextStyle(TextStyle style)
        : this(style, FontManager.Resolve(style))
    {
    }

    /// <summary>The style rendered with a specific font face, e.g. a fallback font.</summary>
    public ResolvedTextStyle(TextStyle style, ResolvedFont resolvedFont)
    {
        Font = resolvedFont;
        var size = style.Size ?? 12;
        Color = style.TextColor ?? Colors.Black;
        LetterSpacing = style.Spacing ?? 0;
        Underline = style.IsUnderline ?? false;
        Strikethrough = style.IsStrikethrough ?? false;
        Overline = style.IsOverline ?? false;
        DecorationColor = style.LineColor;
        DecorationStyle = style.LineStyle ?? TextDecorationStyle.Solid;
        DecorationThickness = style.LineThickness;
        UnderlineOffset = style.LineOffset;
        DecorationRaise = style.LineRaise;
        WordSpacing = style.WordGap ?? 0;
        Wrap = style.Wrap ?? WrapRules.None;
        Kerning = style.NoKerning != true;
        Anchor = style.Anchor ?? VerticalAnchor.Baseline;
        Shadows = style.Shadows is { Length: > 0 } shadows ? shadows : null;
        Shift = style.Raise ?? 0;

        // A subscript or a superscript is set at the size and the offset the font designs them for. The
        // font of the span decides, even for the letters a fallback font draws, so that they line up.
        if (style.Position is ScriptPosition.Subscript or ScriptPosition.Superscript)
        {
            var primary = FontManager.Resolve(style.Family, style.Weight ?? FontWeight.Normal, style.IsItalic ?? false).Font;
            var superscript = style.Position == ScriptPosition.Superscript;
            var designed = (superscript ? primary.SuperscriptSize : primary.SubscriptSize) / (float)primary.UnitsPerEm;
            var offset = (superscript ? primary.SuperscriptOffset : primary.SubscriptOffset) / (float)primary.UnitsPerEm;

            // What a font states is believed only where it is a size and an offset a typesetter would use.
            var plausible = designed is >= 0.3f and <= 1 && offset is > 0 and < 1;
            Shift += (superscript ? 1 : -1) * size * (plausible ? offset : superscript ? 0.35f : 1 / 7f);
            size *= plausible ? designed : 2 / 3f;
        }

        Size = size;
        var font = Font.Font;
        Scale = Size / font.UnitsPerEm;

        // A browser rounds each of the three numbers a font gives for its line — how far it reaches above
        // the baseline, how far below, and the space it asks for between lines — to whole screen pixels,
        // and lays out the line from what is left. Text that is to break over its pages where a browser
        // would break it is measured the same way; everything else is measured as the font states it.
        var screen = style.ScreenMetrics == true;
        ScreenMetrics = screen;
        Ascent = screen ? Pixels(font.Ascender * Scale) : font.Ascender * Scale;
        Descent = screen ? Pixels(-font.Descender * Scale) : -font.Descender * Scale;
        LineHeight = style.LineHeightFactor is { } factor
            ? Size * factor
            : Ascent + Descent + (screen ? Pixels(font.LineGap * Scale) : font.LineGap * Scale);

        // The space a line height leaves beyond the letters is shared out above and below them. A browser
        // gives the top its share in whole pixels, rounded down, and the bottom what is left.
        var leading = LineHeight - Ascent - Descent;
        var above = screen ? MathF.Floor(leading / 2 * 4 / 3) * 0.75f : leading / 2;
        Above = Ascent + above;
        Below = Descent + leading - above;

        if (style.RaiseLineHeights is { } share)
            Shift += share * LineHeight;

        Features = ParseFeatures(style.Features);

        // Letters pulled apart are not joined, as a browser does not join them either.
        Ligatures = LetterSpacing == 0 && style.Ligatures != false;
        ShapesLigatures = Ligatures && style.Ligatures == true && font.Substitution.OffersLatinLigatures;

        if (style.TabSize is { } tabs)
            TabWidth = tabs * (font.GetAdvance(font.GetGlyph(' ')) * Scale + LetterSpacing + WordSpacing);
    }

    /// <summary>A length rounded to whole screen pixels, of which there are 96 to the inch.</summary>
    internal static float Pixels(float points) => MathF.Round(points * 4 / 3) * 0.75f;

    /// <summary>
    /// The features the style asks the font for, by their four-letter names. A number or "on"/"off" after
    /// a name says whether it is wanted, as <c>font-feature-settings</c> writes it.
    /// </summary>
    private static uint[]? ParseFeatures(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var tags = new List<uint>(4);
        foreach (var part in text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = part.Trim('"', '\'');
            if (token is "0" or "off")
            {
                if (tags.Count > 0)
                    tags.RemoveAt(tags.Count - 1);

                continue;
            }

            if (token is "1" or "on")
                continue;

            if (token.Length == 4 && token.All(char.IsAsciiLetterOrDigit))
                tags.Add(Papira.Fonts.TrueTypeFont.Tag(token));
        }

        return tags.Count > 0 ? [.. tags] : null;
    }

    public ResolvedFont Font { get; }
    public float Size { get; }
    public Color Color { get; private set; }
    public float LetterSpacing { get; }
    public bool Underline { get; }
    public bool Strikethrough { get; }
    public bool Overline { get; }

    /// <summary>The colour of the lines drawn over, under and through the text; null for the text's own.</summary>
    public Color? DecorationColor { get; private set; }
    public TextDecorationStyle DecorationStyle { get; }
    public float? DecorationThickness { get; }
    public float? UnderlineOffset { get; }

    /// <summary>How far the box the decoration lines belong to is raised, where that is not the text's own raise.</summary>
    public float? DecorationRaise { get; }
    public float WordSpacing { get; }
    public WrapRules Wrap { get; }
    public bool Kerning { get; }
    public float Scale { get; }
    public float Ascent { get; }
    public float Descent { get; }
    public float LineHeight { get; }

    /// <summary>Whether the text is measured the way a browser measures it; see <see cref="TextStyle.MeasuredLikeAScreen"/>.</summary>
    public bool ScreenMetrics { get; }

    /// <summary>How far the line reaches above the baseline for this text: its ascent and its share of the line height.</summary>
    public float Above { get; }

    /// <summary>How far the line reaches below the baseline for this text: its descent and the rest of the line height.</summary>
    public float Below { get; }

    /// <summary>How far the text is raised off the baseline of its line, in points; negative when it is lowered.</summary>
    public float Shift { get; set; }

    /// <summary>What the text is lined up with, where it is the top or the bottom of its line rather than a baseline.</summary>
    public VerticalAnchor Anchor { get; }

    /// <summary>How far apart the tab stops of the text are, or zero where a tab is only a space.</summary>
    public float TabWidth { get; }

    /// <summary>The copies of the text drawn behind it, or null for none.</summary>
    public TextShadow[]? Shadows { get; }

    /// <summary>The features the font is asked for beyond the ones every text gets, or null for none.</summary>
    public uint[]? Features { get; }

    /// <summary>Whether the shaper may join letters into the ligatures the font offers of its own accord.</summary>
    public bool Ligatures { get; }

    /// <summary>
    /// Whether the text is shaped for its ligatures even where it is plain enough to be drawn as it is
    /// written: text a browser lays out, in a font that offers some.
    /// </summary>
    public bool ShapesLigatures { get; }

    private ResolvedTextStyle[]? _shadowStyles;

    /// <summary>The style each shadow of the text is drawn in: the same letters in the shadow's colour.</summary>
    public ResolvedTextStyle ShadowStyle(int index)
    {
        _shadowStyles ??= new ResolvedTextStyle[Shadows!.Length];
        if (_shadowStyles[index] is { } cached)
            return cached;

        var copy = (ResolvedTextStyle)MemberwiseClone();
        copy._shadowStyles = null;
        copy.Color = Shadows![index].Color;
        copy.DecorationColor = null;
        return _shadowStyles[index] = copy;
    }
}

internal sealed class TextSpan
{
    public string? Text;
    public Func<LayoutContext, string>? DynamicText;
    public TextStyle Style = TextStyle.Default;

    /// <summary>The address this piece of the paragraph opens, if it is a link.</summary>
    public string? Uri;

    /// <summary>The named section this piece of the paragraph jumps to, if it is an internal link.</summary>
    public string? Section;

    public bool IsLink => Uri != null || Section != null;

    /// <summary>A float written at this place in the paragraph, which the lines flow around; it has no text.</summary>
    public FloatElement? Float;

    /// <summary>The innermost inline box the text stands in, whose background and border are drawn behind it.</summary>
    public InlineBox? Box;

    /// <summary>
    /// Which edge of <see cref="Box"/> this piece is, where it is one: the room its margin, border and
    /// padding take on that side of the line. An edge has no text.
    /// </summary>
    public InlineEdge Edge;

    /// <summary>
    /// A box that stands in the line as a word does — an inline-block, a picture — and is laid out and
    /// drawn as an element of its own. It has no text; <see cref="Style"/> is the text around it.
    /// </summary>
    public Element? Atom;

    /// <summary>How <see cref="Atom"/> is lined up in its line, and how far it is raised off the baseline.</summary>
    public VerticalAnchor AtomAnchor;

    public float AtomRaise;

    /// <summary>Which line of <see cref="Atom"/> sits on the baseline of the line it stands in.</summary>
    public AtomBaseline AtomBaseline;

    /// <summary>Whether the piece stands in the line as something other than text: an edge of a box, or a box.</summary>
    public bool IsObject => Edge != InlineEdge.None || Atom != null;
}

/// <summary>The side of an inline box a piece of a paragraph stands for, in the order the box is written.</summary>
/// <summary>
/// The line of a box standing in a line of text that the text lines up on: the first, as a flex box or a
/// table does; the last, as an inline-block does; or none, the bottom of the box, as a picture or an
/// inline-block that hides what overflows it does.
/// </summary>
internal enum AtomBaseline : byte
{
    First,
    Last,
    Bottom,
}

internal enum InlineEdge : byte { None, Start, End }

/// <summary>
/// The box an inline element of markup draws around its text: a background, a border and padding that
/// reach above and below the letters without making the line any taller, and padding, border and margin
/// at either end that take room in the line. Broken over lines, each piece is drawn on its own; by default
/// the box is cut where the line breaks (<c>box-decoration-break: slice</c>), so that its first piece
/// alone has its start edge and its last piece alone its end edge.
/// </summary>
internal sealed class InlineBox
{
    /// <summary>The text style of the element itself, whose font gives the height the background covers; null for that of its text.</summary>
    public TextStyle? Style;

    /// <summary>What the box paints, or null where it only takes room.</summary>
    public BoxPaint? Paint;

    public float MarginLeft, MarginRight;

    /// <summary>How wide the border is on each side, as it takes room.</summary>
    public float BorderLeft, BorderTop, BorderRight, BorderBottom;

    public float PaddingLeft, PaddingTop, PaddingRight, PaddingBottom;

    /// <summary>Whether every piece of the box is drawn as a whole box, as <c>box-decoration-break: clone</c> asks.</summary>
    public bool Clone;

    /// <summary>Whether the box runs right to left, so that it starts on its right.</summary>
    public bool RightToLeft;

    /// <summary>How opaque the box and everything in it is drawn, from 0 to 1.</summary>
    public float Opacity = 1;

    /// <summary>The inline box this one stands in, if any.</summary>
    public InlineBox? Parent;

    /// <summary>Where the box comes among the boxes of its paragraph, in the order they are written; -1 until it is shaped.</summary>
    internal int Index = -1;

    /// <summary>The room the box takes before its content: margin, border and padding on its start side.</summary>
    public float StartWidth => RightToLeft ? MarginRight + BorderRight + PaddingRight : MarginLeft + BorderLeft + PaddingLeft;

    /// <summary>The room the box takes after its content.</summary>
    public float EndWidth => RightToLeft ? MarginLeft + BorderLeft + PaddingLeft : MarginRight + BorderRight + PaddingRight;

    /// <summary>The margin on the start side, which is outside what the box paints.</summary>
    public float StartMargin => RightToLeft ? MarginRight : MarginLeft;

    public float EndMargin => RightToLeft ? MarginLeft : MarginRight;

    /// <summary>
    /// Whether an edge of the box stands on its left: a start that the text around it lays out left to
    /// right, or an end that it lays out the other way. Where the box runs the way its line does, which is
    /// nearly always, this is its start side.
    /// </summary>
    internal static bool OnLeft(InlineEdge edge, byte level) => (edge == InlineEdge.Start) == ((level & 1) == 0);

    /// <summary>The room an edge of the box takes on the side of the line it lands on.</summary>
    internal float EdgeWidth(InlineEdge edge, byte level) =>
        OnLeft(edge, level) ? MarginLeft + BorderLeft + PaddingLeft : MarginRight + BorderRight + PaddingRight;

    /// <summary>The margin of an edge of the box on the side of the line it lands on.</summary>
    internal float EdgeMargin(InlineEdge edge, byte level) => OnLeft(edge, level) ? MarginLeft : MarginRight;
}

internal enum TextAlignment : byte { Left, Center, Right, Justify }

/// <summary>
/// What is worked out for each character of a paragraph on the way to its glyphs, and wanted only while
/// the paragraph is shaped. A layout shapes one paragraph at a time, so its paragraphs share one set, which
/// grows to the longest of them, rather than each keeping its own for as long as it lives.
/// </summary>
internal sealed class CharacterBuffers
{
    public int[] SpanStyleOf = [];
    public int[] CharStyle = [];
    public ushort[] CharGlyph = [];
    public byte[] CharLevels = [];

    public void Ensure(int characters)
    {
        if (SpanStyleOf.Length >= characters)
            return;

        var size = Math.Max(characters, SpanStyleOf.Length * 2);
        SpanStyleOf = new int[size];
        CharStyle = new int[size];
        CharGlyph = new ushort[size];
        CharLevels = new byte[size];
    }
}

/// <summary>
/// A paragraph of styled spans. Text is shaped once (codepoint → glyph → advance) and line-broken
/// per available width; results are cached, so repeated measuring during layout is cheap.
/// </summary>
internal sealed class TextElement : Element
{
    private struct Line
    {
        public int Start;       // first glyph
        public int End;         // end of visible glyphs (trailing spaces excluded)
        public int Next;        // first glyph of the following line
        public float Width;
        public float Height;
        public float Ascent;    // from the top of the line to its baseline
        public float Descent;   // from the baseline to the bottom of the line
        public float Indent;    // how far the line starts in from its edge
        public bool EndsParagraph;
        public bool Hyphen;     // the line ends at a soft hyphen, which is drawn
        public bool Ellipsis;   // the line was cut short, and ends in an ellipsis
        public float Left;      // how far in from the left edge the room for the line begins, beside floats
        public float Room;      // how wide the room for the line is, beside floats
        public float Gap;       // how far below the line before it the line is moved, to clear floats
        public int Hang;        // the spaces from here to the end hang past the end of the line unseen
    }

    public readonly List<TextSpan> Spans = [];

    /// <summary>Unset means left for a left to right paragraph and right for a right to left one.</summary>
    public TextAlignment? Alignment;

    /// <summary>
    /// How the last line, and every line a line break ends, is aligned; unset means as the others, except
    /// that justified text ends on a line set to the start.
    /// </summary>
    public TextAlignment? LastLineAlignment;

    public TextStyle ParagraphStyle = TextStyle.Default;
    public TextDirection Direction = TextDirection.Auto;

    /// <summary>
    /// Whether every line is at least as tall as a line of the paragraph's own style, as the lines of a
    /// browser are: a line of small print in a paragraph of larger text keeps the height of the larger.
    /// </summary>
    public bool Strut;

    /// <summary>How far the first line starts in from its edge, in points and as a share of the width.</summary>
    public float IndentPoints, IndentShare;

    /// <summary>Whether a line too long for its width is cut short and ends in an ellipsis.</summary>
    public bool Ellipsis;

    /// <summary>What this text is in a tagged document: a paragraph, or a heading of some level.</summary>
    public string Role = "P";

    /// <summary>
    /// Where the text stands in the document among the floats: it flows around the floats written before
    /// it and those written inside it, not around one written further down.
    /// </summary>
    public int FloatOrder = int.MaxValue;

    /// <summary>Whether the lines flow around floats; a list's marker keeps its place beside its item.</summary>
    public bool BesideFloats = true;

    /// <summary>
    /// How many lines of the paragraph a page must hold at least where it breaks it — at its foot
    /// (<c>orphans</c>) and at the head of the next (<c>widows</c>). A paragraph that cannot be broken so
    /// moves on whole, or with as many lines as the next page needs. Zero asks for nothing.
    /// </summary>
    public int Orphans, Widows;

    // The paragraph in logical order, one entry per character.
    private int[] _text = [];
    private int _textLength;

    // Lent by the layout while the paragraph is shaped (see CharacterBuffers), and read only then: the
    // next paragraph shaped writes over them.
    private int[] _spanStyleOf = [];  // the style of the span the character came from
    private int[] _charStyle = [];    // the style that draws it, which may use a fallback font
    private ushort[] _charGlyph = []; // the glyph that style has for it, before any shaping
    private byte[] _charLevels = [];  // embedding level from the bidirectional algorithm

    // Shaping results, one entry per glyph. Substitution can merge characters into one glyph or expand
    // one into several, so these do not line up with the characters above; _cluster says where each came from.
    private ushort[] _glyphs = [];
    private int[] _codepoints = [];
    private float[] _advances = [];
    private short[] _kerning = []; // adjustment after each glyph, in font units (already included in _advances)
    private int[] _styleOf = [];   // index into _styles; differs from the span's style where a fallback font is used
    private byte[] _levelOf = [];
    private int[] _cluster = [];
    private ushort[] _clusterLength = [];
    private float[] _offsetX = [];   // where positioning moves the glyph, in points; empty until a glyph is moved
    private float[] _offsetY = [];
    private int[] _visual = [];    // scratch: the order the glyphs of one line are drawn in
    private int _length;
    private bool _bidi;
    private bool _hasLigatures;
    private bool _hasOffsets;     // any glyph is drawn away from where the pen stands
    private bool _hasComplexScript;
    private bool _hasScripts;     // any character belongs to a script, is a picture or a mark: what the shaper is for
    private bool _plainDirection;
    private byte _paragraphLevel;
    private ShapingBuffer? _buffer;
    private ushort[] _reverseGlyphs = [];
    private int[] _reverseCodepoints = [];
    private short[] _reverseKerning = [];
    private readonly List<ResolvedTextStyle> _styles = [];
    private readonly List<TextStyle?> _spanStyles = [];   // parallel to _styles
    private readonly List<List<int>?> _fallbacks = [];    // parallel to _styles
    private readonly List<int> _spanOfStyle = [];         // parallel to _styles: the span a style came from
    private bool _tagSuspended;                           // a link interrupted the paragraph's marked content
    private bool _anyLink;                                // any span of the paragraph is a link
    private int _lastSpanStyle;
    private TextStyle? _shapedForStyle;
    private (int Page, int Total) _shapedForPage = (-1, -1);
    private bool _hasDynamic;
    private ResolvedTextStyle? _strut;     // the paragraph's own style, which every line is as tall as
    private bool _hasSoftBreaks;           // a soft hyphen, a zero width space or a kept tab
    private bool _hasTabs;                 // a kept tab, whose width depends on where in its line it falls
    private bool _hasWordSpacing;          // some text widens the spaces between its words
    private bool _hasWrapRules;            // some text is not to be broken, or may be broken anywhere
    private bool _hasAnchors;              // some text is lined up with the top or the bottom of its line
    private int[] _floatGlyphs = [];       // the glyph each float written in the paragraph stands before
    private FloatElement[] _floats = [];   // those floats, in the order they were written
    private bool _aroundFloats;            // the lines were broken around floats, and say where each stands

    // Pieces of the paragraph that are not text stand in it as one character each, which no font draws:
    // an edge of an inline box, as wide as its margin, border and padding there, or a box laid out as an
    // element of its own. Each has a span of its own, which says what it is.
    private bool _hasObjects;              // some character stands for an edge or a box
    private bool _hasAtoms;                // some character stands for a box laid out on its own
    private bool _hasBoxes;                // some text stands in an inline box, which is drawn behind it
    private bool _hasClones;               // some inline box is drawn whole on every line it reaches
    private bool _hasOpacity;              // some inline box is drawn see-through
    private readonly List<InlineBox> _boxes = [];         // the inline boxes of the paragraph, in the order they are written
    private ResolvedTextStyle[] _boxStyles = [];          // parallel to _boxes: the style that gives each its height
    private int[] _boxFirst = [], _boxLast = [];          // parallel to _boxes: the first and last glyph each holds
    private float[] _objectWidth = [];                    // per span: how much room an edge or a box takes in its line
    private float[] _atomAbove = [], _atomBelow = [];     // per span: how far a box reaches above and below the baseline
    private float[] _atomHeight = [];                     // per span: how tall a box is
    private float _atomsWidth = float.NaN;                // the width the boxes were last laid out at

    // Line breaking results for the text starting at _linesStart. Most paragraphs — the text of a table
    // cell, a label — are a single line, so room is made for one rather than the four a list starts with.
    private List<Line> _lines = new(1);

    /// <summary>
    /// The lines broken at the width asked for before the last one. A row measures an item that is as wide
    /// as its content at the width the row has and then at the width the item took, over and over; with
    /// only one width kept, every measure broke the whole paragraph again.
    /// </summary>
    private List<Line> _otherLines = new(1);
    private float _otherWidth = -1;
    private int _otherStart = -1;
    /// <summary>
    /// Whether the space the text ends with is drawn. A space at the end of a line is normally dropped,
    /// so that it neither widens the line nor pushes centred text off centre; where a box follows the
    /// text in the same line, that space stands between the two and is kept.
    /// </summary>
    public bool KeepTrailingSpace;

    private float _linesWidth = -1;
    private int _linesStart = -1;

    // Pagination state. The position is a glyph offset, not a line index: when the available width changes
    // between pages (e.g. in a Row), the remaining text is re-broken from exactly where the previous page ended.
    private int _resumeAt;
    private bool _done;

    private void EnsureShaped(LayoutContext context)
    {
        var page = (context.PageNumber, context.TotalPages);
        if (ReferenceEquals(_shapedForStyle, context.DefaultStyle) && (!_hasDynamic || _shapedForPage == page))
            return;

        _shapedForStyle = context.DefaultStyle;
        _shapedForPage = page;
        _linesWidth = -1;
        _otherWidth = -1;

        var paragraphStyle = ParagraphStyle.InheritFrom(context.DefaultStyle);
        _styles.Clear();
        _spanStyles.Clear();
        _fallbacks.Clear();
        _spanOfStyle.Clear();
        _anyLink = Spans.Exists(span => span.IsLink);
        _hasDynamic = false;

        CollectCharacters(context, paragraphStyle);
        _strut = Strut ? StrutStyle(paragraphStyle) : null;

        var text = _text.AsSpan(0, _textLength);
        _bidi = !_plainDirection || Direction == TextDirection.RightToLeft;
        _length = 0;
        _paragraphLevel = 0;
        _hasLigatures = false;
        _hasOffsets = false;

        // Text that neither changes direction nor joins its letters is drawn as it is written.
        if (!_bidi && !_hasComplexScript)
        {
            AppendPlainText();
            SpaceWords();
            FindFloats();
            if (_hasBoxes)
                FindBoxGlyphs();

            return;
        }

        if (_bidi)
            _paragraphLevel = ResolveLevels(text);
        else
            Array.Clear(_charLevels, 0, _textLength);

        ResolveFonts();

        for (var start = 0; start < _textLength;)
        {
            var end = RunEnd(start);
            AppendRun(start, end, context.Words);
            start = end;
        }

        SpaceWords();
        FindFloats();
        if (_hasBoxes)
            FindBoxGlyphs();
    }

    /// <summary>
    /// The style every line of the paragraph is as tall as. The text of a paragraph is mostly in the
    /// paragraph's own style, whose resolved style is then taken as it is: only how far it reaches above
    /// and below the baseline is read from it, which raising the text does not change. Only the first few
    /// styles are looked at, so that a paragraph of many spans does not compare them all.
    /// </summary>
    private ResolvedTextStyle StrutStyle(TextStyle paragraphStyle)
    {
        for (var i = 0; i < Math.Min(_styles.Count, 4); i++)
        {
            if (paragraphStyle.Equals(_spanStyles[i]))
                return _styles[i];
        }

        return new ResolvedTextStyle(paragraphStyle);
    }

    /// <summary>
    /// The embedding levels of the characters. An edge of a box and a box laid out on its own are neutral, as
    /// the object replacement character is: they take the direction of the text on both sides of them, and
    /// the direction of the paragraph between text running both ways.
    /// </summary>
    private byte ResolveLevels(Span<int> text)
    {
        if (!_hasObjects)
            return Bidi.Resolve(text, Direction, _charLevels.AsSpan(0, _textLength));

        text.Replace(ObjectCharacter, ObjectReplacement);
        try
        {
            return Bidi.Resolve(text, Direction, _charLevels.AsSpan(0, _textLength));
        }
        finally
        {
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == ObjectReplacement && Spans[_spanOfStyle[_spanStyleOf[i]]].IsObject)
                    text[i] = ObjectCharacter;
            }
        }
    }

    private const int ObjectReplacement = 0xFFFC;

    /// <summary>
    /// Widens the spaces between words by the word spacing of their text. The extra space is written into
    /// the file as an adjustment after the space, as kerning is, so that the words are drawn where they
    /// are measured to be.
    /// </summary>
    private void SpaceWords()
    {
        if (!_hasWordSpacing)
            return;

        for (var i = 0; i < _length; i++)
        {
            if (_codepoints[i] is not (' ' or NoBreakSpace))
                continue;

            var style = _styles[_styleOf[i]];
            if (style.WordSpacing == 0)
                continue;

            var units = (short)Math.Clamp(_kerning[i] + (style.WordSpacing / style.Scale), short.MinValue, short.MaxValue);
            _advances[i] += (units - _kerning[i]) * style.Scale;
            _kerning[i] = units;
        }
    }

    /// <summary>
    /// The common case: one glyph per character, in the order they were written. Fonts are resolved as the
    /// glyphs are produced, and kerning is applied to every stretch that shares a font.
    /// </summary>
    private void AppendPlainText()
    {
        var runStart = 0;
        var runStyle = -1;
        var spanStyle = -1;
        ResolvedTextStyle? style = null;
        TrueTypeFont? font = null;

        for (var i = 0; i < _textLength; i++)
        {
            var codepoint = _text[i];
            if (IsJoiner(codepoint))
                continue;

            var styleIndex = _spanStyleOf[i];
            if (codepoint == ObjectCharacter)
            {
                // Nothing is kerned or shaped across an edge of a box or a box.
                ApplyKerning(runStart, _length);
                Append(0, i, 1, styleIndex, 0, _objectWidth[_spanOfStyle[styleIndex]]);
                (runStart, runStyle) = (_length, -1);
                continue;
            }

            if (styleIndex != spanStyle)
            {
                spanStyle = styleIndex;
                style = _styles[styleIndex];
                font = style.Font.Font;
            }

            ushort glyph = 0;
            float advance = 0;

            if (IsSoftBreak(codepoint))
            {
                glyph = codepoint switch
                {
                    SoftHyphen => HyphenGlyph(ref styleIndex),
                    '\t' => font!.GetGlyph(' '),
                    _ => 0,
                };
            }
            else if (codepoint != '\n')
            {
                glyph = font!.GetGlyph(codepoint);
                if (glyph == 0)
                {
                    foreach (var candidate in Fallbacks(styleIndex))
                    {
                        var fallback = _styles[candidate].Font.Font.GetGlyph(codepoint);
                        if (fallback != 0)
                        {
                            styleIndex = candidate;
                            glyph = fallback;
                            break;
                        }
                    }

                    advance = Advance(_styles[styleIndex], glyph);
                }
                else
                {
                    advance = Advance(style!, glyph);
                }

            }

            // A character no font of the document can draw is left out; see Append.
            if (glyph == 0 && codepoint != '\n' && !IsSoftBreak(codepoint))
                continue;

            if (styleIndex != runStyle && (runStyle < 0 || !ShapesAlike(styleIndex, runStyle)))
            {
                ApplyKerning(runStart, _length);
                runStart = _length;
                runStyle = styleIndex;
            }

            _glyphs[_length] = glyph;
            _codepoints[_length] = codepoint;
            _advances[_length] = advance;
            _kerning[_length] = 0;
            _styleOf[_length] = styleIndex;
            _length++;
        }

        ApplyKerning(runStart, _length);
    }

    /// <summary>Reads the text of every span into one paragraph, in logical order.</summary>
    private void CollectCharacters(LayoutContext context, TextStyle paragraphStyle)
    {
        _hasComplexScript = false;
        _hasScripts = false;
        _plainDirection = true;
        _hasSoftBreaks = false;
        _hasTabs = false;
        _hasWordSpacing = false;
        _hasWrapRules = false;
        _hasAnchors = false;
        _hasObjects = _hasAtoms = _hasBoxes = _hasClones = _hasOpacity = false;
        _atomsWidth = float.NaN;
        foreach (var box in _boxes)
            box.Index = -1;

        _boxes.Clear();
        _boxStyles = [];
        var texts = new string[Spans.Count];
        var capacity = 0;
        for (var s = 0; s < Spans.Count; s++)
        {
            var span = Spans[s];
            if (span.DynamicText != null)
                _hasDynamic = true;

            texts[s] = span.DynamicText?.Invoke(context) ?? span.Text ?? string.Empty;
            capacity += texts[s].Length + (span.IsObject ? 1 : 0);
        }

        EnsureCapacity(capacity);
        var buffers = context.Characters;
        buffers.Ensure(capacity);
        (_spanStyleOf, _charStyle, _charGlyph, _charLevels) = (buffers.SpanStyleOf, buffers.CharStyle, buffers.CharGlyph, buffers.CharLevels);

        var n = 0;
        var floats = 0;
        for (var s = 0; s < Spans.Count; s++)
        {
            if (Spans[s].Float != null)
            {
                floats++;
                continue;
            }

            // A span in the paragraph's own style, as most are, comes to what the paragraph does.
            var textStyle = ReferenceEquals(Spans[s].Style, ParagraphStyle) ? paragraphStyle : Spans[s].Style.InheritFrom(paragraphStyle);
            var primary = AddStyle(new ResolvedTextStyle(textStyle), textStyle, s);
            _lastSpanStyle = primary;

            var resolved = _styles[primary];
            _hasWrapRules |= resolved.Wrap != WrapRules.None;
            _hasWordSpacing |= resolved.WordSpacing != 0;
            if (resolved.Anchor != VerticalAnchor.Baseline)
                Anchor(resolved, textStyle, paragraphStyle);

            var span = Spans[s];
            if (span.Box != null)
                AddBoxes(span.Box, textStyle, paragraphStyle);

            if (span.IsObject)
            {
                AddObject(span, s);
                _text[n] = ObjectCharacter;
                _spanStyleOf[n] = primary;
                n++;
                continue;
            }

            // Small capitals the font does not have are made from its capitals, set smaller, as a browser
            // makes them: the small letters are drawn as capitals of the smaller size, and with "all small
            // capitals" the capitals too.
            var (smallCaps, capitals) = SyntheticSmallCaps(primary, textStyle, s);
            resolved = _styles[primary];

            // Only the shaper can ask the font for features, so text that wants them is shaped even
            // where it is plain enough to be drawn as it is written.
            _hasComplexScript |= resolved.Features != null || resolved.ShapesLigatures;

            // Most text is printable ASCII, none of which is ignored, belongs to a script, reads right to
            // left or breaks softly: it is copied as it is, without asking each character what it is.
            var chars = texts[s].AsSpan();
            if (smallCaps < 0 && !chars.ContainsAnyExceptInRange(' ', '~'))
            {
                var copied = _text.AsSpan(n, chars.Length);
                for (var i = 0; i < chars.Length; i++)
                    copied[i] = chars[i];

                _spanStyleOf.AsSpan(n, chars.Length).Fill(primary);
                n += chars.Length;
                continue;
            }

            foreach (var rune in texts[s].EnumerateRunes())
            {
                var codepoint = rune.Value;
                if (IsIgnorable(codepoint))
                    continue;

                var style = primary;
                if (smallCaps >= 0 && (capitals || Rune.IsLower(rune)))
                {
                    codepoint = Rune.ToUpperInvariant(rune).Value;
                    style = smallCaps;
                }

                _hasScripts |= TextShaper.ScriptOf(codepoint) != 0 || TextShaper.IsEmoji(codepoint) ||
                    (codepoint >= 0x0300 && TextShaper.IsCombining(codepoint));
                _plainDirection &= Bidi.IsPlainLeftToRight(codepoint);
                var tab = codepoint == '\t' && _styles[style].TabWidth > 0;
                _hasTabs |= tab;
                _hasSoftBreaks |= tab || codepoint is SoftHyphen or ZeroWidthSpace;
                _text[n] = codepoint == '\t' && !tab ? ' ' : codepoint;
                _spanStyleOf[n] = style;
                n++;
            }
        }

        // A paragraph of nothing but floats still has lines, empty ones, and they are as tall as its own text.
        if (_styles.Count == 0)
            _lastSpanStyle = AddStyle(new ResolvedTextStyle(paragraphStyle), paragraphStyle, 0);

        _textLength = n;
        _hasComplexScript |= _hasScripts;
        if (_floats.Length != floats)
        {
            _floats = new FloatElement[floats];
            _floatGlyphs = new int[floats];
        }
    }

    /// <summary>
    /// The character an edge of an inline box or a box laid out on its own stands as in the paragraph. It lies
    /// beyond the last character of Unicode, so that no text can hold it and no font draws it.
    /// </summary>
    private const int ObjectCharacter = 0x110000;

    /// <summary>However wide a style sheet makes the margin, border and padding of an inline box, an edge takes no more room than this.</summary>
    private const float MaxEdge = 10_000;

    /// <summary>Notes a piece of the paragraph that is not text, and how much room an edge of a box takes in its line.</summary>
    private void AddObject(TextSpan span, int index)
    {
        _hasObjects = true;
        _hasAtoms |= span.Atom != null;
        if (_objectWidth.Length < Spans.Count)
        {
            _objectWidth = new float[Spans.Count];
            _atomAbove = new float[Spans.Count];
            _atomBelow = new float[Spans.Count];
            _atomHeight = new float[Spans.Count];
        }

        var box = span.Box;
        _objectWidth[index] = span.Edge == InlineEdge.None || box == null
            ? 0
            : Math.Clamp(box.EdgeWidth(span.Edge, 0), -MaxEdge, MaxEdge) is var width && float.IsFinite(width) ? width : 0;
    }

    /// <summary>
    /// Takes note of an inline box and of the boxes it stands in, outermost first, so that the boxes of the
    /// paragraph are numbered in the order they are written: a box before the boxes inside it.
    /// </summary>
    private void AddBoxes(InlineBox innermost, TextStyle spanStyle, TextStyle paragraphStyle)
    {
        if (innermost.Index >= 0)
            return;

        var depth = 0;
        for (var box = innermost; box != null && box.Index < 0; box = box.Parent)
            depth++;

        var chain = new InlineBox[depth];
        var at = depth;
        for (var box = innermost; box != null && box.Index < 0; box = box.Parent)
            chain[--at] = box;

        foreach (var box in chain)
        {
            box.Index = _boxes.Count;
            _boxes.Add(box);
            var style = (box.Style ?? spanStyle).InheritFrom(paragraphStyle);
            var resolved = new ResolvedTextStyle(style);
            if (resolved.Anchor != VerticalAnchor.Baseline)
                Anchor(resolved, style, paragraphStyle);

            if (_boxStyles.Length < _boxes.Count)
                Array.Resize(ref _boxStyles, Math.Max(4, _boxes.Count * 2));

            _boxStyles[box.Index] = resolved;
            _hasBoxes = true;
            _hasClones |= box.Clone;
            _hasOpacity |= box.Opacity < 1;
        }
    }

    /// <summary>The first and the last glyph each inline box holds, which tell the piece of it a line holds whether it begins or ends it.</summary>
    private void FindBoxGlyphs()
    {
        if (_boxFirst.Length < _boxes.Count)
        {
            _boxFirst = new int[_boxStyles.Length];
            _boxLast = new int[_boxStyles.Length];
        }

        _boxFirst.AsSpan(0, _boxes.Count).Fill(int.MaxValue);
        _boxLast.AsSpan(0, _boxes.Count).Fill(-1);
        var previous = -1;
        for (var k = 0; k < _length; k++)
        {
            var span = SpanOf(k);
            if (span == previous && k + 1 < _length && SpanOf(k + 1) == span)
                continue;

            previous = span;
            for (var box = Spans[span].Box; box != null; box = box.Parent)
            {
                _boxFirst[box.Index] = Math.Min(_boxFirst[box.Index], k);
                _boxLast[box.Index] = Math.Max(_boxLast[box.Index], k);
            }
        }
    }

    /// <summary>Finds the glyph each float written in the paragraph stands before, once the text is shaped.</summary>
    private void FindFloats()
    {
        if (_floats.Length == 0)
            return;

        var glyph = 0;
        var k = 0;
        for (var s = 0; s < Spans.Count; s++)
        {
            if (Spans[s].Float is not { } element)
                continue;

            while (glyph < _length && SpanOf(glyph) < s)
                glyph++;

            _floats[k] = element;
            _floatGlyphs[k++] = glyph;
        }
    }

    private int AddStyle(ResolvedTextStyle style, TextStyle textStyle, int span)
    {
        _styles.Add(style);
        _spanStyles.Add(textStyle);
        _fallbacks.Add(null);
        _spanOfStyle.Add(span);
        return _styles.Count - 1;
    }

    /// <summary>
    /// Works out how far text lined up with the middle, the top or the bottom of the text around it is
    /// raised, the way a browser works it out: its own line box is centred on half the height of the small
    /// letters around it, or its top or bottom put level with theirs.
    /// </summary>
    private void Anchor(ResolvedTextStyle style, TextStyle textStyle, TextStyle paragraphStyle)
    {
        if (style.Anchor is VerticalAnchor.Top or VerticalAnchor.Bottom)
        {
            _hasAnchors = true;
            return;
        }

        var parent = new ResolvedTextStyle((textStyle.AnchorParent ?? TextStyle.Default).InheritFrom(paragraphStyle));
        var font = parent.Font.Font;
        style.Shift += style.Anchor switch
        {
            VerticalAnchor.Middle => (style.Below - style.Above) / 2 + Half(font.XHeight * parent.Scale, style.ScreenMetrics),
            VerticalAnchor.TextTop => parent.Ascent - style.Above,
            VerticalAnchor.TextBottom => style.Below - parent.Descent,
            _ => 0,
        };

        // A browser rounds it to the sixty-fourths of a pixel it lays lines out in.
        static float Half(float height, bool screen) => screen ? MathF.Round(height / 2 * 4 / 3 * 64) / 64 * 0.75f : height / 2;
    }

    /// <summary>
    /// The style small capitals are drawn in where the font has none of its own, or -1 where it has them or
    /// none are asked for; and whether all of the text is drawn in them, as a browser draws "all small
    /// capitals" it makes up, rather than only the small letters.
    /// </summary>
    private (int Style, bool Capitals) SyntheticSmallCaps(int primary, TextStyle textStyle, int span)
    {
        var style = _styles[primary];
        if (style.Features is not { } features)
            return (-1, false);

        var capitals = Array.IndexOf(features, SmallCapitalsFromCapitals) >= 0;
        if (!capitals && Array.IndexOf(features, SmallCapitals) < 0)
            return (-1, false);

        var substitution = style.Font.Font.Substitution;
        var latin = TextShaper.ScriptTag(0);
        if (substitution.Has(latin, SmallCapitals) && (!capitals || substitution.Has(latin, SmallCapitalsFromCapitals)))
            return (-1, false);

        // The font is no longer asked for what it does not have, and the letters are drawn at the size a
        // browser draws made-up small capitals at.
        var remaining = string.Join(' ', (textStyle.Features ?? "")
            .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Where(tag => tag.Trim('"', '\'') is not ("smcp" or "c2sc")));
        var plain = textStyle with { Features = remaining.Length > 0 ? remaining : null };
        _styles[primary] = new ResolvedTextStyle(plain) { Shift = style.Shift };
        _spanStyles[primary] = plain;

        var size = (plain.Size ?? 12) * SmallCapsScale;
        var small = plain with { Size = plain.ScreenMetrics == true ? Math.Max(0.75f, ResolvedTextStyle.Pixels(size)) : size };
        return (AddStyle(new ResolvedTextStyle(small) { Shift = style.Shift }, small, span), capitals);
    }

    /// <summary>How large a browser draws the small capitals it makes from capitals.</summary>
    private const float SmallCapsScale = 0.7f;

    private static readonly uint SmallCapitals = TrueTypeFont.Tag("smcp");
    private static readonly uint SmallCapitalsFromCapitals = TrueTypeFont.Tag("c2sc");

    /// <summary>Picks the font that draws each character: the span's own, or a fallback that has the glyph.</summary>
    private void ResolveFonts()
    {
        // Neighbouring characters mostly come from one span, whose font is looked up once for all of them.
        var fontOf = -1;
        TrueTypeFont? font = null;
        for (var i = 0; i < _textLength; i++)
        {
            var primary = _spanStyleOf[i];
            var codepoint = _text[i];
            _charStyle[i] = primary;
            _charGlyph[i] = 0;

            // Printable ASCII, which most text is, holds none of the characters looked for here.
            if (!IsPrintableAscii(codepoint))
            {
                // A character that is never drawn keeps the font of its span: looking for another font for a
                // joiner or a presentation selector would only cut the text around it into separate runs.
                if (codepoint is '\n' or ObjectCharacter || IsJoiner(codepoint))
                    continue;

                if (IsSoftBreak(codepoint))
                {
                    var style = primary;
                    _charGlyph[i] = codepoint switch
                    {
                        SoftHyphen => HyphenGlyph(ref style),
                        '\t' => _styles[primary].Font.Font.GetGlyph(' '),
                        _ => 0,
                    };
                    _charStyle[i] = style;
                    continue;
                }
            }

            if (primary != fontOf)
                (fontOf, font) = (primary, _styles[primary].Font.Font);

            var glyph = font!.GetGlyph(codepoint);
            if (glyph != 0)
            {
                _charGlyph[i] = glyph;
                continue;
            }

            foreach (var candidate in Fallbacks(primary))
            {
                glyph = _styles[candidate].Font.Font.GetGlyph(codepoint);
                if (glyph != 0)
                {
                    _charStyle[i] = candidate;
                    _charGlyph[i] = glyph;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// The end of the run that starts at <paramref name="start"/>: a stretch of characters with one font,
    /// one embedding level and one script, which the shaper can treat as a unit.
    /// </summary>
    private int RunEnd(int start)
    {
        if (_text[start] is '\n' or ObjectCharacter || IsSoftBreak(_text[start]))
            return start + 1;

        var style = _charStyle[start];
        var level = _charLevels[start];
        var script = TextShaper.ScriptOf(_text[start]);

        var end = start + 1;
        while (end < _textLength)
        {
            var codepoint = _text[end];
            var charStyle = _charStyle[end];

            // A printable ASCII character in the style and at the level of the run belongs to no script
            // and breaks nothing, so it continues the run.
            if (IsPrintableAscii(codepoint) && charStyle == style && _charLevels[end] == level)
            {
                end++;
                continue;
            }

            if (codepoint is '\n' or ObjectCharacter || IsSoftBreak(codepoint) || _charLevels[end] != level || (charStyle != style && !ShapesAlike(charStyle, style)))
                break;

            // Characters that belong to no script in particular continue the run they are in. In a
            // paragraph none of whose characters belongs to a script, that is every one of them.
            if (_hasScripts)
            {
                var next = TextShaper.ScriptOf(codepoint);
                if (next != 0 && script != 0 && next != script)
                    break;

                script = script == 0 ? next : script;
            }

            end++;
        }

        return end;
    }

    private void AppendRun(int start, int end, ShapedWords words)
    {
        var styleIndex = _charStyle[start];
        var style = _styles[styleIndex];
        var font = style.Font.Font;
        var level = _charLevels[start];
        var first = _length;

        // A place to break is not shaped: it stands between the letters the font joins or kerns.
        if (_text[start] == '\n' || IsSoftBreak(_text[start]))
        {
            Append(_charGlyph[start], start, 1, styleIndex, level, 0);
            return;
        }

        if (_text[start] == ObjectCharacter)
        {
            // An edge takes the room of the side of the box it lands on, which the direction of the text
            // around it decides: the start of a box in a right to left line is its right side.
            var span = Spans[_spanOfStyle[styleIndex]];
            var width = span is { Box: { } box, Edge: not InlineEdge.None }
                ? Math.Clamp(box.EdgeWidth(span.Edge, level), -MaxEdge, MaxEdge) is var edge && float.IsFinite(edge) ? edge : 0
                : _objectWidth[_spanOfStyle[styleIndex]];
            Append(0, start, 1, styleIndex, level, width);
            return;
        }

        // A paragraph of no script in particular, with no pictures and no marks, has no run that needs
        // looking at for them.
        var script = _hasScripts ? ScriptOfRun(start, end) : 0;
        var rightToLeft = (level & 1) == 1;

        // Text of no particular script, running left to right, is drawn as it is written: one glyph per
        // character, with the glyph the font manager already found. A font that draws pictures composes
        // them from several characters, so its text goes through the shaper as a cursive script does —
        // and so does text that asks the font for features of its own, which only the shaper applies.
        var plain = script == 0 && !rightToLeft && font.Colors.IsEmpty && style.Features == null && (!_hasScripts || !RunNeedsShaping(start, end));
        if (plain && !style.ShapesLigatures)
        {
            for (var i = start; i < end; i++)
            {
                if (!IsJoiner(_text[i]))
                    Append(_charGlyph[i], i, 1, _charStyle[i], level, Advance(style, _charGlyph[i]));
            }
        }
        else if (plain && !HasJoiners(start, end))
        {
            // Plain text shaped only for its ligatures: the font replaces the glyphs already found for its
            // characters, and they are set side by side and kerned as plain text is, which is all the
            // positioning rules would do with them.
            var scriptTag = TextShaper.ScriptTag(script);

            // Words written before are taken as they were shaped. A run with a presentation selector in it,
            // which is not put in the buffer, is shaped whole, as is a run the font does not let be cut.
            if (!HasSelectors(start, end) &&
                words.Apply(font.Substitution, scriptTag, GlyphSubstitution.SimpleStages, _charGlyph.AsSpan(start, end - start), font.GetGlyph(' ')))
            {
                foreach (var piece in words.Pieces)
                {
                    if (piece.Glyphs is not { } shapedGlyphs)
                    {
                        AppendUnshaped(start + piece.Start, start + piece.Start + piece.Length, level, style);
                        continue;
                    }

                    foreach (var shaped in shapedGlyphs)
                    {
                        _hasLigatures |= shaped.Length > 1;
                        var cluster = start + piece.Start + shaped.Cluster;
                        Append(shaped.Glyph, cluster, shaped.Length, _charStyle[Math.Min(cluster, end - 1)], level, Advance(style, shaped.Glyph));
                    }
                }

                KernRun(first, _length, style);
                return;
            }

            _buffer ??= new ShapingBuffer();
            _buffer.Clear();
            for (var i = start; i < end; i++)
            {
                if (!IsJoiner(_text[i]))
                    _buffer.Add(_charGlyph[i], i - start, JoiningForm.Isolated);
            }

            font.Substitution.Apply(scriptTag, GlyphSubstitution.SimpleStages, _buffer);
            foreach (var shaped in _buffer.Glyphs)
            {
                _hasLigatures |= shaped.Length > 1;
                var cluster = start + shaped.Cluster;
                Append(shaped.Glyph, cluster, shaped.Length, _charStyle[Math.Min(cluster, end - 1)], level, Advance(style, shaped.Glyph));
            }
        }
        else
        {
            _buffer ??= new ShapingBuffer();
            TextShaper.Shape(font, _text.AsSpan(start, end - start), script, rightToLeft, _buffer, style.Ligatures, style.Features, style.Kerning);

            foreach (var shaped in _buffer.Glyphs)
            {
                _hasLigatures |= shaped.Length > 1;

                // A mark is drawn on the letter before it, so it takes no letter spacing of its own.
                var advance = (shaped.BaseAdvance + shaped.XAdvance) * style.Scale + (shaped.Mark ? 0 : style.LetterSpacing);

                var appended = _length;
                Append(
                    shaped.Glyph,
                    start + shaped.Cluster,
                    shaped.Length,
                    _charStyle[Math.Min(start + shaped.Cluster, end - 1)],
                    level,
                    advance,
                    shaped.XOffset * style.Scale,
                    shaped.YOffset * style.Scale);

                // What the font adds to or takes off a glyph's advance — the kerning of a pair, mostly — is
                // written into the file after the glyph, so that the next one is drawn where it was measured
                // to stand. Right to left glyphs are drawn last first, so there it goes after the one before.
                var adjusted = rightToLeft ? appended - 1 : appended;
                if (shaped.XAdvance != 0 && _length > appended && adjusted >= first)
                    _kerning[adjusted] = (short)Math.Clamp(_kerning[adjusted] + shaped.XAdvance, short.MinValue, short.MaxValue);
            }

            // The font positioned the pairs itself; kerning them again would space them twice.
            if (!style.Kerning || font.Positioning.HasKerning(TextShaper.ScriptTag(script)))
                return;
        }

        KernRun(first, _length, style);
    }

    /// <summary>
    /// <see cref="ApplyKerning"/> for the glyphs of one run, which holds no line break and no place to break
    /// that is not drawn, and whose styles all share the font, the size and the kerning of <paramref name="style"/>.
    /// </summary>
    private void KernRun(int start, int end, ResolvedTextStyle style)
    {
        var kerning = style.Font.Font.Kerning;
        if (kerning.IsEmpty || !style.Kerning || end - start < 2)
            return;

        var pairs = KerningTable.ThreadCache;
        var scale = style.Scale;
        for (var i = start; i + 1 < end; i++)
        {
            var value = kerning.Get(_glyphs[i], _glyphs[i + 1], pairs);
            if (value == 0)
                continue;

            _kerning[i] = (short)Math.Clamp(_kerning[i] + value, short.MinValue, short.MaxValue);
            _advances[i] += value * scale;
        }
    }

    /// <summary>
    /// Whether text in two styles is shaped as one: a browser shapes the text of neighbouring spans
    /// together where they share a font, a size and what is asked of the font, so a pair of letters is
    /// kerned and joined even where a change of colour falls between them. A link starts a run of its own,
    /// so that no glyph belongs to two of them.
    /// </summary>
    private bool ShapesAlike(int first, int second)
    {
        if (first == second)
            return true;

        var a = _styles[first];
        var b = _styles[second];
        if (!ReferenceEquals(a.Font.Font, b.Font.Font) || a.Scale != b.Scale || a.LetterSpacing != b.LetterSpacing ||
            a.Kerning != b.Kerning || a.Ligatures != b.Ligatures || a.ShapesLigatures != b.ShapesLigatures ||
            a.Shift != b.Shift || !SameFeatures(a.Features, b.Features))
            return false;

        if (!_anyLink)
            return true;

        var spanA = Spans[_spanOfStyle[first]];
        var spanB = Spans[_spanOfStyle[second]];
        return ReferenceEquals(spanA, spanB) || (spanA.Uri == spanB.Uri && spanA.Section == spanB.Section && !spanA.IsLink);
    }

    private static bool SameFeatures(uint[]? a, uint[]? b) =>
        ReferenceEquals(a, b) || (a != null && b != null && a.AsSpan().SequenceEqual(b));

    private static float Advance(ResolvedTextStyle style, ushort glyph) =>
        style.Font.Font.GetAdvance(glyph) * style.Scale + style.LetterSpacing;

    /// <summary>
    /// True when the run holds characters the font has to compose or position itself: the pictures an
    /// emoji font builds out of several characters, and the marks that belong on the letter before them.
    /// </summary>
    private bool RunNeedsShaping(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (TextShaper.IsEmoji(_text[i]) || (_text[i] >= 0x0300 && TextShaper.IsCombining(_text[i])))
                return true;
        }

        return false;
    }

    /// <summary>Whether the run holds a joiner or a non-joiner, which decide whether the letters beside them join.</summary>
    private bool HasJoiners(int start, int end) => _text.AsSpan(start, end - start).IndexOfAny(0x200C, 0x200D) >= 0;

    /// <summary>Whether the run holds a selector that asks for text or emoji presentation, which is never drawn.</summary>
    private bool HasSelectors(int start, int end) => _text.AsSpan(start, end - start).IndexOfAny(0xFE0E, 0xFE0F) >= 0;

    private uint ScriptOfRun(int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            var script = TextShaper.ScriptOf(_text[i]);
            if (script != 0)
                return script;
        }

        return 0;
    }

    /// <summary>
    /// Appends the glyphs the font manager found for the characters from <paramref name="start"/> to
    /// <paramref name="end"/>, one each, as <see cref="Append"/> would one at a time: most of the letters of
    /// a paragraph go this way, so it is done without asking for each one again what holds for all.
    /// </summary>
    private void AppendUnshaped(int start, int end, byte level, ResolvedTextStyle style)
    {
        if (_length + (end - start) > _glyphs.Length)
            GrowGlyphs(_length + (end - start));

        var font = style.Font.Font;
        var (scale, letterSpacing) = (style.Scale, style.LetterSpacing);
        var length = _length;
        for (var i = start; i < end; i++)
        {
            var glyph = _charGlyph[i];
            var codepoint = _text[i];

            // A character no font of the document can draw is left out; see Append.
            if (glyph == 0 && codepoint != '\n' && !IsSoftBreak(codepoint))
                continue;

            if (_offsetX.Length > 0)
                (_offsetX[length], _offsetY[length]) = (0, 0);

            _glyphs[length] = glyph;
            _codepoints[length] = codepoint;
            _advances[length] = font.GetAdvance(glyph) * scale + letterSpacing;
            _kerning[length] = 0;
            _styleOf[length] = _charStyle[i];
            _levelOf[length] = level;
            _cluster[length] = i;
            _clusterLength[length] = 1;
            length++;
        }

        _length = length;
    }

    private void Append(ushort glyph, int cluster, int clusterLength, int styleIndex, byte level, float advance, float offsetX = 0, float offsetY = 0)
    {
        // No font of the document has a glyph for this character. Drawing the one a font keeps for what it
        // cannot draw would leave the reader a blank — and a file that is not accessible, because that
        // glyph stands for no character at all — so the character is left out instead.
        if (glyph == 0 && _text[cluster] is not ('\n' or ObjectCharacter) && !IsSoftBreak(_text[cluster]))
            return;

        if (_length == _glyphs.Length)
            GrowGlyphs(_length + 1);

        // Most text has no glyph the font moves off the line, and keeps no room for where it would.
        if (_offsetX.Length == 0 && (offsetX != 0 || offsetY != 0))
            (_offsetX, _offsetY) = (new float[_glyphs.Length], new float[_glyphs.Length]);

        if (_offsetX.Length > 0)
            (_offsetX[_length], _offsetY[_length]) = (offsetX, offsetY);

        _hasOffsets |= offsetX != 0 || offsetY != 0;
        _glyphs[_length] = glyph;
        _codepoints[_length] = _text[cluster];
        _advances[_length] = advance;
        _kerning[_length] = 0;
        _styleOf[_length] = styleIndex;
        _levelOf[_length] = level;
        _cluster[_length] = cluster;
        _clusterLength[_length] = (ushort)clusterLength;
        _length++;
    }

    private void EnsureCapacity(int characters)
    {
        if (_text.Length < characters)
            _text = new int[characters];

        // Nothing has been written yet, so the buffers are replaced rather than copied.
        if (_glyphs.Length < characters)
        {
            _glyphs = new ushort[characters];
            _codepoints = new int[characters];
            _advances = new float[characters];
            _kerning = new short[characters];
            _styleOf = new int[characters];
            _levelOf = new byte[characters];
            _cluster = new int[characters];
            _clusterLength = new ushort[characters];
            (_offsetX, _offsetY) = _offsetX.Length > 0 ? (new float[characters], new float[characters]) : ([], []);
            _visual = new int[characters];
        }
    }

    private void GrowGlyphs(int capacity)
    {
        // Substitution can add glyphs, so the buffer grows beyond the number of characters.
        capacity = Math.Max(capacity, _glyphs.Length * 2);
        Array.Resize(ref _glyphs, capacity);
        Array.Resize(ref _codepoints, capacity);
        Array.Resize(ref _advances, capacity);
        Array.Resize(ref _kerning, capacity);
        Array.Resize(ref _styleOf, capacity);
        Array.Resize(ref _levelOf, capacity);
        Array.Resize(ref _cluster, capacity);
        Array.Resize(ref _clusterLength, capacity);
        if (_offsetX.Length > 0)
        {
            Array.Resize(ref _offsetX, capacity);
            Array.Resize(ref _offsetY, capacity);
        }
        Array.Resize(ref _visual, capacity);
    }

    /// <summary>
    /// Characters that are not drawn: carriage return, soft hyphen, zero-width space, word joiner,
    /// variation selectors and the byte order mark. The zero width joiner and non-joiner are kept, and so
    /// is the emoji presentation selector, because they decide how the characters beside them are drawn.
    /// </summary>
    /// <summary>
    /// Characters that are never drawn themselves: those that shape the ones beside them, and the marks
    /// that only tell the bidirectional algorithm which way the text around them reads.
    /// </summary>
    private static bool IsJoiner(int codepoint) => codepoint is 0x200C or 0x200D or 0xFE0E or 0xFE0F || TextShaper.IsDirectionMark(codepoint);

    private static bool IsPrintableAscii(int codepoint) => (uint)(codepoint - ' ') <= '~' - ' ';

    private static bool IsIgnorable(int cp) =>
        cp is '\r' or (>= 0x2060 and <= 0x2064) or (>= 0xFE00 and <= 0xFE0D) or 0xFEFF;

    private const int SoftHyphen = 0xAD;
    private const int ZeroWidthSpace = 0x200B;
    private const int NoBreakSpace = 0xA0;

    /// <summary>
    /// A place the line may break that is not drawn as the font draws it: a soft hyphen, which shows as a
    /// hyphen only where the line does break, a zero width space, which never shows, and a tab kept as one,
    /// which reaches as far as the next tab stop. Only a tab of text that keeps its tabs is still one here.
    /// </summary>
    private static bool IsSoftBreak(int codepoint) => codepoint is SoftHyphen or ZeroWidthSpace or '\t';

    /// <summary>The glyph a soft hyphen is drawn with where a line breaks at it, from the span's font or a fallback.</summary>
    private ushort HyphenGlyph(ref int styleIndex)
    {
        var glyph = _styles[styleIndex].Font.Font.GetGlyph('-');
        if (glyph != 0)
            return glyph;

        foreach (var candidate in Fallbacks(styleIndex))
        {
            glyph = _styles[candidate].Font.Font.GetGlyph('-');
            if (glyph != 0)
            {
                styleIndex = candidate;
                return glyph;
            }
        }

        return 0;
    }

    /// <summary>The fallback fonts of a span, resolved the first time one of its characters needs one.</summary>
    private List<int> Fallbacks(int primary)
    {
        if (_fallbacks[primary] is { } cached)
            return cached;

        var result = new List<int>();
        var textStyle = _spanStyles[primary]!;
        var weight = textStyle.Weight ?? FontWeight.Normal;
        var italic = textStyle.IsItalic ?? false;

        foreach (var family in FontManager.FallbackCandidates(textStyle))
        {
            if (!FontManager.TryResolveFamily(textStyle, family, weight, italic, out var font) ||
                ReferenceEquals(font.Font, _styles[primary].Font.Font))
                continue;

            // Letters a fallback font draws stand where the span's own would.
            result.Add(AddStyle(new ResolvedTextStyle(textStyle, font) { Shift = _styles[primary].Shift }, textStyle, _spanOfStyle[primary]));
        }

        _fallbacks[primary] = result;
        return result;
    }

    /// <summary>Applies pair kerning between consecutive glyphs of one run.</summary>
    private void ApplyKerning(int start, int end)
    {
        // A run is mostly in one style, whose font and kerning are looked up when the style changes.
        var styleIndex = -1;
        ResolvedTextStyle? style = null;
        var kerning = KerningTable.None;
        var kerns = false;
        KerningTable.CacheEntry[]? pairs = null;
        for (var i = start; i + 1 < end; i++)
        {
            if (_codepoints[i] == '\n' || _codepoints[i + 1] == '\n')
                continue;

            if (_styleOf[i] != styleIndex)
            {
                styleIndex = _styleOf[i];
                style = _styles[styleIndex];
                kerning = style.Font.Font.Kerning;
                kerns = !kerning.IsEmpty && style.Kerning;
            }

            if (!kerns || (_hasSoftBreaks && (IsSoftBreak(_codepoints[i]) || IsSoftBreak(_codepoints[i + 1]))))
                continue;

            var value = kerning.Get(_glyphs[i], _glyphs[i + 1], pairs ??= KerningTable.ThreadCache);
            if (value == 0)
                continue;

            _kerning[i] = (short)Math.Clamp(_kerning[i] + value, short.MinValue, short.MaxValue);
            _advances[i] += value * style!.Scale;
        }
    }

    private void EnsureLines(float maxWidth, LayoutContext context)
    {
        _aroundFloats = false;
        if (_hasAtoms)
            SizeAtoms(maxWidth, context);
        if (_linesStart == _resumeAt && Math.Abs(_linesWidth - maxWidth) < Size.Epsilon)
            return;

        // The lines of the width before are kept, and are what is asked for when the width goes back to it —
        // unless a tab's width, which depends on where it falls in its line, was worked out for other lines.
        (_lines, _otherLines) = (_otherLines, _lines);
        (_linesWidth, _otherWidth) = (_otherWidth, _linesWidth);
        (_linesStart, _otherStart) = (_otherStart, _linesStart);
        if (_linesStart == _resumeAt && Math.Abs(_linesWidth - maxWidth) < Size.Epsilon && !_hasTabs)
            return;

        _linesWidth = maxWidth;
        _linesStart = _resumeAt;
        _lines.Clear();

        // A share of a width that is not known, as when text is measured for how wide it would like to be,
        // is no indent at all; that is how a browser measures it too.
        var indent = IndentPoints + (float.IsFinite(maxWidth) && maxWidth < 1e6f ? IndentShare * maxWidth : 0);

        var i = Math.Min(_resumeAt, _length);
        do
        {
            var start = i;
            var lineIndent = start == 0 ? indent : 0;
            var room = maxWidth - lineIndent;
            i = BreakLine(start, room, lineIndent, out var end, out var hardBreak, out var hang);
            _lines.Add(MakeLine(start, end, i, endsParagraph: hardBreak || i >= _length, lineIndent, room, hang));

            // A trailing newline produces a final empty line.
            if (hardBreak && i == _length)
                _lines.Add(MakeLine(i, i, i, endsParagraph: true, 0, maxWidth, i));
        }
        while (i < _length);
    }

    /// <summary>Whether the line last broken had to break a word where it reached the edge, having nowhere else to.</summary>
    private bool _brokeWord;

    /// <summary>
    /// Breaks one line that starts at glyph <paramref name="start"/> and has <paramref name="room"/> points.
    /// Returns where the next line starts; <paramref name="end"/> is where the drawn glyphs of this one end.
    /// </summary>
    private int BreakLine(int start, float room, float lineIndent, out int end, out bool hardBreak, out int hang)
    {
        if (!_hasAtoms && !_hasTabs && !_hasClones && !_hasWrapRules && !_hasObjects)
        {
            var next = BreakPlainLine(start, room, out end, out hardBreak);
            hang = end;
            return next;
        }

        var i = start;
        var lastBreak = -1;
        float width = _hasClones ? CloneEdges(start, starts: true) : 0;
        hardBreak = false;
        _brokeWord = false;

        while (i < _length)
        {
            var cp = _codepoints[i];
            if (cp == '\n')
            {
                hardBreak = true;
                break;
            }

            // A line may break before a box that stands in it as a word does, and after it, unless the text
            // around it may not be broken. The edges of the boxes it stands in go with it.
            var atom = _hasAtoms && cp == ObjectCharacter && Spans[SpanOf(i)].Atom != null && !NoWrapAt(i);
            if (atom && i > start)
            {
                var before = i;
                while (before > start && IsEdge(before - 1, InlineEdge.Start))
                    before--;

                if (before > start)
                    lastBreak = before;
            }

            // A tab reaches to the next of the stops set at equal distances from the start of the line.
            if (cp == '\t' && _hasTabs)
            {
                var stop = _styles[_styleOf[i]].TabWidth;
                var at = width + lineIndent;
                _advances[i] = stop > 0 ? (MathF.Floor(at / stop + 1e-4f) + 1) * stop - at : 0;
            }

            var advance = _advances[i];
            var reserved = _hasClones ? CloneEdges(i, starts: false) : 0;
            if (i > start && width + advance + reserved > room + Size.Epsilon && (cp is not (' ' or '\t') || SpaceTakesRoom(i)))
            {
                // Text that may break anywhere breaks right here; text that may not break at all runs
                // on past the edge until it may; anything else breaks where it last could, or, with
                // nowhere to break, where the word reaches the edge.
                var rules = _hasWrapRules ? _styles[_styleOf[i]].Wrap : WrapRules.None;
                if ((rules & WrapRules.BreakAll) != 0 && (_styles[_styleOf[i - 1]].Wrap & WrapRules.NoWrap) == 0)
                    break;

                if (lastBreak > start)
                {
                    i = lastBreak;
                    break;
                }

                if ((rules & WrapRules.NoWrap) == 0)
                {
                    _brokeWord = true;
                    break;
                }
            }

            width += advance;
            i++;

            if (IsBreakChar(cp) && (!_hasWrapRules || (_styles[_styleOf[i - 1]].Wrap & WrapRules.NoWrap) == 0))
            {
                // A soft hyphen is only a place to break where the hyphen it then shows still fits.
                if (cp != SoftHyphen || _glyphs[i - 1] == 0 || width + Advance(_styles[_styleOf[i - 1]], _glyphs[i - 1]) <= room + Size.Epsilon)
                    lastBreak = i;
            }
            else if (atom)
            {
                lastBreak = i;
            }
            else if (_hasObjects && lastBreak == i - 1 && IsEdge(i - 1, InlineEdge.End))
            {
                // The end of a box closed where the line may break stays on the line it closes.
                lastBreak = i;
            }
        }

        end = i;
        var keep = KeepTrailingSpace && i >= _length;
        while (end > start && _codepoints[end - 1] == ' ' && !keep && !SpaceTakesRoom(end - 1))
            end--;

        // The spaces before the ends of boxes closed at the end of the line hang past it as well, unseen,
        // though the ends themselves are drawn.
        hang = end;
        if (_hasObjects && !keep)
        {
            while (hang > start && (IsEdge(hang - 1, InlineEdge.End) || (_codepoints[hang - 1] == ' ' && !SpaceTakesRoom(hang - 1))))
                hang--;
        }

        if (hardBreak)
        {
            i++; // consume '\n'
        }
        else
        {
            while (i < _length && _codepoints[i] == ' ' && !SpaceTakesRoom(i))
                i++; // spaces at a soft break are not carried to the next line
        }

        return i;
    }

    /// <summary>
    /// <see cref="BreakLine"/> for the text most paragraphs hold: glyphs and nothing else, with no box, tab
    /// or rule about wrapping among them. It breaks where that does, without asking at every glyph about
    /// what such text never holds.
    /// </summary>
    private int BreakPlainLine(int start, float room, out int end, out bool hardBreak)
    {
        var codepoints = _codepoints;
        var advances = _advances;
        var length = _length;
        var i = start;
        var lastBreak = -1;
        float width = 0;
        hardBreak = false;
        _brokeWord = false;

        while (i < length)
        {
            var cp = codepoints[i];
            if (cp == '\n')
            {
                hardBreak = true;
                break;
            }

            var advance = advances[i];
            if (i > start && width + advance > room + Size.Epsilon && cp is not (' ' or '\t'))
            {
                if (lastBreak > start)
                    i = lastBreak;
                else
                    _brokeWord = true;

                break;
            }

            width += advance;
            i++;

            // A soft hyphen is only a place to break where the hyphen it then shows still fits.
            if (IsBreakChar(cp) &&
                (cp != SoftHyphen || _glyphs[i - 1] == 0 || width + Advance(_styles[_styleOf[i - 1]], _glyphs[i - 1]) <= room + Size.Epsilon))
            {
                lastBreak = i;
            }
        }

        end = i;
        var keep = KeepTrailingSpace && i >= length;
        while (end > start && codepoints[end - 1] == ' ' && !keep)
            end--;

        if (hardBreak)
        {
            i++; // consume '\n'
        }
        else
        {
            while (i < length && codepoints[i] == ' ')
                i++; // spaces at a soft break are not carried to the next line
        }

        return i;
    }

    /// <summary>
    /// The characters a line may break after: a space, a hyphen, a dash and the soft breaks. A slash is not
    /// one: a browser keeps "mL/min" and "path/to/file" whole, as the rules of Unicode for breaking lines say.
    /// </summary>
    private static bool IsBreakChar(int cp) => cp is ' ' or '-' or 0x2013 or 0x2014 or SoftHyphen or ZeroWidthSpace or '\t';

    /// <summary>
    /// The room the edges of the boxes drawn whole on every line take at one end of a line: at its start
    /// where the line starts with <paramref name="glyph"/>, or at its end where it ends with it. A box whose
    /// own edge that glyph is has it there already.
    /// </summary>
    private float CloneEdges(int glyph, bool starts)
    {
        if (glyph < 0 || glyph >= _length)
            return 0;

        var span = Spans[SpanOf(glyph)];
        var own = span.Edge == (starts ? InlineEdge.Start : InlineEdge.End) ? span.Box : null;
        float sum = 0;
        for (var box = span.Box; box != null; box = box.Parent)
        {
            if (box.Clone && box != own)
                sum += Math.Clamp(starts ? box.StartWidth : box.EndWidth, -MaxEdge, MaxEdge);
        }

        return float.IsFinite(sum) ? sum : 0;
    }

    /// <summary>Whether the glyph is the given edge of an inline box.</summary>
    private bool IsEdge(int position, InlineEdge edge) =>
        _codepoints[position] == ObjectCharacter && Spans[SpanOf(position)].Edge == edge;

    /// <summary>Whether the text a glyph stands in may not be broken.</summary>
    private bool NoWrapAt(int position) =>
        _hasWrapRules && (_styles[_styleOf[position]].Wrap & WrapRules.NoWrap) != 0;

    /// <summary>
    /// Whether a space takes room at the end of a line like a letter, rather than hanging past the edge
    /// unseen. With <c>white-space: break-spaces</c> it does, and wraps to the next line like one.
    /// </summary>
    private bool SpaceTakesRoom(int position) =>
        _hasWrapRules && (_styles[_styleOf[position]].Wrap & WrapRules.BreakSpaces) != 0;

    private Line MakeLine(int start, int end, int next, bool endsParagraph, float indent, float room, int hang)
    {
        float width = 0, ascent = 0, descent = 0;

        for (var k = start; k < end; k++)
            width += _advances[k];

        if (_hasObjects)
        {
            for (var k = hang; k < end; k++)
            {
                if (_codepoints[k] == ' ')
                    width -= _advances[k];
            }

            if (_hasClones && end > start)
                width += CloneEdges(start, starts: true) + CloneEdges(end - 1, starts: false);
        }

        // The last glyph's kerning pairs it with the first glyph of the next line; it doesn't belong to this line.
        if (end > start)
            width -= _kerning[end - 1] * _styles[_styleOf[end - 1]].Scale;

        // A line that breaks at a soft hyphen shows the hyphen.
        var hyphen = !endsParagraph && end > start && _codepoints[end - 1] == SoftHyphen && _glyphs[end - 1] != 0;
        if (hyphen)
            width += Advance(_styles[_styleOf[end - 1]], _glyphs[end - 1]);

        // A line too long for its width that is to end in an ellipsis loses the letters the ellipsis needs room for.
        var ellipsis = false;
        if (Ellipsis && width > room + Size.Epsilon && end > start)
        {
            ellipsis = true;
            var mark = EllipsisWidth(_styles[_styleOf[end - 1]]);
            while (end > start && width + mark > room + Size.Epsilon)
            {
                end--;
                width -= _advances[end];
            }

            while (end > start && _codepoints[end - 1] == ' ')
                width -= _advances[--end];

            if (end > start)
                width -= _kerning[end - 1] * _styles[_styleOf[end - 1]].Scale;

            width += EllipsisWidth(_styles[_styleOf[Math.Max(start, end - 1)]]);
            hyphen = false;
        }

        // The line reaches as far above and below its baseline as any of the text in it does, raised or
        // lowered as that text is, and never less far than a line of the paragraph's own text would.
        if (_strut is { } strut)
            (ascent, descent) = (strut.Above, strut.Below);

        if (start == end)
        {
            // Empty line: size it with the style of the character at that position (or the last span).
            var style = start < _length ? _styles[_styleOf[start]] : _styles[_lastSpanStyle];
            ascent = Math.Max(ascent, style.Above + style.Shift);
            descent = Math.Max(descent, style.Below - style.Shift);
        }
        else
        {
            var previous = -1;
            for (var k = start; k < end; k++)
            {
                var s = _styleOf[k];
                if (s == previous)
                    continue;
                previous = s;
                var style = _styles[s];
                if (style.Anchor is VerticalAnchor.Top or VerticalAnchor.Bottom)
                    continue;

                ascent = Math.Max(ascent, style.Above + style.Shift);
                descent = Math.Max(descent, style.Below - style.Shift);
            }

            // A box that stands in the line reaches as far above and below its baseline as it is lined up to.
            if (_hasAtoms)
            {
                for (var k = start; k < end; k++)
                {
                    if (Atom(k) is not { } span || span.AtomAnchor is VerticalAnchor.Top or VerticalAnchor.Bottom)
                        continue;

                    var index = SpanOf(k);
                    ascent = Math.Max(ascent, _atomAbove[index]);
                    descent = Math.Max(descent, _atomBelow[index]);
                }

                for (var k = start; k < end; k++)
                {
                    if (Atom(k) is not { AtomAnchor: VerticalAnchor.Top or VerticalAnchor.Bottom } span)
                        continue;

                    var height = _atomHeight[SpanOf(k)];
                    if (height <= ascent + descent)
                        continue;

                    if (span.AtomAnchor == VerticalAnchor.Top)
                        descent = height - ascent;
                    else
                        ascent = height - descent;
                }
            }

            // Text lined up with the top or the bottom of the line goes where the rest of the line puts
            // those, and only makes the line taller where it is taller than all the rest.
            if (_hasAnchors)
            {
                for (var k = start; k < end; k++)
                {
                    var style = _styles[_styleOf[k]];
                    var height = style.Above + style.Below;
                    if (style.Anchor == VerticalAnchor.Top && height > ascent + descent)
                        descent = height - ascent;
                    else if (style.Anchor == VerticalAnchor.Bottom && height > ascent + descent)
                        ascent = height - descent;
                }
            }
        }

        return new Line
        {
            Start = start,
            End = end,
            Next = next,
            Width = width,
            Height = ascent + descent,
            Ascent = ascent,
            Descent = descent,
            Indent = indent,
            EndsParagraph = endsParagraph,
            Hyphen = hyphen,
            Ellipsis = ellipsis,
            Hang = Math.Min(hang, end),
        };
    }

    /// <summary>The span of the box laid out on its own that a glyph stands for, or null where it stands for none.</summary>
    private TextSpan? Atom(int position) =>
        _codepoints[position] == ObjectCharacter && Spans[SpanOf(position)] is { Atom: not null } span ? span : null;

    /// <summary>
    /// Lays out the boxes that stand in the lines as words do in the room the lines have, which is what a
    /// box as wide as its content is as wide as at most, and notes how far each reaches above and below the
    /// baseline of its line: its own baseline is the baseline of its first line of text, or its bottom where
    /// it has none, and it is lined up on the baseline, its middle or its top or bottom as it asks.
    /// </summary>
    private void SizeAtoms(float width, LayoutContext context)
    {
        if (!_hasAtoms || _atomsWidth == width)
            return;

        _atomsWidth = width;
        var room = new Size(float.IsFinite(width) ? Math.Max(0, width) : ContentWidth.Unbounded, ContentWidth.Unbounded);
        for (var k = 0; k < _length; k++)
        {
            if (Atom(k) is not { } span)
                continue;

            var index = SpanOf(k);
            var plan = span.Atom!.Measure(room, context);
            var (across, down) = plan.HasContent ? (Finite(plan.Width), Finite(plan.Height)) : (0f, 0f);
            _advances[k] = across;
            _objectWidth[index] = across;
            _atomHeight[index] = down;

            // The text around the box, which its middle and its top and bottom are measured from.
            var text = _styles[_styleOf[k]];
            float above;
            switch (span.AtomAnchor)
            {
                case VerticalAnchor.Middle:
                    var half = text.Font.Font.XHeight * text.Scale / 2;
                    if (text.ScreenMetrics)
                        half = MathF.Round(half * 4 / 3 * 64) / 64 * 0.75f;

                    above = (down / 2) + half;
                    break;

                case VerticalAnchor.TextTop:
                    above = text.Ascent;
                    break;

                case VerticalAnchor.TextBottom:
                    above = down - text.Descent;
                    break;

                default:
                    var baseline = !plan.HasContent ? down : span.AtomBaseline switch
                    {
                        AtomBaseline.First => span.Atom.FirstBaseline(new Size(across, down), context) ?? down,
                        AtomBaseline.Last => span.Atom.LastBaseline(new Size(across, down), context) ?? down,
                        _ => down,
                    };
                    above = Finite(baseline) + span.AtomRaise;
                    break;
            }

            above += text.Shift;
            _atomAbove[index] = above;
            _atomBelow[index] = down - above;
        }

        static float Finite(float value) => float.IsFinite(value) ? Math.Clamp(value, 0, ContentWidth.Unbounded) : 0;
    }

    /// <summary>The ellipsis a line cut short ends with: the font's own character, or three full stops where it has none.</summary>
    private static (ushort Glyph, int Count) EllipsisGlyph(ResolvedTextStyle style)
    {
        var font = style.Font.Font;
        var glyph = font.GetGlyph(0x2026);
        return glyph != 0 ? (glyph, 1) : (font.GetGlyph('.'), 3);
    }

    private static float EllipsisWidth(ResolvedTextStyle style)
    {
        var (glyph, count) = EllipsisGlyph(style);
        return Advance(style, glyph) * count;
    }

    /// <summary>
    /// Breaks the lines for the space given: at its width, or line by line around the floats beside the
    /// text where there are any, which is only worked out where a float reaches into the text or is
    /// written inside it.
    /// </summary>
    private void Lines(Size available, LayoutContext context)
    {
        if (context.Floats is { } space && BesideFloats &&
            (HasFloatsAfter(_resumeAt) || space.Intrudes(context.FloatY, context.FloatX, context.FloatX + available.Width, FloatOrder)))
        {
            BreakAround(available, context, space);
            return;
        }

        EnsureLines(available.Width, context);
    }

    private bool HasFloatsAfter(int glyph)
    {
        foreach (var at in _floatGlyphs)
        {
            if (at >= glyph)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Breaks the lines one at a time, each into the room the floats leave beside it where it stands. A
    /// line with no room for its first word goes down to where a float ends. A float written in the text
    /// is put in its place when its line is reached: at the top of that line where it fits beside what
    /// the line already holds, which is then broken again in the room left, and below the line otherwise.
    /// Only the lines down to the foot of the space are worked out, so that a float written further down
    /// is put in its place on the page it is reached on.
    /// </summary>
    private void BreakAround(Size available, LayoutContext context, FloatSpace space)
    {
        _aroundFloats = true;
        _linesWidth = -1;
        _linesStart = -1;
        _lines.Clear();

        var maxWidth = available.Width;
        SizeAtoms(maxWidth, context);
        var (originX, originY) = (context.FloatX, context.FloatY);
        var indent = IndentPoints + (float.IsFinite(maxWidth) && maxWidth < 1e6f ? IndentShare * maxWidth : 0);
        var anchor = 0;
        while (anchor < _floatGlyphs.Length && _floatGlyphs[anchor] < _resumeAt)
            anchor++;

        float bottom = 0;
        var i = Math.Min(_resumeAt, _length);
        do
        {
            var start = i;
            var lineIndent = start == 0 ? indent : 0;
            var top = bottom;
            var before = space.Count;
            var estimate = LineHeightAt(start);
            var deferred = -1;
            Line line;
            float left, right;
            int next;
            bool hardBreak;

            for (var attempt = 0; ; attempt++)
            {
                (left, right) = space.Band(originY + top, estimate, originX, originX + maxWidth, FloatOrder);
                left -= originX;
                right -= originX;
                var full = left <= Size.Epsilon && right >= maxWidth - Size.Epsilon;
                var room = right - left - lineIndent;
                next = BreakLine(start, room, lineIndent, out var end, out hardBreak, out var hang);
                line = MakeLine(start, end, next, hardBreak || next >= _length, lineIndent, room, hang);

                var bounded = attempt < space.Count + 2;
                if (!full && bounded && (line.Width > room + Size.Epsilon || room <= 0 || _brokeWord) &&
                    space.Below(originY + top, estimate, originX, originX + maxWidth, FloatOrder) is { } below)
                {
                    // Not even the first word fits beside the floats: the line goes below one of them.
                    top = Math.Max(top, below - originY);
                    continue;
                }

                if (bounded && line.Height > estimate + Size.Epsilon)
                {
                    // The line is taller than it was thought to be, and may reach floats further down.
                    var (lower, upper) = space.Band(originY + top, line.Height, originX, originX + maxWidth, FloatOrder);
                    estimate = line.Height;
                    if (lower - originX > left + Size.Epsilon || upper - originX < right - Size.Epsilon)
                        continue;
                }

                // A float written in this line is put in its place before the line is kept. One that fits
                // beside what comes before it in the line goes at the top of the line, which is then
                // broken again around it; one that does not goes below the line.
                if (deferred < 0 && anchor < _floatGlyphs.Length && top + line.Height <= available.Height + Size.Epsilon &&
                    (_floatGlyphs[anchor] < next || (next >= _length && _floatGlyphs[anchor] >= start)))
                {
                    var element = _floats[anchor];
                    var taken = Advances(start, Math.Min(_floatGlyphs[anchor], _length));
                    var size = element.MeasureContent(new Size(maxWidth, Math.Max(0, space.Limit - originY - top)), context);
                    if (!size.HasContent || taken + size.Width <= right - left - lineIndent + Size.Epsilon || taken <= 0)
                    {
                        space.Place(element, originY + top, originX, originX + maxWidth, context);
                        anchor++;
                        continue;
                    }

                    deferred = anchor++;
                }

                break;
            }

            line.Gap = top - bottom;
            line.Left = left;
            line.Room = right - left;
            _lines.Add(line);
            if (top + line.Height > available.Height + Size.Epsilon)
            {
                // The line goes on the next page, and so do the floats written in it.
                space.Truncate(before);
                return;
            }

            bottom = top + line.Height;
            i = next;

            if (deferred >= 0)
                space.Place(_floats[deferred], originY + bottom, originX, originX + maxWidth, context);

            // The floats that stand together at this place in the text go with the first.
            while (deferred >= 0 && anchor < _floatGlyphs.Length && _floatGlyphs[anchor] == _floatGlyphs[deferred])
                space.Place(_floats[anchor++], originY + bottom, originX, originX + maxWidth, context);

            // A trailing newline produces a final empty line.
            if (hardBreak && i == _length)
            {
                var (from, to) = space.Band(originY + bottom, estimate, originX, originX + maxWidth, FloatOrder);
                var empty = MakeLine(i, i, i, endsParagraph: true, 0, maxWidth, i);
                empty.Left = from - originX;
                empty.Room = to - from;
                _lines.Add(empty);
            }
        }
        while (i < _length);
    }

    /// <summary>How tall a line that starts at the given glyph is at least: as tall as the paragraph's own lines.</summary>
    private float LineHeightAt(int start)
    {
        var style = start < _length ? _styles[_styleOf[start]] : _styles[_lastSpanStyle];
        var height = style.Above + style.Below;
        return _strut is { } strut ? Math.Max(height, strut.Above + strut.Below) : height;
    }

    private float Advances(int from, int to)
    {
        float width = 0;
        for (var k = from; k < to; k++)
            width += _advances[k];

        return width;
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        if (Spans.Count == 0 || _done)
            return SpacePlan.Empty;

        EnsureShaped(context);
        Lines(available, context);

        var count = Fitting(available.Height, context);
        if (count == 0)
            return SpacePlan.Wrap;

        float height = 0, width = 0;
        for (var i = 0; i < count; i++)
        {
            var line = _lines[i];
            height += line.Gap + line.Height;
            width = Math.Max(width, line.Left + line.Indent + line.Width);
        }

        // A line that may not break runs on past the edge, as it does in a browser; it is drawn so, but
        // takes no more room than there is.
        width = Math.Min(width, available.Width);

        return count == _lines.Count ? SpacePlan.Full(width, height) : SpacePlan.Partial(width, height);
    }

    /// <summary>
    /// How many of the lines left are laid out in <paramref name="height"/>: as many as fit, fewer where the
    /// lines carried over would be fewer than <see cref="Widows"/> and enough stay behind, and none where fewer
    /// than <see cref="Orphans"/> would stay behind — unless the page is empty and the rules have to give way.
    /// </summary>
    private int Fitting(float height, LayoutContext context)
    {
        float used = 0;
        var count = 0;
        for (; count < _lines.Count; count++)
        {
            used += _lines[count].Gap + _lines[count].Height;
            if (used > height + Size.Epsilon)
                break;
        }

        if (count == _lines.Count || count == 0 || context.RelaxKeepTogether || (Orphans <= 1 && Widows <= 1))
            return count;

        var kept = Math.Min(count, _lines.Count - Math.Max(1, Widows));
        if (kept >= Math.Max(1, Orphans))
            return kept;

        // Lines carried over to keep the widows company would leave too few behind. A paragraph that short
        // keeps its orphans and lets the widows go, as Chrome prints it: three lines with room for two break
        // two and one, rather than all three moving on.
        return count >= Math.Max(1, Orphans) ? count : 0;
    }

    internal override float? FirstBaseline(Size available, LayoutContext context)
    {
        if (Spans.Count == 0 || _done)
            return null;

        EnsureShaped(context);
        EnsureLines(available.Width, context);
        if (_lines.Count == 0)
            return null;

        return _lines[0].Ascent;
    }

    internal override float? LastBaseline(Size available, LayoutContext context)
    {
        if (Spans.Count == 0 || _done)
            return null;

        EnsureShaped(context);
        EnsureLines(available.Width, context);
        if (_lines.Count == 0)
            return null;

        float top = 0;
        for (var i = 0; i < _lines.Count - 1; i++)
            top += _lines[i].Gap + _lines[i].Height;

        return top + _lines[^1].Gap + _lines[^1].Ascent;
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (Spans.Count == 0 || _done)
            return;

        EnsureShaped(context);
        Lines(available, context);

        _tagSuspended = false;
        using var tag = context.Tag(Role);

        float y = 0;
        var fitting = Fitting(available.Height, context);
        if (_hasBoxes)
            MeasureStrips(available);

        var drawn = 0;
        for (; drawn < fitting; drawn++)
        {
            var line = _lines[drawn];
            y += line.Gap;
            DrawLine(line, y, _aroundFloats ? line.Room : available.Width, context);
            y += line.Height;
        }

        if (_hasBoxes)
            Array.Copy(_boxBefore, _boxDone, _boxes.Count);

        if (drawn == _lines.Count)
        {
            _done = true;
            return;
        }

        // Continue from the first line that did not fit. The cached lines after it stay valid,
        // because breaking from that position at the same width yields the same lines — unless they
        // were broken around floats, which the next page does not have.
        _resumeAt = _lines[drawn].Start;
        _lines.RemoveRange(0, drawn);
        _linesStart = _aroundFloats ? -1 : _resumeAt;
    }

    /// <summary>
    /// Where a line starts and how far each of its spaces is stretched: the line is placed in its room as
    /// it is aligned, and a justified line shares out what it does not fill between its spaces.
    /// </summary>
    private (float X, float Stretch) Place(in Line line, float availableWidth)
    {
        // A right to left paragraph is aligned to the right unless the caller said otherwise, and so is the
        // first line indented from the right.
        var rightToLeftParagraph = (_paragraphLevel & 1) == 1;
        var alignment = Alignment ?? (rightToLeftParagraph ? TextAlignment.Right : TextAlignment.Left);
        if (line.EndsParagraph)
        {
            alignment = LastLineAlignment ?? (alignment == TextAlignment.Justify
                ? (rightToLeftParagraph ? TextAlignment.Right : TextAlignment.Left)
                : alignment);
        }

        var extra = availableWidth - line.Indent - line.Width;
        float x = alignment switch
        {
            TextAlignment.Center => extra / 2,
            TextAlignment.Right => extra,
            _ => 0,
        };

        if (!rightToLeftParagraph)
            x += line.Indent;

        if (_aroundFloats)
            x += line.Left;

        // The edges that boxes drawn whole on every line carry over the break stand before the first glyph.
        if (_hasClones && line.End > line.Start)
            x += rightToLeftParagraph ? CloneEdges(line.End - 1, starts: false) : CloneEdges(line.Start, starts: true);

        float spaceStretch = 0;
        if (alignment == TextAlignment.Justify && extra > 0 && !line.Ellipsis)
        {
            var spaces = 0;
            for (var k = line.Start; k < line.End; k++)
            {
                if (_codepoints[k] == ' ' && k < line.Hang)
                    spaces++;
            }

            if (spaces > 0)
                spaceStretch = extra / spaces;
        }

        return (x, spaceStretch);
    }

    private void DrawLine(in Line line, float top, float availableWidth, LayoutContext context)
    {
        if (line.Start == line.End && !line.Ellipsis)
            return;

        var baseline = top + line.Ascent;
        var (x, spaceStretch) = Place(line, availableWidth);
        var order = Order(line);

        // The backgrounds and borders of the inline boxes go behind the text of the line.
        if (_hasBoxes)
        {
            Fragments(line, order, x, spaceStretch);
            PaintBoxes(line, top, baseline, null, context);
        }

        var runX = DrawRuns(line, order, x, spaceStretch, top, baseline, null, context);

        // A box drawn see-through is drawn after the rest of the line, as one, with all it holds.
        if (_hasOpacity && _fragmentCount > 0)
            DrawLayers(line, order, x, spaceStretch, top, baseline, null, context);

        if (_hasBoxes)
        {
            for (var i = 0; i < _fragmentCount; i++)
            {
                ref readonly var fragment = ref _fragmentList[i];
                _boxBefore[fragment.Box] += fragment.Right - fragment.Left;
            }
        }

        if (line.Ellipsis)
        {
            var style = _styles[_styleOf[Math.Max(line.Start, line.End - 1)]];
            var (glyph, repeat) = EllipsisGlyph(style);
            DrawMark(style, glyph, repeat == 1 ? 0x2026 : '.', repeat, runX, Baseline(style, line, top, baseline), ResumeTag(context));
        }
    }

    /// <summary>
    /// Draws the runs of a line, from where it starts, and returns where it ends. Where some of the line is
    /// in see-through boxes, only what belongs to <paramref name="layer"/> is drawn — what is in no such box
    /// where it is null — and the rest is passed over, keeping its room.
    /// </summary>
    private float DrawRuns(in Line line, ReadOnlySpan<int> order, float x, float spaceStretch, float top, float baseline, InlineBox? layer, LayoutContext context)
    {
        var count = line.End - line.Start;
        var runStart = 0;
        var runX = x;
        var layered = _hasOpacity;

        for (var k = 0; k <= count; k++)
        {
            var position = k < count ? order[k] : -1;

            // A run is a stretch of glyphs with one style and one direction, drawn in one go. A link
            // also ends a run, so that the area a reader clicks covers exactly the linked words; and so
            // does a place to break that is not drawn, which is left out of the run, and so does what is
            // not text at all.
            var boundary = k == count
                || _styleOf[position] != _styleOf[order[runStart]]
                || (_bidi && _levelOf[position] != _levelOf[order[runStart]])
                || (_anyLink && SpanOf(position) != SpanOf(order[runStart]))
                || (spaceStretch > 0 && _codepoints[position] == ' ')
                || (_hasSoftBreaks && IsSoftBreak(_codepoints[position]))
                || (_hasObjects && (_codepoints[position] == ObjectCharacter || (position >= line.Hang && _codepoints[position] == ' ')));

            if (!boundary)
                continue;

            if (k > runStart)
            {
                var style = _styles[_styleOf[order[runStart]]];
                var span = Spans[SpanOf(order[runStart])];
                var rightToLeft = _bidi && (_levelOf[order[runStart]] & 1) == 1;
                var from = Math.Min(order[runStart], order[k - 1]);
                var to = Math.Max(order[runStart], order[k - 1]);

                runX += !layered || LayerOf(span.Box) == layer
                    ? DrawSyllables(span, style, from, to, rightToLeft, runX, Baseline(style, line, top, baseline), context)
                    : Advances(from, to + 1);
            }

            runStart = k;
            if (k == count)
                break;

            var drawn = !layered || LayerOf(Spans[SpanOf(position)].Box) == layer;
            if (_hasObjects && _codepoints[position] == ObjectCharacter)
            {
                // An edge of a box only takes room; a box laid out on its own is drawn where it stands.
                if (drawn && Atom(position) != null)
                    DrawAtom(line, position, runX, top, baseline, context);

                runX += _advances[position];
                runStart = k + 1;
            }
            else if (_hasObjects && position >= line.Hang && _codepoints[position] == ' ')
            {
                // A space that hangs past the end of the line is not drawn and takes no room.
                runStart = k + 1;
            }
            else if (spaceStretch > 0 && _codepoints[position] == ' ')
            {
                // In justified text every space becomes its own positioned gap.
                var style = _styles[_styleOf[position]];
                if (drawn)
                    DrawDecorations(style, runX, Baseline(style, line, top, baseline), _advances[position] + spaceStretch, ResumeTag(context));

                runX += _advances[position] + spaceStretch;
                runStart = k + 1;
            }
            else if (_hasTabs && _codepoints[position] == '\t')
            {
                // A tab is drawn as a space, so that it reads as one, and takes the room to the next tab stop.
                if (drawn)
                {
                    var style = _styles[_styleOf[position]];
                    var tabBaseline = Baseline(style, line, top, baseline);
                    var canvas = ResumeTag(context);
                    canvas.DrawGlyphs(style, runX, tabBaseline, _glyphs.AsSpan(position, 1), [' '], []);
                    DrawDecorations(style, runX, tabBaseline, _advances[position], canvas);
                }

                runX += _advances[position];
                runStart = k + 1;
            }
            else if (_hasSoftBreaks && IsSoftBreak(_codepoints[position]))
            {
                // A soft hyphen shows only at the end of a line that breaks at it.
                if (line.Hyphen && position == line.End - 1)
                {
                    var style = _styles[_styleOf[position]];
                    runX += drawn
                        ? DrawMark(style, _glyphs[position], '-', 1, runX, Baseline(style, line, top, baseline), ResumeTag(context))
                        : Advance(style, _glyphs[position]);
                }

                runStart = k + 1;
            }
        }

        return runX;
    }

    /// <summary>The nearest of the boxes a piece of text stands in that is drawn see-through, or null for none.</summary>
    private static InlineBox? LayerOf(InlineBox? box)
    {
        for (; box != null; box = box.Parent)
        {
            if (box.Opacity < 1)
                return box;
        }

        return null;
    }

    /// <summary>
    /// Draws the boxes of the line drawn see-through whose nearest such box outside them is
    /// <paramref name="layer"/>: each is put together on its own with all it holds — its background, its
    /// text and the boxes inside it — and laid onto the page as one.
    /// </summary>
    private void DrawLayers(in Line line, ReadOnlySpan<int> order, float x, float spaceStretch, float top, float baseline, InlineBox? layer, LayoutContext context)
    {
        for (var i = 0; i < _fragmentCount; i++)
        {
            var box = _boxes[_fragmentList[i].Box];
            if (box.Opacity >= 1 || LayerOf(box.Parent) != layer)
                continue;

            var canvas = context.Canvas;
            SuspendTag(context);
            canvas.BeginLayer(Math.Clamp(box.Opacity, 0, 1), null);
            PaintBoxes(line, top, baseline, box, context);
            DrawRuns(line, order, x, spaceStretch, top, baseline, box, context);
            DrawLayers(line, order, x, spaceStretch, top, baseline, box, context);
            SuspendTag(context);
            canvas.EndLayer();
        }
    }

    /// <summary>A box laid out on its own, drawn where it stands in its line and as it is lined up there.</summary>
    private void DrawAtom(in Line line, int position, float x, float top, float baseline, LayoutContext context)
    {
        var index = SpanOf(position);
        var span = Spans[index];
        var height = _atomHeight[index];
        var y = span.AtomAnchor switch
        {
            VerticalAnchor.Top => top,
            VerticalAnchor.Bottom => top + line.Height - height,
            _ => baseline - _atomAbove[index],
        };

        // What the box draws belongs to structure elements of its own, inside the paragraph's.
        SuspendTag(context);
        var canvas = context.Canvas;
        canvas.Translate(x, y);
        span.Atom!.Draw(new Size(_advances[position], height), context);
        canvas.Translate(-x, -y);
    }

    /// <summary>
    /// Ends the marked content of the paragraph before what is not its text is drawn: the background of a
    /// box, which is an artifact a reader for the blind passes over, or a box with structure elements of its
    /// own. The text that follows opens it again.
    /// </summary>
    private void SuspendTag(LayoutContext context)
    {
        if (_tagSuspended || context.Artifact || context.Structure == null)
            return;

        context.Canvas.EndTagged();
        _tagSuspended = true;
    }

    // ---- inline boxes ----

    /// <summary>The piece of an inline box a line holds: from its left edge to its right, where they are drawn.</summary>
    private struct Fragment
    {
        public int Box;
        public float Left;
        public float Right;
    }

    private Fragment[] _fragmentList = [];
    private int _fragmentCount;
    private int[] _fragmentOf = [];    // per box: the piece of it the line holds, or -1

    // How wide the pieces of each box are on the lines drawn before, on this page and the pages before, and
    // in all: a box cut where its lines break is painted as one long box cut into its pieces.
    private float[] _boxBefore = [], _boxTotal = [], _boxDone = [];

    /// <summary>
    /// Finds the piece of each inline box the line holds: from the edge of the first glyph it holds to the
    /// edge of the last, its own margins left out. A box drawn whole on every line also has the edges it
    /// carries over the break.
    /// </summary>
    private void Fragments(in Line line, ReadOnlySpan<int> order, float x, float spaceStretch)
    {
        for (var i = 0; i < _fragmentCount; i++)
            _fragmentOf[_fragmentList[i].Box] = -1;

        _fragmentCount = 0;
        if (_fragmentOf.Length < _boxes.Count)
        {
            _fragmentOf = new int[_boxStyles.Length];
            _fragmentOf.AsSpan().Fill(-1);
        }

        var pen = x;
        foreach (var position in order)
        {
            var codepoint = _codepoints[position];
            var advance = _advances[position];
            if (_hasObjects && position >= line.Hang && codepoint == ' ')
                advance = 0;
            else if (spaceStretch > 0 && codepoint == ' ')
                advance += spaceStretch;
            else if (codepoint == SoftHyphen)
                advance = line.Hyphen && position == line.End - 1 ? Advance(_styles[_styleOf[position]], _glyphs[position]) : 0;

            var span = Spans[SpanOf(position)];
            if (span.Box is { } box)
            {
                var (left, right) = (pen, pen + advance);
                if (span.Edge != InlineEdge.None)
                {
                    // The margin of the edge is outside the box, on whichever side of it the edge landed.
                    var margin = Math.Clamp(box.EdgeMargin(span.Edge, _levelOf[position]), -MaxEdge, MaxEdge);
                    if (InlineBox.OnLeft(span.Edge, _levelOf[position]))
                        Extend(box, left + margin, right);
                    else
                        Extend(box, left, right - margin);

                    box = box.Parent;
                }

                for (; box != null; box = box.Parent)
                    Extend(box, left, right);
            }

            pen += advance;
        }

        if (_hasClones && line.End > line.Start)
        {
            var rightToLeft = (_paragraphLevel & 1) == 1;
            var (leftGlyph, rightGlyph) = rightToLeft ? (line.End - 1, line.Start) : (line.Start, line.End - 1);
            CarriedEdges(leftGlyph, starts: !rightToLeft, x - CloneEdges(leftGlyph, starts: !rightToLeft), toTheRight: true);
            CarriedEdges(rightGlyph, starts: rightToLeft, pen + CloneEdges(rightGlyph, starts: rightToLeft), toTheRight: false);
        }
    }

    /// <summary>
    /// Adds the edges that the boxes drawn whole on every line carry over a break to their pieces, the
    /// outermost box's farthest out, from <paramref name="from"/> inwards.
    /// </summary>
    private void CarriedEdges(int glyph, bool starts, float from, bool toTheRight)
    {
        var span = Spans[SpanOf(glyph)];
        var own = span.Edge == (starts ? InlineEdge.Start : InlineEdge.End) ? span.Box : null;
        var depth = 0;
        for (var box = span.Box; box != null; box = box.Parent)
            depth++;

        // The boxes are walked from the outermost in, so the edges are laid from the outside.
        var chain = depth <= 64 ? stackalloc int[depth] : new int[depth];
        var at = depth;
        for (var box = span.Box; box != null; box = box.Parent)
            chain[--at] = box.Index;

        var cursor = from;
        foreach (var index in chain)
        {
            var box = _boxes[index];
            if (!box.Clone || box == own)
                continue;

            var width = Math.Clamp(starts ? box.StartWidth : box.EndWidth, -MaxEdge, MaxEdge);
            var margin = Math.Clamp(starts ? box.StartMargin : box.EndMargin, -MaxEdge, MaxEdge);
            if (toTheRight)
            {
                Extend(box, cursor + margin, cursor + width);
                cursor += width;
            }
            else
            {
                Extend(box, cursor - width, cursor - margin);
                cursor -= width;
            }
        }
    }

    private void Extend(InlineBox box, float left, float right)
    {
        var index = _fragmentOf[box.Index];
        if (index < 0)
        {
            if (_fragmentCount == _fragmentList.Length)
                Array.Resize(ref _fragmentList, Math.Max(4, _fragmentCount * 2));

            // The pieces are kept in the order the boxes are written, which is the order they are painted
            // in: a box before the boxes inside it.
            index = _fragmentCount++;
            while (index > 0 && _fragmentList[index - 1].Box > box.Index)
            {
                _fragmentList[index] = _fragmentList[index - 1];
                _fragmentOf[_fragmentList[index].Box] = index;
                index--;
            }

            _fragmentList[index] = new Fragment { Box = box.Index, Left = left, Right = right };
            _fragmentOf[box.Index] = index;
            return;
        }

        ref var fragment = ref _fragmentList[index];
        fragment.Left = Math.Min(fragment.Left, left);
        fragment.Right = Math.Max(fragment.Right, right);
    }

    /// <summary>
    /// Works out how wide all the pieces of each inline box are, on the lines left to draw and on the pages
    /// drawn before, so that a box cut where its lines break is painted as one long box cut into pieces.
    /// </summary>
    private void MeasureStrips(Size available)
    {
        if (_boxDone.Length < _boxes.Count)
            Array.Resize(ref _boxDone, _boxStyles.Length);

        if (_boxBefore.Length < _boxes.Count)
        {
            _boxBefore = new float[_boxStyles.Length];
            _boxTotal = new float[_boxStyles.Length];
        }

        Array.Copy(_boxDone, _boxBefore, _boxes.Count);
        Array.Copy(_boxDone, _boxTotal, _boxes.Count);
        foreach (var line in _lines)
        {
            if (line.Start == line.End)
                continue;

            var (x, stretch) = Place(line, _aroundFloats ? line.Room : available.Width);
            Fragments(line, Order(line), x, stretch);
            for (var i = 0; i < _fragmentCount; i++)
                _boxTotal[_fragmentList[i].Box] += _fragmentList[i].Right - _fragmentList[i].Left;
        }
    }

    /// <summary>
    /// Paints the backgrounds and borders of the pieces of the inline boxes the line holds that belong to
    /// <paramref name="layer"/> — the nearest box drawn see-through they are in — outer boxes before the
    /// boxes inside them. A background reaches from the top of the font of its box to the bottom, and the
    /// padding and the border reach beyond, whatever the height of the line.
    /// </summary>
    private void PaintBoxes(in Line line, float top, float baseline, InlineBox? layer, LayoutContext context)
    {
        for (var i = 0; i < _fragmentCount; i++)
        {
            var fragment = _fragmentList[i];
            var box = _boxes[fragment.Box];
            if (box.Paint is not { } paint || (_hasOpacity && LayerOf(box) != layer))
                continue;

            var style = _boxStyles[fragment.Box];
            var y = Baseline(style, line, top, baseline) - style.Ascent - box.PaddingTop - box.BorderTop;
            var height = style.Ascent + style.Descent + box.PaddingTop + box.PaddingBottom + box.BorderTop + box.BorderBottom;
            var width = fragment.Right - fragment.Left;
            if (!(width > 0) || !(height > 0) || !float.IsFinite(width) || !float.IsFinite(height) || !float.IsFinite(y))
                continue;

            SuspendTag(context);
            var canvas = context.Canvas;
            canvas.Mark();

            var first = _boxFirst[fragment.Box] >= line.Start && _boxFirst[fragment.Box] < line.End;
            var last = _boxLast[fragment.Box] >= line.Start && _boxLast[fragment.Box] < line.End;
            if (box.Clone || (first && last))
            {
                BoxPainter.PaintBehind(canvas, paint, fragment.Left, y, width, height, paint.Radii.Resolve(width, height));
                continue;
            }

            // A piece of a box cut where its lines break is a window onto the whole box laid out in one
            // long line: its border and its rounded corners show only where the box begins and ends, and a
            // gradient runs on from one piece to the next.
            var before = _boxBefore[fragment.Box];
            var total = Math.Max(_boxTotal[fragment.Box], before + width);
            var stripX = box.RightToLeft ? fragment.Left - (total - before - width) : fragment.Left - before;
            var reach = paint.Overhang + height + 1;
            canvas.BeginClipGroup(fragment.Left, y - reach, width, height + (2 * reach), 0);
            BoxPainter.PaintBehind(canvas, paint, stripX, y, total, height, paint.Radii.Resolve(total, height));
            canvas.EndGroup();
        }
    }

    /// <summary>
    /// Where the baseline of a piece of the line is: the line's own, raised or lowered as the piece asks,
    /// or wherever lines the piece up with the top or the bottom of the line.
    /// </summary>
    private static float Baseline(ResolvedTextStyle style, in Line line, float top, float baseline) => style.Anchor switch
    {
        VerticalAnchor.Top => top + style.Above,
        VerticalAnchor.Bottom => top + line.Height - style.Below,
        _ => baseline - style.Shift,
    };

    /// <summary>Draws a mark the text itself does not hold — a hyphen, an ellipsis — and returns its width.</summary>
    private static float DrawMark(ResolvedTextStyle style, ushort glyph, int codepoint, int repeat, float x, float baseline, Canvas canvas)
    {
        if (glyph == 0)
            return 0;

        Span<ushort> glyphs = stackalloc ushort[repeat];
        Span<int> codepoints = stackalloc int[repeat];
        glyphs.Fill(glyph);
        codepoints.Fill(codepoint);
        var width = Advance(style, glyph) * repeat;

        DrawShadows(style, glyphs, codepoints, x, baseline, width, canvas);
        canvas.DrawGlyphs(style, x, baseline, glyphs, codepoints, []);
        DrawDecorations(style, x, baseline, width, canvas);
        return width;
    }

    /// <summary>
    /// Draws a run, saying what each syllable stands for wherever its glyphs are drawn in a different
    /// order than it was written in. The scripts of India write a vowel after its consonant and draw it
    /// before; without this the text would come out of the file with its letters shuffled.
    /// </summary>
    private float DrawSyllables(TextSpan span, ResolvedTextStyle style, int from, int to, bool rightToLeft, float x, float baseline, LayoutContext context)
    {
        // Text that reads the other way round is not reordered: a reader knows what to do with that.
        if (rightToLeft || !NeedsActualText(from, to))
        {
            return span.IsLink
                ? DrawLinkedRun(span, style, from, to, rightToLeft, x, baseline, context)
                : DrawRun(style, from, to, rightToLeft, x, baseline, ResumeTag(context));
        }

        float width = 0;
        var start = from;
        while (start <= to)
        {
            // One syllable: the glyphs that came out of the same stretch of characters.
            var end = start;
            int lo = _cluster[start], hi = _cluster[start] + _clusterLength[start];
            while (end + 1 <= to && _cluster[end + 1] < hi)
            {
                end++;
                lo = Math.Min(lo, _cluster[end]);
                hi = Math.Max(hi, _cluster[end] + _clusterLength[end]);
            }

            var shuffled = IsShuffled(start, end);
            if (shuffled)
                context.Canvas.BeginActualText(_text.AsSpan(lo, hi - lo));

            width += span.IsLink
                ? DrawLinkedRun(span, style, start, end, false, x + width, baseline, context)
                : DrawRun(style, start, end, false, x + width, baseline, ResumeTag(context));

            if (shuffled)
                context.Canvas.EndActualText();

            start = end + 1;
        }

        return width;
    }

    /// <summary>True when any glyph of the run comes before one it was written after.</summary>
    private bool NeedsActualText(int from, int to) => IsShuffled(from, to);

    private bool IsShuffled(int from, int to)
    {
        var last = _cluster[from];
        for (var i = from + 1; i <= to; i++)
        {
            if (_cluster[i] < last)
                return true;

            last = _cluster[i];
        }

        return false;
    }

    /// <summary>The span a character came from, through the style it was drawn with.</summary>
    private int SpanOf(int position) => _spanOfStyle[_styleOf[position]];

    /// <summary>
    /// Draws a run of a link and records the area that opens it. In a tagged document the run becomes a
    /// structure element of its own: a reader for the blind announces the link, not the paragraph
    /// around it, and PDF/UA asks for the annotation to sit inside that element.
    /// </summary>
    private float DrawLinkedRun(TextSpan span, ResolvedTextStyle style, int from, int to, bool rightToLeft, float x, float baseline, LayoutContext context)
    {
        var canvas = context.Canvas;
        var tree = context.Artifact ? null : context.Structure;
        StructureElement? element = null;

        if (tree != null)
        {
            // The paragraph's own marked content ends here and resumes after the link.
            element = tree.Push("Link");
            canvas.BeginTagged("Link", tree.NextMarkedContent(context.PageNumber - 1));
            _tagSuspended = true;
        }

        var width = DrawRun(style, from, to, rightToLeft, x, baseline, canvas);

        var (left, bottom, right, top) = canvas.BoundsOnPage(x, baseline - style.Ascent, width, style.Ascent + style.Descent);
        context.PageLinks.Add(new LinkArea(left, bottom, right, top, span.Uri, span.Section)
        {
            Structure = element,
        });

        if (tree != null)
        {
            canvas.EndTagged();
            tree.Pop();
        }

        return width;
    }

    /// <summary>Reopens the marked content of the paragraph after a link ended it.</summary>
    private Canvas ResumeTag(LayoutContext context)
    {
        if (_tagSuspended && context.Structure is { } tree)
        {
            _tagSuspended = false;
            context.Canvas.BeginTagged(Role, tree.NextMarkedContent(context.PageNumber - 1));
        }

        return context.Canvas;
    }

    /// <summary>The order the glyphs of a line are drawn in; only bidirectional text differs from logical order.</summary>
    private ReadOnlySpan<int> Order(in Line line)
    {
        var count = line.End - line.Start;
        var order = _visual.AsSpan(0, count);
        for (var i = 0; i < count; i++)
            order[i] = line.Start + i;

        if (_bidi)
            Bidi.ReorderByLevel(_levelOf, order);

        return order;
    }

    /// <summary>Draws the glyphs from <paramref name="from"/> to <paramref name="to"/> and returns their width.</summary>
    private float DrawRun(ResolvedTextStyle style, int from, int to, bool rightToLeft, float x, float baseline, Canvas canvas)
    {
        float width = 0;
        for (var k = from; k <= to; k++)
            width += _advances[k];

        if (_hasLigatures)
        {
            // A glyph that replaced several characters has to extract as all of them.
            var usage = canvas.Resources.GetFont(style.Font.Font);
            for (var k = from; k <= to; k++)
            {
                if (_clusterLength[k] > 1)
                    usage.UseSequence(_glyphs[k], _text.AsSpan(_cluster[k], _clusterLength[k]));
            }
        }

        // A shadow is drawn first, so that the text covers it.
        if (style.Shadows is { } shadows && style.Font.Font.Colors.IsEmpty)
        {
            for (var i = shadows.Length - 1; i >= 0; i--)
            {
                var shadow = shadows[i];
                var shade = style.ShadowStyle(i);
                BeginShadow(shadow, canvas);
                DrawGlyphRange(shade, from, to, rightToLeft, x + shadow.X, baseline + shadow.Y, canvas);
                DrawDecorations(shade, x + shadow.X, baseline + shadow.Y, width, canvas);
                EndShadow(shadow, canvas);
            }
        }

        // An emoji font draws some of its glyphs in colour, one at a time, with plain text around them.
        if (style.Font.Font.Colors.IsEmpty)
            DrawGlyphRange(style, from, to, rightToLeft, x, baseline, canvas);
        else
            DrawColoredRun(style, from, to, rightToLeft, x, baseline, canvas);

        DrawDecorations(style, x, baseline, width, canvas);
        return width;
    }

    private void DrawColoredRun(ResolvedTextStyle style, int from, int to, bool rightToLeft, float x, float baseline, Canvas canvas)
    {
        var colors = style.Font.Font.Colors;
        var pen = x;
        var plainFrom = -1;
        var plainTo = -1;

        for (var i = 0; i <= to - from; i++)
        {
            var position = rightToLeft ? to - i : from + i;
            if (colors.KindOf(_glyphs[position]) == ColorGlyphKind.None)
            {
                plainFrom = plainFrom < 0 ? position : plainFrom;
                plainTo = position;
                continue;
            }

            pen += Flush();
            if (!canvas.DrawColorGlyph(style, pen, baseline, _glyphs[position], _codepoints[position]))
                DrawGlyphRange(style, position, position, rightToLeft, pen, baseline, canvas);

            pen += _advances[position];
        }

        Flush();

        float Flush()
        {
            if (plainFrom < 0)
                return 0;

            var width = DrawGlyphRange(
                style,
                Math.Min(plainFrom, plainTo),
                Math.Max(plainFrom, plainTo),
                rightToLeft,
                pen,
                baseline,
                canvas);

            plainFrom = plainTo = -1;
            return width;
        }
    }

    /// <summary>Draws a stretch of glyphs in one go and returns how wide it is.</summary>
    private float DrawGlyphRange(ResolvedTextStyle style, int from, int to, bool rightToLeft, float x, float baseline, Canvas canvas)
    {
        float width = 0;
        for (var k = from; k <= to; k++)
            width += _advances[k];

        if (_hasOffsets && HasOffset(from, to))
        {
            DrawPositioned(style, from, to, rightToLeft, x, baseline, canvas);
            return width;
        }

        var length = to - from + 1;
        if (!rightToLeft)
        {
            canvas.DrawGlyphs(style, x, baseline, _glyphs.AsSpan(from, length), _codepoints.AsSpan(from, length), _kerning.AsSpan(from, length));
            return width;
        }

        // The glyphs of a right to left run are drawn from the last one; the kerning of a pair follows it.
        if (_reverseGlyphs.Length < length)
        {
            _reverseGlyphs = new ushort[length];
            _reverseCodepoints = new int[length];
            _reverseKerning = new short[length];
        }

        for (var i = 0; i < length; i++)
        {
            var source = to - i;
            _reverseGlyphs[i] = _glyphs[source];
            _reverseCodepoints[i] = _codepoints[source];
            _reverseKerning[i] = source > from ? _kerning[source - 1] : (short)0;
        }

        canvas.DrawGlyphs(style, x, baseline, _reverseGlyphs.AsSpan(0, length), _reverseCodepoints.AsSpan(0, length), _reverseKerning.AsSpan(0, length));
        return width;
    }

    private bool HasOffset(int from, int to)
    {
        for (var k = from; k <= to; k++)
        {
            if (_offsetX[k] != 0 || _offsetY[k] != 0)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Draws a run in which the font moved glyphs off the line the pen follows — an accent over its
    /// letter, say. Each glyph is placed on its own, because a single run of text can only be moved
    /// along the line, not across it.
    /// </summary>
    private void DrawPositioned(ResolvedTextStyle style, int from, int to, bool rightToLeft, float x, float baseline, Canvas canvas)
    {
        var pen = x;
        var length = to - from + 1;
        for (var i = 0; i < length; i++)
        {
            var position = rightToLeft ? to - i : from + i;
            canvas.DrawGlyphs(
                style,
                pen + _offsetX[position],
                baseline - _offsetY[position],
                _glyphs.AsSpan(position, 1),
                _codepoints.AsSpan(position, 1),
                []);

            pen += _advances[position];
        }
    }

    /// <summary>The shadows of a mark the text does not hold, such as the hyphen at a soft break.</summary>
    private static void DrawShadows(ResolvedTextStyle style, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<int> codepoints, float x, float baseline, float width, Canvas canvas)
    {
        if (style.Shadows is not { } shadows)
            return;

        for (var i = shadows.Length - 1; i >= 0; i--)
        {
            var shadow = shadows[i];
            var shade = style.ShadowStyle(i);
            BeginShadow(shadow, canvas);
            canvas.DrawGlyphs(shade, x + shadow.X, baseline + shadow.Y, glyphs, codepoints, []);
            DrawDecorations(shade, x + shadow.X, baseline + shadow.Y, width, canvas);
            EndShadow(shadow, canvas);
        }
    }

    private static void BeginShadow(TextShadow shadow, Canvas canvas)
    {
        if (shadow.Alpha < 1)
            canvas.BeginOpacityGroup(shadow.Alpha);
    }

    private static void EndShadow(TextShadow shadow, Canvas canvas)
    {
        if (shadow.Alpha < 1)
            canvas.EndGroup();
    }

    /// <summary>
    /// Draws the lines over, under and through a run of text. Text laid out from markup puts them where a
    /// browser puts them — the underline a pixel or two below the baseline, the line through the text at a
    /// third of its ascent, the overline on top of its ascent — and as thick as a tenth of the size, in
    /// whole pixels; other text puts them where its font says.
    /// </summary>
    private static void DrawDecorations(ResolvedTextStyle style, float x, float baseline, float width, Canvas canvas)
    {
        if ((!style.Underline && !style.Strikethrough && !style.Overline) || width <= 0)
            return;

        var font = style.Font.Font;
        var color = style.DecorationColor ?? style.Color;
        var screen = style.ScreenMetrics;

        // Lines that belong to a box around raised text stay where that box puts them.
        if (style.DecorationRaise is { } raise && style.Anchor is not (VerticalAnchor.Top or VerticalAnchor.Bottom))
            baseline += style.Shift - raise;

        if (style.Underline)
        {
            var thickness = style.DecorationThickness ?? (screen ? Math.Max(0.75f, style.Size / 10) : Math.Max(0.5f, font.UnderlineThickness * style.Scale));
            var drawn = Drawn(thickness, screen);
            float offset;
            if (style.UnderlineOffset is { } stated)
                offset = stated;
            else if (screen)
                offset = Math.Max(0.75f, MathF.Ceiling(thickness / 2 * 4 / 3) * 0.75f);
            else
                offset = -font.UnderlinePosition * style.Scale - drawn / 2;

            DrawDecorationLine(style.DecorationStyle, x, baseline + offset, width, drawn, thickness, 1, color, screen, canvas);
        }

        if (style.Overline)
        {
            var thickness = style.DecorationThickness ?? (screen ? Math.Max(0.75f, style.Size / 10) : Math.Max(0.5f, font.UnderlineThickness * style.Scale));
            var drawn = Drawn(thickness, screen);
            var top = screen ? baseline - style.Ascent - drawn : baseline - style.Ascent - drawn / 2;
            DrawDecorationLine(style.DecorationStyle, x, top, width, drawn, thickness, -1, color, screen, canvas);
        }

        if (style.Strikethrough)
        {
            var thickness = style.DecorationThickness ?? (screen ? Math.Max(0.75f, style.Size / 10) : Math.Max(0.5f, font.StrikeoutSize * style.Scale));
            var drawn = Drawn(thickness, screen);
            var above = screen
                ? ResolvedTextStyle.Pixels(style.Ascent / 3 + thickness / 2)
                : font.StrikeoutPosition * style.Scale + drawn / 2;
            DrawDecorationLine(style.DecorationStyle, x, baseline - above, width, drawn, thickness, 1, color, screen, canvas);
        }

        // A browser draws a line in whole pixels, and never thinner than one.
        static float Drawn(float thickness, bool screen) =>
            screen ? Math.Max(0.75f, MathF.Floor(thickness * 4 / 3 + 0.01f) * 0.75f) : thickness;
    }

    /// <summary>
    /// Draws one decoration line from its top edge. A double line puts its second line on the side away from
    /// the text, which <paramref name="away"/> says: down for an underline, up for an overline.
    /// </summary>
    private static void DrawDecorationLine(TextDecorationStyle kind, float x, float top, float width, float thickness, float nominal, int away, Color color, bool screen, Canvas canvas)
    {
        // A browser draws a solid line in whole pixels from where it starts, but a dotted or a dashed one
        // centred there, as thick as it is meant to be.
        if (screen && kind is TextDecorationStyle.Dotted or TextDecorationStyle.Dashed)
            (top, thickness) = (top - (nominal / 2), nominal);

        switch (kind)
        {
            case TextDecorationStyle.Doubled:
            {
                // The second line is a pixel beyond the first, measured from where the first would end at
                // the thickness meant for it.
                var apart = nominal + 0.75f;
                if (screen)
                    apart = MathF.Ceiling(apart * 4 / 3 - 0.01f) * 0.75f;

                canvas.FillRectangle(x, top, width, thickness, color);
                canvas.FillRectangle(x, top + (away * apart), width, thickness, color);
                break;
            }

            case TextDecorationStyle.Dotted:
            {
                // Square dots as long as the line is thick, a dot apart, cut off where the text ends.
                var dot = Math.Max(0.75f, MathF.Ceiling(nominal * 4 / 3) * 0.75f);
                for (var at = 0f; at < width; at += dot * 2)
                    canvas.FillRectangle(x + at, top, Math.Min(dot, width - at), thickness, color);

                break;
            }

            case TextDecorationStyle.Dashed:
            {
                // Dashes three times as long as the line is thick. The gaps are stretched so that the line
                // starts and ends with a whole dash, as a browser draws it.
                var dash = 3 * Math.Max(0.75f, MathF.Ceiling(nominal * 4 / 3) * 0.75f);
                var gap = dash / 2;
                var count = Math.Max(1, (int)((width + gap) / (dash + gap)));
                if (count == 1)
                {
                    canvas.FillRectangle(x, top, Math.Min(dash, width), thickness, color);
                    break;
                }

                gap = (width - (count * dash)) / (count - 1);
                for (var i = 0; i < count; i++)
                    canvas.FillRectangle(x + (i * (dash + gap)), top, dash, thickness, color);

                break;
            }

            case TextDecorationStyle.Wavy:
            {
                // A wave as high as three times the line is thick, a wavelength of eight times it, drawn
                // as a curve the thickness of the line.
                var amplitude = nominal;
                var half = Math.Max(1.5f, 4 * nominal);
                var middle = top + (away * amplitude) + (thickness / 2);
                canvas.BeginPath(null, color, thickness);
                canvas.MoveTo(x, middle);
                var up = true;
                for (var at = 0f; at < width - 0.01f; at += half)
                {
                    var step = Math.Min(half, width - at);
                    var peak = middle + ((up ? -1 : 1) * amplitude * 4 / 3 * (step / half));
                    canvas.CurveTo(x + at + (step / 3), peak, x + at + (step * 2 / 3), peak, x + at + step, middle);
                    up = !up;
                }

                canvas.EndPath(fill: false, stroke: true);
                break;
            }

            default:
                canvas.FillRectangle(x, top, width, thickness, color);
                break;
        }
    }

    internal override void Reset()
    {
        _resumeAt = 0;
        _done = false;
        // A float written in the text is laid out again whenever the text is: for the page totals, a
        // rehearsal of balanced columns, or a table header that repeats. It has to start over with it.
        foreach (var span in Spans)
        {
            span.Float?.Reset();
            span.Atom?.Reset();
        }

        if (_boxDone.Length > 0)
            Array.Clear(_boxDone);
    }

    /// <summary>
    /// How narrow the text can be laid out without breaking a word: the widest stretch between two places a
    /// line may break at. A column of a table is never made narrower than this, as a browser sizes one.
    /// </summary>
    internal float MinContentWidth(LayoutContext context, int depth)
    {
        if (Spans.Count == 0 || _done)
            return 0;

        EnsureShaped(context);
        float widest = 0, word = 0;
        for (var i = Math.Min(_resumeAt, _length); i < _length; i++)
        {
            var cp = _codepoints[i];

            // A box that stands in the line as a word does is a word of its own, as narrow as it can be.
            if (_hasAtoms && Atom(i) is { } atom && !NoWrapAt(i))
            {
                widest = Math.Max(Math.Max(widest, word), ContentWidth.Min(atom.Atom!, context, depth));
                word = 0;
                continue;
            }

            // A space ends a word and hangs at the end of the line it ends, so it takes no width of its own.
            if (cp is ' ' or '\n')
            {
                widest = Math.Max(widest, word);
                word = 0;
                continue;
            }

            word += _hasAtoms && Atom(i) is { } glued ? ContentWidth.Min(glued.Atom!, context, depth) : _advances[i];
            if (cp is '-' or 0x2013 or 0x2014)
            {
                widest = Math.Max(widest, word);
                word = 0;
            }
        }

        return Math.Max(widest, word);
    }

    /// <summary>Plain text of all static spans; used for diagnostics.</summary>
    public override string ToString()
    {
        var builder = new StringBuilder();
        foreach (var span in Spans)
            builder.Append(span.Text ?? "{dynamic}");
        return builder.ToString();
    }
}
