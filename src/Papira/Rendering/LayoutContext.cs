namespace Papira.Rendering;

/// <summary>A position on a page, in PDF coordinates (origin at the bottom left).</summary>
internal readonly record struct Destination(int PageIndex, float X, float Y);

/// <summary>A clickable area on the current page that opens a URI or jumps to a section.</summary>
internal readonly record struct LinkArea(float Left, float Bottom, float Right, float Top, string? Uri, string? Section)
{
    /// <summary>The element of a tagged document this link belongs to, so that a reader can announce it.</summary>
    public StructureElement? Structure { get; init; }
}

internal readonly record struct Bookmark(string Title, int Level, Destination Destination);

/// <summary>State shared by all elements while a document is laid out.</summary>
internal sealed class LayoutContext(Canvas canvas)
{
    public Canvas Canvas { get; } = canvas;

    /// <summary>1-based number of the page being laid out.</summary>
    public int PageNumber { get; set; }

    /// <summary>Total page count; only known in the second pass of documents that display it.</summary>
    public int TotalPages { get; set; }

    /// <summary>Set by text elements that display the total page count; triggers a second layout pass.</summary>
    public bool TotalPagesRequested { get; set; }

    /// <summary>
    /// Set while drawing something that occupies space but has no content of its own: a cell whose content finished
    /// on a previous page while its row continues, or a fixed-size box without content. Backgrounds and borders
    /// are still drawn, so rows keep their frame and sized boxes stay visible.
    /// </summary>
    public bool DrawEmptyDecorations { get; set; }

    /// <summary>
    /// Set when the content of an otherwise empty page would not fit because of keep-together rules
    /// (<c>EnsureSpace</c>); the rules are then ignored for that page instead of failing the layout.
    /// </summary>
    public bool RelaxKeepTogether { get; set; }

    /// <summary>Corner radius applied to backgrounds, borders and gradients below a <c>CornerRadius</c> element.</summary>
    public float CornerRadius { get; set; }

    /// <summary>
    /// The structure of the document, when it is being tagged. Elements open a structure element around
    /// what they draw, so that a reader for the blind is given the meaning of the page and not its layout.
    /// </summary>
    public StructureTree? Structure { get; set; }

    /// <summary>
    /// Set while drawing page furniture — a header, a footer, a watermark. Such content is not part of
    /// what the document says, so it is marked as an artifact instead of being given a structure element.
    /// </summary>
    public bool Artifact { get; set; }

    /// <summary>
    /// Opens a structure element around what is drawn next, when the document is being tagged. With
    /// <paramref name="content"/> the element also holds the drawing itself; without it, it only holds
    /// the elements opened inside it, as a table holds its rows.
    /// </summary>
    public TagScope Tag(string role, string? alt = null, bool content = true) =>
        Structure is { } tree && !Artifact ? new TagScope(this, tree, role, alt, content) : default;

    /// <summary>The structure element that is open right now, if any.</summary>
    public StructureElement? CurrentStructure { get; set; }

    /// <summary>
    /// The nearest box around the element being laid out that was given a height of its own. A chart
    /// fills such a box when nothing but single-child wrappers (padding, a border, a background) stand
    /// between the two; anywhere else it takes the height its aspect ratio gives it.
    /// </summary>
    public Elements.Element? HeightBox { get; set; }

    /// <summary>
    /// The height of the box a percentage height of the element being laid out is a share of, where that
    /// box was given a height that is known; null where it was not, and such a percentage then means as
    /// tall as the content, as CSS says.
    /// </summary>
    public float? ContainingHeight { get; set; }

    /// <summary>Height of the content area (between header and footer) of the current page.</summary>
    public float BodyHeight { get; set; } = float.MaxValue;

    /// <summary>
    /// Set while measuring something that is only as wide as what it holds. A box placed against its
    /// container is sized that way where nothing holds it to both sides, which is what CSS calls
    /// shrink-to-fit: a label in a corner is as wide as its words, not as wide as the corner.
    /// </summary>
    public bool ShrinkToFit { get; set; }

    /// <summary>
    /// The size of the page inside its margins, which is what the viewport units of a style sheet refer
    /// to. In print a browser measures <c>vh</c> against the page area, not against a window.
    /// </summary>
    public Infrastructure.Size Viewport { get; set; } = new(595.28f, 841.89f);

    /// <summary>Link areas of the page being laid out; collected by the renderer after each page.</summary>
    public List<LinkArea> PageLinks { get; } = [];

    /// <summary>Form fields placed on the page being laid out; collected by the renderer after each page.</summary>
    public List<Elements.FormField> PageFormFields { get; } = [];

    /// <summary>Named sections (first occurrence wins), targets of internal links.</summary>
    public Dictionary<string, Destination> Sections { get; } = new(StringComparer.Ordinal);

    /// <summary>Document outline entries in document order.</summary>
    public List<Bookmark> Bookmarks { get; } = [];

    /// <summary>Fully resolved default text style in effect for the element being laid out.</summary>
    public TextStyle DefaultStyle { get; set; } = TextStyle.BuiltIn;

    /// <summary>
    /// The floats of the formatting context the element being laid out belongs to, or null where there
    /// are none. Only a document with floats has such a space, and only the elements that move what they
    /// hold keep <see cref="FloatX"/> and <see cref="FloatY"/> up to date, so everything else lays out as
    /// it always has.
    /// </summary>
    public Elements.FloatSpace? Floats { get; set; }

    /// <summary>Where the element being laid out stands in <see cref="Floats"/>, from its left edge.</summary>
    public float FloatX { get; set; }

    /// <summary>Where the element being laid out stands in <see cref="Floats"/>, from its top.</summary>
    public float FloatY { get; set; }

    /// <summary>
    /// Set while what a column of a multi-column box holds is laid out ahead of drawing it, to find where
    /// its columns end. Nothing drawn then reaches the page.
    /// </summary>
    public bool Rehearsing { get; private init; }

    /// <summary>How many multi-column boxes stand around the element being laid out.</summary>
    public int ColumnDepth { get; set; }

    /// <summary>
    /// How many columns the multi-column boxes of the document have laid out ahead of drawing them, in this
    /// context and every rehearsal made from it.
    /// </summary>
    public Elements.ColumnRehearsals ColumnRehearsals { get; private init; } = new();

    /// <summary>
    /// The words of the document shaped so far, which text written again takes from here rather than
    /// shaping it again; shared with every rehearsal made from this context.
    /// </summary>
    public Fonts.ShapedWords Words { get; private init; } = new();

    /// <summary>What a paragraph works out for each of its characters while it is shaped; shared with every rehearsal made from this context.</summary>
    public Elements.CharacterBuffers Characters { get; private init; } = new();

    /// <summary>
    /// Set while the element being laid out stands at the top of a column that its content ran on into
    /// from the one before. A margin there is cut off, as a browser cuts the margins that meet a break.
    /// </summary>
    public bool AfterBreak { get; set; }

    /// <summary>What the elements laid out now read from the context; see <see cref="LayoutState"/>.</summary>
    public LayoutState State => new(
        this, PageNumber, TotalPages, DrawEmptyDecorations, RelaxKeepTogether, CornerRadius, Artifact, HeightBox, ContainingHeight,
        BodyHeight, ShrinkToFit, Viewport, DefaultStyle, Floats, FloatX, FloatY, ColumnDepth, AfterBreak);

    /// <summary>
    /// A context to lay content out in ahead of drawing it: the same page, styles and sizes, but a canvas
    /// whose drawing is thrown away and nothing — links, sections, fields, structure — that outlives it.
    /// </summary>
    public LayoutContext Rehearsal(Pdf.ByteBuffer scratch)
    {
        var canvas = new Canvas(Canvas.Resources);
        canvas.BeginPage(scratch, Viewport.Width, Viewport.Height);
        return new LayoutContext(canvas)
        {
            Rehearsing = true,
            PageNumber = PageNumber,
            TotalPages = TotalPages,
            RelaxKeepTogether = RelaxKeepTogether,
            CornerRadius = CornerRadius,
            Artifact = true,
            HeightBox = HeightBox,
            BodyHeight = BodyHeight,
            ShrinkToFit = ShrinkToFit,
            Viewport = Viewport,
            DefaultStyle = DefaultStyle,
            ColumnDepth = ColumnDepth,
            ColumnRehearsals = ColumnRehearsals,
            Words = Words,
            Characters = Characters,
            AfterBreak = AfterBreak,
        };
    }

    /// <summary>
    /// Moves where the element about to be laid out stands among the floats, for as long as the returned
    /// scope lives. Does nothing where there are no floats.
    /// </summary>
    public FloatOffset Offset(float x, float y) => Floats is null ? default : new FloatOffset(this, x, y);

    /// <summary>
    /// Hides the floats from what is laid out next, for as long as the returned scope lives: a box that
    /// lays out its content in a formatting context of its own does not let the floats around it in.
    /// </summary>
    public FloatOffset HideFloats() => Floats is null ? default : new FloatOffset(this);
}

/// <summary>Keeps the floats moved or hidden while an element lays out what it holds; see <see cref="LayoutContext.Offset"/>.</summary>
internal readonly ref struct FloatOffset
{
    private readonly LayoutContext? _context;
    private readonly Elements.FloatSpace? _floats;
    private readonly float _x, _y;

    public FloatOffset(LayoutContext context, float x, float y)
    {
        _context = context;
        _floats = context.Floats;
        (_x, _y) = (context.FloatX, context.FloatY);
        context.FloatX = _x + x;
        context.FloatY = _y + y;
    }

    public FloatOffset(LayoutContext context)
    {
        _context = context;
        _floats = context.Floats;
        (_x, _y) = (context.FloatX, context.FloatY);
        context.Floats = null;
    }

    public void Dispose()
    {
        if (_context is not { } context)
            return;

        context.Floats = _floats;
        context.FloatX = _x;
        context.FloatY = _y;
    }
}

/// <summary>
/// Everything about a context that what is laid out in it can depend on: an element measured twice in
/// the same state, with nothing drawn in between, comes to the same both times. The styles and the
/// elements are compared by reference, as they are handed down unchanged.
/// </summary>
internal readonly struct LayoutState(
    LayoutContext context,
    int pageNumber,
    int totalPages,
    bool drawEmptyDecorations,
    bool relaxKeepTogether,
    float cornerRadius,
    bool artifact,
    Elements.Element? heightBox,
    float? containingHeight,
    float bodyHeight,
    bool shrinkToFit,
    Infrastructure.Size viewport,
    TextStyle defaultStyle,
    Elements.FloatSpace? floats,
    float floatX,
    float floatY,
    int columnDepth,
    bool afterBreak)
{
    private readonly LayoutContext _context = context;
    private readonly int _pageNumber = pageNumber;
    private readonly int _totalPages = totalPages;
    private readonly bool _drawEmptyDecorations = drawEmptyDecorations;
    private readonly bool _relaxKeepTogether = relaxKeepTogether;
    private readonly float _cornerRadius = cornerRadius;
    private readonly bool _artifact = artifact;
    private readonly Elements.Element? _heightBox = heightBox;
    private readonly float? _containingHeight = containingHeight;
    private readonly float _bodyHeight = bodyHeight;
    private readonly bool _shrinkToFit = shrinkToFit;
    private readonly Infrastructure.Size _viewport = viewport;
    private readonly TextStyle _defaultStyle = defaultStyle;
    private readonly Elements.FloatSpace? _floats = floats;
    private readonly float _floatX = floatX;
    private readonly float _floatY = floatY;
    private readonly int _columnDepth = columnDepth;
    private readonly bool _afterBreak = afterBreak;

    public bool Same(in LayoutState other) =>
        ReferenceEquals(_context, other._context) && _pageNumber == other._pageNumber && _totalPages == other._totalPages &&
        _drawEmptyDecorations == other._drawEmptyDecorations && _relaxKeepTogether == other._relaxKeepTogether &&
        _cornerRadius.Equals(other._cornerRadius) && _artifact == other._artifact && ReferenceEquals(_heightBox, other._heightBox) &&
        Nullable.Equals(_containingHeight, other._containingHeight) && _bodyHeight.Equals(other._bodyHeight) &&
        _shrinkToFit == other._shrinkToFit && _viewport.Equals(other._viewport) && ReferenceEquals(_defaultStyle, other._defaultStyle) &&
        ReferenceEquals(_floats, other._floats) && _floatX.Equals(other._floatX) && _floatY.Equals(other._floatY) &&
        _columnDepth == other._columnDepth && _afterBreak == other._afterBreak;
}

/// <summary>Keeps a structure element open for as long as the element that opened it is drawing.</summary>
internal readonly ref struct TagScope
{
    private readonly LayoutContext? _context;

    private readonly StructureElement? _previous;

    public TagScope(LayoutContext context, StructureTree tree, string role, string? alt, bool content)
    {
        _context = context;
        _previous = context.CurrentStructure;

        var element = tree.Push(role);
        element.Alt = alt;
        context.CurrentStructure = element;

        if (content)
            context.Canvas.BeginTagged(role, tree.NextMarkedContent(context.PageNumber - 1));
    }

    public void Dispose()
    {
        if (_context is not { Structure: { } tree })
            return;

        _context.Canvas.EndTagged();
        tree.Pop();
        _context.CurrentStructure = _previous;
    }
}
