---
title: Moving from QuestPDF to Papira
description: What is the same, renamed or missing between QuestPDF and Papira, with the edits a document needs and the licence terms of both.
---
# Moving from QuestPDF to Papira

QuestPDF and Papira both build a PDF from C# with a fluent API, and the two look alike: pages with a header,
content and footer, columns, rows, tables, and styles chained onto text. **Papira is not source-compatible with
QuestPDF, though.** Changing the `using` lines is not enough. The structure of a document usually carries over,
but lengths, colours, cell styles and document classes need edits, and several QuestPDF elements have no
counterpart.

QuestPDF is the more mature library. It was first published on NuGet in November 2020, Papira in September 2026.
If QuestPDF works for you and you are content with its licence, there may be no reason to move. Reasons that
may apply are an MIT licence, HTML templates as input, form fields, signatures, or a package with no native
files.

This page compares QuestPDF 2026.9.2 with Papira 1.6.0, as of 1 January 2027. The names in the tables were
checked by compiling them against both packages.

## The usual document

```csharp
// QuestPDF
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;   // the one that applies to you

new InvoiceDocument(1042).GeneratePdf("invoice.pdf");

public class InvoiceDocument(int number) : IDocument
{
    public DocumentMetadata GetMetadata() => new() { Title = $"Invoice {number}" };

    public void Compose(IDocumentContainer container) => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(2, Unit.Centimetre);

        page.Header().Text($"Invoice {number}").FontSize(24).SemiBold().FontColor(Colors.Blue.Medium);
        page.Content().PaddingVertical(1, Unit.Centimetre).Element(ComposeTable);
        page.Footer().AlignCenter().Text(x => { x.Span("Page "); x.CurrentPageNumber(); });
    });

    void ComposeTable(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(columns => { columns.RelativeColumn(3); columns.RelativeColumn(); });

        table.Header(header =>
        {
            header.Cell().Element(CellStyle).Text("Item").SemiBold();
            header.Cell().Element(CellStyle).AlignRight().Text("Price").SemiBold();
        });

        for (var i = 1; i <= 40; i++)
        {
            table.Cell().Element(CellStyle).Text($"Item {i}");
            table.Cell().Element(CellStyle).AlignRight().Text($"{i * 9.5m:0.00}");
        }

        static IContainer CellStyle(IContainer cell) =>
            cell.BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5);
    });
}
```

```csharp
// Papira
using Papira;

InvoiceDocument.Create(1042).GeneratePdf("invoice.pdf");

public static class InvoiceDocument
{
    public static Document Create(int number) => Document.Create(document => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(Unit.Centimetre(2));

        page.Header().Text($"Invoice {number}").FontSize(24).SemiBold().FontColor(Palette.BlueMedium);
        page.Content().PaddingVertical(Unit.Centimetre(1)).Element(ComposeTable);
        page.Footer().AlignCenter().Text(x => { x.Span("Page "); x.CurrentPageNumber(); });
    }))
    .WithMetadata(new DocumentMetadata { Title = $"Invoice {number}" });

    static void ComposeTable(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(columns => { columns.RelativeColumn(3); columns.RelativeColumn(); });

        table.Header(header =>
        {
            header.Cell().Element(CellStyle).Text("Item").SemiBold();
            header.Cell().Element(CellStyle).AlignRight().Text("Price").SemiBold();
        });

        for (var i = 1; i <= 40; i++)
        {
            table.Cell().Element(CellStyle).Text($"Item {i}");
            table.Cell().Element(CellStyle).AlignRight().Text($"{i * 9.5m:0.00}");
        }

        static IContainer CellStyle(IContainer cell) =>
            cell.BorderBottom(1).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5);
    });
}

public static class Palette
{
    public static readonly Color BlueMedium = "#2196F3";
}

public static class ContainerStyles
{
    public static IContainer Element(this IContainer container, Func<IContainer, IContainer> style) =>
        style(container);
}
```

Both use Lato at 12 points unless told otherwise, and in this example the pages break at the same rows. That is
one simple document, not a promise: compare your own output before you switch.

The next sections take the changes one at a time.

## Lengths

In Papira every length is in points and no method takes a unit. `Unit` is a set of conversion functions, so the
unit moves in front of the number:

| QuestPDF | Papira |
| --- | --- |
| `Margin(2, Unit.Centimetre)` | `Margin(Unit.Centimetre(2))` |
| `PaddingVertical(1, Unit.Centimetre)` | `PaddingVertical(Unit.Centimetre(1))` |
| `Size(21, 29.7f, Unit.Centimetre)` | `Size(Unit.Centimetre(21), Unit.Centimetre(29.7f))` |
| `Padding(10)`, `Padding(10, Unit.Point)` | `Padding(10)` |
| `Unit.Inch`, `Unit.Millimetre` | `Unit.Inch(1)`, `Unit.Millimetre(10)` |
| `Unit.Feet`, `Unit.Mil`, `Unit.Meter` | None; multiply yourself |

Where the length is a plain number, a find and replace with regular expressions does most of it:

```text
find:     (-?[\d.]+f?), Unit\.(Centimetre|Millimetre|Inch)\b
replace:  Unit.$2($1)
```

It gets `Size(width, height, unit)` wrong, because only the last number is next to the unit. Change those by hand.

## Cell styles and other `Element` methods

`.Element(Method)` works as it is when the method returns `void`. Papira 1.6.0 has no overload for a method that
returns an `IContainer`, which is how QuestPDF's cell style pattern is written. This extension method adds it, and
the two overloads work side by side:

```csharp
using Papira;

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A5).Margin(30);
    page.Content().Column(column =>
    {
        column.Item().Element(Title);                                       // returns void: built in
        column.Item().Element(Box).Text("A styled box");                    // returns IContainer: the extension
        column.Item().Element(c => Tinted(c, "#E3F2FD")).Text("In a tint"); // with an argument
    });
}))
.GeneratePdf("styles.pdf");

static void Title(IContainer container) => container.Text("Styles").FontSize(20).Bold();
static IContainer Box(IContainer container) => container.Border(1).Padding(8);
static IContainer Tinted(IContainer container, Color color) => container.Background(color).Padding(8);

public static class ContainerStyles
{
    public static IContainer Element(this IContainer container, Func<IContainer, IContainer> style) =>
        style(container);
}
```

## Colours

`Colors.Grey` has the same shades, `Lighten5` to `Darken4`, in both libraries. The others do not: in Papira
`Colors.Blue`, `Red`, `Green`, `Orange`, `Yellow` and `Purple` are single colours, so `Colors.Blue.Medium` does not
compile, and `Colors.Blue` is a slightly different blue. Keep the shades you use in a class of your own, as
`Palette` does above. A hex string converts to a `Color` in both.

Papira colours are opaque. `Colors.Transparent` does not exist, and an eight-digit value such as `"#801E88E5"`
**compiles but throws a `FormatException` when the document is written**. Search for them, and use a
lighter colour, or `.Opacity(0.5f)` on the container, which fades its content as well.

## Documents and components

There is no `IDocument` and no `IDocumentContainer`. Turn a document class into a method that returns a `Document`,
as above; `GetMetadata` becomes `WithMetadata` and `GetSettings` becomes `WithSettings`. Components stay as they are:
`IComponent` has the same `Compose(IContainer container)` method, and only `Component<T>()` has to become
`Component(new T())`.

`Placeholders` and `Placeholder()` do not exist either. Put in sample text of your own, or a grey box:

```csharp
using Papira;

const string sampleText = "The quick brown fox jumps over the lazy dog.";

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A5).Margin(30);
    page.Content().Column(column =>
    {
        column.Spacing(10);
        column.Item().Text(sampleText);
        column.Item().Height(80).Background(Colors.Grey.Lighten3).AlignCenter().AlignMiddle().Text("Chart goes here");
    });
}))
.GeneratePdf("draft.pdf");
```

## What is the same

These compiled unchanged in both, in their plain form (lengths in points, no unit):

| Area | Names |
| --- | --- |
| Page | `Size`, `Margin` and its variants, `PageColor`, `DefaultTextStyle`, `Header`, `Content`, `Footer`, `Background`, `Foreground` |
| Layout | `Column`, `Row` with `RelativeItem`, `ConstantItem` and `AutoItem`, `MultiColumn`, `Spacing`, `Padding*`, `Width`, `Height`, `Min*`, `Max*`, `Extend*`, `Align*` |
| Tables | `ColumnsDefinition`, `ConstantColumn`, `RelativeColumn`, `Header`, `Cell`, `ColumnSpan`, `RowSpan` |
| Text | `Span`, `Line`, `EmptyLine`, `CurrentPageNumber`, `TotalPages`, `FontSize`, `FontFamily`, `FontColor`, `Bold`, `SemiBold`, `Italic`, `Underline`, `LineHeight`, `Justify`, `Style(TextStyle...)` |
| Decoration | `Background`, `Border` and its sides, `BorderColor`, `CornerRadius`, `BackgroundLinearGradient`, `LineHorizontal`, `LineVertical`, `LineColor` |
| Paging and links | `PageBreak`, `ShowEntire`, `EnsureSpace`, `Hyperlink(url)`, `Section`, `SectionLink(name)` |
| Pictures | `Image(path)`, `Image(bytes)`, `Image.FromFile`, `Image.FromStream`, `Svg(path)`, `SvgImage.FromFile`, `FitWidth`, `FitHeight`, `FitArea` |
| Output | `GeneratePdf()` to a file, a stream or a `byte[]` |

## What has another name

| QuestPDF | Papira |
| --- | --- |
| `using QuestPDF.Fluent;` and the others | `using Papira;` |
| `QuestPDF.Settings.License = ...` | Delete the line |
| `Border(1, color)` | `Border(1).BorderColor(color)` |
| `Shadow(new BoxShadowStyle { ... })` | `Shadow(offsetX, offsetY, blur, color, opacity, spread)` |
| `ScaleHorizontal(2)`, `ScaleVertical(2)` | `Scale(2, 1)`, `Scale(1, 2)` |
| `OffsetX(5)`, `OffsetY(5)` | `Translate(5, 0)`, `Translate(0, 5)` |
| `RotateLayoutClockwise()`, `RotateLayoutCounterclockwise()` | `RotateRight()`, `RotateLeft()` |
| `ShowIf(condition)` | A C# `if` around the item |
| `PreventPageBreak()` | `ShowEntire()`, if the content is shorter than a page; `EnsureSpace(height)` if it may be longer |
| `text.Hyperlink("label", url)` | `text.Span("label").Hyperlink(url)` |
| `text.SectionLink("label", name)` | `text.Span("label").SectionLink(name)` |
| `.ExtraBold()`, `.NormalWeight()` on text | `.FontWeight(FontWeight.ExtraBold)`, `.FontWeight(FontWeight.Normal)` |
| `.DecorationWavy()` and the others | `.DecorationStyle(TextDecorationStyle.Wavy)` |
| `.DirectionFromRightToLeft()` on text | `.RightToLeft()` |
| `Color.FromRGB(r, g, b)` | `new Color(r, g, b)` |
| `.EnableFontFeature("tnum")` | `TextStyle.Default.FontFeatures("tnum")`, passed to `.Style(...)` |
| `Image(stream)` | `Image(Image.FromStream(stream))` |
| `Image.FromBinaryData(bytes)` | `Image.FromBytes(bytes)` |
| `FitUnproportionally()` | `Stretch()` |
| `Svg(markup)`, `SvgImage.FromText(markup)` | `Svg(SvgImage.FromString(markup))`; `Svg(string)` takes only a path |
| `MultiColumn`: `BalanceHeight()`, `Spacer()` | Balanced already; `Balance(false)` fills one column after the other, as QuestPDF does by default. `Divider()` draws a line between columns. |
| `FontManager.RegisterFontFromFile`, `RegisterFontFromStream`, `RegisterFontFromBinaryData` | `FontManager.RegisterFont(...)` |
| `PageSizes.B5`, `Tabloid` and others | `A3` to `A6`, `Letter` and `Legal` are defined; otherwise `Size(width, height)` |
| `SemanticHeading1()` | `.Heading(1)` on the text |
| `SemanticImage("...")` | `.Alt("...")` on the image |
| `SemanticIgnore()` | `Decoration()` |
| `PDFA_Conformance`, `PDFUA_Conformance` | `DocumentSettings { Standard = PdfStandard.PdfA3b, Tagged = true }` |
| `CompressDocument` | `DocumentSettings { Compression = PdfCompression.Optimal }` |
| `DocumentOperation...Encrypt(...)` | `DocumentSettings { Encryption = new PdfEncryptionSettings { ... } }` |

## What is missing, and the nearest thing

| QuestPDF | In Papira 1.6.0 |
| --- | --- |
| `Decoration(...)` with `Before` and `After` | Papira's `Decoration()` means something else. A one-column table with a `Header` repeats what is above the content; nothing repeats below it. |
| `table.Footer(...)` | No repeating table footer. Put totals in the last row. |
| `Cell().Row(n).Column(n)`, overlapping cells | No. Cells are placed in order, around the spans before them. |
| `Layers`, `ZIndex`, `Unconstrained` | `page.Background()` and `page.Foreground()` for whole pages, `BackgroundImage` behind one container |
| `Inlined` | None in the fluent API. A piece of `Html(...)` with `display: inline-block` wraps in the same way. |
| `ShowOnce`, `SkipOnce`, `ShowIf(context => ...)` | None in the fluent API. In a document made from HTML, `@page :first` has margin boxes of its own. |
| `Repeat`, `StopPaging`, `Dynamic`, `Lazy`, `CaptureContentPosition` | No |
| `FlipHorizontal`, `FlipVertical`, `FlipOver` | None in the fluent API, and a negative `Scale` draws nothing. A piece of `Html(...)` with `transform: scaleX(-1)` is mirrored. |
| `ContentFromRightToLeft()` | No. `.RightToLeft()` sets the direction of text, not of rows and tables. |
| `AspectRatio`, `Shrink`, `ScaleToFit` | No. Set the width and height yourself. |
| `ContinuousSize`, `MinSize`, `MaxSize` | No. Pages have a fixed size. |
| `ClampLines`, `ParagraphSpacing`, `ParagraphFirstLineIndentation`, `text.Element(...)` | None in the fluent API |
| Page number formats and page numbers within a section | `CurrentPageNumber` and `TotalPages` only |
| `LineDashPattern`, gradients on lines and borders, a radius for one corner | None in the fluent API |
| `Image(size => ...)`, `Svg(size => ...)` | `Canvas((canvas, width, height) => ...)` draws shapes to fit the space |
| `Document.Merge(...)` | Call `document.Page(...)` once for each part. The page numbers run on through all of them. |
| `DocumentOperation` on existing files | No. Papira cannot open a PDF. |
| `GenerateImages`, `GenerateSvg` | No. Papira writes only PDF. |
| `ShowInCompanion`, `GeneratePdfAndShow`, `DebugArea`, `DebugPointer` | No |

A caption that repeats above content that runs over several pages:

```csharp
using Papira;

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A5).Margin(30);
    page.Content().Table(table =>
    {
        table.ColumnsDefinition(columns => columns.RelativeColumn());
        table.Header(header => header.Cell().PaddingBottom(10).Text("Customer instructions").Bold());
        table.Cell().Text(string.Join(" ", Enumerable.Repeat("Please wrap the item in gift paper.", 150)));
    });
}))
.GeneratePdf("instructions.pdf");
```

A header that is left out on the first page, in a document made from HTML:

```csharp
using Papira;

const string style = """
    @page { size: A5; margin: 20mm; @top-left { content: "Annual report"; } }
    @page :first { @top-left { content: none; } }
    """;
var body = string.Concat(Enumerable.Repeat("<p>A paragraph of the report.</p>", 60));

Document.FromHtml($"<style>{style}</style><h1>Annual report</h1>{body}").GeneratePdf("report.pdf");
```

## What compiles but behaves differently

The compiler does not find these, so look for them yourself. The eight-digit colours above are another.

- **Letter and word spacing.** QuestPDF takes a share of the font size, Papira takes points. `LetterSpacing(0.1f)`
  on 20-point text becomes `LetterSpacing(2)`. Left as it is, the spacing all but disappears.
- **Content taller than a fixed `Height`.** QuestPDF carries it on to the next page. Papira cuts it off at the
  bottom of the box, without an error. Use `MinHeight` where the text may grow.
- **Content that is too wide.** QuestPDF throws a `DocumentLayoutException`. Papira throws one for a `Row` whose
  items are too wide together, but lets a wide box or table hang over the edge. Something too tall for an empty
  page that cannot be split throws in both.
- **Missing fonts and characters.** QuestPDF throws by default when a font family or a character is not available.
  Papira sets the text in another font, and leaves out a character that no font has. Check the output for names in
  scripts your fonts do not cover.
- **Installed fonts.** QuestPDF ignores the fonts of the machine unless you turn them on; Papira uses them unless
  you set `FontManager.UseSystemFonts = false`. QuestPDF also loads font files it finds beside the application.
  Papira does not: call `FontManager.RegisterFontsFromDirectory(...)`.
- **The order of border and corner calls.** QuestPDF takes `Border`, `BorderColor`, `CornerRadius` and `Background`
  in any order. In Papira `BorderColor` has to follow `Border` directly, or a `DocumentComposeException` is thrown
  when the document is written. `CornerRadius` has to come before the background and border it rounds:
  `Background(color).CornerRadius(8)` leaves the corners square, `CornerRadius(8).Background(color)` rounds them.
- **Rotation.** `Rotate(angle)` turns the content around its own centre in QuestPDF, and around the centre of the
  space it is given in Papira. They agree when the content fills that space; otherwise it ends up elsewhere.
- **Columns of text.** `MultiColumn` makes its columns equally long in Papira unless you call `Balance(false)`.
- **Empty boxes.** Padding around nothing takes no room in Papira. Use `Height` for a gap.

## What QuestPDF has that Papira does not

- **The Companion App**, a live preview with hot reload and inspection of the layout. With Papira you write the
  file and open it.
- **Work on existing PDFs**: merging, choosing pages, overlays, attachments, encryption and decryption.
- **Images (PNG, JPEG, WebP) and SVG as output**, one for each page.
- **More layout elements** and finer control, as the table above shows, and layout errors that can name the element
  at fault.
- **More conformance levels**: PDF/A-2a and 3a as well as the b and u levels. Papira has only b and u.
- **More platforms**: .NET 5 and newer and .NET Framework 4.6.2 and newer. Papira 1.6.0 needs .NET 8 or newer, and
  its next minor release will drop .NET 8.
- **Years of use**, far more users, paid support, and extensive documentation. Papira is young, has one maintainer
  and has been tried on far fewer real documents.

## What Papira has that QuestPDF does not

- **HTML and CSS as input**, for a whole document or for a piece of a page
  (see [HTML templates](https://github.com/mertgundoganx/Papira/blob/main/README.md#-html-templates)).
- **Form fields**: text fields, checkboxes, radio buttons and dropdowns. Basic support is on
  [QuestPDF's roadmap](https://www.questpdf.com/roadmap.html).
- **Digital signatures** with an X.509 certificate, also on QuestPDF's roadmap.
- **Charts, QR codes and Code 128 barcodes** in the package. QuestPDF's documentation shows how to add them with
  ScottPlot and ZXing.Net, which offer more kinds of both.
- **Factur-X / ZUGFeRD in one call**, `WithElectronicInvoice`. QuestPDF supports these too, by attaching the XML and
  supplying the metadata.
- **No native files.** QuestPDF's package contains native builds of Skia and qpdf for Windows, Linux and macOS, so
  it runs on the systems and architectures it has a build for. Papira is managed code only.

## Licences

Papira is under the [MIT licence](https://github.com/mertgundoganx/Papira/blob/main/LICENSE).

QuestPDF's source is public, under a licence of its own. According to its
[pricing page](https://www.questpdf.com/pricing.html) and
[License Selection Guide](https://www.questpdf.com/license/guide.html) (version 3.0, effective 6 July 2026), read on
1 January 2027:

- The Community licence is free, commercial use included, for individuals and organisations with annual gross
  revenue under 1,000,000 US dollars, for individuals learning or evaluating it, and for qualifying charities, academic institutions and open-source projects.
- Public-sector bodies, other than qualifying academic institutions, and publicly traded companies need a paid
  licence whatever their revenue.
- Professional costs 1,999 US dollars plus tax for one company and a year of updates, Enterprise 4,999 for a
  corporate group. Both cover any number of developers, and the versions released during the term may be used for
  good.
- All licences have the same features, and there is no licence key.

These terms can change, and this is a summary rather than legal advice. Read the originals before you decide. If
you qualify for the Community licence, price is not a reason to move.
