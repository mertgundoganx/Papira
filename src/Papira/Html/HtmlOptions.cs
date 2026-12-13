using System.Text;
using Papira.Svg;

namespace Papira;

/// <summary>
/// How a piece of HTML is read: where its pictures are, which style sheets apply to it, and the text
/// it starts from.
/// </summary>
public sealed partial class HtmlOptions
{
    private readonly List<string> _styleSheets = [];
    private readonly Dictionary<string, object> _resources = new(StringComparer.Ordinal);
    private Papira.Fonts.FontScope? _fonts;

    /// <summary>
    /// What has already been read for a source. A template that shows the same picture several times —
    /// a logo at the top of every section — reads it once and embeds it once.
    /// </summary>
    private readonly Dictionary<string, object?> _loaded = new(StringComparer.Ordinal);

    internal IReadOnlyList<string> StyleSheets => _styleSheets;

    internal string? Directory { get; private set; }

    internal float BaseFontSize { get; private set; } = 12;

    internal float ZoomFactor { get; private set; } = 1;

    /// <summary>How wide the page is, which is what a style sheet's "@media (min-width: …)" is answered with.</summary>
    internal float Width { get; set; } = 595.28f;

    /// <summary>
    /// Whether the markup is a whole document written without a doctype, which a browser lays out in quirks
    /// mode. Markup laid out in a container is a piece of a page, and never is.
    /// </summary>
    internal bool Quirks { get; set; }

    internal Papira.Html.RemoteImages? Remote { get; private set; }

    internal string? FontFamily { get; private set; }

    internal Color? TextColor { get; private set; }

    /// <summary>
    /// The fonts only this markup sees: those given with <see cref="Font(string, byte[])"/>, and those the
    /// <c>@font-face</c> rules of its style sheets add while it is read.
    /// </summary>
    internal Papira.Fonts.FontScope Fonts => _fonts ??= new Papira.Fonts.FontScope();

    /// <summary>True once a font has been given to this markup.</summary>
    internal bool HasFonts => _fonts is { IsEmpty: false };

    /// <summary>
    /// The folder the <c>src</c> of a picture and the <c>href</c> of a style sheet are resolved against.
    /// Only a path relative to it is read, and only a file inside it: an absolute path, a <c>file:</c>
    /// address, a path that climbs out of the folder or a link inside it that leads out of it names
    /// nothing. Without it, no file is read, and only pictures given as a data URI or registered with
    /// <see cref="Resource(string, Image)"/> can be drawn.
    /// </summary>
    public HtmlOptions BaseDirectory(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Directory = path;
        return this;
    }

    /// <summary>
    /// Lets the pictures of the markup be fetched over http and https. They are all fetched at once,
    /// before the document is laid out, and a picture that does not arrive is left out — a page that
    /// cannot be reached never stops the document being written.
    /// <para>
    /// Addresses on the machine itself and on its own network are refused unless
    /// <paramref name="allowPrivateNetworks"/> says otherwise, so that markup from elsewhere cannot read
    /// what only this machine can reach. Turn this on for markup you trust.
    /// </para>
    /// </summary>
    /// <param name="timeout">How long one picture may take. Default: ten seconds.</param>
    /// <param name="maximumBytes">How large one picture may be. Default: 16 MB.</param>
    /// <param name="allowPrivateNetworks">Whether addresses inside the machine's own network may be fetched.</param>
    public HtmlOptions AllowRemoteImages(TimeSpan? timeout = null, int maximumBytes = 16 * 1024 * 1024, bool allowPrivateNetworks = false)
    {
        Fetcher().Images = Policy(timeout, maximumBytes, allowPrivateNetworks);
        return this;
    }

    /// <summary>
    /// Lets the style sheets a document links to be fetched over http and https, as
    /// <see cref="AllowRemoteImages"/> lets its pictures be. A sheet that does not arrive is left out and
    /// the document is laid out without it. Turn this on for markup you trust.
    /// </summary>
    /// <param name="timeout">How long one sheet may take. Default: ten seconds.</param>
    /// <param name="maximumBytes">How large one sheet may be. Default: 4 MB.</param>
    /// <param name="allowPrivateNetworks">Whether addresses inside the machine's own network may be fetched.</param>
    public HtmlOptions AllowRemoteStyleSheets(TimeSpan? timeout = null, int maximumBytes = 4 * 1024 * 1024, bool allowPrivateNetworks = false)
    {
        Fetcher().Styles = Policy(timeout, maximumBytes, allowPrivateNetworks);
        return this;
    }

    /// <summary>
    /// How wide the page the markup is laid out on is, in points. A style sheet may say that some of its
    /// rules only apply to a page of a certain width, and this is what such a rule is answered with; the
    /// zoom is taken into account by itself. Default: the width of an A4 page. A document made with
    /// <see cref="Document.FromHtml"/> answers with the width of its pages instead, as a browser does.
    /// </summary>
    public HtmlOptions PageWidth(float points)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(points);
        Width = points;
        return this;
    }

    /// <summary>
    /// The one fetcher of the markup. Pictures and style sheets each keep the limits they were allowed
    /// with: allowing one kind no longer sets the timeout, the size or the networks of the other.
    /// </summary>
    private Papira.Html.RemoteImages Fetcher() => Remote ??= new Papira.Html.RemoteImages();

    private static Papira.Html.RemotePolicy Policy(TimeSpan? timeout, int maximumBytes, bool allowPrivateNetworks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        var wait = timeout ?? TimeSpan.FromSeconds(10);
        if (wait <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "The timeout must be positive.");

        return new Papira.Html.RemotePolicy(wait, maximumBytes, allowPrivateNetworks);
    }

    /// <summary>
    /// A style sheet that applies to the document, as if it stood in a <c>&lt;style&gt;</c> element
    /// before it. Can be called several times; later sheets win ties.
    /// </summary>
    public HtmlOptions StyleSheet(string css)
    {
        ArgumentNullException.ThrowIfNull(css);
        _styleSheets.Add(css);
        return this;
    }

    /// <summary>
    /// The size, in points, that <c>1em</c> refers to at the top of the document. Text that states no
    /// size of its own is left to the style of the document around it; this only scales relative sizes.
    /// It is the size of the root, the &lt;html&gt; element, unless a style sheet gives that one of its own,
    /// and so what <c>1rem</c> refers to throughout; markup with no &lt;html&gt; or &lt;body&gt; of its own,
    /// as a piece of a page usually is, has no root to set it, and its <c>rem</c> are always this size.
    /// Default: 12, the 16 pixels a browser starts from.
    /// </summary>
    public HtmlOptions FontSize(float points)
    {
        if (points <= 0)
            throw new ArgumentOutOfRangeException(nameof(points), "The font size must be positive.");

        BaseFontSize = points;
        return this;
    }

    /// <summary>
    /// Magnifies the whole document, as the scale of a browser's print dialog does: everything is drawn
    /// <paramref name="factor"/> times as large, and the markup is laid out in a page that much narrower,
    /// so the same template fills the page the same way. Default: 1.
    /// </summary>
    public HtmlOptions Zoom(float factor)
    {
        if (factor is <= 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(factor), "The zoom factor must be greater than zero.");

        ZoomFactor = factor;
        return this;
    }

    /// <summary>The font family the document starts from, unless its own styles say otherwise.</summary>
    public HtmlOptions DefaultFontFamily(string family)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        FontFamily = family;
        return this;
    }

    /// <summary>
    /// A font the markup can name in <c>font-family</c>, under <paramref name="familyName"/>, as if a style sheet
    /// declared it with <c>@font-face</c>. Only this markup sees it: it is found before the fonts of the
    /// document and those registered with <see cref="FontManager"/>, and nothing else is affected. Call it once
    /// for each face of a family — regular, bold, italic — and the weight and slant each file states decide
    /// which is used where. The font may be a .ttf, .otf, .ttc, .woff or .woff2 file; the data is copied.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public HtmlOptions Font(string familyName, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        ArgumentNullException.ThrowIfNull(data);
        Fonts.Add(data, familyName);
        return this;
    }

    /// <summary>The colour the text starts from, unless the document's own styles say otherwise.</summary>
    public HtmlOptions DefaultFontColor(Color color)
    {
        TextColor = color;
        return this;
    }

    /// <summary>
    /// A picture the markup refers to by name, so that a template can be filled with pictures that are
    /// already in memory: <c>&lt;img src="logo"&gt;</c> draws the image registered as "logo".
    /// </summary>
    public HtmlOptions Resource(string name, Image image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(image);
        _resources[name] = image;
        return this;
    }

    /// <summary>A vector drawing the markup refers to by name; see <see cref="Resource(string, Image)"/>.</summary>
    public HtmlOptions Resource(string name, SvgImage drawing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(drawing);
        _resources[name] = drawing;
        return this;
    }

    /// <summary>How large a style sheet beside the markup may be.</summary>
    private const int MaximumStyleSheet = 8 * 1024 * 1024;

    /// <summary>
    /// The style sheet a document links to: a file beside the markup, a data URI, or one fetched over
    /// the network where the document says it may be. Null where there is none to be had, which lays
    /// the document out without it rather than not at all.
    /// </summary>
    internal string? LoadStyleSheet(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
            return null;

        // A sheet is read once however often it is linked or imported; a sheet that imports itself thousands
        // of times would otherwise be read from the disk as often.
        if (_loaded.TryGetValue("css:" + href, out var already))
            return already as string;

        var sheet = ReadStyleSheet(href);
        _loaded["css:" + href] = sheet;
        return sheet;
    }

    private string? ReadStyleSheet(string href)
    {
        return Read<string>(() =>
        {
            if (TryDataUri(href, out _, out var data))
                return System.Text.Encoding.UTF8.GetString(data);

            if (Papira.Html.RemoteImages.IsRemote(href))
            {
                return Remote?.GetStyle(href) is { } fetched
                    ? System.Text.Encoding.UTF8.GetString(fetched).TrimStart('\uFEFF')
                    : null;
            }

            return Path(href) is { } path && ReadFile(path, MaximumStyleSheet) is { } file
                ? System.Text.Encoding.UTF8.GetString(file).TrimStart('\uFEFF')
                : null;
        });
    }

    /// <summary>The drawing a picture source refers to, if it is a vector drawing.</summary>
    internal SvgImage? LoadSvg(string source)
    {
        if (_loaded.TryGetValue("svg:" + source, out var already))
            return already as SvgImage;

        var drawing = ReadSvg(source);
        _loaded["svg:" + source] = drawing;
        return drawing;
    }

    private SvgImage? ReadSvg(string source)
    {
        if (_resources.TryGetValue(source, out var registered))
            return registered as SvgImage;

        return Read<SvgImage>(() =>
        {
            if (TryDataUri(source, out var mediaType, out var data))
                return mediaType.Contains("svg", StringComparison.OrdinalIgnoreCase) ? SvgImage.FromBytes(data) : null;

            if (Papira.Html.RemoteImages.IsRemote(source))
                return Remote?.GetImage(source) is { } fetched && LooksLikeSvg(fetched) ? SvgImage.FromBytes(fetched) : null;

            return Path(source) is { } path && path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) && ReadFile(path, MaximumPicture) is { } file
                ? SvgImage.FromBytes(file)
                : null;
        });
    }

    /// <summary>
    /// The picture a source refers to: a registered one, a data URI, a file, or one fetched over the
    /// network. Null where it cannot be read, which leaves it out of the document — a picture that is
    /// missing, broken or pointed at by an address that leads nowhere is skipped, as a browser skips it,
    /// because the address of a picture is often data and data is often wrong.
    /// </summary>
    internal Image? LoadImage(string source)
    {
        if (_loaded.TryGetValue(source, out var already))
            return already as Image;

        var image = ReadImage(source);
        _loaded[source] = image;
        return image;
    }

    private Image? ReadImage(string source, DecodeGate? gate = null)
    {
        if (_resources.TryGetValue(source, out var registered))
        {
            return registered as Image ??
                throw new InvalidOperationException($"The resource '{source}' is a vector drawing, and is used where a picture is expected.");
        }

        return Read<Image>(() =>
        {
            var image = Open(source);
            if (image == null)
                return null;

            // Only the header of a picture is read when it is opened; its pixels are decoded later, while
            // the document is written, where damage could no longer leave the picture out. They are decoded
            // here instead, so that a picture that is damaged past its header is left out like any other.
            var held = gate?.Enter(image.DecodeCost) ?? 0;
            try
            {
                _ = image.Encoded;
            }
            finally
            {
                gate?.Exit(held);
            }

            return image;
        });
    }

    private Image? Open(string source)
    {
        if (TryDataUri(source, out _, out var data))
            return Image.FromBytes(data);

        if (Papira.Html.RemoteImages.IsRemote(source))
            return Remote?.GetImage(source) is { } fetched ? Image.FromBytes(fetched) : null;

        return Path(source) is { } path && ReadFile(path, MaximumPicture) is { } file ? Image.FromBytes(file) : null;
    }

    /// <summary>
    /// A picture may be anything at all — missing, truncated, in a format Papira does not read, or named
    /// by an address that leads nowhere — so one that cannot be read is left out of the document.
    /// </summary>
    private static T? Read<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or ArgumentException
            or IOException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool LooksLikeSvg(byte[] data)
    {
        var start = System.Text.Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 256)).TrimStart();
        return start.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || start.StartsWith("<?xml", StringComparison.Ordinal);
    }

    /// <summary>The largest picture read from a file, which is as large as one fetched over the network may be.</summary>
    private const int MaximumPicture = 64 * 1024 * 1024;

    /// <summary>
    /// The file a source names inside <see cref="BaseDirectory"/>, or null when it does not name one there.
    /// </summary>
    /// <remarks>
    /// The markup is often a template filled with data, and the data may come from anyone, so a source is
    /// only ever a path relative to the folder the application named: one that names a scheme (file:, a
    /// drive), starts at a root or at another machine (which on Windows would hand that machine the
    /// credentials of the process), or climbs out of the folder with "..", names nothing. Nor does one that
    /// leads out of the folder through a link inside it: the links along the path are followed as the
    /// system would follow them, and the file it would open has to be inside the folder too. Without a
    /// folder, no file is read at all.
    /// </remarks>
    private string? Path(string source)
    {
        if (Directory == null || source.Length == 0 || source.Contains(':', StringComparison.Ordinal) ||
            System.IO.Path.IsPathRooted(source) || Names(source) > MaxNames)
        {
            return null;
        }

        var root = System.IO.Path.GetFullPath(Directory);
        if (!System.IO.Path.EndsInDirectorySeparator(root))
            root += System.IO.Path.DirectorySeparatorChar;

        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, source));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root, comparison))
            return null;

        // The folder itself may be reached through a link, which is the application's business; it is
        // resolved once, and every path is then followed from where it really is.
        var real = _realRoot;
        if (real == null || !string.Equals(real.Given, root, StringComparison.Ordinal))
        {
            var drive = System.IO.Path.GetPathRoot(root)!;
            _realRoot = real = new RealRoot(root, Resolve(drive, root[drive.Length..]));
        }

        if (real.Real == null || Resolve(real.Real, full[root.Length..]) is not { } target)
            return null;

        var inside = System.IO.Path.EndsInDirectorySeparator(real.Real) ? real.Real : real.Real + System.IO.Path.DirectorySeparatorChar;
        return target.StartsWith(inside, comparison) ? target : null;
    }

    /// <summary>
    /// How many names a path the markup gives may have. Each costs a look at the disk, and a real path has a
    /// handful; one of thousands of "a/" is only there to make the disk be looked at thousands of times.
    /// </summary>
    private const int MaxNames = 64;

    private static int Names(string path)
    {
        var names = 1;
        foreach (var c in path)
        {
            if (c == System.IO.Path.DirectorySeparatorChar || c == System.IO.Path.AltDirectorySeparatorChar)
                names++;
        }

        return names;
    }

    /// <summary>The folder as it was given, and where it really is once the links on the way are followed.</summary>
    private sealed record RealRoot(string Given, string? Real);

    private RealRoot? _realRoot;

    /// <summary>How many links one path may pass through, as many as the system itself follows.</summary>
    private const int MaxLinks = 40;

    /// <summary>
    /// The path that <paramref name="relative"/> leads to from the real folder <paramref name="start"/>,
    /// following every link on the way as the system does when the file is opened: a link is replaced by
    /// where it points, and ".." after it climbs from there, not from the link. Null where the links go
    /// round in a circle or cannot be read. Each name costs one look at the disk, and only the names below
    /// the folder are looked at.
    /// </summary>
    private static string? Resolve(string start, string relative)
    {
        var pending = new Stack<string>();
        Push(relative);

        var current = start;
        var links = 0;
        while (pending.TryPop(out var name))
        {
            if (name == ".")
                continue;

            if (name == "..")
            {
                current = System.IO.Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = System.IO.Path.Join(current, name);
            string? target;
            try
            {
                target = new FileInfo(next).LinkTarget;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            if (target == null)
            {
                current = next;
                continue;
            }

            if (++links > MaxLinks)
                return null;

            // A link names a path from the root, or one from the folder it stands in.
            if (System.IO.Path.IsPathRooted(target))
            {
                var root = System.IO.Path.GetPathRoot(target)!;
                current = System.IO.Path.IsPathFullyQualified(target) ? root : System.IO.Path.GetPathRoot(current)!;
                target = target[root.Length..];
            }

            Push(target);
        }

        return current;

        void Push(string path)
        {
            var names = path.Split([System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            for (var i = names.Length - 1; i >= 0; i--)
                pending.Push(names[i]);
        }
    }

    /// <summary>
    /// The bytes of a file no larger than <paramref name="maximum"/>, or null. A device or a pipe states no
    /// length, and reading one never ends or never begins, so a file that states none is not opened.
    /// </summary>
    private static byte[]? ReadFile(string path, long maximum)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length <= 0 || info.Length > maximum)
            return null;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        var data = new byte[info.Length];
        stream.ReadExactly(data);
        return data;
    }

    private static bool TryDataUri(string source, out string mediaType, out byte[] data)
    {
        mediaType = string.Empty;
        data = [];
        if (!source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;

        var comma = source.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0)
            throw new InvalidOperationException("A picture given as a data URI has no comma separating its data.");

        var header = source[5..comma];
        mediaType = header.Split(';')[0];
        var payload = source[(comma + 1)..];

        data = header.Contains("base64", StringComparison.OrdinalIgnoreCase)
            ? Convert.FromBase64String(payload.Replace("\n", string.Empty, StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal))
            : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));

        return true;
    }
}
