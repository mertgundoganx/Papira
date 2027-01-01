using System.Globalization;
using System.Text;
using Papira.Elements;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// Turns a parsed document into Papira's own elements: blocks become a column, runs of text become
/// paragraphs, tables become tables, floats are taken to the edge of the box they stand in. It is a
/// document formatter, not a browser engine, but it lays out the markup templates are written in.
/// </summary>
internal sealed partial class HtmlComposer(HtmlOptions options)
{
    /// <summary>Elements that start a block of their own rather than flowing with the text.</summary>
    private static readonly HashSet<string> BlockTags = new(StringComparer.Ordinal)
    {
        "address", "article", "aside", "blockquote", "center", "dd", "div", "dl", "dt", "fieldset", "figcaption",
        "dir", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "menu", "nav",
        "legend", "ol", "p", "pre", "section", "table", "ul",
    };

    private readonly StyleSheet _sheet = new();

    /// <summary>The elements being laid out, from the outermost in.</summary>
    private readonly List<HtmlNode> _path = [];

    /// <summary>The boxes an element placed against its container may be placed against, innermost last.</summary>
    private readonly List<AnchoredElement> _anchors = [];

    /// <summary>The elements that have already been given their marker and what a rule puts before or after them.</summary>
    private readonly HashSet<HtmlNode> _generated = [];

    /// <summary>
    /// Where a paragraph's writer puts together a piece of text as it writes it. Each piece is finished
    /// before the next is begun, whichever paragraph it is in, so one does for every writer rather than
    /// each paragraph growing its own.
    /// </summary>
    private readonly StringBuilder _pieces = new();

    /// <summary>
    /// What the blocks being laid out were split into, one list for each that is open, innermost last. A
    /// block hands its list back emptied when it is done, for the next block as deep as it.
    /// </summary>
    private readonly List<List<Flow>> _splits = [];

    private int _openSplits;

    /// <summary>The elements displayed as their contents that a split is looking through, outermost first.</summary>
    private readonly List<HtmlNode> _through = [];

    public void Compose(IContainer container, HtmlNode root)
    {
        // The root's own rem are those of the size the markup starts from; once its size is known, every
        // rem inside is a share of it.
        var before = HtmlValues.EnterRoot(options.BaseFontSize);
        try
        {
            ComposeRoot(container, root);
        }
        finally
        {
            HtmlValues.LeaveRoot(before);
        }
    }

    private void ComposeRoot(IContainer container, HtmlNode root)
    {
        // How wide the page is settles which of a style sheet's rules apply to it; a document drawn
        // larger is laid out in a page that much narrower, so the zoom is part of the answer.
        _sheet.MediaWidth = options.Width / options.ZoomFactor * 4 / 3;
        _sheet.SupportsProperty = Properties.Contains;
        _sheet.Loader = Import;

        // A picture a sheet names is found from where the sheet was read, as an import is; one a sheet given
        // as data names is found from the document, as Chrome finds it.
        _sheet.ResolveAddress = (href, location) =>
            location.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? href : ResolveStyleSheet(href, location);

        // Everything the document points at is fetched at once, before any of it is read, and its
        // pictures are then decoded side by side rather than one at a time as the layout reaches them.
        var sources = Sources(root);
        if (options.Remote is { } remote)
        {
            remote.Fetch(sources, Links(root));
            FetchImports(root, remote);
        }

        options.Preload(sources);

        foreach (var css in options.StyleSheets)
        {
            _sheet.Add(css);
            Note(css);
        }

        CollectStyles(root);
        _floats = UsesFloats(root);

        // The pictures style sheets put behind boxes and the fonts they declare are only known once the
        // sheets have been read; they are fetched together, and the fonts join those of the markup.
        FontFaces(root);

        // The fonts of the markup — given in its options or declared by its style sheets, which have all
        // been read by now — go with every piece of its text, and are looked up before the document's.
        if (options.HasFonts)
            container = container.DefaultTextStyle(TextStyle.Default with { MarkupFonts = options.Fonts });

        var found = Find(root, "body");
        var body = found ?? root;
        var document = DocumentElement(root, found);
        Count(root, document, body);

        var style = new HtmlStyle
        {
            FontSize = options.BaseFontSize,
            Color = options.TextColor,
            Family = options.FontFamily,
        };

        // The document and its body are elements like any other: what they say about the text is passed
        // down to everything, and the margin a browser gives the body is the margin of the whole page. A
        // fragment with no <html> of its own is given one, as a browser gives it one, so that what a sheet
        // says about the root still reaches it.
        Dictionary<string, string>? outermost = null;
        HtmlStyle? outerStyle = null;
        if (document is { } outer)
        {
            Push(outer);
            outermost = Declarations(outer);
            style = outerStyle = Inherit(style, outermost, outer);
            HtmlValues.EnterRoot(style.FontSize);
        }

        Push(body);
        var declarations = Declarations(body);
        style = Inherit(style, declarations, body);

        var anchor = new AnchoredElement();
        _anchors.Add(anchor);

        // The body is a block like any other: the margin of its first child collapses with its own, so that
        // a paragraph at the top of the page is as far from its edge as the larger of the two, as in a
        // browser. The root around it starts a formatting context, which no margin collapses through.
        var box = Root(outermost, Box(declarations, style, body), style.FontSize);

        // The background of the root — or of the body, where the root has none — is the background of the
        // whole canvas, painted over the page area of every page; the body then paints none of its own.
        if (_pages != null)
        {
            if (Canvas(outermost, outerStyle) is { } canvas)
            {
                _pages.Canvas = canvas;
            }
            else if (Canvas(declarations, style) is { } bodyCanvas)
            {
                _pages.Canvas = bodyCanvas;
                box = box with { Background = null, Paint = box.Paint is { } paint ? paint with { BackgroundColor = null, Layers = [] } : null };
            }
        }

        var (margins, inner, opens, stacks) = OpenMargins(body, box, declarations, default, forced: false);
        inner = inner with { QuirkyStart = QuirkyContainer(body) };
        // A body that still paints a box of its own stands in a column, as every other block does, so that
        // its box ends where what it holds ends rather than filling the rest of the last page.
        var slot = container;
        if (box.Background != null || box.Paint != null || box.Border.Top + box.Border.Bottom + box.Border.Left + box.Border.Right > 0)
            container.Column(column => slot = column.Item());
        IContainer page = Decorate(slot, box, margins: margins).Assign(anchor);

        // What is fixed to the page with a z-index below zero is painted over the background of the root
        // and under everything else. Where the root paints a background of its own, the root draws them
        // over it; otherwise they go with the page's background, which also reaches pages left blank.
        if (_pages != null)
        {
            _pages.RootPaints = box.Background != null || box.Paint is { BackgroundColor: not null } or { Layers.Length: > 0 };
            anchor.Underlay = _pages.RootPaints ? new FixedUnderlay(_pages, options.ZoomFactor) : null;
        }

        // The page is the box that holds the floats written outside any box of their own.
        var area = OpenArea(ref page);
        _inherited = stacks ? (body, inner) : null;
        Blocks(page, body, style);
        CloseArea(area);
        Settle(CloseMargins(body, box, declarations, margins, default, inner, stacks));
    }

    /// <summary>The background an element's declarations give it, drawn to fill whatever room it is given; null where it has none.</summary>
    private BoxDecorationElement? Canvas(Dictionary<string, string>? declarations, HtmlStyle? style)
    {
        if (declarations == null || style == null)
            return null;

        var picked = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (property, value) in declarations)
        {
            if (property.StartsWith("background", StringComparison.Ordinal))
                picked[property] = value;
        }

        return picked.Count > 0 && HtmlPaint.Box(picked, style, default, default, BackgroundSource) is { } paint && (paint.BackgroundColor != null || paint.Layers.Length > 0)
            ? new BoxDecorationElement(paint) { Child = new FillElement() }
            : null;
    }

    /// <summary>
    /// The root of the document, which the rules for <c>html</c> and <c>:root</c> apply to and the pages
    /// inherit from: its &lt;html&gt;, or for markup written without one the node above it, which stands for
    /// the &lt;html&gt; a browser would give it. Markup with no body either is a piece of a page, whose node
    /// above is taken as the body, and has no root apart from it.
    /// </summary>
    private static HtmlNode? DocumentElement(HtmlNode root) => DocumentElement(root, Find(root, "body"));

    /// <summary><see cref="DocumentElement(HtmlNode)"/> for markup whose &lt;body&gt; has been looked for already.</summary>
    private static HtmlNode? DocumentElement(HtmlNode root, HtmlNode? body) =>
        Find(root, "html") ?? (body != null && body != root ? root : null);

    private void CollectStyles(HtmlNode node)
    {
        if (node.Tag == "style")
        {
            if (!ForThisMedium(node))
                return;

            foreach (var child in node.Children)
            {
                if (child.IsText)
                {
                    _sheet.Add(child.Text);
                    Note(child.Text);
                }
            }

            return;
        }

        // A sheet the document links to is read where it stands, so that what it says and what the
        // document says itself are weighed in the order they were written. What it imports is found
        // from where it was read.
        if (IsStyleSheet(node) && ForThisMedium(node) && ResolveStyleSheet(node.Attribute("href") ?? string.Empty, null) is { } location &&
            options.LoadStyleSheet(location) is { } linked)
        {
            _sheet.Add(linked, location);
            Note(linked);
        }

        foreach (var child in node.Children)
            CollectStyles(child);
    }

    /// <summary>Whether the <c>media</c> a sheet is given for, if any, includes a printed page.</summary>
    private bool ForThisMedium(HtmlNode node) =>
        node.Attribute("media") is not { } media || CssConditions.MediaMatches(media, _sheet.MediaWidth, _sheet.MediaHeight);

    /// <summary>
    /// True for a &lt;link&gt; that names a style sheet. Its <c>rel</c> is a list of words; one that also says
    /// <c>alternate</c> names a sheet the reader may switch to, which a browser does not apply by itself.
    /// </summary>
    private static bool IsStyleSheet(HtmlNode node)
    {
        if (node.Tag != "link" || node.Attribute("rel") is not { Length: > 0 } rel)
            return false;

        var sheet = false;
        foreach (var word in rel.Split(HtmlWhiteSpace, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Equals("alternate", StringComparison.OrdinalIgnoreCase))
                return false;

            sheet |= word.Equals("stylesheet", StringComparison.OrdinalIgnoreCase);
        }

        return sheet;
    }

    /// <summary>The characters HTML separates the words of an attribute with.</summary>
    private static readonly char[] HtmlWhiteSpace = [' ', '\t', '\n', '\r', '\f'];

    /// <summary>The style sheets the document links to, so that they can all be fetched at once.</summary>
    private static List<string> Links(HtmlNode node)
    {
        var links = new List<string>();
        Collect(node);
        return links;

        void Collect(HtmlNode current)
        {
            if (IsStyleSheet(current) && current.Attribute("href") is { Length: > 0 } href)
                links.Add(href);

            foreach (var child in current.Children)
                Collect(child);
        }
    }

    /// <summary>Every picture the document points at, so that they can all be fetched at once.</summary>
    private static List<string> Sources(HtmlNode node)
    {
        var sources = new List<string>();
        Collect(node);
        return sources;

        void Collect(HtmlNode current)
        {
            if (current.Tag == "img" && current.Attribute("src") is { Length: > 0 } source)
                sources.Add(source);

            foreach (var child in current.Children)
                Collect(child);
        }
    }

    /// <summary>
    /// Whether the element stands for the page number or for how many pages there are. These are the
    /// names a browser's own print templates use, so a footer written for one reads the same here.
    /// </summary>
    private static bool? Counter(HtmlNode node)
    {
        foreach (var name in node.Classes)
        {
            if (name.Equals("pageNumber", StringComparison.OrdinalIgnoreCase))
                return false;

            if (name.Equals("totalPages", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return null;
    }

    private static HtmlNode? Find(HtmlNode node, string tag)
    {
        foreach (var child in node.Children)
        {
            if (child.Tag == tag)
                return child;

            if (Find(child, tag) is { } found)
                return found;
        }

        return null;
    }

    // ---- blocks ----

    /// <summary>
    /// Lays out the children of an element: every block becomes an item of a column, and the text
    /// between the blocks is gathered into paragraphs of its own, as a browser does.
    /// </summary>
    private void Blocks(IContainer container, HtmlNode node, HtmlStyle style)
    {
        // The margins a box that collapses with its first child was handed go on into its children; any other
        // box starts from none, and lays out what its last child leaves behind inside itself.
        var inherited = _inherited is { } given && given.Node == node ? given.Run : (MarginRun?)null;
        _inherited = null;

        if (_openSplits == _splits.Count)
            _splits.Add([]);

        var groups = _splits[_openSplits++];
        try
        {
            Split(node, groups, _through, 0);
            Stack(container, node, style, groups, inherited);
        }
        finally
        {
            groups.Clear();
            _openSplits--;
        }
    }

    /// <summary>The blocks and runs of text a box was split into, laid out one under another.</summary>
    private void Stack(IContainer container, HtmlNode node, HtmlStyle style, List<Flow> groups, MarginRun? inherited)
    {
        var (clearsBefore, clearsAfter) = _floats ? (node.ClearsBefore, node.ClearsAfter) : default;
        var run = inherited ?? new MarginRun { QuirkyStart = QuirkyContainer(node) };
        if (groups.Count == 0 && clearsBefore == ClearSides.None && clearsAfter == ClearSides.None)
        {
            Finish();
            return;
        }

        // The column is filled before it takes its place, as Column(...) does it, without a delegate.
        var column = new ColumnDescriptor();
        if (Clearance(clearsBefore) is { } before)
            column.Item().Assign(before);

        // The space between two blocks is the larger of the two margins that meet, not their sum:
        // that is how CSS collapses them, and why a heading after a paragraph is not pushed twice.
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if (group.Through != null)
            {
                run = ThroughBlock(column, group, style, run);
            }
            else if (group.Block is { } block)
            {
                run = Block(column, block, style, run);
            }
            else
            {
                BeginLine(column);
                Line(Lined(column, run), group.Inline!, style);
                run = default;
            }
        }

        // What a rule puts after the content, empty but clearing the floats inside the element, takes
        // the element down to their foot.
        if (Clearance(clearsAfter) is { } after)
            column.Item().Assign(after);

        container.Assign(column.Element);
        Finish();

        void Finish()
        {
            if (inherited != null)
                _leftover = (node, run);
            else
                Settle(QuirkyContainer(node) ? run with { Set = run.Plain } : run);
        }
    }

    /// <summary>What an element displayed as its contents holds, laid out where the element stands.</summary>
    private MarginRun ThroughBlock(ColumnDescriptor column, Flow group, HtmlStyle style, MarginRun run)
    {
        var current = run;
        Through(group, style, inner => current = group.Block is { } inside ? Block(column, inside, inner, current) : Flowed(column, group, inner, current));
        return current;
    }

    /// <summary>
    /// The item a line of text is laid out in, below the margins that meet above it, which end there. They
    /// are laid out in the margin of the box they belong to, and only where there is none, above the line.
    /// </summary>
    private static IContainer Lined(ColumnDescriptor column, in MarginRun run)
    {
        var item = column.Item();
        if (Settle(run))
            return item;

        return item.Assign(new PaddingElement { Top = run.Set.Value - run.Emitted, AtTheEnds = true, Truncates = true });
    }

    /// <summary>
    /// One block on its own, where there is no column to add page breaks to. An item of a grid lays out what
    /// it holds in a formatting context of its own, and does not float.
    /// </summary>
    private void BlockIn(IContainer container, HtmlNode node, HtmlStyle style, bool item = false) =>
        container.Column(column => Settle(Block(column, node, style, default, item)));

    /// <summary>
    /// A block, or a run of text between blocks. <see cref="Through"/> holds the elements displayed as their
    /// contents that it was found inside, which still pass their style down to it.
    /// </summary>
    private readonly record struct Flow(HtmlNode? Block, List<HtmlNode>? Inline, HtmlNode[]? Through = null);

    /// <summary>A run of text found inside an element displayed as its contents, which ends the margins above it.</summary>
    private MarginRun Flowed(ColumnDescriptor column, Flow group, HtmlStyle style, MarginRun run)
    {
        Line(Lined(column, run), group.Inline!, style);
        return default;
    }

    /// <summary>
    /// Splits the children into blocks and the runs of text between them. An element displayed as its
    /// contents that holds a block is looked through: what it holds takes its place, and remembers the
    /// element it was found in, whose style it still inherits.
    /// </summary>
    private void Split(HtmlNode node, List<Flow> groups, List<HtmlNode> through, int depth)
    {
        List<HtmlNode>? run = null;
        var path = through.Count > 0 ? through.ToArray() : null;

        foreach (var child in node.Children)
        {
            if (child.Tag is "head" or "script" or "style" or "title" or "meta" or "link" or "col" or "colgroup")
                continue;

            // The style of an element is settled once here, for whether it is looked through and whether it
            // is a block: an element that holds no others is settled anew each time it is asked for.
            var declarations = child.IsText ? null : StyleOf(child);
            var block = declarations != null && IsBlock(child, declarations);
            if (block && depth < MaxContentsDepth && declarations!.GetValueOrDefault("display") == "contents")
            {
                if (run != null)
                {
                    if (run.Exists(HasText) || run.Exists(IsFloated))
                        AddRun(groups, run, path);

                    run = null;
                }

                Push(child);
                through.Add(child);
                try
                {
                    Split(child, groups, through, depth + 1);
                }
                finally
                {
                    through.RemoveAt(through.Count - 1);
                    Pop();
                }

                continue;
            }

            if (block)
            {
                if (run != null)
                {
                    AddRun(groups, run, path);
                    run = null;
                }

                groups.Add(new Flow(child, null, path));
                continue;
            }

            // Whitespace between two blocks is not a paragraph of its own.
            if (child.IsText && run == null && child.Text.AsSpan().Trim().IsEmpty)
                continue;

            run ??= [];
            run.Add(child);
        }

        if (run != null && (run.Exists(HasText) || run.Exists(IsFloated)))
            AddRun(groups, run, path);
    }

    private static bool HasText(HtmlNode node)
    {
        if (node.IsText)
            return !node.Text.AsSpan().Trim().IsEmpty;

        // A picture or a drawing is something to draw, though it holds no words of its own.
        if (node.Tag is "br" or "img" or "svg")
            return true;

        return node.Children.Exists(HasText);
    }

    private bool IsBlock(HtmlNode node) => !node.IsText && IsBlock(node, StyleOf(node));

    /// <summary><see cref="IsBlock(HtmlNode)"/> for an element whose <paramref name="declarations"/> are already settled.</summary>
    private bool IsBlock(HtmlNode node, Dictionary<string, string> declarations)
    {
        // An element placed against its container is a block of its own, whatever it would otherwise be:
        // it is taken out of the flow, and only a block can be.
        if (declarations.GetValueOrDefault("position") is "absolute" or "fixed" || RunsIntoMargins(declarations))
            return true;

        // A float is taken out of the flow where it is written, which may be among the words of a line.
        if (_floats && FloatOf(declarations) != null)
            return false;

        if (declarations.GetValueOrDefault("display") is { } display)
        {
            if (display.StartsWith("inline", StringComparison.OrdinalIgnoreCase))
                return false;

            if (display is "block" or "flex" or "grid" or "table" or "list-item" or "flow-root")
                return true;

            // An element displayed as its contents is no box at all, and only needs looking through where
            // it holds a block; one that holds nothing but text is written out with the text around it.
            if (display == "contents")
            {
                Push(node);
                try
                {
                    return node.Children.Exists(IsBlock);
                }
                finally
                {
                    Pop();
                }
            }
        }

        if (node.Tag == "a")
            return node.Children.Exists(child => IsBlock(child) || child.Tag == "img");

        return BlockTags.Contains(node.Tag);
    }

    /// <summary>
    /// True for an element that stands in a line of text and yet draws a box of its own. A picture and a
    /// drawing are such elements by nature: they sit among the words and keep a size all the same.
    /// </summary>
    private bool IsInlineBlock(HtmlNode node)
    {
        if (node.IsText)
            return false;

        var declarations = StyleOf(node);
        if (_floats && FloatOf(declarations) != null)
            return false;

        if (declarations.GetValueOrDefault("display") is { } display)
        {
            return display.StartsWith("inline-", StringComparison.OrdinalIgnoreCase) ||
                (node.Tag is "img" or "svg" && !display.StartsWith("block", StringComparison.OrdinalIgnoreCase));
        }

        return node.Tag is "img" or "svg";
    }

    /// <summary>Everything that has a say in how an element is laid out, from the element's own place in the document.</summary>
    private Dictionary<string, string> StyleOf(HtmlNode node) => Declarations(node);

    /// <summary>How an element is displayed, from everything that has a say in it.</summary>
    private string? Display(HtmlNode node) =>
        node.IsText ? null : StyleOf(node).GetValueOrDefault("display");

    /// <summary>A declaration of the style attribute, which is enough to tell how an element is displayed.</summary>
    private static string? Declaration(HtmlNode node, string property) =>
        node.Attribute("style") is { Length: > 0 } inline && StyleSheet.ParseDeclarations(inline).TryGetValue(property, out var value)
            ? value
            : null;

    /// <summary>
    /// Lays out one block and returns the margins that meet whatever comes after it: <paramref name="run"/>
    /// holds those that met before it. An item of a flexible box or a grid lays out what it holds in a
    /// formatting context of its own, keeps its margins to itself, and does not float.
    /// </summary>
    private MarginRun Block(ColumnDescriptor column, HtmlNode node, HtmlStyle parent, MarginRun run, bool item = false)
    {
        // A shape that stands inside a list item is drawn in its first line, and a block has none.
        _pendingMarker = null;
        Push(node);
        try
        {
            var declarations = Declarations(node);
            var style = Inherit(parent, declarations, node);
            var box = Box(declarations, style, node);
            if (box.Hidden)
                return run;

            box = Placed(box, parent, node, declarations);
            if (Legend(column, node, style, box, declarations))
                return run;

            // A list inside a list item is part of that item, not a block of its own with space around it —
            // unless a style sheet gives it a margin, which wins over the browser's own rule as any does.
            if (node.Tag is "ul" or "ol" && _path.Exists(ancestor => ancestor.Tag == "li"))
            {
                box = box with
                {
                    Margin = box.Margin with
                    {
                        Top = HtmlDefaults.DefaultMargin(node.Tag, declarations, "margin-top") ? 0 : box.Margin.Top,
                        Bottom = HtmlDefaults.DefaultMargin(node.Tag, declarations, "margin-bottom") ? 0 : box.Margin.Bottom,
                    },
                };
            }

            if (!item)
                box = PlacedByDirection(box, declarations, node, parent);

            if (OutOfFlow(column, node, style, box, declarations))
                return run;

            // An element placed against its container is taken out of the flow: it leaves no space where
            // it was written, and is drawn over the box it belongs to.
            if (box.Absolute && _anchors.Count > 0)
            {
                var anchored = Anchored(box, parent);
                _anchors[^1].Children.Add(anchored);
                Fill(anchored, node, style, box, declarations, root: true);
                return run;
            }

            // A float takes no part in the margins around it: the block after it meets the margin of the
            // block before it, as though the float were not there.
            if (_floats && box.Float != null && !item)
            {
                FloatBlock(column.Item(), node, style, box, declarations);
                return run;
            }

            // In columns, a column break is what a page break is outside them.
            if (box.ColumnBreakBefore && _columnDepth > 0 && !box.BreakBefore)
                column.Item().PageBreak();

            var slot = BeginBlock(column, declarations);

            // A break that has come between this block and the one above leaves the margins above it on the
            // page or the column before, and keeps this block's own, as a browser keeps it after a break
            // that was asked for.
            var forced = AtBreak || (box.ColumnBreakBefore && _columnDepth > 0);
            var after = Fill(slot, node, style, box, declarations, inFlow: !item, root: item, forced: forced, run: run);
            EndBlock(column, declarations);

            return after;
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>
    /// <see cref="Fill"/> on a stack of its own. Kept apart from it, so that what the work takes along is only
    /// gathered up where the stack runs low, not on every call.
    /// </summary>
    private MarginRun FillOnFreshStack(IContainer slot, HtmlNode node, HtmlStyle style, HtmlBox box, Dictionary<string, string> declarations,
        bool inFlow, bool root, bool forced, MarginRun run) =>
        FreshStack.Run(() => Fill(slot, node, style, box, declarations, inFlow, root, forced, run));

    /// <summary>
    /// Draws the box of an element into the place it was given and lays out what it holds. An element that
    /// others are placed against becomes the box they are placed against while its own content is read.
    /// </summary>
    /// <remarks>
    /// A block in the flow (<paramref name="inFlow"/>) may have to go below the floats before it, or keep
    /// clear of them where it lays out its content on its own; a box that is itself the root of such a
    /// context (<paramref name="root"/>) holds the floats written inside it. A block that follows a break
    /// that was asked for (<paramref name="forced"/>) keeps its margin at the top of the column. The margins of
    /// a block in the flow collapse with those of <paramref name="run"/>, which met before it, and the
    /// margins that meet what comes after it are returned.
    /// </remarks>
    private MarginRun Fill(
        IContainer slot,
        HtmlNode node,
        HtmlStyle style,
        HtmlBox box,
        Dictionary<string, string> declarations,
        bool inFlow = false,
        bool root = false,
        bool forced = false,
        MarginRun run = default)
    {
        // Each box of markup nests the boxes inside it a little deeper into the stack.
        if (FreshStack.Needed)
            return FillOnFreshStack(slot, node, style, box, declarations, inFlow, root, forced, run);

        box = Contained(box);
        var marks = MarkStart();
        var anchor = box.Positioned ? new AnchoredElement() : null;

        // A box placed against its container or the page is painted in the layer its z-index names.
        if (slot is AnchoredChild placed)
            placed.Layer = ZIndex(declarations.GetValueOrDefault("z-index"));
        var frame = node.Tag == "table" ? TableFrame(node, box, declarations, style.FontSize) : box;

        // A block that its margins push to one side, or centre, with only a largest width is as wide as its
        // line allows up to that width, as any block is, and not as narrow as what it holds.
        if (inFlow && frame is { Align: not null, Width: null, Fit: null, MaxWidth: not null } && node.Tag != "table")
            frame = frame with { Width = new CssLength(0, 100) };
        var clear = inFlow ? Clearance(box.Clear) : null;
        var beside = _floats && inFlow && box.Root ? new BesideFloatsElement { Order = ++_order, FixedWidth = box.Width != null } : null;

        var flows = inFlow && !root;
        var (margins, inner, opens, stacks) = flows ? OpenMargins(node, frame, declarations, run, forced) : default;
        var fieldset = Fieldset(node, frame);
        var container = Decorate(slot, frame, anchor, clear, beside, cut: _columnDepth > 0 && !forced, margins: margins, fieldset: fieldset);

        // An element with an id is where a link to "#id" jumps to.
        if (node.Attribute("id") is { Length: > 0 } id)
            container = container.Section(id);

        container = Listed(container, node, style);

        if (anchor != null)
            _anchors.Add(anchor);

        var area = root || box.Root ? OpenArea(ref container) : null;
        _inherited = stacks ? (node, inner) : null;
        var definite = _definite;
        _definite = box.Height != null;
        var turns = _turns;
        var legends = _legends;
        _legends = fieldset != null ? (node, fieldset) : null;
        try
        {
            Content(container, node, style, box, declarations);
        }
        finally
        {
            _legends = legends;
            CloseArea(area);
            _definite = definite;
            if (anchor != null)
                _anchors.RemoveAt(_anchors.Count - 1);
        }

        if (_turns != turns && (box.KeepTogether || declarations.GetValueOrDefault("break-inside") == "avoid-page"))
            Unavoid(slot);

        Mark(slot, node, declarations, marks);
        return margins != null ? CloseMargins(node, frame, declarations, margins, run, inner, stacks) : default;
    }

    /// <summary>The fieldset being composed whose legend is still to come, and the element that sets the legend into its border.</summary>
    private (HtmlNode Node, FieldsetElement Element)? _legends;

    /// <summary>The element that sets the legend of a fieldset into its top border, for a fieldset with a legend.</summary>
    private static FieldsetElement? Fieldset(HtmlNode node, in HtmlBox box) =>
        node.Tag == "fieldset" && node.Children.Exists(child => child.Tag == "legend")
            ? new FieldsetElement
            {
                BorderTop = box.Border.Top,
                InsetLeft = box.Border.Left + box.Padding.Left,
                InsetRight = box.Border.Right + box.Padding.Right,
            }
            : null;

    /// <summary>
    /// Lays out the first legend of a fieldset apart from what the fieldset holds, to be set into its border,
    /// and leaves in its place the room it reaches down into the box. Returns false for any other element.
    /// </summary>
    private bool Legend(ColumnDescriptor column, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        if (node.Tag != "legend" || _legends is not { } legends || node.Parent != legends.Node || box.Float != null || box.Absolute)
            return false;

        _legends = null;
        var slot = new Slot();
        Fill(slot, node, style, box with { Margin = default }, declarations, root: true);
        legends.Element.Legend = slot;
        column.Item().Assign(legends.Element.Space);
        return true;
    }

    /// <summary>
    /// Lets a box that asked not to be broken be broken where a break was asked for inside it, which wins
    /// in CSS: kept whole, it would be moved to a page of its own and broken there all the same. The box's
    /// own decorations come before what it holds, so the first box kept whole below its slot is its own.
    /// </summary>
    private static void Unavoid(IContainer slot)
    {
        for (var element = slot as ContainerElement; element != null; element = element.Child as ContainerElement)
        {
            if (element is ShowEntireElement { Avoid: true } kept)
            {
                kept.Forced = true;
                return;
            }
        }
    }

    /// <summary>
    /// What the element holds, once the box around it has been drawn. How the children are laid out is the
    /// element's own business: most stack, a flexible box lines them up, a grid puts them in tracks.
    /// </summary>
    private void Content(IContainer container, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        var display = declarations.GetValueOrDefault("display");
        if (display is "flex" or "inline-flex")
        {
            Flex(container, node, style, declarations, box);
            return;
        }

        if (display is "grid" or "inline-grid")
        {
            Grid(container, node, style, declarations, box);
            return;
        }

        if (IsMultiColumn(declarations))
        {
            Columns(container, node, style, box, declarations);
            return;
        }

        Inside(container, node, style, box, declarations);
    }

    /// <summary>What an element that neither lines up nor sets out its children in columns holds.</summary>
    private void Inside(IContainer container, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        if (Counter(node) is { } total && !node.Children.Exists(HasText))
        {
            container.Text(text => new InlineWriter(text, _pieces).Counter(total, style));
            return;
        }

        switch (node.Tag)
        {
            case "table":
                Table(container, node, style, box, declarations);
                break;

            case "img":
                Picture(container, node, style);
                break;

            case "svg" when node.Raw is { Length: > 0 } markup:
                Drawing(container, markup, style, declarations);
                break;

            // A rule is the border a browser gives it. One whose style sheet says what its border is — none at
            // all, or a line the box already paints around its empty content — draws no line of its own,
            // which would show over its background or make its border twice as thick.
            case "hr" when box.Border.Left > 0 || box.Border.Top > 0 || box.Border.Right > 0 || box.Border.Bottom > 0 || StatesBorder(declarations):
                break;

            case "hr":
                container.LineHorizontal(box.Border.Top > 0 ? box.Border.Top : 0.75f).LineColor(box.BorderColor);
                break;

            case "pre" when !node.Children.Exists(IsBlock):
                // The line break that follows the opening tag is part of the markup, not of the text.
                Paragraph(container, node.Children, style, 0, preformatted: true);
                break;

            case "a" when Link(node) is { } link:
                var linked = link.Section != null ? container.SectionLink(link.Section) : container.Hyperlink(link.Uri!);
                style.LinkUri = null;
                style.LinkSection = null;
                Blocks(linked, node, style);
                break;

            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6" when !node.Children.Exists(IsBlock):
                Paragraph(container, node.Children, style, node.Tag[1] - '0');
                break;

            default:
                Blocks(container, node, style);
                break;
        }
    }

    /// <summary>Whether a style sheet says anything about the lines of a border: its width, style or colour, on any side.</summary>
    private static bool StatesBorder(Dictionary<string, string> declarations)
    {
        foreach (var property in declarations.Keys)
        {
            if (property.StartsWith("border", StringComparison.Ordinal) &&
                !property.EndsWith("radius", StringComparison.Ordinal) &&
                property is not ("border-collapse" or "border-spacing") &&
                !property.StartsWith("border-image", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The whole number a <c>z-index</c> names, or 0 for <c>auto</c> and anything that is not one.</summary>
    private static int ZIndex(string? text) =>
        text != null && int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var layer) ? layer : 0;

    /// <summary>
    /// Wraps the content in what the box around it says: margins, a background, borders, padding. Inside its
    /// margins a box goes below the floats it is to clear, and keeps beside the floats it is not to flow
    /// around; in columns, its margins are cut off where a column ends (<paramref name="cut"/>).
    /// </summary>
    private static IContainer Decorate(
        IContainer container,
        in HtmlBox box,
        AnchoredElement? anchor = null,
        ClearanceElement? clear = null,
        BesideFloatsElement? beside = null,
        bool cut = false,
        PaddingElement? margins = null,
        FieldsetElement? fieldset = null)
    {
        // The margins of a block in the flow are given, worked out with those they collapse with.
        if (margins != null)
        {
            container = container.Assign(margins);
        }
        else if (box.Margin.Any)
        {
            container = container
                .Padding(box.Margin.Left, box.Margin.Top, box.Margin.Right, box.Margin.Bottom)
                .PadAtTheEnds();

            if (cut)
                container = container.CutAtBreaks();
        }

        if (clear != null)
            container = container.Assign(clear);

        if (beside != null)
            container = container.Assign(beside);

        // Where the box stands in the space it was given is settled before how wide it is, so that a box
        // narrower than that space can be centred in it.
        container = box.Align switch
        {
            HorizontalAlignment.Center => container.AlignCenter(),
            HorizontalAlignment.Right => container.AlignRight(),
            _ => container,
        };

        container = Sizing(container, box, out var sizing);

        // A box that asks not to be broken is broken all the same where it is taller than a page, as Chrome breaks it.
        if (box.KeepTogether)
            container = container.Assign(new ShowEntireElement { Avoid = true });

        // A fieldset sets its legend into its top border, outside the box it paints.
        if (fieldset != null)
            container = container.Assign(fieldset);

        container = Paint(container, box, sizing);

        // What is placed against this box is placed against the inside of its border, padding included,
        // which is the box CSS measures such offsets from.
        if (anchor != null)
        {
            (anchor.BorderLeft, anchor.BorderTop, anchor.BorderRight, anchor.BorderBottom) = (box.Border.Left, box.Border.Top, box.Border.Right, box.Border.Bottom);
            container = container.Assign(anchor);
        }

        // A border stands between the box and what it holds, so it takes room of its own; the padding
        // stands inside it. The two are one inset, which is why they are added together.
        var inset = new Edges(
            box.Border.Left + box.Padding.Left,
            box.Border.Top + box.Padding.Top,
            box.Border.Right + box.Padding.Right,
            box.Border.Bottom + box.Padding.Bottom);

        // Given an element of its own, the inset is never merged into the padding of the margins, which is cut
        // off at a break where the inset is not.
        if (inset.Any)
            container = container.Assign(new PaddingElement { Left = inset.Left, Top = inset.Top, Right = inset.Right, Bottom = inset.Bottom, AtTheEnds = true, KeepsRoom = true });

        // What does not fit in a box given a height overflows it, as it does in a browser, rather than
        // being moved to a page where the box would not hold it either.
        if (sizing != null && box.Height != null)
            container = container.Assign(new OverflowElement(sizing));

        return container;
    }

    /// <summary>
    /// How the box is drawn, around the room it takes: through its transform, with its opacity and blend
    /// mode, or not at all where it is not to be seen, and then the box itself — shadows, backgrounds,
    /// border and outline. None of it changes where anything is laid out, as none of it does in CSS.
    /// </summary>
    private static IContainer Paint(IContainer container, in HtmlBox box, ConstrainedElement? sizing)
    {
        if (box.Transform is { } transform)
            container = container.Assign(new TransformElement(transform.Resolve));

        if (box.Invisible)
            container = container.Assign(new InvisibleElement());

        if (box.Opacity < 1 || box.Blend != null)
            container = container.Assign(new LayerElement(box.Opacity, box.Blend));

        if (box.Paint is { } paint)
            container = container.Assign(new BoxDecorationElement(paint) { Sizing = sizing });

        return container;
    }

    /// <summary>
    /// What the element says about its own size. A width stands for both a smallest and a largest size, and
    /// is itself held inside <c>max-width</c> where there is one, as CSS resolves the three against each other.
    /// </summary>
    private static IContainer Sizing(IContainer container, in HtmlBox box, out ConstrainedElement? element)
    {
        element = null;
        if (box.Width == null && box.Height == null && box.MinWidth == null && box.MaxWidth == null &&
            box.MinHeight == null && box.MaxHeight == null && box.Aspect == null)
        {
            return box.Fit is { } only ? container.Assign(new FitElement(only)) : container;
        }

        element = container.Constrain(box.Width, box.MinWidth, box.MaxWidth, box.Height, box.MinHeight, box.MaxHeight);
        element.Aspect = box.Aspect;

        // A percentage of a height is a share of the box the element stands in, where that box has a
        // height; one placed against its container is measured against that container instead.
        element.OfContaining = !box.Absolute;
        element.Inset = box.Padding.Top + box.Padding.Bottom + box.Border.Top + box.Border.Bottom;

        // A box of markup that is taller than the page has left carries on over the next one, as a
        // browser lays it out, rather than leaving the rest of the page empty.
        element.Splits = true;
        return box.Fit is { } fit ? element.Assign(new FitElement(fit)) : element;
    }

    // ---- text ----

    /// <summary>
    /// A run of text between two blocks, laid out as a paragraph. The boxes that stand among its words — a
    /// picture, an inline-block — are laid out on their own and stand in its lines as words do.
    /// </summary>
    private void Line(IContainer container, List<HtmlNode> nodes, HtmlStyle style) =>
        Paragraph(container, nodes, style, heading: 0);

    private void Paragraph(IContainer container, List<HtmlNode> nodes, HtmlStyle style, int heading, bool preformatted = false)
    {
        var marker = _pendingMarker;
        _pendingMarker = null;
        container.Text(text =>
        {
            marker?.Inside = text.Element;

            // The paragraph reads the way its block does, whatever its first letter is, and starts and ends
            // on the sides that direction gives it.
            var direction = ParagraphDirection(style);
            text.Direction(direction);
            if (Resolved(style.Align, style.AlignLogical, direction) is { } alignment)
            {
                _ = alignment switch
                {
                    TextAlignment.Center => text.AlignCenter(),
                    TextAlignment.Right => text.AlignRight(),
                    TextAlignment.Justify => text.Justify(),
                    _ => text.AlignLeft(),
                };
            }

            if (heading > 0)
                text.Heading(heading);

            // Every line is as tall as a line of the block's own text, as a browser's lines are; the first
            // line of the block is indented, and only that one, not one that follows a box in the line.
            var paragraphStyle = style.ToTextStyle();
            text.Paragraph(paragraphStyle, style.Indent, Resolved(style.AlignLast, style.AlignLastLogical, direction), style.Ellipsis);
            text.KeepLines(style.Orphans, style.Widows);

            var writer = new InlineWriter(text, _pieces) { SkipLeadingNewline = preformatted };
            writer.Styled(style, paragraphStyle);
            var overridden = BlockOverride(style);
            if (overridden is { } opening)
                writer.OpenMarks(opening.Open);

            foreach (var node in nodes)
                Inline(node, style, writer);

            if (overridden is { } closing)
                writer.CloseMarks(closing.Close, style);

            writer.Finish(style);

            // The text flows around the floats written before its end, its own among them.
            if (_floats)
                text.Element.FloatOrder = ++_order;
        });
    }

    private void Inline(HtmlNode node, HtmlStyle parent, InlineWriter writer)
    {
        if (node.IsText)
        {
            writer.Write(node.Text, parent);
            return;
        }

        if (node.Tag is "script" or "style" or "head" or "title")
            return;

        Push(node);
        try
        {
            var declarations = Declarations(node);
            var style = Inherit(parent, declarations, node);
            if (declarations.TryGetValue("display", out var display) && display == "none")
                return;

            InlineStrings(node, declarations);

            // A float written among the words is put in its place when its line is reached, and the lines
            // flow around it from there.
            if (_floats && _floatless == 0 && node.Tag != "br" && FloatOf(declarations) != null)
            {
                var box = Box(declarations, style, node);
                if (box.Hidden)
                    return;

                var element = NewFloat(box);
                element.Whole = node.Tag is "img" or "svg";
                Fill(element, node, style, box with { Align = null, Clear = ClearSides.None }, declarations, root: true);
                writer.Float(element);
                return;
            }

            switch (node.Tag)
            {
                case "br":
                    writer.Break();
                    return;

                case "wbr":
                    writer.Write("\u200B", style);
                    return;

                default:
                    break;
            }

            // A box that stands in the line as a word does — an inline-block, a picture — is laid out on its
            // own and put in its place in the line, lined up as its vertical-align says.
            if (IsInlineBlock(node))
            {
                Atom(node, style, parent, declarations, writer);
                return;
            }

            // A picture that cannot stand in a line of text leaves the words that stand for it.
            if (node.Tag == "img")
            {
                if (node.Attribute("alt") is { Length: > 0 } alt)
                    writer.Write(alt, style);

                return;
            }

            // The box of an inline element is drawn around its text, line by line.
            VerticalAlign(style, parent, declarations);
            var inline = InlineBoxOf(declarations, style, node);
            if (inline != null)
                writer.Open(inline);

            InlineContent(node, style, parent, writer);
            if (inline != null)
                writer.Close(inline);
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>
    /// The text inside an inline element, set apart from the text around it where its <c>unicode-bidi</c>
    /// says so — as an isolate where it has a <c>dir</c> of its own — so that it reads in its own direction.
    /// </summary>
    private void Children(HtmlNode node, HtmlStyle style, InlineWriter writer)
    {
        var isolation = Isolation(style);
        if (isolation is { } opening)
            writer.OpenMarks(opening.Open);

        foreach (var child in node.Children)
            Inline(child, style, writer);

        if (isolation is { } closing)
            writer.CloseMarks(closing.Close, style);
    }

    /// <summary>What an inline element holds: its text and the elements inside it, or the number of a page.</summary>
    private void InlineContent(HtmlNode node, HtmlStyle style, HtmlStyle parent, InlineWriter writer)
    {
        if (Counter(node) is { } total && !node.Children.Exists(HasText))
        {
            writer.Counter(total, style);
            return;
        }

        switch (node.Tag)
        {
            case "a" when Link(node) is { } link:
                style.LinkUri = link.Uri;
                style.LinkSection = link.Section;
                break;

            case "q":
                // A quotation is set in the quotation marks of its language, the inner ones inside another.
                style.QuoteDepth = parent.QuoteDepth + 1;
                writer.Write(Quote(style, parent, open: true), style);
                Children(node, style, writer);
                writer.Write(Quote(style, parent, open: false), style);
                return;

            default:
                break;
        }

        Children(node, style, writer);
    }

    /// <summary>
    /// Lays out a box that stands in a line of text as a word does: as wide as what it holds, within the
    /// width of the line, unless it says how wide it is, and in a formatting context of its own.
    /// </summary>
    private void Atom(HtmlNode node, HtmlStyle style, HtmlStyle parent, Dictionary<string, string> declarations, InlineWriter writer)
    {
        var box = Box(declarations, style, node);
        if (box.Hidden)
            return;

        // A picture wider than the line is shrunk to it, as Papira has always printed one: a page cannot be
        // scrolled to see the rest.
        if (node.Tag is "img" or "svg" && box.MaxWidth == null)
            box = box with { MaxWidth = new CssLength(0, Percent: 100) };

        var (anchor, raise) = BoxAlign(declarations, style, parent);
        ContainerElement holder = box.Width == null && box.Fit == null ? new FitElement(ContentSizing.FitContent) : new Slot();
        Fill(holder, node, style, box with { Align = null, Clear = ClearSides.None, Float = null }, declarations, root: true);
        writer.Atom(holder, parent, anchor, raise, AtomBaselineOf(node, declarations));
    }

    /// <summary>
    /// An inline-block lines up on its last line, unless it hides what overflows it, when it sits on its
    /// bottom edge; a flex box, a grid and a table line up on their first, and a picture on its bottom.
    /// </summary>
    private static AtomBaseline AtomBaselineOf(HtmlNode node, Dictionary<string, string> declarations)
    {
        var display = declarations.GetValueOrDefault("display");
        if (display == null || node.Tag is "img" or "svg")
            return node.Tag is "img" or "svg" ? AtomBaseline.Bottom : AtomBaseline.Last;

        if (!display.Trim().Equals("inline-block", StringComparison.OrdinalIgnoreCase))
            return AtomBaseline.First;

        var overflow = declarations.GetValueOrDefault("overflow")?.Trim();
        return overflow is null or "visible" or "clip" ? AtomBaseline.Last : AtomBaseline.Bottom;
    }

    /// <summary>The properties that give an inline element a box of its own to draw or to take room with.</summary>
    private static bool StatesInlineBox(Dictionary<string, string> declarations)
    {
        foreach (var property in declarations.Keys)
        {
            switch (property[0])
            {
                case 'b' when property.StartsWith("background", StringComparison.Ordinal) ||
                    (property.StartsWith("border", StringComparison.Ordinal) && property is not ("border-collapse" or "border-spacing")) ||
                    property == "box-shadow":
                case 'p' when property.StartsWith("padding", StringComparison.Ordinal):
                case 'm' when property.StartsWith("margin", StringComparison.Ordinal):
                case 'o' when property == "opacity":
                    return true;
                default:
                    break;
            }
        }

        return false;
    }

    /// <summary>
    /// The box an inline element draws around its text — its background, border and padding — and the room
    /// its margins, border and padding take at either end; null where it has none.
    /// </summary>
    private InlineBox? InlineBoxOf(Dictionary<string, string> declarations, HtmlStyle style, HtmlNode node)
    {
        if (!StatesInlineBox(declarations))
            return null;

        var box = Box(declarations, style, node);
        var paint = box.Invisible ? null : box.Paint;
        if (paint == null && box.Margin.Left == 0 && box.Margin.Right == 0 && !box.Padding.Any && !box.Border.Any && box.Opacity >= 1)
            return null;

        var decorationBreak = declarations.GetValueOrDefault("box-decoration-break") ?? declarations.GetValueOrDefault("-webkit-box-decoration-break");
        return new InlineBox
        {
            Style = style.ToTextStyle(),
            Paint = paint,
            MarginLeft = box.Margin.Left,
            MarginRight = box.Margin.Right,
            BorderLeft = box.Border.Left,
            BorderTop = box.Border.Top,
            BorderRight = box.Border.Right,
            BorderBottom = box.Border.Bottom,
            PaddingLeft = Math.Max(0, box.Padding.Left),
            PaddingTop = Math.Max(0, box.Padding.Top),
            PaddingRight = Math.Max(0, box.Padding.Right),
            PaddingBottom = Math.Max(0, box.Padding.Bottom),
            Clone = decorationBreak?.Trim().Equals("clone", StringComparison.OrdinalIgnoreCase) == true,
            RightToLeft = style.RightToLeft,
            Opacity = float.IsFinite(box.Opacity) ? Math.Clamp(box.Opacity, 0, 1) : 1,
        };
    }

    /// <summary>Where a link leads: a named section of the document, or an address.</summary>
    private static (string? Uri, string? Section)? Link(HtmlNode node)
    {
        var href = node.Attribute("href");
        if (string.IsNullOrWhiteSpace(href))
            return null;

        href = href.Trim();
        return href.StartsWith('#') && href.Length > 1 ? (null, href[1..]) : (href, null);
    }

    /// <summary>
    /// Writes the text of a paragraph, collapsing runs of spaces and line breaks into single spaces the
    /// way a browser does, so that markup indented for reading does not come out full of gaps — unless
    /// <c>white-space</c> says to keep them.
    /// </summary>
    private sealed class InlineWriter(TextDescriptor text, StringBuilder builder)
    {
        private readonly StringBuilder _builder = builder;
        private HtmlStyle? _spaceStyle;
        private bool _pendingSpace;

        /// <summary>The inline box the text written now stands in, and the one the space waiting to be written was written in.</summary>
        private InlineBox? _box, _spaceBox;

        /// <summary>
        /// The boxes closed after a space that is still waiting: the space is theirs, and is drawn inside them
        /// where something follows it in the line, so their ends wait for it.
        /// </summary>
        private readonly List<InlineBox> _closing = [];

        /// <summary>
        /// A line break waits until something follows it: a browser draws no empty line for the break a
        /// block ends with, but does for one between two breaks.
        /// </summary>
        private bool _pendingBreak;

        /// <summary>Whether anything has been written yet; a space before the first word is not drawn.</summary>
        private bool _any;

        /// <summary>
        /// Whether the last thing written was a space that runs together with the next, with nothing but
        /// edges of boxes since: a space after it is dropped, as a browser drops it across an empty span.
        /// </summary>
        private bool _afterSpace;

        /// <summary>Whether any text has been written, which a line break alone is not.</summary>
        private bool _content;

        /// <summary>Whether the line break the text starts with is dropped, as it is right after &lt;pre&gt;.</summary>
        public bool SkipLeadingNewline { get; set; }

        /// <summary>
        /// The style text was last written in, and the text style made of it. The pieces of a paragraph are
        /// mostly in one style, the paragraph's own above all, whose text style is then made once rather than
        /// for every piece. The style of an element is settled before any of its text is written.
        /// </summary>
        private HtmlStyle? _styled;
        private TextStyle? _textStyle;

        /// <summary>Says that <paramref name="textStyle"/> is what <paramref name="style"/> makes, as the paragraph has made it already.</summary>
        public void Styled(HtmlStyle style, TextStyle textStyle) => (_styled, _textStyle) = (style, textStyle);

        private TextStyle TextStyleOf(HtmlStyle style)
        {
            if (!ReferenceEquals(style, _styled) || _textStyle == null)
                (_styled, _textStyle) = (style, style.ToTextStyle());

            return _textStyle;
        }

        public void Write(string raw, HtmlStyle style)
        {
            raw = Transform(raw, style);

            // Where hyphens are not wanted, the places the markup marks for them are not places to break.
            if (style.NoHyphens && raw.Contains('\u00AD', StringComparison.Ordinal))
                raw = raw.Replace("\u00AD", "", StringComparison.Ordinal);

            switch (style.WhiteSpace)
            {
                case WhiteSpace.Pre or WhiteSpace.PreWrap or WhiteSpace.BreakSpaces:
                    WriteKept(raw, style);
                    return;

                case WhiteSpace.PreLine:
                    // The spaces run together, but every line break is kept.
                    var lines = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
                    for (var i = 0; i < lines.Length; i++)
                    {
                        if (i > 0)
                            Break();

                        WriteCollapsed(lines[i], style);
                    }

                    return;

                default:
                    WriteCollapsed(raw, style);
                    return;
            }
        }

        private void WriteCollapsed(string raw, HtmlStyle style)
        {
            _builder.Clear();
            foreach (var ch in raw)
            {
                // Runs of spaces, tabs and line breaks all stand for a single space, as they do in a
                // browser; markup indented for reading must not come out full of gaps.
                if (ch is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    if (_afterSpace && _builder.Length == 0)
                        continue;

                    // The space belongs to the text it was written in, which is what it is drawn with — and
                    // where the boxes it was written in have closed since, it is the first space that stays.
                    if (!_pendingSpace || _closing.Count == 0)
                        (_spaceStyle, _spaceBox) = (style, _box);

                    _pendingSpace = _any || _builder.Length > 0;
                    continue;
                }

                if (_pendingSpace)
                {
                    if (_builder.Length > 0)
                    {
                        _pendingSpace = false;
                        _builder.Append(' ');
                    }
                    else
                    {
                        // A space between two spans keeps the style of the text it was written in:
                        // drawn as part of a link it would be underlined and clickable, which the
                        // markup does not say.
                        FlushPending();
                    }
                }
                else if (_closing.Count > 0)
                {
                    FlushPending();
                }

                _builder.Append(ch);
            }

            // Text that had no spaces to run together, as most text has, is written as it came rather than copied.
            if (_builder.Length == raw.Length && raw.AsSpan().IndexOfAny('\t', '\n', '\r') < 0 && !raw.Contains('\f'))
                Add(raw, style, _box);
            else if (_builder.Length > 0)
                Add(_builder.ToString(), style, _box);
        }

        /// <summary>
        /// Text whose spaces, tabs and line breaks are kept as they are written. A tab reaches to the next
        /// tab stop, which is as many spaces apart as <c>tab-size</c> states; the text sets those stops.
        /// </summary>
        private void WriteKept(string raw, HtmlStyle style)
        {
            FlushPending();
            raw = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (SkipLeadingNewline)
            {
                SkipLeadingNewline = false;
                if (raw.StartsWith('\n'))
                    raw = raw[1..];
            }

            _builder.Clear();
            foreach (var ch in raw)
            {
                if (ch == '\n')
                {
                    Flush();
                    Break();
                    continue;
                }

                _builder.Append(ch);
            }

            Flush();

            void Flush()
            {
                if (_builder.Length > 0)
                    Add(_builder.ToString(), style, _box);

                _builder.Clear();
            }
        }

        /// <summary>
        /// Writes the space waiting to be written, now that something follows it in the line, and then the
        /// ends of the boxes that closed after it.
        /// </summary>
        private void FlushPending()
        {
            if (_pendingSpace)
            {
                _pendingSpace = false;
                Add(" ", _spaceStyle!, _spaceBox);
                _afterSpace = true;
            }

            CloseWaiting();
        }

        /// <summary>Writes the ends of the boxes that closed after a space, which is now drawn or dropped.</summary>
        private void CloseWaiting()
        {
            foreach (var box in _closing)
                Edge(box, InlineEdge.End);

            _closing.Clear();
        }

        /// <summary>Opens an inline box: what is written until it closes stands in it.</summary>
        public void Open(InlineBox box)
        {
            // A space written before the box is drawn before it.
            FlushPending();
            FlushBreak();
            box.Parent = _box;
            _box = box;
            Edge(box, InlineEdge.Start);
        }

        /// <summary>Closes the inline box opened last.</summary>
        public void Close(InlineBox box)
        {
            _box = box.Parent;

            // A space written last inside the box is the box's own where something follows it in the line,
            // and is dropped with the rest at the end of the line, so the end of the box waits to see.
            if (_pendingSpace)
                _closing.Add(box);
            else
                Edge(box, InlineEdge.End);
        }

        /// <summary>
        /// Writes an edge of an inline box, where the box takes room at that end: a box with no margin, border
        /// or padding at either end is drawn around its text and needs no edges.
        /// </summary>
        private void Edge(InlineBox box, InlineEdge edge)
        {
            if (box.StartWidth == 0 && box.EndWidth == 0)
                return;

            text.Element.Spans.Add(new TextSpan { Edge = edge, Box = box, Style = box.Style ?? TextStyle.Default });
        }

        /// <summary>Writes a box that stands in the line as a word does, lined up in it as it asks.</summary>
        public void Atom(Element element, HtmlStyle around, VerticalAnchor anchor, float raise, AtomBaseline baseline)
        {
            FlushPending();
            FlushBreak();
            text.Element.Spans.Add(new TextSpan
            {
                Atom = element,
                AtomAnchor = anchor,
                AtomRaise = raise,
                AtomBaseline = baseline,
                Style = TextStyleOf(around),
                Box = _box,
                Uri = around.LinkUri,
                Section = around.LinkUri == null ? around.LinkSection : null,
            });

            _afterSpace = false;
            _any = true;
            _content = true;
        }

        /// <summary>
        /// The marks that set apart the text of an element that has not begun yet. They wait for its first
        /// letter, so that a space written before the element, which is only written once something follows
        /// it, stays outside it as it does in a browser; an element that holds nothing has no marks at all.
        /// </summary>
        private List<string>? _opening;

        /// <summary>Begins a stretch of text set apart by a mark of the bidirectional algorithm.</summary>
        public void OpenMarks(string marks) => (_opening ??= []).Add(marks);

        /// <summary>Ends the stretch the last <see cref="OpenMarks"/> began.</summary>
        public void CloseMarks(string marks, HtmlStyle style)
        {
            if (_opening is { Count: > 0 })
            {
                _opening.RemoveAt(_opening.Count - 1);
                return;
            }

            text.Span(marks).Style(TextStyleOf(style));
        }

        /// <summary>Writes the marks of the elements whose first letter is about to be written.</summary>
        private void WriteOpening(HtmlStyle style)
        {
            if (_opening is not { Count: > 0 })
                return;

            text.Span(string.Concat(_opening)).Style(TextStyleOf(style));
            _opening.Clear();
        }

        /// <summary>Writes a float at this place in the text.</summary>
        public void Float(FloatElement element)
        {
            FlushBreak();
            text.Float(element);
        }

        /// <summary>Writes the number of the page this text ends up on, or how many pages there are.</summary>
        public void Counter(bool total, HtmlStyle style)
        {
            FlushPending();
            FlushBreak();
            WriteOpening(style);
            var span = total ? text.TotalPages() : text.CurrentPageNumber();
            span.Style(TextStyleOf(style));
            text.Element.Spans[^1].Box = _box;
            _afterSpace = false;
            _any = true;
            _content = true;
        }

        /// <summary>
        /// The text as it is drawn: a style sheet may ask for capital letters where small ones are
        /// written, which is what <c>text-transform</c> says.
        /// </summary>
        private static string Transform(string text, HtmlStyle style)
        {
            var culture = style.Language ?? CultureInfo.InvariantCulture;
            return style.Transform switch
            {
                "uppercase" => text.ToUpper(culture),
                "lowercase" => text.ToLower(culture),
                "capitalize" => Capitalize(text, culture),
                _ => text,
            };
        }

        private static string Capitalize(string text, CultureInfo culture)
        {
            var letters = text.ToCharArray();
            var start = true;
            for (var i = 0; i < letters.Length; i++)
            {
                if (start && char.IsLetter(letters[i]))
                    letters[i] = char.ToUpper(letters[i], culture);

                start = !char.IsLetter(letters[i]) && letters[i] != '\'';
            }

            return new string(letters);
        }

        public void Break()
        {
            // The space before a line break is dropped, and the boxes that waited for it end on this line.
            _pendingSpace = false;
            CloseWaiting();
            FlushBreak();
            _pendingBreak = true;
            _afterSpace = false;
            _any = false;
        }

        /// <summary>Ends the text. A block that holds nothing but a line break is still a line tall.</summary>
        public void Finish(HtmlStyle style)
        {
            _pendingSpace = false;
            CloseWaiting();
            if (_pendingBreak && !_content)
                text.Span(string.Empty).Style(TextStyleOf(style));

            _pendingBreak = false;
        }

        private void FlushBreak()
        {
            if (!_pendingBreak)
                return;

            _pendingBreak = false;
            text.Span("\n");
        }

        private void Add(string value, HtmlStyle style, InlineBox? box)
        {
            FlushBreak();

            // The space before an element's first letter is the text's around it, not the element's.
            if (value != " ")
                WriteOpening(style);

            var span = text.Span(value).Style(TextStyleOf(style));
            if (style.LinkUri != null)
                span.Hyperlink(style.LinkUri);
            else if (style.LinkSection != null)
                span.SectionLink(style.LinkSection);

            if (box != null)
                text.Element.Spans[^1].Box = box;

            _afterSpace = false;
            _any = true;
            _content = true;
        }
    }

    // ---- pictures ----

    private void Picture(IContainer container, HtmlNode node, HtmlStyle style)
    {
        var source = node.Attribute("src");
        if (string.IsNullOrWhiteSpace(source))
            return;

        var declarations = Declarations(node);

        // The width and height attributes belong to the picture itself; what a style sheet says about its
        // size is part of its box and has already been applied around it. A style sheet that names a size
        // at all, even as auto, puts the attribute aside, as it does any presentation of the markup.
        var width = declarations.ContainsKey("width") ? null : HtmlValues.Measure(node.Attribute("width"), style.FontSize);
        var height = declarations.ContainsKey("height") ? null : HtmlValues.Measure(node.Attribute("height"), style.FontSize);
        var hasWidth = width != null || Stated("width");
        var hasHeight = height != null || Stated("height");

        var drawing = options.LoadSvg(source);
        var image = drawing == null ? options.LoadImage(source) : null;

        // A picture that was to be fetched and did not arrive leaves its place empty rather than the
        // document unwritten.
        if (drawing == null && image == null)
            return;

        if (width != null || height != null)
        {
            container = container.Constrain(width: width, height: height);
        }
        else if (!hasWidth && !hasHeight)
        {
            // Told nothing about its size, a picture is drawn at its own, in the pixels it was made of —
            // and shrunk to the page where it is wider than the room it has, as a browser prints it.
            var pixels = drawing is { } vector ? vector.Width : image!.Width;
            container = container.Constrain(maxWidth: CssLength.FromPoints(pixels * 0.75f));
        }

        var fit = declarations.GetValueOrDefault("object-fit");
        var scaling = fit switch
        {
            "contain" or "scale-down" => ImageScaling.FitArea,
            "cover" when hasWidth && hasHeight => ImageScaling.Cover,

            // A picture told how wide and how tall it is fills exactly that box, as a browser draws it.
            _ when hasWidth && hasHeight => ImageScaling.Stretch,
            _ when hasHeight => ImageScaling.FitHeight,
            _ => ImageScaling.FitWidth,
        };

        var alt = node.Attribute("alt");

        // A picture given an empty description says so: it is decoration, and a reader for the blind is
        // meant to pass over it. That is what HTML means by alt="".
        if (alt is { Length: 0 })
            container = container.Decoration();

        if (drawing != null)
        {
            var svg = container.Assign(new SvgElement(drawing));
            svg.Scaling = scaling;
            svg.Alt = alt;
            return;
        }

        var picture = container.Assign(new ImageElement(image!));
        picture.Scaling = scaling;
        picture.Alt = alt;

        bool Stated(string property) => HtmlValues.Measure(declarations.GetValueOrDefault(property), style.FontSize) != null;
    }

    /// <summary>A drawing written out in the markup itself, drawn at the size it states.</summary>
    private static void Drawing(IContainer container, string markup, HtmlStyle style, Dictionary<string, string> declarations)
    {
        SvgImage drawing;
        try
        {
            drawing = SvgImage.FromString(markup);
        }
        catch (InvalidDataException)
        {
            // A drawing Papira cannot read leaves its place empty rather than the document unwritten.
            return;
        }

        // The width and height attributes are the size of the box unless a style sheet says otherwise, and
        // the box is drawn around them already. Told both, the drawing fills the box, its viewBox placed in
        // it as preserveAspectRatio says; told one, the other follows the shape of the drawing.
        var width = HtmlValues.Measure(declarations.GetValueOrDefault("width"), style.FontSize) != null;
        var height = HtmlValues.Measure(declarations.GetValueOrDefault("height"), style.FontSize) != null;

        if (!width && !height)
            container = container.Constrain(maxWidth: CssLength.FromPoints(drawing.Width * 0.75f));

        container.Assign(new SvgElement(drawing)).Scaling = (width, height) switch
        {
            (true, true) => ImageScaling.Stretch,
            (false, true) => ImageScaling.FitHeight,
            _ => ImageScaling.FitWidth,
        };
    }

    // ---- styles ----

    private void Push(HtmlNode node) => _path.Add(node);

    private void Pop() => _path.RemoveAt(_path.Count - 1);

    /// <summary>The attributes older markup carries its presentation in.</summary>
    private static void Presentation(HtmlNode node, Dictionary<string, string> declarations)
    {
        if (node.Attributes == null)
            return;

        foreach (var (name, value) in node.Attributes)
        {
            switch (name)
            {
                case "align" when node.Tag is not ("img" or "table"):
                    declarations["text-align"] = AlignAttribute(node.Tag, value);
                    break;

                // A picture or a table aligned to one side floats to it, which is what the attribute has
                // always meant.
                case "align" when FloatAlign(value) is { } side:
                    declarations["float"] = side;
                    break;
                case "bgcolor":
                    declarations["background-color"] = value;
                    break;
                case "color":
                    declarations["color"] = value;
                    break;
                case "face":
                    declarations["font-family"] = value;
                    break;
                case "width" when node.Tag is not ("img" or "col" or "td" or "th" or "table"):
                    declarations["width"] = value;
                    break;

                // The height of a drawing written in the markup is the height of its box, as its width is.
                case "height" when node.Tag == "svg":
                    declarations["height"] = value;
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>
    /// What the <c>align</c> attribute means. On a &lt;div&gt; and the parts of a table it places the blocks
    /// inside as well as the text, which Chrome writes as the <c>-webkit-</c> alignments; elsewhere it is
    /// the alignment of the text alone. "middle" is an old word for the centre.
    /// </summary>
    private static string AlignAttribute(string tag, string value)
    {
        var word = value.Trim().ToLowerInvariant();
        if (word == "middle")
            word = "center";

        return tag is "div" or "td" or "th" or "tr" or "thead" or "tbody" or "tfoot" && word is "left" or "center" or "right"
            ? "-webkit-" + word
            : word;
    }

    /// <summary>The style an element passes on, which is its parent's with what it declares itself on top.</summary>
    private static HtmlStyle Inherit(HtmlStyle parent, Dictionary<string, string> declarations, HtmlNode? node = null)
    {
        var style = parent.Clone();

        if (node?.Attribute("lang") is { Length: > 0 } language && Culture(language) is { } culture)
            style.Language = culture;

        // An element nothing is declared for, as most cells and rows of a table are, inherits all there is,
        // and starts afresh only what is not inherited: what follows comes to that.
        if (declarations.Count == 0)
        {
            if (node?.Tag == "table" && style.BlockAlign != null)
                (style.Align, style.AlignLogical, style.BlockAlign) = (null, false, null);

            style.Bidi = UnicodeBidi.Normal;
            style.Ellipsis = false;
            return style;
        }

        if (declarations.TryGetValue("font-size", out var size))
            style.FontSize = FontSize(size, parent.FontSize, ref style);

        if (declarations.TryGetValue("font-family", out var family))
        {
            // "initial" goes back to the family the document started from where no other was given.
            if (family == InitialFamily)
                (style.Family, style.Substitutes) = (null, null);
            else if (HtmlValues.Families(family) is { } families)
                (style.Family, style.Substitutes) = (families[0], families.Length > 1 ? families[1..] : null);
        }

        if (declarations.TryGetValue("font-weight", out var weight) && HtmlValues.Weight(weight) is { } parsed)
            style.Weight = parsed;

        if (declarations.TryGetValue("font-style", out var fontStyle))
            style.Italic = Slanted(fontStyle);

        if (declarations.TryGetValue("color", out var color) && HtmlValues.Color(color) is { } parsedColor)
            style.Color = parsedColor;

        if (declarations.TryGetValue("line-height", out var lineHeight))
            LineHeight(lineHeight, style);

        if (declarations.TryGetValue("letter-spacing", out var spacing))
            style.LetterSpacing = spacing.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase) ? 0 : HtmlValues.Length(spacing, style.FontSize) ?? style.LetterSpacing;

        if (declarations.TryGetValue("text-align", out var align) && HtmlValues.Align(align) is { } alignment)
        {
            // A header cell is centred only where the row around it says nothing of its own alignment.
            if (align == "-internal-center" && parent.Align != null)
                (style.Align, style.AlignLogical, style.BlockAlign) = (parent.Align, parent.AlignLogical, parent.BlockAlign);
            else
                (style.Align, style.AlignLogical, style.BlockAlign) = (alignment, IsLogical(align), HtmlValues.BlockAlign(align));
        }

        // A table takes none of the -webkit- alignments from around it: what it holds starts at the start
        // again, as Chrome resets it.
        if (node?.Tag == "table" && style.BlockAlign != null)
            (style.Align, style.AlignLogical, style.BlockAlign) = (null, false, null);

        Directions(style, declarations);

        if (declarations.TryGetValue("text-transform", out var transform))
            style.Transform = transform.ToLowerInvariant();

        // What the text asks the font for may be written out in names or in four-letter tags, and the two
        // add up: a paragraph may ask for figures of equal width and for a stylistic set at the same time.
        // Each property speaks for itself, though: set again inside, or put back by a font shorthand, it
        // replaces what it asked for outside rather than adding to it. font-variant stands for the others
        // of its kind, and puts them back too.
        var features = style.FeatureParts;
        var asks = false;
        if (declarations.TryGetValue("font-variant", out var variants))
            (features, asks) = ((HtmlValues.Variants(variants), null, null, features.Settings), true);

        if (declarations.TryGetValue("font-variant-numeric", out var numeric))
            (features.Numeric, asks) = (HtmlValues.Variants(numeric), true);

        if (declarations.TryGetValue("font-variant-caps", out var caps))
            (features.Caps, asks) = (HtmlValues.Variants(caps), true);

        if (declarations.TryGetValue("font-feature-settings", out var featureSettings))
            (features.Settings, asks) = (featureSettings.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase) ? null : featureSettings, true);

        if (asks)
        {
            style.FeatureParts = features;
            style.Features = Join(Join(features.Variant, features.Numeric), Join(features.Caps, features.Settings));
        }

        // A browser joins the letters the font offers ligatures for unless the text says not to, by name or
        // by turning the font's own feature off.
        if (declarations.TryGetValue("font-variant", out var variant) && HtmlValues.Ligatures(variant) is { } shorthand)
            style.NoLigatures = !shorthand;

        if (declarations.TryGetValue("font-variant-ligatures", out var ligatures) && HtmlValues.Ligatures(ligatures) is { } longhand)
            style.NoLigatures = !longhand;

        if (declarations.TryGetValue("font-feature-settings", out var settings) && HtmlValues.LigatureFeature(settings) is { } feature)
            style.NoLigatures = !feature;

        Text(style, declarations);
        return style;
    }

    private static string? Join(string? first, string? second) =>
        first is not { Length: > 0 } ? second : second is not { Length: > 0 } ? first : first + " " + second;

    /// <summary>
    /// Whether a <c>font-style</c> slants the text: italic, or oblique. Chrome takes the italic face of a family
    /// for an oblique that leans at least as far as an italic does, 14 degrees, which is also how far an
    /// oblique without an angle leans; one that leans less, or back, is set upright.
    /// </summary>
    private static bool Slanted(string fontStyle)
    {
        if (fontStyle is "italic" or "oblique")
            return true;

        if (!fontStyle.StartsWith("oblique ", StringComparison.Ordinal))
            return false;

        var angle = fontStyle.AsSpan(8).Trim();
        if (angle.StartsWith("calc("))
            return true;

        var unit = angle.IndexOfAnyExcept(NumberCharacters);
        if (unit <= 0 || !float.TryParse(angle[..unit], NumberStyles.Float, CultureInfo.InvariantCulture, out var lean))
            return false;

        var degrees = angle[unit..] switch
        {
            "deg" => lean,
            "grad" => lean * 0.9f,
            "rad" => lean * 180 / MathF.PI,
            "turn" => lean * 360,
            _ => 0,
        };

        return degrees >= ItalicAngle;
    }

    /// <summary>How far an italic leans, in degrees, as Chrome reckons it when it matches an oblique to a face.</summary>
    private const float ItalicAngle = 14;

    private static readonly System.Buffers.SearchValues<char> NumberCharacters = System.Buffers.SearchValues.Create("+-.0123456789");

    /// <summary>The language a <c>lang</c> names, or null where it names none Papira knows.</summary>
    private static CultureInfo? Culture(string language)
    {
        try
        {
            return CultureInfo.GetCultureInfo(language.Trim());
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static float FontSize(string text, float parent, ref HtmlStyle style)
    {
        style.FontSizeSet = true;
        var size = Named(text, parent);

        // A negative size is not a size, and a browser ignores it. A size of nothing, which markup uses to
        // hide the space between inline blocks, draws text too small to see rather than stopping the document.
        if (!float.IsFinite(size) || size < 0)
            return parent;

        return Math.Max(size, MinimumFontSize);
    }

    /// <summary>The smallest size text is drawn at: small enough to take no room a reader could see.</summary>
    private const float MinimumFontSize = 0.01f;

    /// <summary>
    /// A size in points. The keywords are the sizes Chrome gives them where text is 16 pixels to start with:
    /// 9, 10, 13, 16, 18, 24, 32 and 48 pixels.
    /// </summary>
    private static float Named(string text, float parent)
    {
        return text.ToLowerInvariant() switch
        {
            "xx-small" => 6.75f,
            "x-small" => 7.5f,
            "small" => 9.75f,
            "medium" => 12,
            "large" => 13.5f,
            "x-large" => 18,
            "xx-large" => 24,
            "xxx-large" => 36,
            "smaller" => parent / 1.2f,
            "larger" => parent * 1.2f,
            _ => HtmlValues.Length(text, parent, parent) ?? parent,
        };
    }

    /// <summary>
    /// A line height. A bare number is a factor of the font size and is inherited as one, so that text of
    /// another size inside keeps the proportion; a length or a percentage is worked out here and inherited
    /// as the length it comes to, as CSS says.
    /// </summary>
    private static void LineHeight(string text, HtmlStyle style)
    {
        text = text.Trim();
        if (text.Equals("normal", StringComparison.OrdinalIgnoreCase))
        {
            (style.LineHeight, style.LineHeightPoints) = (null, null);
            return;
        }

        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor))
        {
            if (factor >= 0 && float.IsFinite(factor))
                (style.LineHeight, style.LineHeightPoints) = (factor, null);

            return;
        }

        if (HtmlValues.Length(text, style.FontSize, style.FontSize) is { } length && length >= 0 && float.IsFinite(length))
            (style.LineHeight, style.LineHeightPoints) = (null, length);
    }

    /// <summary>What the element draws around its content.</summary>
    private HtmlBox Box(Dictionary<string, string> declarations, HtmlStyle style, HtmlNode node)
    {
        // An element nothing is declared for, as most cells and rows of a table are, has a box that adds
        // nothing around its content: what follows comes to that, without reading a property of it.
        if (declarations.Count == 0)
        {
            return new HtmlBox
            {
                BorderColor = Colors.Grey.Medium,
                Opacity = 1,
                Hidden = node.Attributes?.ContainsKey("hidden") == true,
                Root = RootOf(declarations, node),
            };
        }

        var size = style.FontSize;
        var margin = Sides(declarations, "margin", size);
        var padding = Sides(declarations, "padding", size);
        var (border, borderColor) = Borders(declarations, size);

        var background = declarations.TryGetValue("background-color", out var color)
            ? HtmlValues.Color(color)
            : declarations.TryGetValue("background", out var shorthand)
                ? HtmlValues.Color(shorthand)
                : null;

        // Which edges a size covers: by default a width is the width of the content, and the padding and
        // the border stand outside it; "border-box" counts them as part of it, as most templates ask.
        var borderBox = declarations.GetValueOrDefault("box-sizing") == "border-box";
        var around = borderBox
            ? (Width: 0f, Height: 0f)
            : (Width: padding.Left + padding.Right + border.Left + border.Right,
                Height: padding.Top + padding.Bottom + border.Top + border.Bottom);

        var width = Measure("width", around.Width);
        var height = Measure("height", around.Height);
        var maxWidth = Measure("max-width", around.Width);
        var fit = Fit(declarations.GetValueOrDefault("width"));
        var ratio = AspectRatio(declarations.GetValueOrDefault("aspect-ratio"));

        // A box with a width and nothing but room on either side stands in the middle of it, which is
        // what "margin: 0 auto" has always meant; with room on its left only, it is pushed to the right.
        // The automatic margins of a float or of a box in a line of text are nothing.
        HorizontalAlignment? align = null;
        if ((width != null || maxWidth != null || fit != null) && FloatOf(declarations) == null &&
            declarations.GetValueOrDefault("display")?.StartsWith("inline", StringComparison.Ordinal) != true)
        {
            (align, margin) = AutoAlign(declarations, margin);
        }

        var position = declarations.GetValueOrDefault("position");
        return new HtmlBox
        {
            Margin = margin,
            Padding = padding,
            Border = border,
            BorderColor = borderColor ?? Colors.Grey.Medium,
            Background = background,
            Paint = HtmlPaint.Box(declarations, style, border, padding, LoadBackground),
            Transform = HtmlPaint.Transform(declarations, size),
            Opacity = HtmlPaint.Opacity(declarations),
            Blend = HtmlPaint.BlendMode(declarations),
            Invisible = HtmlPaint.Invisible(declarations),
            Width = width,
            Height = height,
            MinWidth = Measure("min-width", around.Width),
            MaxWidth = maxWidth,
            MinHeight = Measure("min-height", around.Height),
            MaxHeight = Measure("max-height", around.Height),
            Absolute = position is "absolute" or "fixed",
            Positioned = position is "relative" or "absolute" or "fixed",
            Left = Measure("left", 0),
            Top = Measure("top", 0),
            Right = Measure("right", 0),
            Bottom = Measure("bottom", 0),
            Hidden = declarations.GetValueOrDefault("display") == "none" ||
                node.Attributes?.ContainsKey("hidden") == true,
            BreakBefore = Breaks(declarations, "page-break-before") || Breaks(declarations, "break-before"),
            BreakAfter = Breaks(declarations, "page-break-after") || Breaks(declarations, "break-after"),
            KeepTogether = declarations.GetValueOrDefault("page-break-inside") == "avoid" ||
                declarations.GetValueOrDefault("break-inside") == "avoid",
            Align = align,
            Float = FloatOf(declarations),
            Clear = ClearOf(declarations),
            Root = RootOf(declarations, node),
            ColumnBreakBefore = declarations.GetValueOrDefault("break-before") == "column" ||
                declarations.GetValueOrDefault("-webkit-column-break-before") == "always",
            Fit = fit,
            Aspect = ratio is { } r ? (r, around.Width, around.Height) : null,
        };

        // A size counts the edges around the content where the box model says it does, which is why the
        // padding and the border are added to what the markup states.
        CssLength? Measure(string property, float extra) =>
            HtmlValues.Measure(declarations.GetValueOrDefault(property), size) is { } length
                ? length + new CssLength(extra)
                : null;
    }

    /// <summary>
    /// A block narrower than its line stands where the <c>-webkit-</c> alignment of the text around it puts
    /// it — in the middle of a &lt;center&gt;, at the right of a &lt;td align="right"&gt; — whatever margins it
    /// has, unless they are told to take the room left themselves. A table is as narrow as its columns.
    /// </summary>
    private static HtmlBox Placed(in HtmlBox box, HtmlStyle parent, HtmlNode node, Dictionary<string, string> declarations)
    {
        if (parent.BlockAlign is not { } side || box.Align != null || box.Float != null || box.Absolute ||
            (box.Width == null && box.MaxWidth == null && box.Fit == null && node.Tag != "table"))
        {
            return box;
        }

        var auto = HtmlValues.AutoMargins(declarations);
        if (auto.Left || auto.Right || side == HorizontalAlignment.Left)
            return box;

        return box with { Align = side, Margin = box.Margin with { Left = 0, Right = 0 } };
    }

    /// <summary>
    /// Where the margins told to take whatever room is left put a box narrower than its line: in the middle
    /// where both sides take it, at the right where only the left one does. Such a margin is no length.
    /// </summary>
    private static (HorizontalAlignment? Align, Edges Margin) AutoAlign(Dictionary<string, string> declarations, Edges margin)
    {
        if (Centred(declarations))
            return (HorizontalAlignment.Center, margin with { Left = 0, Right = 0 });

        var auto = HtmlValues.AutoMargins(declarations);
        return auto.Left ? (HorizontalAlignment.Right, margin with { Left = 0 }) : (null, margin);
    }

    /// <summary>
    /// Whether the margins on either side of the box are told to take whatever room is left, which centres
    /// it. They may be written out one at a time or stand in the shorthand, where the sides a list of one
    /// to four values stands for are the ones CSS says.
    /// </summary>
    private static bool Centred(Dictionary<string, string> declarations)
    {
        var (left, right) = (Side("margin-left"), Side("margin-right"));
        if (declarations.TryGetValue("margin", out var shorthand))
        {
            var parts = shorthand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            (string? Left, string? Right) sides = parts.Length switch
            {
                1 => (parts[0], parts[0]),
                2 or 3 => (parts[1], parts[1]),
                >= 4 => (parts[3], parts[1]),
                _ => (null, null),
            };

            left ??= Auto(sides.Left);
            right ??= Auto(sides.Right);
        }

        return left == true && right == true;

        bool? Side(string property) =>
            declarations.TryGetValue(property, out var value) ? Auto(value) : null;

        static bool? Auto(string? value) =>
            value == null ? null : value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Breaks(Dictionary<string, string> declarations, string property) =>
        declarations.GetValueOrDefault(property) is "always" or "page" or "left" or "right";

    private static Edges Sides(Dictionary<string, string> declarations, string property, float fontSize)
    {
        var edges = declarations.TryGetValue(property, out var shorthand)
            ? HtmlValues.Sides(shorthand, fontSize, default)
            : default;

        var names = property switch
        {
            "margin" => MarginSides,
            "padding" => PaddingSides,
            _ => SideProperties(property),
        };

        var left = HtmlValues.Length(declarations.GetValueOrDefault(names[0]), fontSize) ?? edges.Left;
        var top = HtmlValues.Length(declarations.GetValueOrDefault(names[1]), fontSize) ?? edges.Top;
        var right = HtmlValues.Length(declarations.GetValueOrDefault(names[2]), fontSize) ?? edges.Right;
        var bottom = HtmlValues.Length(declarations.GetValueOrDefault(names[3]), fontSize) ?? edges.Bottom;
        return new Edges(left, top, right, bottom);
    }

    // The properties of each side, left first, named once rather than every time a box is read.
    private static readonly string[] MarginSides = SideProperties("margin");
    private static readonly string[] PaddingSides = SideProperties("padding");
    private static readonly string[] BorderSides = SideProperties("border");
    private static readonly string[] BorderSideWidths = [.. BorderSides.Select(side => side + "-width")];
    private static readonly string[] BorderSideStyles = [.. BorderSides.Select(side => side + "-style")];
    private static readonly string[] BorderSideColors = [.. BorderSides.Select(side => side + "-color")];

    private static string[] SideProperties(string property) => [property + "-left", property + "-top", property + "-right", property + "-bottom"];

    private static (Edges Widths, Color? Color) Borders(Dictionary<string, string> declarations, float fontSize)
    {
        float left = 0, top = 0, right = 0, bottom = 0;
        Color? color = null;

        if (declarations.TryGetValue("border", out var all))
        {
            var (width, borderColor, none) = HtmlValues.Border(all, fontSize);
            left = top = right = bottom = none ? 0 : width;
            color ??= borderColor;
        }

        for (var i = 0; i < 4; i++)
        {
            if (!declarations.TryGetValue(BorderSides[i], out var text))
                continue;

            var (width, borderColor, none) = HtmlValues.Border(text, fontSize);
            Set(i, none ? 0 : width);
            color = borderColor ?? color;
        }

        if (declarations.TryGetValue("border-width", out var widths))
        {
            var edges = HtmlValues.Sides(widths, fontSize, new Edges(left, top, right, bottom));
            (left, top, right, bottom) = (edges.Left, edges.Top, edges.Right, edges.Bottom);
        }

        for (var i = 0; i < 4; i++)
        {
            if (declarations.TryGetValue(BorderSideWidths[i], out var text) && HtmlValues.Length(text, fontSize) is { } width)
                Set(i, width);
        }

        if (declarations.TryGetValue("border-color", out var colorText) && HtmlValues.Color(colorText.Split(' ')[0]) is { } parsed)
            color = parsed;

        // A side drawn in no style is not drawn and takes no room, whichever way the style was written.
        var styles = HtmlPaint.BorderStyles(declarations);
        if (styles[0] == Papira.Rendering.BorderStyle.None)
            top = 0;
        if (styles[1] == Papira.Rendering.BorderStyle.None)
            right = 0;
        if (styles[2] == Papira.Rendering.BorderStyle.None)
            bottom = 0;
        if (styles[3] == Papira.Rendering.BorderStyle.None)
            left = 0;

        return (new Edges(left, top, right, bottom), color);

        // The sides are counted from the left, as the properties above are listed.
        void Set(int side, float width)
        {
            switch (side)
            {
                case 0:
                    left = width;
                    break;
                case 1:
                    top = width;
                    break;
                case 2:
                    right = width;
                    break;
                default:
                    bottom = width;
                    break;
            }
        }
    }
}
