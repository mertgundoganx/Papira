using Papira.Elements;
using Papira.Fonts;
using Papira.Rendering;

namespace Papira;

/// <summary>
/// A document waiting to be written. What it holds is described by a delegate rather than built once, and
/// that delegate runs again on every generation — so the same document may be written as often as you
/// like, and from as many threads at once as you like, as long as the delegate itself can be run that way.
/// Nothing is written until one of the <c>GeneratePdf</c> methods is called.
/// </summary>
/// <example>
/// <code>
/// var pdf = Document.Create(document => document.Page(page =>
/// {
///     page.Size(PageSizes.A4).Margin(40);
///     page.Content().Text("Merhaba");
/// })).GeneratePdf();
/// </code>
/// </example>
public sealed class Document
{
    private readonly Action<DocumentDescriptor> _compose;
    private readonly List<DocumentAttachment> _attachments = [];
    private readonly FontScope _fonts = new();
    private DocumentMetadata _metadata = new();
    private DocumentSettings _settings = new();
    private ElectronicInvoice? _invoice;

    private Document(Action<DocumentDescriptor> compose) => _compose = compose;

    /// <summary>Describes a document. The delegate runs again every time the document is written.</summary>
    public static Document Create(Action<DocumentDescriptor> compose) =>
        new(compose ?? throw new ArgumentNullException(nameof(compose)));

    /// <summary>
    /// A document that is a whole page of HTML, printed as Chrome prints it: the markup flows over as many
    /// pages as it needs, and its print style sheet decides what they look like — the size and margins of
    /// <c>@page</c> rules, for the first, left, right, blank and named pages; what their margin boxes show,
    /// "page 3 of 7", strings the headings set and elements running into the margins; elements fixed to
    /// every page; page breaks; and the fonts of its <c>@font-face</c> rules. Its <c>&lt;title&gt;</c>, its
    /// author, description and keywords and its language become the metadata of the file, except where
    /// <see cref="WithMetadata"/> gives them.
    /// <para>
    /// The markup is read, and the options run, each time the document is written, as the delegate of
    /// <see cref="Create"/> is. A picture, sheet or font that cannot be had is left out. Where <c>@page</c>
    /// says nothing, the pages are A4 with Chrome's margins, or what <see cref="HtmlOptions.PageSize"/> and
    /// <see cref="HtmlOptions.PageMargin(float)"/> say.
    /// </para>
    /// <para>
    /// As with markup laid out in a container, writing the document throws an <see cref="InvalidDataException"/>
    /// where the markup is nested more than 64 elements deep, and a <see cref="DocumentLayoutException"/> where
    /// something in it cannot be split and is larger than the pages its <c>@page</c> rules ask for.
    /// </para>
    /// </summary>
    /// <example>
    /// <code>
    /// var pdf = Document.FromHtml(html, options => options.BaseDirectory("templates")).GeneratePdf();
    /// </code>
    /// </example>
    public static Document FromHtml(string html, Action<HtmlOptions>? options = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        return new Document(document => Papira.Html.HtmlDocument.Compose(document, html, options));
    }

    /// <summary>
    /// A document that is an HTML file, read now; see <see cref="FromHtml"/>. Its pictures, style sheets and
    /// fonts are found in the folder it is in, unless the options name another.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static Document FromHtmlFile(string path, Action<HtmlOptions>? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var html = File.ReadAllText(path);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        return FromHtml(html, settings =>
        {
            if (directory is { Length: > 0 })
                settings.BaseDirectory(directory);

            options?.Invoke(settings);
        });
    }

    /// <summary>What the file says about itself: its title, its author, the language it is written in.</summary>
    public Document WithMetadata(DocumentMetadata metadata)
    {
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        return this;
    }

    /// <summary>
    /// Embeds a file in the document, for example the machine-readable XML of an invoice.
    /// Readers show attachments in their attachments panel.
    /// </summary>
    public Document WithAttachment(DocumentAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        _attachments.Add(attachment);
        return this;
    }

    /// <summary>Embeds a file with its contents read from <paramref name="data"/>.</summary>
    public Document WithAttachment(string fileName, byte[] data, string mediaType = "application/octet-stream") =>
        WithAttachment(new DocumentAttachment(fileName, data) { MediaType = mediaType });

    /// <summary>
    /// Makes the document an electronic invoice in the Factur-X / ZUGFeRD format: the pages are the invoice
    /// a person reads, and <paramref name="xml"/>, the same invoice as a Cross Industry Invoice, is embedded
    /// for software to read. The XML is embedded as <c>factur-x.xml</c> (<c>xrechnung.xml</c> for
    /// <see cref="ElectronicInvoiceProfile.XRechnung"/>), and the metadata says which profile it follows.
    /// Calling it again replaces the invoice.
    /// <para>
    /// An e-invoice is a PDF/A-3 file. A document whose settings name no standard is written as
    /// <see cref="PdfStandard.PdfA3b"/>; one that asks for <see cref="PdfStandard.PdfA3u"/> stays so; one that
    /// asks for PDF/A-2, which cannot carry the XML, cannot be written and throws
    /// <see cref="InvalidOperationException"/>, as does one that is to be encrypted.
    /// </para>
    /// <para>
    /// The XML is checked to be well-formed and a Cross Industry Invoice, and, where it names the
    /// profile it was written for, that it names <paramref name="profile"/>; it is not checked against the
    /// schema or the business rules of the profile. Run a validator over what you send.
    /// </para>
    /// </summary>
    /// <param name="xml">The invoice as Cross Industry Invoice XML. It is copied.</param>
    /// <param name="profile">The profile the XML follows.</param>
    /// <exception cref="InvalidDataException">The XML is not well-formed, not a Cross Industry Invoice, or names another profile.</exception>
    public Document WithElectronicInvoice(byte[] xml, ElectronicInvoiceProfile profile)
    {
        _invoice = new ElectronicInvoice(xml, profile);
        return this;
    }

    /// <summary>
    /// Adds a font that only this document uses, under the family its file names. The text of this document
    /// finds it before any font registered with <see cref="FontManager"/>, and no other document sees it, so
    /// documents written side by side — for different tenants, say — may each have their own font of the
    /// same name. The font may be a .ttf, .otf, .ttc, .woff or .woff2 file; the data is copied, and a file
    /// given to many documents is read only once.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public Document WithFont(byte[] data)
    {
        _fonts.Add(data ?? throw new ArgumentNullException(nameof(data)));
        return this;
    }

    /// <summary>
    /// Adds a font that only this document uses, under <paramref name="familyName"/> whatever its file calls it;
    /// see <see cref="WithFont(byte[])"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is not a valid font.</exception>
    /// <exception cref="NotSupportedException">The font has no outlines Papira can draw.</exception>
    public Document WithFont(string familyName, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(familyName);
        _fonts.Add(data ?? throw new ArgumentNullException(nameof(data)), familyName);
        return this;
    }

    /// <summary>Adds a font read from <paramref name="stream"/> that only this document uses; see <see cref="WithFont(byte[])"/>.</summary>
    public Document WithFont(Stream stream) => WithFont(ReadAll(stream));

    /// <summary>
    /// Adds a font read from <paramref name="stream"/> that only this document uses, under <paramref name="familyName"/>;
    /// see <see cref="WithFont(byte[])"/>.
    /// </summary>
    public Document WithFont(string familyName, Stream stream) => WithFont(familyName, ReadAll(stream));

    private static byte[] ReadAll(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>What the file is: the standard it conforms to, whether it is signed, locked or tagged.</summary>
    public Document WithSettings(DocumentSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        return this;
    }

    /// <summary>Writes the document and gives back the bytes of the file.</summary>
    /// <exception cref="DocumentComposeException">The document is described in a way that cannot be built.</exception>
    /// <exception cref="DocumentLayoutException">The content cannot be laid out on the pages it was given.</exception>
    public byte[] GeneratePdf()
    {
        using var stream = new MemoryStream();
        GeneratePdf(stream);
        return stream.ToArray();
    }

    /// <summary>Writes the document to a file, replacing whatever was there.</summary>
    /// <exception cref="DocumentComposeException">The document is described in a way that cannot be built.</exception>
    /// <exception cref="DocumentLayoutException">The content cannot be laid out on the pages it was given.</exception>
    public void GeneratePdf(string path)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        GeneratePdf(stream);
    }

    /// <summary>Writes the document to <paramref name="stream"/>, which is not closed.</summary>
    /// <exception cref="DocumentComposeException">The document is described in a way that cannot be built.</exception>
    /// <exception cref="DocumentLayoutException">The content cannot be laid out on the pages it was given.</exception>
    public void GeneratePdf(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var descriptor = new DocumentDescriptor();
        _compose(descriptor);
        if (descriptor.Pages.Count == 0)
            throw new DocumentComposeException("The document has no pages. Add one with document.Page(page => ...).");

        // What the markup of the document says about it fills in what the metadata given in code leaves out.
        var metadata = descriptor.Markup is { } markup
            ? _metadata with
            {
                Title = _metadata.Title ?? markup.Title,
                Author = _metadata.Author ?? markup.Author,
                Subject = _metadata.Subject ?? markup.Subject,
                Keywords = _metadata.Keywords ?? markup.Keywords,
                Creator = _metadata.Creator ?? markup.Creator,
                Language = _metadata.Language ?? markup.Language,
            }
            : _metadata;

        DocumentRenderer.Render(descriptor, metadata, _settings, _attachments, _invoice, _fonts, stream);
    }
}

/// <summary>
/// The document being described: the pages it holds and the text style they start from.
/// </summary>
public sealed class DocumentDescriptor
{
    internal List<PageDescriptor> Pages { get; } = [];
    internal TextStyle Style { get; private set; } = TextStyle.Default;

    /// <summary>What a document written as markup says about itself, for what the metadata given in code leaves out.</summary>
    internal DocumentMetadata? Markup { get; set; }

    /// <summary>Default text style for all pages.</summary>
    public DocumentDescriptor DefaultTextStyle(TextStyle style)
    {
        Style = style;
        return this;
    }

    public DocumentDescriptor DefaultTextStyle(Func<TextStyle, TextStyle> style) => DefaultTextStyle(style(TextStyle.Default));

    /// <summary>
    /// Adds a page template. Its content flows over as many physical pages as needed;
    /// call again to start a new section with a different page setup.
    /// </summary>
    public DocumentDescriptor Page(Action<PageDescriptor> page)
    {
        var descriptor = new PageDescriptor();
        page(descriptor);
        Pages.Add(descriptor);
        return this;
    }
}

/// <summary>
/// One page of a document, or rather one run of them: its size and margins, the content that flows
/// through as many pages as it needs, and the header, footer, background and foreground that are drawn
/// on each of them.
/// </summary>
public sealed class PageDescriptor
{
    internal PageSize PageSize { get; private set; } = PageSizes.A4;
    internal float LeftMargin, TopMargin, RightMargin, BottomMargin;
    internal Color? BackgroundColor { get; private set; }
    internal TextStyle Style { get; private set; } = TextStyle.Default;

    internal Slot BackgroundSlot { get; } = new();
    internal Slot ForegroundSlot { get; } = new();
    internal Slot HeaderSlot { get; } = new();
    internal Slot ContentSlot { get; } = new();
    internal Slot FooterSlot { get; } = new();

    /// <summary>Decides the size and margins of each page in place of the ones set here, where it is set.</summary>
    internal PageMaster? Master { get; set; }

    public PageDescriptor Size(PageSize size)
    {
        if (!(float.IsFinite(size.Width) && float.IsFinite(size.Height) && size.Width > 0 && size.Height > 0))
            throw new ArgumentOutOfRangeException(nameof(size), "A page is a finite number of points wide and high, greater than zero.");

        PageSize = size;
        return this;
    }

    public PageDescriptor Size(float width, float height) => Size(new PageSize(width, height));

    public PageDescriptor Margin(float value) => Margin(value, value, value, value);
    public PageDescriptor MarginHorizontal(float value) => Margin(value, TopMargin, value, BottomMargin);
    public PageDescriptor MarginVertical(float value) => Margin(LeftMargin, value, RightMargin, value);
    public PageDescriptor MarginLeft(float value) => Margin(value, TopMargin, RightMargin, BottomMargin);
    public PageDescriptor MarginTop(float value) => Margin(LeftMargin, value, RightMargin, BottomMargin);
    public PageDescriptor MarginRight(float value) => Margin(LeftMargin, TopMargin, value, BottomMargin);
    public PageDescriptor MarginBottom(float value) => Margin(LeftMargin, TopMargin, RightMargin, value);

    public PageDescriptor Margin(float left, float top, float right, float bottom)
    {
        // A margin that is not a number used to come out as a page of no size at all.
        if (!(float.IsFinite(left) && float.IsFinite(top) && float.IsFinite(right) && float.IsFinite(bottom)))
            throw new ArgumentOutOfRangeException(nameof(left), "A margin is a finite number of points.");

        (LeftMargin, TopMargin, RightMargin, BottomMargin) = (left, top, right, bottom);
        return this;
    }

    public PageDescriptor PageColor(Color color)
    {
        BackgroundColor = color;
        return this;
    }

    public PageDescriptor DefaultTextStyle(TextStyle style)
    {
        Style = style;
        return this;
    }

    public PageDescriptor DefaultTextStyle(Func<TextStyle, TextStyle> style) => DefaultTextStyle(style(TextStyle.Default));

    /// <summary>Repeated at the top of every page.</summary>
    public IContainer Header() => HeaderSlot;

    /// <summary>Main content; flows across pages.</summary>
    public IContainer Content() => ContentSlot;

    /// <summary>Repeated at the bottom of every page.</summary>
    public IContainer Footer() => FooterSlot;

    /// <summary>Full-page layer drawn behind everything else on every page (ignores margins).</summary>
    public IContainer Background() => BackgroundSlot;

    /// <summary>Full-page layer drawn above everything else on every page, e.g. a watermark (ignores margins).</summary>
    public IContainer Foreground() => ForegroundSlot;
}
