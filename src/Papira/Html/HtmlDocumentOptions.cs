namespace Papira;

public sealed partial class HtmlOptions
{
    /// <summary>How large a font read from a file beside the markup may be.</summary>
    private const int MaximumFont = 64 * 1024 * 1024;

    /// <summary>The size of the pages of a document made from the markup, where its <c>@page</c> rules state none.</summary>
    internal PageSize? DocumentPageSize { get; private set; }

    /// <summary>The margins of the pages of a document made from the markup, where its <c>@page</c> rules state none.</summary>
    internal Papira.Html.Edges? DocumentMargins { get; private set; }

    /// <summary>Whether the headings of the markup become the outline of the document.</summary>
    internal bool Outline { get; private set; }

    /// <summary>
    /// The size of the pages of a document made with <see cref="Document.FromHtml"/>, where the markup's own
    /// <c>@page</c> rules do not say: a <c>size</c> there wins, as it does when Chrome prints with
    /// "prefer CSS page size". Default: A4. Markup laid out in a container takes the page it is on instead.
    /// </summary>
    public HtmlOptions PageSize(PageSize size)
    {
        if (!(float.IsFinite(size.Width) && float.IsFinite(size.Height) && size.Width > 0 && size.Height > 0))
            throw new ArgumentOutOfRangeException(nameof(size), "A page is a finite number of points wide and high, greater than zero.");

        DocumentPageSize = size;
        return this;
    }

    /// <summary>
    /// The margins of the pages of a document made with <see cref="Document.FromHtml"/>, in points, where the
    /// markup's own <c>@page</c> rules do not say; a <c>margin</c> there wins. Default: Chrome's, 27.75 points
    /// (a centimetre, in whole pixels). The body of the markup keeps its own margin inside them, as in a browser.
    /// </summary>
    public HtmlOptions PageMargin(float points) => PageMargin(points, points, points, points);

    /// <summary>The margins of each side of the pages; see <see cref="PageMargin(float)"/>.</summary>
    public HtmlOptions PageMargin(float left, float top, float right, float bottom)
    {
        if (!(float.IsFinite(left) && float.IsFinite(top) && float.IsFinite(right) && float.IsFinite(bottom)) ||
            left < 0 || top < 0 || right < 0 || bottom < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(left), "A margin is a finite number of points, not less than zero.");
        }

        DocumentMargins = new Papira.Html.Edges(left, top, right, bottom);
        return this;
    }

    /// <summary>
    /// Makes the headings of the markup, <c>h1</c> to <c>h6</c>, the outline of the document — the bookmarks
    /// a reader lists beside the pages, each jumping to its heading, nested as the headings are. Default: off,
    /// as when Chrome prints.
    /// </summary>
    public HtmlOptions Bookmarks(bool enabled = true)
    {
        Outline = enabled;
        return this;
    }

    /// <summary>Whether the <c>@font-face</c> rules of the markup's style sheets are read.</summary>
    internal bool WebFontsEnabled { get; private set; } = true;

    /// <summary>
    /// Whether the <c>@font-face</c> rules of the markup's style sheets are read. Default: on, as in a browser.
    /// The font a rule names comes from the markup — a data URI, a file inside <see cref="BaseDirectory"/>, or
    /// the network where <see cref="AllowRemoteFonts"/> lets it be fetched — so reading it hands whoever writes
    /// the markup Papira's font parsers. Turn it off for markup from people you do not trust whose text need
    /// not be set in fonts of its own: the rules are then passed over, and the text is set in the fonts given
    /// with <see cref="Font(string, byte[])"/>, the document's and the registered ones.
    /// </summary>
    public HtmlOptions WebFonts(bool enabled = true)
    {
        WebFontsEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Lets the fonts the <c>@font-face</c> rules of the markup name be fetched over http and https, as
    /// <see cref="AllowRemoteImages"/> lets its pictures be. They are fetched together with the pictures the
    /// style sheets put behind boxes, and a font that does not arrive is left out: the rule's next source is
    /// tried, and the text falls back to the next family it names. Turn this on for markup you trust.
    /// </summary>
    /// <param name="timeout">How long one font may take. Default: ten seconds.</param>
    /// <param name="maximumBytes">How large one font may be. Default: 16 MB.</param>
    /// <param name="allowPrivateNetworks">Whether addresses inside the machine's own network may be fetched.</param>
    public HtmlOptions AllowRemoteFonts(TimeSpan? timeout = null, int maximumBytes = 16 * 1024 * 1024, bool allowPrivateNetworks = false)
    {
        Fetcher().Fonts = Policy(timeout, maximumBytes, allowPrivateNetworks);
        return this;
    }

    /// <summary>
    /// The bytes of the font an <c>@font-face</c> source names: a data URI, a file inside
    /// <see cref="BaseDirectory"/>, or one fetched over the network where the options let it be. Null where
    /// there is none to be had.
    /// </summary>
    internal byte[]? LoadFont(string location) => Read<byte[]>(() =>
    {
        if (TryDataUri(location, out _, out var data))
            return data.Length > 0 ? data : null;

        if (Papira.Html.RemoteImages.IsRemote(location))
            return Remote?.GetFont(location);

        return Path(location) is { } path ? ReadFile(path, MaximumFont) : null;
    });
}
