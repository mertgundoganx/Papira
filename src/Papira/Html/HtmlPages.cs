using System.Text;
using Papira.Elements;
using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Html;

/// <summary>Where a break between pages is asked for, and what it asks: nothing, to avoid one, or a new page on a side.</summary>
internal enum PageSide : byte
{
    None,
    Avoid,
    Page,
    Left,
    Right,
    Recto,
    Verso,
}

/// <summary>
/// A break to a new page the markup asks for: the name of the pages that follow it and the side the next
/// one is to be on. Breaks that meet with nothing between them — a block that ends with one and the next
/// that begins with one — are the same break, so the one object is changed rather than a second added.
/// </summary>
internal sealed class PageTurn
{
    public string? Name { get; set; }

    public PageSide Side { get; set; }
}

/// <summary>
/// How a whole document is laid out on pages: the breaks between them, the named pages blocks ask for, the
/// elements taken out of the flow into the margins or onto every page, and the strings that headers repeat.
/// The pages themselves are worked out by <see cref="Paged"/> while the document is laid out.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>The pages of the document, where the markup is a whole document; null for markup in a container.</summary>
    private Paged? _pages;

    /// <summary>
    /// The elements being laid out as blocks, from the outermost in: the name of the pages each asks for,
    /// how much had been placed when it began, and the item of the column it stands in.
    /// </summary>
    private readonly List<(string Name, int Placed, ContainerElement Item)> _blocks = [];

    /// <summary>The name of the pages the last thing placed asked for; null before anything is placed.</summary>
    private string? _flowName;

    /// <summary>How many boxes and runs of text have been placed so far, which tells two breaks with nothing between them.</summary>
    private int _placed;

    /// <summary>The last break added, and how much had been placed when it was.</summary>
    private PageTurn? _turn;

    private int _turnPlaced = -1;

    /// <summary>
    /// What <see cref="_placed"/> was when the table cell, grid item or flex item being read began, or -1
    /// outside one. Chrome makes no break that is asked for before anything of such an item has been laid
    /// out: there is nothing in the item yet for the break to come after.
    /// </summary>
    private int _itemStart = -1;

    /// <summary>Lays out a grid item or a flex item, which holds what it holds in a formatting context of its own.</summary>
    private void FillItem(IContainer slot, HtmlNode node, HtmlStyle style, HtmlBox box, Dictionary<string, string> declarations)
    {
        var itemStart = _itemStart;
        _itemStart = _placed;
        try
        {
            Fill(slot, node, style, box, declarations, root: true);
        }
        finally
        {
            _itemStart = itemStart;
        }
    }

    /// <summary>How many breaks to a new page have been added, which tells a box whether one was asked for inside it.</summary>
    private int _turns;

    /// <summary>The block placed last in a column, and whether it asked not to be parted from the block after it.</summary>
    private (ColumnDescriptor Column, ContainerElement Item, bool AvoidAfter)? _previousBlock;

    /// <summary>
    /// Above zero while an element that repeats on every page is read — one taken into the margins or
    /// fixed to the page. Nothing inside it breaks a page, starts a named page or marks a place.
    /// </summary>
    private int _furniture;

    /// <summary>The document laid out on pages of its own, whose root and body may name its pages.</summary>
    private HtmlNode? _document;

    /// <summary>The name of the pages the root and the body of the document ask for, once read.</summary>
    private string? _rootPageName;

    /// <summary>The strings the inline elements of the block being read set, until the block marks its place.</summary>
    private readonly List<(string Name, string Value)> _inlineStrings = [];

    /// <summary>
    /// Lays out a whole document on pages of its own: the size and margins of every page come from its
    /// <c>@page</c> rules, and what those rules put in the margins, what is fixed to the page and what the
    /// page background is are drawn on each of them.
    /// </summary>
    internal void ComposeDocument(PageDescriptor page, HtmlNode root)
    {
        var size = options.DocumentPageSize ?? PageSizes.A4;
        var margin = options.DocumentMargins ?? Paged.ChromeMargins;

        // A browser answers a style sheet's width with the page area of the paper it prints on, before any
        // @page rule has a say, and so does this — in the whole pixels Chrome lays that area out in.
        options.Width = Math.Max(1, MathF.Ceiling(((size.Width - margin.Left - margin.Right) / 0.75f) - 0.01f) * 0.75f);
        _sheet.MediaHeight = Math.Max(1, MathF.Ceiling(((size.Height - margin.Top - margin.Bottom) / 0.75f) - 0.01f) * 0.75f) / options.ZoomFactor * 4 / 3;

        _pages = new Paged(this, size, margin, RightToLeft(root));
        _document = root;
        _turn = _pages.Start;
        _turnPlaced = 0;
        page.Master = _pages;

        var content = page.Content();
        if (options.ZoomFactor != 1)
            content = content.Scale(options.ZoomFactor);

        Compose(content, root);

        var style = new HtmlStyle { FontSize = options.BaseFontSize, Color = options.TextColor, Family = options.FontFamily };
        Computed? settled = null;
        if (DocumentElement(root) is { } html)
        {
            settled = Compute(html);
            var before = HtmlValues.EnterRoot(options.BaseFontSize);
            try
            {
                style = Inherit(style, settled.Declarations, html);
            }
            finally
            {
                HtmlValues.LeaveRoot(before);
            }
        }

        _pages.Prepare(_sheet.PageRules, style, settled);

        var background = page.Background();
        var foreground = page.Foreground();
        if (options.HasFonts)
        {
            var fonts = TextStyle.Default with { MarkupFonts = options.Fonts };
            background = background.DefaultTextStyle(fonts);
            foreground = foreground.DefaultTextStyle(fonts);
        }

        background.Assign(new PageBackdrop(_pages, options.ZoomFactor));
        foreground.Assign(new PageFurniture(_pages, options.ZoomFactor));
    }

    /// <summary>A document written right to left starts on a left-hand page.</summary>
    private static bool RightToLeft(HtmlNode root) =>
        (Find(root, "html")?.Attribute("dir") ?? Find(root, "body")?.Attribute("dir")) is { } dir &&
        dir.Trim().Equals("rtl", StringComparison.OrdinalIgnoreCase);

    // ---- breaks ----

    /// <summary>
    /// Begins a block: the break before it, if it asks for one or starts pages of another name, and the item
    /// of the column it is laid out in — kept on the page with the block before it where either asks for that.
    /// </summary>
    private IContainer BeginBlock(ColumnDescriptor column, Dictionary<string, string> declarations)
    {
        if (_furniture > 0)
        {
            var plain = (ContainerElement)column.Item();
            _blocks.Add((CurrentPageName, _placed, plain));
            return plain;
        }

        var name = _pages == null ? string.Empty : PageName(declarations);
        var before = Side(declarations, "break-before", "page-break-before");
        var renamed = _pages != null && name != _flowName;
        var turned = renamed || (before >= PageSide.Page && _placed != _itemStart);
        if (turned)
            Turn(column, before, name);

        var item = (ContainerElement)column.Item();

        // A block that may not be parted from the next is measured with the start of it: where nothing of the
        // next would fit below it, both go on to the next page.
        if (!turned && _previousBlock is { } previous && ReferenceEquals(previous.Column, column) &&
            (previous.AvoidAfter || before == PageSide.Avoid))
        {
            previous.Item.Wrap(new KeepWithNextElement(item));
        }

        _previousBlock = null;
        _blocks.Add((name, _placed, item));

        // "avoid-page" keeps the block on one page as "avoid" does; the box itself only knows the latter.
        if ((declarations.GetValueOrDefault("break-inside") ?? declarations.GetValueOrDefault("page-break-inside")) is "avoid-page")
            return item.Assign(new ShowEntireElement { Avoid = true });

        return item;
    }

    /// <summary>Whether a break to a new page has been added with nothing placed since it: the next block begins the page.</summary>
    private bool AtBreak => _turn != null && _turnPlaced == _placed && _placed > 0;

    /// <summary>Ends a block: what it leaves placed, and the break after it, if it asks for one.</summary>
    private void EndBlock(ColumnDescriptor column, Dictionary<string, string> declarations)
    {
        var (_, placed, item) = _blocks[^1];
        _blocks.RemoveAt(_blocks.Count - 1);
        if (_furniture > 0)
            return;

        // A block that held nothing laid out of its own is still a box on the page, which a break after it
        // does not merge with the break before it: an empty block between two breaks is an empty page.
        if (_placed == placed)
            _placed++;

        var after = Side(declarations, "break-after", "page-break-after");
        if (after >= PageSide.Page)
        {
            Turn(column, after, _flowName ?? CurrentPageName);
            _previousBlock = null;
            return;
        }

        _previousBlock = (column, item, after == PageSide.Avoid);
    }

    /// <summary>Begins a run of text between blocks, which belongs to the pages of the block it stands in.</summary>
    private void BeginLine(ColumnDescriptor column)
    {
        _previousBlock = null;
        if (_furniture > 0)
            return;

        if (_pages != null && CurrentPageName != _flowName)
            Turn(column, PageSide.None, CurrentPageName);

        _placed++;
    }

    /// <summary>What a name of pages or of a running element cannot hold: it is one word, not a list or a function.</summary>
    private static readonly System.Buffers.SearchValues<char> NotInName = System.Buffers.SearchValues.Create(" \t\n\r\f(),\"'");

    /// <summary>The name of the pages the block being read is on: its own, or the one of the block around it.</summary>
    private string CurrentPageName => _blocks.Count > 0 ? _blocks[^1].Name : _rootPageName ??= RootPageName();

    /// <summary>
    /// The name the body asks for, or the root where the body does not: they are laid out around everything
    /// else rather than as blocks of it, so they are read on their own, once the style sheets are known.
    /// </summary>
    private string RootPageName()
    {
        if (_document == null)
            return string.Empty;

        foreach (var tag in (string[])["body", "html"])
        {
            if (Find(_document, tag) is { } node && Declarations(node).GetValueOrDefault("page")?.Trim() is { Length: > 0 } name &&
                !name.Equals("auto", StringComparison.OrdinalIgnoreCase) && !name.AsSpan().ContainsAny(NotInName))
            {
                return name;
            }
        }

        return string.Empty;
    }

    private string PageName(Dictionary<string, string> declarations) =>
        declarations.GetValueOrDefault("page")?.Trim() is { Length: > 0 } name && !name.Equals("auto", StringComparison.OrdinalIgnoreCase) &&
        !name.AsSpan().ContainsAny(NotInName)
            ? name
            : CurrentPageName;

    /// <summary>What <c>break-before</c> or <c>break-after</c> asks, read from the older <c>page-break-*</c> where it is not given.</summary>
    private static PageSide Side(Dictionary<string, string> declarations, string property, string legacy) =>
        (declarations.GetValueOrDefault(property) ?? declarations.GetValueOrDefault(legacy))?.Trim().ToLowerInvariant() switch
        {
            "page" or "always" => PageSide.Page,
            "left" => PageSide.Left,
            "right" => PageSide.Right,
            "recto" => PageSide.Recto,
            "verso" => PageSide.Verso,
            "avoid" or "avoid-page" => PageSide.Avoid,
            _ => PageSide.None,
        };

    /// <summary>
    /// Adds a break to a new page — or, where nothing has been placed since the last one, makes that one
    /// say what this one says, since two breaks with nothing between them are one break.
    /// </summary>
    private void Turn(ColumnDescriptor column, PageSide side, string name)
    {
        if (_turn != null && _turnPlaced == _placed)
        {
            _turn.Name = name;
            if (side > PageSide.Page || (side == PageSide.Page && _turn.Side < PageSide.Page))
                _turn.Side = side;
        }
        else
        {
            _turn = new PageTurn { Name = name, Side = side };
            _turnPlaced = _placed;
            _turns++;
            column.Item().Assign(new PageTurnElement(_turn, _pages));
        }

        _flowName = name;
    }

    /// <summary>What <c>orphans</c> and <c>widows</c> say: a whole number of lines, at least one.</summary>
    private static void Fragments(HtmlStyle style, Dictionary<string, string> declarations)
    {
        if (Lines(declarations.GetValueOrDefault("orphans")) is { } orphans)
            style.Orphans = orphans;

        if (Lines(declarations.GetValueOrDefault("widows")) is { } widows)
            style.Widows = widows;

        static int? Lines(string? text) =>
            text != null && int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var lines) && lines >= 1
                ? Math.Min(lines, 1000)
                : null;
    }

    // ---- elements out of the flow ----

    /// <summary>
    /// Takes an element out of the flow where it belongs to the pages rather than to the text: one fixed to
    /// the page, which is drawn on every page as a browser prints it, and one running into the margins,
    /// which a margin box shows with <c>element()</c>. True where the element was taken.
    /// </summary>
    private bool OutOfFlow(ColumnDescriptor column, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        if (_pages == null || _furniture > 0)
            return false;

        var position = declarations.GetValueOrDefault("position")?.Trim();
        if (position == "fixed")
        {
            var anchored = Anchored(box, style);
            _pages.Fixed.Add(anchored);
            Furniture(anchored, node, style, box, declarations);
            return true;
        }

        if (Running(position) is not { } name)
            return false;

        // What runs into the margins is laid out on its own, as the box it will be drawn in, and a mark is
        // left where it stood: the page the mark lands on is the page from which the margins show it.
        var slot = new Slot();
        Furniture(slot, node, style, box with { Positioned = true, Absolute = false }, declarations);
        column.Item().Assign(new RunningMark(_pages, name, _pages.AddRunning(name, slot)));
        return true;
    }

    /// <summary>
    /// Lays out an element that repeats on the pages. Taken out of the flow, it is the root of a formatting
    /// context of its own, as a box placed against its container is, and holds the floats written inside it.
    /// </summary>
    private void Furniture(IContainer slot, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        _furniture++;
        try
        {
            Fill(slot, node, style, box, declarations, root: true);
        }
        finally
        {
            _furniture--;
        }
    }

    /// <summary>The name in <c>position: running(name)</c>, or null.</summary>
    private static string? Running(string? position) =>
        position is { Length: > 9 } && position.StartsWith("running(", StringComparison.OrdinalIgnoreCase) && position.EndsWith(')') &&
        position[8..^1].Trim() is { Length: > 0 } name && !name.AsSpan().ContainsAny(NotInName)
            ? name
            : null;

    /// <summary>Whether an element is a block because it runs into the margins, wherever it would stand otherwise.</summary>
    private bool RunsIntoMargins(Dictionary<string, string> declarations) =>
        _pages != null && _furniture == 0 && Running(declarations.GetValueOrDefault("position")?.Trim()) != null;

    // ---- marks ----

    /// <summary>Where the strings the inline elements of a block set begin, taken before the block is read.</summary>
    private int MarkStart() => _inlineStrings.Count;

    /// <summary>
    /// Marks the place of a block once it has been read: an entry of the outline for a heading, where the
    /// options ask for one, and the strings it and the text inside it set for the margins to repeat.
    /// </summary>
    private void Mark(IContainer slot, HtmlNode node, Dictionary<string, string> declarations, int start)
    {
        if (slot is ContainerElement target && _furniture == 0)
        {
            if (options.Outline && node.Tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" && TextContent(node, generated: true) is { Length: > 0 } title)
                target.Wrap(new BookmarkElement(title, node.Tag[1] - '1'));

            if (_pages != null)
            {
                var sets = declarations.TryGetValue("string-set", out var value) ? StringSets(node, value) : [];
                for (var i = start; i < _inlineStrings.Count; i++)
                    sets.Add(_inlineStrings[i]);

                if (sets.Count > 0)
                    target.Wrap(new StringMark(_pages, sets));
            }
        }

        if (start < _inlineStrings.Count)
            _inlineStrings.RemoveRange(start, _inlineStrings.Count - start);
    }

    /// <summary>Keeps what an inline element sets with <c>string-set</c>, for the block it stands in to mark.</summary>
    private void InlineStrings(HtmlNode node, Dictionary<string, string> declarations)
    {
        if (_pages != null && _furniture == 0 && declarations.TryGetValue("string-set", out var value))
            _inlineStrings.AddRange(StringSets(node, value));
    }

    /// <summary>The names a <c>string-set</c> sets and the text each is set to, worked out against the element.</summary>
    private List<(string Name, string Value)> StringSets(HtmlNode node, string value)
    {
        var sets = new List<(string, string)>();
        foreach (var (name, parts) in CssContent.StringSets(value))
        {
            var text = new StringBuilder();
            foreach (var part in parts)
            {
                switch (part.Kind)
                {
                    case CssContent.Kind.Text:
                        text.Append(part.Value);
                        break;

                    case CssContent.Kind.Attribute:
                        text.Append(node.Attribute(part.Value));
                        break;

                    case CssContent.Kind.Content when part.Value is "before" or "after":
                        if (_pseudoTexts.TryGetValue(node, out var generated))
                            text.Append(part.Value == "before" ? generated.Before : generated.After);

                        break;

                    case CssContent.Kind.Content when part.Value == "first-letter":
                        if (TextContent(node) is { Length: > 0 } content)
                            text.Append(content, 0, char.IsSurrogatePair(content, 0) ? 2 : 1);

                        break;

                    case CssContent.Kind.Content when part.Value == "text":
                        text.Append(TextContent(node));
                        break;

                    default:
                        break;
                }
            }

            sets.Add((name, text.ToString()));
        }

        return sets;
    }

    /// <summary>
    /// The text an element holds, its runs of spaces and line breaks taken as one space, as a reader sees it;
    /// with what the rules put before and after its parts where <paramref name="generated"/> says so, as the
    /// entry of an outline shows the number a heading is given.
    /// </summary>
    private static string TextContent(HtmlNode node, bool generated = false)
    {
        var builder = new StringBuilder();
        var space = false;
        Collect(node);
        return builder.ToString();

        void Collect(HtmlNode current)
        {
            foreach (var child in current.Children)
            {
                if (child.Tag is "script" or "style" or "head" || (child.Generated && !generated))
                    continue;

                if (!child.IsText)
                {
                    Collect(child);
                    continue;
                }

                foreach (var c in child.Text)
                {
                    if (char.IsWhiteSpace(c))
                    {
                        space = builder.Length > 0;
                        continue;
                    }

                    if (space)
                        builder.Append(' ');

                    space = false;
                    if (builder.Length < 4096)
                        builder.Append(c);
                }
            }
        }
    }
}
