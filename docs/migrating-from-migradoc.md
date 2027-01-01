---
title: Moving from MigraDoc and PDFsharp to Papira
description: What changed in the PDFsharp licence, when to stay, and how MigraDoc documents and XGraphics drawings are written with Papira, an MIT library.
---
# Moving from MigraDoc and PDFsharp to Papira

This guide fits two kinds of code: documents generated with MigraDoc (sections, paragraphs, tables, headers and
footers), and simple pages drawn with PDFsharp's `XGraphics`, such as labels or certificates. Both can be
written with Papira, which is MIT licensed.

**Papira only writes new PDFs.** It cannot open, edit, merge, split, stamp or fill in an existing one. PDFsharp does
open, modify, merge and split files. If your code calls `PdfReader.Open`, keep PDFsharp for that part, either on its
last MIT version or under its current licence, or pick another library that reads PDFs.

## What changed in the licence

These facts were checked on 1 January 2027, in the packages' nuspec files and on PDFsharp's own sites.

| Version | Published on NuGet | Licence in the nuspec |
| --- | --- | --- |
| 6.2.4, the last stable MIT version | 6 January 2026 | `MIT` |
| 7.0.0-preview-1 | 24 March 2026 | `MIT` |
| 6.5.0 and 7.0.0-preview-2 | 14 October 2026 | `AGPL-3.0-only` |
| 6.5.1, the current stable version, and 7.0.0-preview-3 | 14 December 2026 | `AGPL-3.0-only` |

The `PDFsharp` and `PDFsharp-MigraDoc` packages changed together. From 6.5.0 the libraries are
[dual-licensed](https://docs.pdfsharp.net/General/License/License.html): AGPL, or a commercial licence. The
[pricing page](https://www.pdfsharp.com/Pricing) lists the commercial licence at €750 before tax for business
customers. It is perpetual, covers unlimited developers, projects and servers, and includes the updates of the 6.5.x
and 7.0.x lines. The same page says that closed-source products, and products under another licence, need it. Your code
also has to [select a licence](https://docs.pdfsharp.net/General/License/License-loading.html) when it starts.

So moving is not the only answer:

- **Buy the licence** if MigraDoc serves you well. For a large code base it may cost less than a rewrite.
- **Use the AGPL version** if its terms suit your project.
- **Stay on 6.2.4**, which was published under MIT. The project says 6.2 and older versions
  [get no further updates](https://www.pdfsharp.com/). On 1 January 2027, restoring it also warned about
  [known vulnerabilities](https://github.com/advisories/GHSA-846f-f764-76mx) in a dependency,
  `System.Security.Cryptography.Pkcs` 8.0.1. Referencing a newer version of that package in your project (we tried
  10.0.16) removed the warning.
- **Move to Papira** if you only generate documents and the gaps listed [below](#what-has-no-equivalent) do not
  affect you.

This is a summary, not legal advice.

## Before you start

- Papira 1.6 targets .NET 8 and .NET 10, and the next minor release will drop .NET 8. There is no build for .NET
  Framework or .NET Standard. PDFsharp 6 has a .NET Standard 2.0 build and supports .NET Framework 4.6.2.
- Papira first came out in September 2026. PDFsharp has been around since 2005 and has been used far more widely.
- Papira has no import for MigraDoc documents or MDDDL files. The layout code is rewritten by hand.

## A small invoice in both

Each block is a whole `Program.cs`. The MigraDoc and PDFsharp ones also need a font
resolver, see [Fonts](#fonts).

```csharp
// MigraDoc 6.2.4
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;

(string Item, int Quantity, decimal Price)[] lines =
[
    ("Desk lamp", 2, 45.00m),
    ("Oak shelf", 1, 120.00m),
    ("Cable tray", 4, 12.50m),
];

var document = new Document();
document.Info.Title = "Invoice 1042";

var normal = document.Styles[StyleNames.Normal]!;
normal.Font.Name = "Lato";
normal.Font.Size = 10;

var heading = document.Styles[StyleNames.Heading1]!;
heading.Font.Size = 20;
heading.Font.Bold = true;
heading.ParagraphFormat.SpaceAfter = 12;

var section = document.AddSection();
section.PageSetup.PageFormat = PageFormat.A4;
section.PageSetup.LeftMargin = Unit.FromMillimeter(20);
section.PageSetup.RightMargin = Unit.FromMillimeter(20);
section.PageSetup.TopMargin = Unit.FromMillimeter(20);
section.PageSetup.BottomMargin = Unit.FromMillimeter(25);

var footer = section.Footers.Primary.AddParagraph();
footer.Format.Alignment = ParagraphAlignment.Center;
footer.AddText("Page ");
footer.AddPageField();
footer.AddText(" of ");
footer.AddNumPagesField();

section.AddParagraph("Invoice 1042", StyleNames.Heading1);

var table = section.AddTable();
table.Borders.Bottom.Width = 0.5;
table.TopPadding = 4;
table.BottomPadding = 4;
table.AddColumn(Unit.FromMillimeter(90));
table.AddColumn(Unit.FromMillimeter(30)).Format.Alignment = ParagraphAlignment.Right;
table.AddColumn(Unit.FromMillimeter(50)).Format.Alignment = ParagraphAlignment.Right;

var header = table.AddRow();
header.HeadingFormat = true;
header.Format.Font.Bold = true;
header.Shading.Color = Colors.LightGray;
header.Cells[0].AddParagraph("Item");
header.Cells[1].AddParagraph("Quantity");
header.Cells[2].AddParagraph("Amount");

foreach (var line in lines)
{
    var row = table.AddRow();
    row.Cells[0].AddParagraph(line.Item);
    row.Cells[1].AddParagraph($"{line.Quantity}");
    row.Cells[2].AddParagraph($"€{line.Quantity * line.Price:0.00}");
}

var total = table.AddRow();
total.Format.Font.Bold = true;
total.Cells[0].MergeRight = 1;
total.Cells[0].AddParagraph("Total");
total.Cells[2].AddParagraph($"€{lines.Sum(l => l.Quantity * l.Price):0.00}");

var renderer = new PdfDocumentRenderer { Document = document };
renderer.RenderDocument();
renderer.PdfDocument.Save("invoice.pdf");
```

```csharp
// Papira 1.6.0
using Papira;

(string Item, int Quantity, decimal Price)[] lines =
[
    ("Desk lamp", 2, 45.00m),
    ("Oak shelf", 1, 120.00m),
    ("Cable tray", 4, 12.50m),
];

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A4);
    page.Margin(Unit.Millimetre(20));
    page.DefaultTextStyle(style => style.FontSize(10));

    page.Footer().AlignCenter().Text(text =>
    {
        text.Span("Page ");
        text.CurrentPageNumber();
        text.Span(" of ");
        text.TotalPages();
    });

    page.Content().Column(column =>
    {
        column.Spacing(12);
        column.Item().Text("Invoice 1042").FontSize(20).Bold().Heading(1);

        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(Unit.Millimetre(90));
                columns.ConstantColumn(Unit.Millimetre(30));
                columns.ConstantColumn(Unit.Millimetre(50));
            });

            table.Header(header =>
            {
                HeaderCell(header.Cell()).Text("Item").Bold();
                HeaderCell(header.Cell()).AlignRight().Text("Quantity").Bold();
                HeaderCell(header.Cell()).AlignRight().Text("Amount").Bold();
            });

            foreach (var line in lines)
            {
                BodyCell(table.Cell()).Text(line.Item);
                BodyCell(table.Cell()).AlignRight().Text($"{line.Quantity}");
                BodyCell(table.Cell()).AlignRight().Text($"€{line.Quantity * line.Price:0.00}");
            }

            BodyCell(table.Cell().ColumnSpan(2)).Text("Total").Bold();
            BodyCell(table.Cell()).AlignRight().Text($"€{lines.Sum(l => l.Quantity * l.Price):0.00}").Bold();
        });
    });
}))
.WithMetadata(new DocumentMetadata { Title = "Invoice 1042" })
.GeneratePdf("invoice.pdf");

// What a MigraDoc style does, a method does here.
static IContainer BodyCell(IContainer cell) => cell.BorderBottom(0.5f).PaddingVertical(4).PaddingHorizontal(3);
static IContainer HeaderCell(IContainer cell) => BodyCell(cell.Background(Colors.Grey.Lighten2));
```

The two pages look nearly the same. Three differences are worth knowing about:

- MigraDoc fills in a document object and then renders it. Papira describes the page in nested calls, and the
  description runs again each time the document is written.
- MigraDoc places the footer inside the bottom margin, at a distance of its own. In Papira, the footer stands above the
  margin and takes its height from the content, so a smaller bottom margin moves it down.
- MigraDoc lets a table stick out to the left by its cell padding, so that the text lines up with the paragraphs. In
  Papira, the edge of the table lines up, and a cell has no padding until you give it some.

## Concepts, one by one

### MigraDoc

| MigraDoc | Papira |
| --- | --- |
| `Document`, `PdfDocumentRenderer` | `Document.Create(...)` and `GeneratePdf(...)`, to a path, a `Stream` or a `byte[]` |
| `Section`, `PageSetup` | `document.Page(...)` with `Size` and `Margin`. Each call starts a new page with its own set-up, and page numbers run on. |
| `Orientation.Landscape` | `PageSizes.A4.Landscape()` |
| `AddParagraph(text)` | `column.Item().Text(text)`. Items in a `Column` follow one another and break over pages. |
| `AddFormattedText` | `Text(text => ...)` with several `text.Span(...)`, each with its own style |
| `Style`, `document.Styles` | A `TextStyle` in a variable for the text, and a C# method for padding, borders and backgrounds. There are no named styles that inherit from one another. |
| The `Normal` style | `page.DefaultTextStyle(...)` or `document.DefaultTextStyle(...)` |
| `SpaceBefore`, `SpaceAfter` | `column.Spacing(...)`, or `PaddingTop` and `PaddingBottom` |
| `Format.Alignment` | `AlignCenter()`, `AlignRight()` or `Justify()` |
| `KeepWithNext`, `KeepTogether` | `EnsureSpace(minHeight)` before a heading, `ShowEntire()` around a block |
| `AddPageBreak()` | `column.Item().PageBreak()` |
| `AddTable`, `AddColumn(width)` | `Table` with `ColumnsDefinition`. Columns may also share the width that is left (`RelativeColumn`) or fit their content (`AutoColumn`). |
| `row.HeadingFormat = true` | `table.Header(...)`, repeated on every page |
| `MergeRight = 1`, `MergeDown = 1` | `ColumnSpan(2)`, `RowSpan(2)`: the count includes the cell itself |
| `Shading`, `Borders` | `Background(...)`, `Border(...)`, `BorderColor(...)` |
| `VerticalAlignment`, `row.Height` | `AlignMiddle()` or `AlignBottom()`, `MinHeight(...)` on a cell |
| `Headers.Primary`, `Footers.Primary` | `page.Header()`, `page.Footer()` |
| `AddPageField()`, `AddNumPagesField()` | `text.CurrentPageNumber()`, `text.TotalPages()` |
| `AddDateField(format)` | `DateTime.Now.ToString(format)` |
| `AddImage(path)`, or a `base64:` string | `Image(path)` or `Image(bytes)` |
| `TextFrame` at a fixed place | `page.Background()` or `page.Foreground()` with padding; both repeat on every page |
| `AddBookmark`, internal hyperlinks | `Section(name)` and `SectionLink(name)` |
| `OutlineLevel` | `Bookmark(title, level)`, where the top level is 0 |
| `ListInfo` | `List(...)` and `NumberedList(...)` |
| `Chart` | `BarChart`, `LineChart`, `AreaChart`, `PieChart`, `ScatterChart` |
| `document.Info` | `WithMetadata(new DocumentMetadata { ... })` |
| `Unit.FromMillimeter(20)`, `"2cm"` | `Unit.Millimetre(20)`, `Unit.Centimetre(2)`. Plain numbers are points. |

`Document`, `Unit`, `Colors` and `Image` exist in both libraries, so convert one file at a time and do not import both
namespaces in it.

### PDFsharp's XGraphics

| PDFsharp | Papira |
| --- | --- |
| `document.AddPage()`, `page.Width` | `document.Page(...)`, `page.Size(width, height)`. Content that does not fit goes on to another page. |
| `DrawLine`, `DrawRectangle`, `DrawRoundedRectangle`, `DrawBezier` | `Canvas((canvas, width, height) => ...)` with `Line`, `Rectangle`, `RoundedRectangle`, `MoveTo`, `LineTo` and `CurveTo`. The origin is also the top left corner, in points. |
| `DrawEllipse` | `canvas.Circle`; draw an ellipse with `CurveTo` |
| `XPen`, `XBrush` | `canvas.Stroke(color, width)`, `canvas.Fill(color)` |
| `DrawString` at a point | The canvas draws no text. Use layout elements, or HTML with `position: absolute` as below. |
| `XTextFormatter` | `Text(...)`, which wraps and breaks over pages |
| `MeasureString` | Usually not needed, since layout does the measuring. There is no public call for it. |
| `DrawImage` | `Width(...).Image(...)` |
| `TranslateTransform`, `RotateTransform`, `ScaleTransform` | `Translate`, `Rotate`, `Scale` around any content |
| `XFont`, `IFontResolver` | `FontFamily(...)`, `FontManager.RegisterFont(path)` |

A label with text at fixed places:

```csharp
// PDFsharp 6.2.4
using PdfSharp.Drawing;
using PdfSharp.Pdf;

var document = new PdfDocument();
var page = document.AddPage();
page.Width = XUnit.FromMillimeter(100);
page.Height = XUnit.FromMillimeter(60);

using var gfx = XGraphics.FromPdfPage(page);
var bold = new XFont("Lato", 14, XFontStyleEx.Bold);
var regular = new XFont("Lato", 10);

gfx.DrawRectangle(new XPen(XColors.Black, 1), 14, 14, page.Width.Point - 28, page.Height.Point - 28);
gfx.DrawLine(new XPen(XColors.Gray, 0.5), 14, 50, page.Width.Point - 14, 50);
gfx.DrawString("Shelf B-12", bold, XBrushes.Black, new XPoint(24, 38));
gfx.DrawString("Fragile, keep upright", regular, XBrushes.Black, new XPoint(24, 72));

document.Save("label.pdf");
```

```csharp
// Papira 1.6.0
using Papira;

Document.Create(document => document.Page(page =>
{
    page.Size(Unit.Millimetre(100), Unit.Millimetre(60));

    page.Background().Canvas((canvas, width, height) =>
    {
        canvas.Rectangle(14, 14, width - 28, height - 28);
        canvas.Stroke(Colors.Black, 1);
        canvas.Line(14, 50, width - 14, 50, Colors.Grey.Medium, 0.5f);
    });

    // Text is placed by its top left corner, not by its baseline.
    page.Content().Html("""
        <div style="position: relative; height: 150pt">
          <b style="position: absolute; left: 24pt; top: 24pt; font-size: 14pt">Shelf B-12</b>
          <span style="position: absolute; left: 24pt; top: 62pt; font-size: 10pt">Fragile, keep upright</span>
        </div>
        """);
}))
.GeneratePdf("label.pdf");
```

`DrawString` with a point puts the baseline of the text there, while `top` in the HTML is the top of the line. That is why
the two numbers differ.

## Fonts

The Core build of PDFsharp finds no fonts by default: you
[write a font resolver](https://docs.pdfsharp.net/PDFsharp/Topics/Fonts/Font-Resolving.html), or on Windows switch on
its support for a few common system fonts. To run the MigraDoc and PDFsharp
examples on this page, put `Lato-Regular.ttf` and `Lato-Bold.ttf` in a
`fonts` folder and set a resolver first:

```csharp
using PdfSharp.Fonts;

GlobalFontSettings.FontResolver = new LatoResolver();

class LatoResolver : IFontResolver
{
    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        new(bold ? "Lato-Bold" : "Lato-Regular");

    public byte[]? GetFont(string faceName) => File.ReadAllBytes($"fonts/{faceName}.ttf");
}
```

Papira bundles Lato and uses it when you name no font, so the examples need nothing else. For your own fonts, turn the
resolver into calls to `FontManager.RegisterFont` or `FontManager.RegisterFontsFromDirectory`. Papira also finds fonts
installed on the machine. Register the ones you need if the output must be the same everywhere.

## What has no equivalent

- **Anything that starts from an existing PDF**: merging, splitting, stamping, filling in a form, signing a file made
  elsewhere, or placing a page of a PDF as a picture (`XPdfForm`), for example as a letterhead. Convert the letterhead
  to SVG, PNG or JPEG.
- **RTF output.** MigraDoc writes RTF as well as PDF. Papira writes only PDF.
- **MDDDL**, MigraDoc's text format for documents.
- **The preview controls** and drawing to a window or a printer with the same code (GDI+ and WPF builds).
- **Tab stops and tab leaders.** Use a `Row` or a table without borders.
- **Different headers on the first page, or on odd and even pages.** The fluent API has one header for each `Page(...)`. A
  whole document written as HTML can do it with `@page :first`, `:left` and `:right`.
- **Some page fields**: the page a bookmark is on (`AddPageRefField`), so a table of contents has links but no page
  numbers; section numbers and section page counts; Roman page numbers; `StartingNumber`. In an HTML document, page
  counters can be set and take other number styles.
- **CMYK colours.** Papira writes RGB.
- **GIF, BMP and TIFF pictures.** Papira reads JPEG, PNG and WebP. Convert the others first.
- **Dash styles, arcs, pies, splines and arbitrary clipping paths on the canvas.** An SVG drawing covers most of these.
- **Timestamps in signatures.** PDFsharp can ask a time-stamping authority for one; Papira does not.

Footnotes are missing from both: MigraDoc has a class for them but
[does not render them to PDF](https://docs.pdfsharp.net/MigraDoc/DOM/Contents/Footnotes.html).

## What you may gain

- **HTML templates.** `Document.FromHtml(html)` lays out a whole document, and `container.Html(...)` a part of one. See
  [Moving from PuppeteerSharp](migrating-from-puppeteersharp.md) for what it covers. PDFsharp
  [does not convert HTML](https://docs.pdfsharp.net/PDFsharp/Overview/FAQ.html) itself.
- **Tagged, accessible output (PDF/UA)** from the document you already describe, with `DocumentSettings.Tagged`. PDFsharp
  supports PDF/UA too, by [marking the structure](https://docs.pdfsharp.net/PDFsharp/Topics/PDF-Features/Accessibility.html)
  around your drawing calls. We found no use of that support in MigraDoc's source for 6.5.1.
- **PDF/A-2 and PDF/A-3**, chosen with `DocumentSettings.Standard`, and Factur-X / ZUGFeRD invoices. PDFsharp's
  documentation, written for 6.2,
  [describes its PDF/A support](https://docs.pdfsharp.net/PDFsharp/Topics/PDF-Features/Archiving.html) as being in a
  very early state.
- **Form fields in new documents**: text fields, checkboxes, radio buttons and dropdowns. PDFsharp's vendor sells an
  [add-on for forms](https://www.pdfsharp.com/Offers), which also fills in and flattens existing ones. Papira cannot.

The 7.0 previews of PDFsharp [add to its PDF/A and form support](https://docs.pdfsharp.net/PDFsharp/History.html), so
check the current state there if one of these is your reason to move.

Encryption and digital signatures for new documents are available in both. Papira's options are described in the
[readme](https://github.com/mertgundoganx/Papira/blob/main/README.md), together with its [limitations](https://github.com/mertgundoganx/Papira/blob/main/README.md#-limitations).

If something you use in MigraDoc is missing from this page, please
[open an issue](https://github.com/mertgundoganx/Papira/issues).
