![Papira](https://raw.githubusercontent.com/mertgundoganx/Papira/main/assets/logo.png)

# Papira

**Build PDFs in C#, or from the HTML templates you already have** — no browser, no native libraries, no
third-party packages, and an MIT licence whatever the size of your company.

[Documentation](https://mertgundoganx.github.io/Papira/) · [HTML to PDF](https://mertgundoganx.github.io/Papira/html-to-pdf.html) · [Compared with QuestPDF, MigraDoc and PuppeteerSharp](https://mertgundoganx.github.io/Papira/comparison.html)

[![CI](https://github.com/mertgundoganx/Papira/actions/workflows/ci.yml/badge.svg)](https://github.com/mertgundoganx/Papira/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Papira.svg)](https://www.nuget.org/packages/Papira)
[![Downloads](https://img.shields.io/nuget/dt/Papira.svg)](https://www.nuget.org/packages/Papira)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/mertgundoganx/Papira/blob/main/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%2010.0-512BD4)](https://dotnet.microsoft.com/)

---

Papira builds PDF documents from C# with a fluent layout API — or from the HTML templates you already
have. Everything is part of the library: the PDF writer, the TrueType parser, the font subsetter, the
image decoders, the text shaper and the layout engine.

```csharp
using Papira;

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A4).Margin(40);
    page.Content().Text("Merhaba, dünya!").FontSize(24).Bold();
}))
.GeneratePdf("hello.pdf");
```

![An invoice and a report made with Papira](https://raw.githubusercontent.com/mertgundoganx/Papira/main/assets/samples.png)

*The two ways round: an invoice written in C#, and a report laid out from an HTML template. Both come out
of [the samples in this repository](#-samples).*

## ✨ What you get

|  |  |
| --- | --- |
| ⚡ **Fast** | About **0.7 ms** for a two-page invoice on a single core, and **thousands a second** across a machine's cores |
| 🪶 **Nothing to install** | One package, **zero dependencies**, no browser and no native binaries — it runs in a scratch container |
| 🔤 **Real typography** | Kerning and ligatures from the font itself, fonts embedded as subsets, text that stays selectable and searchable |
| 🌍 **Every writing system** | Right-to-left, cursive Arabic, the nine scripts of India, and colour emoji — compared glyph by glyph with HarfBuzz |
| 🌐 **Your HTML templates** | Flexible boxes, grids, tables, pictures, style sheets — laid out [close to what Chrome prints](https://github.com/mertgundoganx/Papira/blob/main/tools/chrome-parity/RESULTS.md) |
| ♿ **Accessible** | One setting writes the structure beside the pages; the output passes **PDF/UA-1** |
| 🗄️ **Archivable** | **PDF/A-2b/2u** and **PDF/A-3b/3u**, with attachments, and **Factur-X / ZUGFeRD** e-invoices |
| ✍️ **Signed and sealed** | Sign with a certificate as the file is written, or lock it with AES-256 |
| 🧾 **Fillable forms** | Text fields, checkboxes, radio buttons and dropdowns, drawn by Papira so every viewer shows the same thing |
| 📐 **The same everywhere** | The bundled font is the default, and identical input gives byte-identical output |
| 🆓 **Free for any use** | MIT, commercial use included |

Runs on **.NET 8**, **.NET 10** and **.NET 11**. Trimming and Native AOT compatible — and checked on every build.

## 📊 Numbers

Measured on one core of an ordinary laptop processor, with a two-page invoice of twenty line items:

| | |
| --- | --- |
| 📄 One document | **0.4–0.7 ms**, about **25–40 KB** of PDF |
| 🧵 Across eight cores | **~4,000 documents a second** |
| 🧠 Memory | **~385 KB** allocated a document; a process that has written thousands sits at **~12 MB** |
| ❄️ First document in a fresh process | **~100 ms**, or **~44 ms** compiled ahead of time — the font is read once |
| 📦 Package | **4.7 MB**, no dependencies |
| 🏗️ Native binary | **~13 MB**, standalone: no .NET runtime on the machine |

And how far the output has been checked against something else:

| | |
| --- | --- |
| ✅ Tests | **1,688**, run on .NET 8, 10 and 11, on Linux, macOS and Windows, and in a container with no fonts at all |
| 🌐 Against Chrome | **8 templates**, word by word, with [a tool you can run](https://github.com/mertgundoganx/Papira/blob/main/tools/chrome-parity/README.md): the same pages, 95 words in 100 within 0.1 pt across and 0.5 pt down. [One table is off by up to 17.6 pt](https://github.com/mertgundoganx/Papira/blob/main/tools/chrome-parity/RESULTS.md) |
| 🔠 Against HarfBuzz | Tens of thousands of lines of Arabic, Hebrew and Indic text, glyph by glyph |
| 📜 Against veraPDF and Mustang | PDF/A-2b, PDF/A-3b, PDF/A-3u and PDF/UA-1, and a Factur-X invoice, on every build |
| 🔍 Against the Unicode tests | Both bidirectional conformance files — **861,948 cases**, on every build |
| 🖼️ Against libwebp and fontTools | 229 pictures and 6,888 glyph outlines, identical |

## ⚖️ Compared with other libraries

| | Papira | QuestPDF | PDFsharp / MigraDoc | PuppeteerSharp |
| --- | --- | --- | --- | --- |
| Licence | MIT | Its own; paid above 1M USD revenue | AGPL or paid since 6.5 | MIT |
| Needs at run time | Nothing | Native libraries | Managed packages | A browser |
| HTML input | Yes | No | No | Yes, with JavaScript |
| Opens or merges existing PDFs | **No** | In part | Yes | No |
| Forms and signatures | Both | Neither yet | Signatures, limited forms | Neither |
| First release | 2026 | 2020 | 2005 | 2017 |

As of January 2027. [The full comparison](https://mertgundoganx.github.io/Papira/comparison.html) has sources and says when another library is the
better choice. Guides for moving: [from MigraDoc and PDFsharp](https://mertgundoganx.github.io/Papira/migrating-from-migradoc.html), [from
QuestPDF](https://mertgundoganx.github.io/Papira/migrating-from-questpdf.html), [from PuppeteerSharp](https://mertgundoganx.github.io/Papira/migrating-from-puppeteersharp.html).

## 📚 Contents

**Getting started** · [Installation](#-installation) · [Quick start](#-quick-start) · [Layout building blocks](#-layout-building-blocks)

**Content** · [Lists and tables](#-lists-and-merged-table-cells) · [Graphics](#-graphics) · [Charts](#-charts) · [QR codes and barcodes](#-qr-codes-and-barcodes) · [Fillable forms](#-fillable-forms) · [Images](#-images) · [SVG drawings](#-svg-drawings)

**Templates** · [HTML templates](#-html-templates) · [Whole documents from HTML](#-whole-documents-from-html) · [The page number and remote pictures](#-the-page-number-and-pictures-from-the-network) · [How close it is to a browser](#-how-close-it-is-to-a-browser)

**Files that have to hold up** · [Accessible documents](#-accessible-documents) · [Archiving, attachments and encryption](#-archiving-attachments-and-encryption) · [Signing](#-signing)

**Text** · [Right-to-left and cursive](#-right-to-left-and-cursive-text) · [Scripts of India](#-scripts-of-india) · [Colour emoji](#-colour-emoji) · [Fonts](#-fonts)

**Running it** · [Is Papira right for you?](#-is-papira-right-for-you) · [In production](#-in-production) · [Performance tips](#-performance-tips) · [Samples](#-samples) · [Limitations](#-limitations) · [Versions and support](#-versions-and-support)

## 📦 Installation

```bash
dotnet add package Papira
```

## 🚀 Quick start

```csharp
using Papira;

var items = new[] { (Name: "Notebook", Price: 12.50m), (Name: "Pen", Price: 1.20m) };

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A4);
    page.Margin(40);
    page.DefaultTextStyle(s => s.FontSize(10));

    page.Header().Text("Invoice #123").FontSize(20).Bold();

    page.Content().PaddingVertical(20).Column(column =>
    {
        column.Spacing(10);
        column.Item().Text("Thank you for your order!");

        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(3);
                columns.RelativeColumn();
            });

            table.Header(header =>
            {
                header.Cell().Background(Colors.Grey.Lighten3).Padding(5).Text("Product").Bold();
                header.Cell().Background(Colors.Grey.Lighten3).Padding(5).AlignRight().Text("Price").Bold();
            });

            foreach (var item in items)
            {
                table.Cell().BorderBottom(0.5f).Padding(5).Text(item.Name);
                table.Cell().BorderBottom(0.5f).Padding(5).AlignRight().Text(item.Price.ToString("C"));
            }
        });
    });

    page.Footer().AlignCenter().Text(text =>
    {
        text.Span("Page ");
        text.CurrentPageNumber();
        text.Span(" of ");
        text.TotalPages();
    });
}))
.GeneratePdf("invoice.pdf");
```

`GeneratePdf()` returns a `byte[]`. `GeneratePdf(Stream)` writes to any stream, such as an ASP.NET Core response body.

Content flows across pages automatically. Table headers repeat on every page, and text, columns and tables split where the page ends.

## 🧱 Layout building blocks

| Category | API |
|---|---|
| Structure | `Column`, `Row` (`RelativeItem`, `ConstantItem`, `AutoItem`), `Table` (`ColumnsDefinition`, `Header`, `Cell().ColumnSpan(n)`, `Cell().RowSpan(n)`), `List`, `NumberedList`, `MultiColumn` (`Columns(n)`, `Spacing`, `Divider`, `Balance`, `Content()`: newspaper columns, balanced where the content ends) |
| Text | `Text("...")`, `Text(t => { t.Span(...); t.CurrentPageNumber(); t.TotalPages(); })`, `AlignLeft/Center/Right`, `Justify`, `LineHeight`, `LetterSpacing`, `WordSpacing`, `Underline`, `Strikethrough`, `Overline` and their `DecorationColor`/`DecorationStyle`/`DecorationThickness`/`UnderlineOffset`, `Subscript`, `Superscript`, `BaselineShift`, `BackgroundColor` on a span, font weights, italic, `Direction`/`RightToLeft` |
| Spacing and size | `Padding*`, `Width`, `Height`, `MinWidth`/`MaxWidth`, `MinHeight`/`MaxHeight`, `Extend*` |
| Decoration | `Background`, `Border*` with `BorderColor`, `LineHorizontal`, `LineVertical` |
| Positioning | `AlignLeft/Center/Right`, `AlignTop/Middle/Bottom` |
| Paging | `PageBreak`, `ShowEntire` (never split), `EnsureSpace(minHeight)` (keep a heading with the content that follows) |
| Page | `Size`, `Margin*`, `PageColor`, `Header`/`Content`/`Footer`, `Background`/`Foreground` full-page layers (for example watermarks), several `Page(...)` sections with different setups |
| Graphics | `CornerRadius`, `Opacity`, `Rotate`/`RotateLeft`/`RotateRight`, `Scale`, `Translate`, `Skew`, `BackgroundLinearGradient`, `BackgroundRadialGradient` (colours or `GradientStop`s), `BackgroundImage` (a picture or an SVG, sized, placed and repeated), `Canvas` for custom vector drawing |
| Codes | `QrCode(text)`, `Barcode(text)` (Code 128) |
| Navigation | `Hyperlink(url)`, `Section(name)` with `SectionLink(name)`, `Bookmark(title, level)` for the outline panel |
| Images | `Image(...)` with `FitWidth` (default), `FitHeight`, `FitArea`. JPEG, PNG (all color types and bit depths, transparency, interlacing) and WebP (lossy and lossless, with transparency) |
| Vector drawings | `Svg(...)` for SVG logos, icons and charts, with the same `FitWidth`/`FitHeight`/`FitArea` options |
| Reuse | `Element(c => ...)`, `Component(IComponent)`, `DefaultTextStyle(...)` on the document, a page or any container |

All sizes are in points (1/72 inch). Use `Unit.Millimetre(...)`, `Unit.Centimetre(...)` or `Unit.Inch(...)` to convert.

### 📋 Lists and merged table cells

```csharp
container.NumberedList(list =>
{
    list.Item().Text("First step");
    list.Item().Column(item =>
    {
        item.Item().Text("Second step, with details:");
        item.Item().List(inner => inner.Item().Text("A nested bullet"));
    });
});

table.Cell().RowSpan(2).Text("Spans two rows");
table.Cell().ColumnSpan(2).Text("Spans two columns");
```

Rows connected by a row span are kept together: if they don't fit on the page, they move to the next one as a group.

### 🎨 Graphics

```csharp
container.CornerRadius(8).Background(Colors.Blue);                       // rounded, and the content is clipped
container.Opacity(0.4f).Background(Colors.Green);
container.Shadow(0, 2, 6, Colors.Black, opacity: 0.2f)                   // moved, softened, and behind
    .CornerRadius(8).Background(Colors.White);
container.BackgroundLinearGradient(90, Colors.Blue, Colors.Purple);      // 0° left to right, 90° top to bottom
container.BackgroundLinearGradient(0,                                     // stops where you put them
    new GradientStop(0, Colors.Blue), new GradientStop(0.25f, Colors.Purple), new GradientStop(1, Colors.Red, 0.5f));
container.BackgroundImage(Image.FromFile("paper.png"), b => b.Size(40, 40).Repeat());   // tiled, embedded once
container.Translate(10, 5).Skew(-10, 0).Text("Slanted");                 // moved and slanted, layout unchanged
container.RotateLeft().Text("Vertical heading");                         // swaps width and height
container.Rotate(-20).Text("DRAFT");                                     // keeps the layout size

container.Height(80).Canvas((canvas, width, height) =>
{
    canvas.RoundedRectangle(0, 0, width, height / 2, 4);
    canvas.Fill(Colors.Blue);
    canvas.Circle(width / 2, height / 2, 10);
    canvas.FillAndStroke(Colors.Yellow, Colors.Orange, 2);
    canvas.Line(0, height, width, height, Colors.Grey.Darken1);
});
```

### 📈 Charts

Bar, line, area, pie and scatter charts are drawn by Papira itself — vector shapes and real, selectable text in the document's fonts, with no browser or JavaScript chart library behind them.

```csharp
container.Height(220).BarChart(chart => chart
    .Title("Revenue")
    .Categories("Q1", "Q2", "Q3", "Q4")
    .Series("2025", 182, 214, 198, 251)
    .Series("2026", [205, 238, 226, 289], Colors.Green)
    .ValueFormat("N0")
    .DataLabels());

container.LineChart(chart => chart
    .Categories("Jan", "Feb", "Mar", "Apr")
    .Series("Web", 12.1, 12.8, 13.9, 15.2)
    .Series("Mobile", [8.4, 9.0, null, 11.6])   // null leaves a gap
    .Smooth()
    .Markers());

container.Height(180).PieChart(chart => chart
    .Slice("Salaries", 540).Slice("Rent", 96).Slice("Marketing", 120)
    .Donut()
    .Labels(PieLabels.Name | PieLabels.Percent));
```

- **Kinds:** `BarChart` (upright or `.Horizontal()`, side by side, `.Stacked()` or `.StackedPercent()`, with optional `.LineSeries(...)` drawn over the bars), `LineChart` (straight or `.Smooth()` curves that never overshoot, optional `.Markers()`), `AreaChart` (overlapping or `.Stacked()`), `PieChart` (and `.Donut()`), `ScatterChart`.
- **Axes** get round ticks (steps of 1, 2 or 5) and light gridlines; `.ValueRange(min, max)`, `.ValueAxisTitle(...)`, `.CategoryAxisTitle(...)` and `.Gridlines(false)` change them. Negative values hang below the zero line.
- **Numbers** are written with a .NET format string — `.ValueFormat("C0")`, `.PercentFormat("0.0%")` — in the **invariant culture** unless `.Culture(...)` gives another, so a document comes out the same on every machine.
- **Labels** that don't fit side by side break into two lines, end in an ellipsis, or turn 45° and thin out; they never overlap. Data labels (`.DataLabels()`) are written only where they fit.
- **Legend** at the bottom when there are two or more series, or wherever `.Legend(LegendPosition.Top | Bottom | Right | None)` puts it; **colours** come from an eight-colour palette that people with colour blindness can tell apart, or from `.Palette(...)` and the colour of each series.
- **Text** follows the default text style around the chart and its own `.DefaultTextStyle(...)`; labels are drawn at four fifths of that size unless it sets one.
- **Size:** a chart is as wide as its container and as tall as a `Height` set on it (padding, borders and backgrounds may stand between), or `.AspectRatio(...)` × its width (0.6 by default). It never splits over two pages.
- **Accessible:** in a tagged document a chart is a figure; `.Alt("...")` says what it shows, and its title is used when there is none.
- Values must be finite — `NaN` and infinities throw an `ArgumentException` — and a chart holds at most 64 series, 10,000 categories and 100,000 values.

### 🔳 QR codes and barcodes

```csharp
container.Width(90).QrCode("https://example.com/invoice/123");
container.Width(90).QrCode(payload, QrErrorCorrection.High);   // survives more damage
container.Height(40).Barcode("PAP-2026-000123");               // Code 128
```

QR codes use the smallest version that fits and the best mask, and include the quiet zone needed for scanning. The encoder is verified by decoding its output with an independent reader.

### 🧾 Fillable forms

![A fillable form made with Papira](https://raw.githubusercontent.com/mertgundoganx/Papira/main/assets/sample-form.png)

```csharp
container.TextField("name").Tooltip("Your full name").Required();
container.TextField("notes").Multiline().MaxLength(400);
container.Dropdown("city", "İstanbul", "Ankara", "İzmir").Value("İstanbul");
container.Checkbox("terms").Tooltip("I accept the terms");

// One of a group: the buttons share a name and differ in what they stand for.
container.Radio("payment", "card").Checked();
container.Radio("payment", "transfer");

// A place to sign, by hand or on screen.
container.SignatureField("approval").Tooltip("Approved by");
```

The reader fills these in on screen and saves the file, or prints it and fills it in by hand. Papira
draws every field itself — the frame, the value, the tick — so a form looks and prints the same in
every viewer. Files that leave this to the viewer (`/NeedAppearances`) come out blank in some of them,
and are not allowed in PDF/A at all.

Every field has a name of its own, which is what identifies it in the filled-in form, and a `Tooltip`
saying what it is for; a tagged document needs that tooltip, so Papira falls back to the name. Fields
also take `ReadOnly()`, `Height(...)`, `BackgroundColor(...)` and `BorderColor(...)`. A field belongs
in the content of a page: one placed in a header or footer would repeat on every page, which a form
cannot express, and Papira says so rather than writing a broken file.

### ♿ Accessible documents

```csharp
Document.Create(...)
    .WithMetadata(new DocumentMetadata { Title = "Annual report", Language = "en" })
    .WithSettings(new DocumentSettings { Tagged = true })
    .GeneratePdf("report.pdf");
```

A tagged document carries its structure beside its pages, and that structure is what a screen reader
follows. Papira builds it from the document itself:

| What you write | What the reader is told |
| --- | --- |
| `Text("...")` | a paragraph |
| `Text("...").Heading(1)` … `Heading(6)` | a heading of that level, which readers navigate by |
| `Table(...)` with a `Header` | a table, its rows, and header cells that say which column they head |
| `List(...)` / `NumberedList(...)` | a list, its items, and each marker beside its text |
| `Image(...).Alt("...")` / `Svg(...).Alt("...")` | a figure with the words that replace it |
| `Hyperlink(...)` | a link, with the address it opens |
| `TextField(...)` / `Checkbox(...)` / `Dropdown(...)` | a form field, with what it is for and what it holds |
| `Html(...)` | the structure the markup itself carries: headings, lists, tables, links |
| Header, footer, watermarks, borders, backgrounds | nothing: they are marked as decoration and skipped |

Set `Language` to the language of the text, give every picture an `Alt`, and use `Heading` rather than
just a larger font: those three are what separate a file that passes from one that helps.

CI validates the accessible sample and the form sample against PDF/UA-1 with veraPDF, and PDF/A-3b on
the same file.

## 🌐 HTML templates

```csharp
container.Html(html);                                   // markup you have in hand
container.HtmlFile("templates/invoice.html");           // a file, with its folder for pictures

container.Html(html, options => options
    .StyleSheet(File.ReadAllText("invoice.css"))        // a style sheet beside the markup
    .Resource("logo", companyLogo)                      // <img src="logo"> draws this image
    .Font("Brand", brandWoff2)                          // font-family: Brand, for this markup only
    .BaseDirectory("templates")                         // the one folder files are read from
    .AllowRemoteImages(TimeSpan.FromSeconds(10))        // and pictures from http(s), see below
    .AllowRemoteStyleSheets()                           // <link rel="stylesheet" href="https://…">
    .Zoom(1.7f));                                       // everything 1.7 times the size
```

A template engine of your choice fills the markup in; Papira lays it out. The markup becomes ordinary
Papira elements, so it paginates, and takes part in a tagged document, like anything else — a report
written as HTML comes out as an accessible PDF, with its headings, lists and tables intact.

This is a document formatter, not a browser: there is no JavaScript, and nothing is fetched but the
pictures you allow. What it does cover is what document templates are written in.

| Supported | Not supported |
| --- | --- |
| Headings, paragraphs, `div`, `section`, `blockquote`, `pre`, `hr`, `br` | `JavaScript` |
| `float: left` and `right` (and `align` on a picture or a table) with `clear`: lines and inline content flow around floats line by line, floats stack side by side and drop below one another, a box with a formatting context of its own (`overflow: hidden`, `display: flow-root`, a table, a flexible box) stands beside them, only such a box grows to hold its floats, the `::after { clear: both }` clearfix works, and a float too tall for the room left moves to the next page or carries on there, as Chrome prints it | `shape-outside`; `<br clear>`; list markers stay where they are beside a float |
| Multi-column boxes: `columns`, `column-count`, `column-width`, `column-gap`, `column-rule`, `column-fill`, `column-span: all`, `break-before: column`, `break-inside: avoid`; the content fills the columns of a page, goes on to the next, and is balanced where it ends, as Chrome prints it; margins are cut off where a column breaks | `orphans` and `widows`; `column-span` on anything but the box's own children; columns nested more than eight deep are one column, more than two deep are not balanced |
| `display: flex` and `inline-flex` with every direction (`row-reverse`, `column-reverse`), `flex-wrap` (`wrap-reverse` too), `justify-content`, `align-items`, `align-self`, `align-content`, `order`, `gap`, `flex`/`flex-grow`/`flex-shrink`/`flex-basis`, `margin: auto` on items, baselines, items no narrower than their content; wrapped lines and tall items run over pages | A column with a height of its own, or one that wraps, is laid out on one page |
| `display: grid` and `inline-grid` with `grid-template-columns`/`-rows`/`-areas`, `grid-template` and `grid` shorthands, every track size (`fr`, lengths, percentages, `auto`, `min-content`, `max-content`, `fit-content()`, `minmax()`), `repeat()` with `auto-fill`/`auto-fit`, named and numbered lines (negative ones and `span` too), `grid-area`/`-row`/`-column`, `grid-auto-rows`/`-columns`, `grid-auto-flow` (`row`, `column`, `dense`), gaps, `justify-`/`align-`/`place-` `items`, `self` and `content`; tracks sized as the CSS algorithm sizes them, items that span tracks included; rows run over pages as Chrome breaks them | Subgrid, masonry |
| `position: relative` and `absolute`, offsets from any edge as a length or a share of the box, negative ones included; `fixed`, repeated on every page of a [whole document](#-whole-documents-from-html) | `position: sticky`; in a container, `fixed` is placed like `absolute` |
| `display: inline-block`, which keeps its size, padding and background and stands in the line of the text as a word does, aligned, wrapped and broken with it; `vertical-align` for it, for pictures and for text (`sub`, `super`, `middle`, `top`, `bottom`, `text-top`, `text-bottom`, lengths, percentages) | |
| `b`, `strong`, `i`, `em`, `u`, `s`, `small`, `big`, `sub`, `sup`, `q` (with the quotation marks of its language, or `quotes`), `wbr`, `code`, `span`, `mark` and the rest of the inline elements, each drawing its background, border, radius, shadow and padding around its text line by line, with `box-decoration-break` | `::first-letter`, `::first-line` |
| `ul`, `ol` (with `type`, `start` and `reversed`), `li` with `value`, nested lists, `dl`, `display: list-item`; `list-style-type` (decimal, roman, latin, greek, armenian, georgian, hebrew, CJK and Indic digits, `disc`/`circle`/`square` drawn as Chrome draws them, strings), `list-style-position`, `::marker` with its own `content`, colour and font; `counter-reset`, `counter-increment`, `counter-set`, `counter()` and `counters()` in `content` | `list-style-image`; `@counter-style`; a `::marker` larger than its text does not make its line taller |
| `table` with `thead` and `tfoot` repeated on every page, `caption` above or below, `colspan`, `rowspan`, `col` and `colgroup`, `border-collapse` with the borders of cells, rows, groups and columns resolved as CSS says, `border-spacing`, `empty-cells`, `vertical-align` in cells, backgrounds from the table up to the cell, `table-layout: fixed`, `cellpadding`, `cellspacing`, `border`; column widths shared out as Chrome shares them, and rows split across pages unless they ask not to be | Mitred corners where borders of two colours meet; `vertical-align: baseline` sits at the top, as Chrome prints it |
| `img` from a file, a data URI, a registered resource or an address, drawn at its own size; `<svg>` written in the markup and SVG files, drawn as vectors | |
| `a` to an address or to an `id` in the document, inside a paragraph or around a block | |
| Colours in every CSS notation: names, hex, `rgb()`/`hsl()` in both syntaxes, `hwb()`, `lab()`, `lch()`, `oklab()`, `oklch()` and `color()` in the predefined spaces (`display-p3`, `rec2020` and the rest, brought into sRGB as Chrome prints them); margins (they collapse, as CSS says), padding, `box-sizing` | `color-mix()`, relative colours |
| Backgrounds: colours, `linear-`, `radial-` and `conic-gradient()` and their `repeating-` forms, `url()` pictures and SVG files, several layers, `background-size`, `-position` (with edge offsets), `-repeat` (`space` and `round` too), `-origin`, `-clip` and the `background` shorthand; a box carried over a page is cut at the fold, as Chrome cuts it | `background-attachment`, `background-blend-mode` |
| Borders in every style (`dashed`, `dotted`, `double`, `groove`, `ridge`, `inset`, `outset`), a colour and width for each side, `border-radius` for each corner, elliptical and in percentages, `outline` with `outline-offset`, `box-shadow` outside and `inset` | `border-image` |
| `opacity`, `mix-blend-mode`, `filter: opacity()` and `drop-shadow()` (on a box with an opaque background) | Other `filter` functions, such as `grayscale()` and `blur()` |
| `width`, `height`, `min-`/`max-` of both, in lengths, percentages, `vh`/`vw`/`vmin`/`vmax` (of the page inside its margins) and `calc()`; a percentage of a height is a share of the box that has one, and nothing where it has none, as CSS says; `width: min-content`/`max-content`/`fit-content`; `aspect-ratio` | Percentages of a height inside a grid area or a flexible item measured against the area or the item |
| `display: contents`, `flow-root` | |
| Fonts, sizes in `px`/`pt`/`em`/`rem`/`%`, weight, style, line height, the `font` shorthand, `text-transform`, `font-variant` (small capitals made up where the font has none), `font-variant-numeric`, `font-feature-settings`, `font-kerning` | `font-stretch` |
| `@font-face` with `url()` (beside the markup, a data URI, or over the network with permission), `local()`, `format()` hints, `font-family`, `font-weight` as one value or a range, `font-style`; WOFF2, WOFF, TrueType, OpenType and collections | `unicode-range` only chooses the face that covers Latin when several share a name; SVG and EOT fonts; `tech()` |
| Underlines, overlines and lines through the text in any colour, thickness and style (`solid`, `double`, `dotted`, `dashed`, `wavy`), `text-underline-offset`; letter and word spacing; `text-shadow` | The blur of a `text-shadow` |
| `direction`, the `dir` attribute (`auto` too), `<bdi>`, `<bdo>` and every `unicode-bidi` value; in a box that reads right to left, flexible boxes, grids, multi-column boxes and tables run from the right, list markers hang on the right and narrow blocks stand against it; the logical properties (`margin-inline`, `padding-block-start`, `inset-inline`, `inline-size`, `border-start-end-radius`, `float: inline-start` and the rest) | `writing-mode` and `text-orientation`: text is set horizontally |
| `text-align`, `text-align-last`, `text-indent`, every `white-space` value, `word-break`, `overflow-wrap`, soft hyphens, `tab-size`, `text-overflow: ellipsis`, `display: none`, `visibility`, `object-fit` | `visibility: visible` inside a hidden box; `hyphens: auto` breaks only where a soft hyphen is, `word-break: keep-all` |
| `break-before`/`-after` (`page`, `left`, `right`, `recto`, `verso`, `avoid`), `break-inside: avoid`, the older `page-break-*`, `orphans` and `widows` | |
| `@page` in a [whole document](#-whole-documents-from-html): `size`, margins, border, padding and background, `:first`, `:left`, `:right`, `:blank` and named pages, the sixteen margin boxes with `counter(page)`, `counter(pages)`, `string()` and `element()` | `@page` in a container, whose page the code describes; `width` and `height` of a margin box |
| `transform` with `translate`, `rotate`, `scale`, `skew` and `matrix` in any combination, and `transform-origin`; as in a browser it moves what is drawn and not the room the box takes, and links follow it | Depth: `perspective` and the 3D functions are flattened onto the page |
| Selectors by tag, class, id, attribute (every operator, with `i` and `s`) and `*`, with the descendant, child, `+` and `~` combinators; the structural pseudo-classes (`:first-child`, `:nth-child(… of S)`, `:nth-of-type`, `:only-child`, `:empty`, `:root` and the rest), `:not()`, `:is()`, `:where()`, `:has()`, `:lang()`, `:dir()`, `:link` and the form states a printed page can have; `::before`, `::after` and `::marker` with `content`; the `style` attribute; specificity, `!important`, `@layer` and custom properties with `var()` | `::first-letter`, `::first-line`; states that need a pointer or focus (`:hover`, `:focus`) never match, as on paper |
| `<style>`, the `style` attribute, a sheet passed in the options, `<link rel="stylesheet">` and `@import` — beside the markup, as a data URI, or over the network with permission | |
| `@media` with the full query syntax (`and`, `or`, `not`, ranges such as `(400px <= width < 800px)`): `print` and `all` apply and `screen` does not, as when a browser prints; `width`, `height`, `orientation` and `aspect-ratio` are answered from the page, and the other features as a printer answers them; `@supports` with property and `selector()` tests | `@keyframes`, `@container` |

Sizes without a unit are CSS pixels, three quarters of a point each. `1em` starts from 12 points unless
`options.FontSize(...)` says otherwise; text that states no size of its own keeps the style of the
document around it. A rule whose selector Papira does not understand is skipped rather than guessed at.

### 📄 Whole documents from HTML

A page of HTML can be the whole document, printed as Chrome prints it — the pages, what stands in their
margins and where they break all come from its print style sheet:

```csharp
Document.FromHtmlFile("templates/report.html").GeneratePdf("report.pdf");

Document.FromHtml(html, options => options
    .BaseDirectory("templates")                         // the same options as container.Html
    .PageSize(PageSizes.Letter).PageMargin(36)          // where no @page rule says otherwise
    .AllowRemoteFonts()                                 // @font-face fonts from http(s)
    .Bookmarks())                                       // the headings become the outline
    .GeneratePdf("report.pdf");
```

```css
@page {
  size: A4;                                        /* or A5, letter, legal, "A4 landscape", "210mm 297mm" */
  margin: 25mm 18mm;
  @top-left     { content: element(masthead); }    /* an element taken out of the flow */
  @top-right    { content: string(chapter); }      /* the heading the page is in */
  @bottom-right { content: "Page " counter(page) " of " counter(pages); }
}
@page :first { @top-left { content: none; } }      /* :left, :right and :blank too */
@page wide { size: A4 landscape; }                 /* a named page… */
.appendix { page: wide; }                          /* …which a block asks for, on a page of its own */

.masthead { position: running(masthead); }
h2 { string-set: chapter content(); break-before: page; }
```

Each page gets the size and margins its `@page` rules give it, with their border, padding and background;
the first page is a right-hand page, and a break to the side the next page is not on leaves a blank page
between, as the CSS fragmentation module asks (Chrome prints none). All sixteen margin boxes are drawn,
shared out along each side as CSS Paged Media shares them, with the centre box kept in the middle; their
`content` may hold text, the page counter and the number of pages in any list style, strings that
`string-set` sets as the document goes (with `first`, `start`, `last` and `first-except`), and elements
running in from the flow. A page counter may be set or stepped by the `@page` rules. An element with
`position: fixed` is drawn on every page, placed against the page area as Chrome places it. Breaks merge as
they do in a browser: the break after one block and the one before the next are one break.

Where no `@page` rule says, the pages are A4 with Chrome's margins of a centimetre; the options' `PageSize`
and `PageMargin` replace those, and a rule in the style sheet wins over both, as when Chrome prints with
"prefer CSS page size". `@media` queries are answered with the page area of that default paper, as Chrome
answers them. The `<title>`, the `author`, `description`, `keywords`, `subject` and `generator` of its
`<meta>` elements and the `lang` of the root become the metadata of the file, except where `WithMetadata`
gives them. Links to an `id` jump to its page. The markup is read each time the document is written, so
one `Document` written twice gives the same file twice.

The fonts `@font-face` rules declare are read from beside the markup or from a data URI, and fetched over
the network only where `AllowRemoteFonts` lets them be — together with the pictures, under the same rules
as remote pictures. They are added for this markup only, in containers as well as in whole documents.
Only the fonts of families the markup's styles name are read, as a browser reads only those, and a
document reads at most 128 MB of them; `options.WebFonts(false)` ignores `@font-face` altogether, for
markup from people you do not trust with Papira's font parsers.

### 🔢 The page number, and pictures from the network

A footer written as markup can say which page it is on. The names are the ones a browser's own print
templates use, so a footer written for one reads the same here:

```csharp
page.Footer().Html("<div>Sayfa <span class='pageNumber'></span> / <span class='totalPages'></span></div>");
```

`AllowRemoteImages` and `AllowRemoteStyleSheets` let the pictures and the style sheets of a document be
fetched over http and https. They are all fetched
at once, before the document is laid out, so a page of pictures costs one round of waiting; a picture
that does not arrive is left out and the document is still written. Addresses on the machine itself and
on its own network are refused unless `allowPrivateNetworks` says otherwise, so that markup from
elsewhere cannot read what only the machine can reach: every redirection is checked like the address it
came from, and the address is checked again as the connection is made. Turn it on for markup you trust.

Files are read the same way: only from inside `BaseDirectory`, by a path relative to it. An absolute path,
a `file:` address or a path that climbs out of the folder names nothing — nor does a link inside the
folder that leads out of it — and without a folder no file is read at all: the markup is often a template
filled with data, and the data may come from anyone.

The pictures a document shows are read and decoded side by side, up to eight at a time, before it is laid
out; a page of forty photographs is written about three and a half times as fast as when each waited for
the last. The file comes out the same, byte for byte, whichever picture finishes first.

### 🔬 How close it is to a browser

[A tool in the repository](https://github.com/mertgundoganx/Papira/blob/main/tools/chrome-parity/README.md) prints eight templates with Chrome and with Papira and
measures how far apart the words stand; its [results](https://github.com/mertgundoganx/Papira/blob/main/tools/chrome-parity/RESULTS.md) name the differences that are left.
The largest is a table beside a taller one in a grid or a flexible box: Chrome stretches it to the same height and
Papira does not.

While it was written, every layout above was also compared with what Chrome prints, word by word. On a report
of a kind templates are written as — a header laid out with flexible boxes, a seven-column grid, a
picture with seventy-two points marked on it, inline boxes, and a table of fifty rows — the words stand
a tenth of a point apart across the page and a third of a point down it. The widest a word stood from
where Chrome put it was a point and a quarter across, and three points down.

Content that does not fit behaves as it does in a browser rather than stopping the document: a box wider
than the space it was given hangs over the edge, a box taller than the page carries on over the next one,
and a picture that cannot be read is left out. A document is written whatever the markup asks for.

Lines are as tall as a browser makes them, down to the last fraction: text laid out from markup is
measured the way a browser measures it, with what the font says about its letters rounded to whole screen
pixels first. A page of fifty table rows breaks where Chrome breaks it. (Text laid out through the fluent
API is measured as the font states it, which is what a page without a browser in mind should do.)

Three differences are worth knowing about:

- **Symbols come from a font Papira bundles, not from the machine.** For a character the document's fonts
  lack, browsers reach for any font on the machine; Papira draws with the fonts it was given, so that a
  document comes out the same on a developer's machine and in a container with no fonts installed. For
  the symbols templates use — ★ ✓ ✗ ▲ ▼ ☐ ☑ ☎ ✉ ⚠ ⌘, 1,890 of them in all — it has a font of its own, tried
  after all of those (see [Fallback fonts](#-fallback-fonts)). They are drawn as Noto draws them rather
  than as whichever font the browser found, and a line of the normal height that holds one is as tall as
  that font asks for: a sixth of an em taller than Lato's own, where Chrome's grows by what the font it
  found asks for. With a set `line-height`, a symbol makes a line of Lato no taller in either. A character
  no font has is left out.
- **A word too long for its line is broken at the edge.** Chrome lets it run past the edge unless
  `overflow-wrap` or `word-break` says otherwise; Papira breaks it, so that none of it is lost off the page.
- **Shadows come out a little stronger than Chrome prints them.** Papira draws the shadow the style
  sheet asks for; Chrome's own print output washes it out. On screen, the two agree. A soft `inset`
  shadow is darker near the edge than Chrome draws it.

## 🗄 Archiving, attachments and encryption

```csharp
Document.Create(Compose)
    .WithAttachment(new DocumentAttachment("invoice.xml", xmlBytes)
    {
        MediaType = "text/xml",
        Relationship = AttachmentRelationship.Data,
    })
    .WithSettings(new DocumentSettings { Standard = PdfStandard.PdfA3b })
    .GeneratePdf("invoice.pdf");
```

`PdfStandard.PdfA2b` and `PdfA3b` produce archivable files: Papira embeds an sRGB color profile it generates itself and XMP metadata that matches the document information. `PdfA2u` and `PdfA3u` add the promise that all text reads back as Unicode, which Papira keeps for every glyph it draws, so they cost nothing more. CI validates the output with veraPDF. Attachments require PDF/A-3; each one says how it relates to the document (`AttachmentRelationship`), as PDF/A-3 asks.

### 🧾 E-invoices: Factur-X and ZUGFeRD

An e-invoice in the Factur-X / ZUGFeRD format is a PDF/A-3 file that is both the invoice a person reads
and, embedded in it, the same invoice as Cross Industry Invoice XML for the software that receives it:

```csharp
Document.Create(Compose)
    .WithElectronicInvoice(ciiXmlBytes, ElectronicInvoiceProfile.EN16931)
    .GeneratePdf("invoice.pdf");
```

Papira embeds the XML as `factur-x.xml` (`xrechnung.xml` for the XRechnung profile) with the relationship
Factur-X 1.07 asks of the profile — `Data` for MINIMUM and BASIC WL, `Alternative` for the others — lists
it among the document's associated files, and writes the `fx:` metadata and the extension schema that
declares it. A document whose settings name no standard is written as PDF/A-3b; ask for `PdfA3u` if you
prefer, and PDF/A-2 or encryption is refused. The XML is checked to be well-formed and a Cross Industry
Invoice of the profile it is embedded as; it is not checked against the schema or the EN 16931 rules, so
run a validator over what you send. The e-invoice sample passes veraPDF and the Mustang validator on every
build.

```csharp
.WithSettings(new DocumentSettings
{
    Encryption = new PdfEncryptionSettings
    {
        UserPassword = "secret",          // leave empty to let anyone open the file
        OwnerPassword = "owner",          // lifts all restrictions; left empty, nobody can
        Permissions = PdfPermissions.Print | PdfPermissions.PrintHighResolution,
    },
})
```

Encryption uses AES-256 (PDF 2.0, revision 6) and covers every stream and string, including the metadata. Encrypted files cannot be PDF/A.

### ✍ Signing

```csharp
using var certificate = X509CertificateLoader.LoadPkcs12FromFile("company.pfx", password);

Document.Create(Compose)
    .WithSettings(new DocumentSettings
    {
        Signature = new PdfSignatureSettings
        {
            Certificate = certificate,
            FieldName = "approval",          // leave it out to sign invisibly
            Reason = "I approve this invoice",
            Location = "İstanbul",
        },
    })
    .GeneratePdf("invoice.pdf");
```

The signature covers every byte of the file apart from itself, so a reader can tell that nothing has
changed since it was signed, and who signed it. Papira builds the signature itself — a detached CMS
message as RFC 5652 describes it, over a SHA-256 digest, with an RSA or an elliptic curve key — so
signing needs nothing beyond the certificate and .NET's own cryptography. OpenSSL verifies the result,
and reports it as broken as soon as a single bit of the document is changed.

A signed document can be PDF/A; it cannot be encrypted. Timestamps from a time-stamping authority are
not fetched: that would mean talking to a server, which Papira never does.

### 🔗 Links and bookmarks

```csharp
container.Hyperlink("https://example.com").Text("Visit our website").Underline();

// A link on a few words in the middle of a paragraph.
container.Text(text =>
{
    text.Span("Read the ");
    text.Span("documentation").Hyperlink("https://example.com/docs").FontColor(Colors.Blue).Underline();
    text.Span(" before you start.");
});

// Jump inside the document, also to later pages.
container.SectionLink("totals").Text("See totals");
container.Section("totals").Text("Totals").Bold();

// Entries in the bookmarks panel of PDF viewers; level 1 nests under the previous level 0 entry.
column.Item().Bookmark("Invoice").Text("Invoice").FontSize(20);
column.Item().Bookmark("Line items", level: 1).Table(...);
```

Links must be absolute URIs with a scheme (`https:`, `mailto:`, `tel:` …); `javascript:` and `data:` links are rejected.

### ♻ Reusable components

```csharp
public sealed class AddressBlock(string title, string address) : IComponent
{
    public void Compose(IContainer container) => container.Column(column =>
    {
        column.Item().Text(title).SemiBold();
        column.Item().Text(address);
    });
}

row.RelativeItem().Component(new AddressBlock("Seller", sellerAddress));
```

## 🔄 Right-to-left and cursive text

Arabic, Hebrew and their neighbours need no setting: the direction of a paragraph is taken from its first
strongly directional character, exactly as a browser does it.

```csharp
container.Text("الفاتورة رقم 12345 بتاريخ 2026");     // right to left, with the number left to right
container.Text("Papira ile عربي metin");              // mixed, each part in its own direction
container.Text(t => t.Span("(1) abc").RightToLeft()); // forced, whatever the text starts with
```

What happens behind that:

- **Direction.** The Unicode bidirectional algorithm (UAX #9) resolves an embedding level for every
  character and reorders each line for display, so numbers, punctuation and Latin words inside Arabic text
  end up where they belong. Brackets and quotation marks are mirrored. Papira passes both conformance test
  files of the Unicode Character Database — 861,948 cases — with no failures.
- **Shape.** Cursive letters take their initial, medial, final or isolated form, and the ligatures a script
  requires (lam-alef and the like) are formed, using the font's own `GSUB` rules — the positional features,
  compositions, required and contextual ligatures. The result was compared glyph by glyph and position by
  position with HarfBuzz, the shaper browsers use: 1,198 of 1,200 generated lines across three Arabic fonts
  came out identical.
- **Marks.** Accents, vowel signs and the harakat of Arabic are placed by the font's own `GPOS` rules —
  on the letter, on another mark, at the join of two cursive letters. A font that says nothing about
  them has its marks centred over the letter by Papira instead.
- **Extraction.** A glyph that replaced several characters is mapped back to all of them, so the text can
  still be selected and searched.
- **Alignment.** A right-to-left paragraph is aligned to the right unless you say otherwise.
- **Boxes.** In markup, `dir="rtl"` or `direction: rtl` lays out more than the text: flexible boxes, grids,
  tables and lists run from the right, as Chrome lays them out. The fluent API's `Row` and `Table` still run
  from the left; give their items in the order they should appear.

Any font with the right tables works. The bundled Lato covers Latin, Greek and Cyrillic; for Arabic or
Hebrew, register a font that has those characters:

```csharp
FontManager.RegisterFont("NotoSansArabic-Regular.ttf");
container.Text("مرحبا بالعالم").FontFamily("Noto Sans Arabic");
```

Papira reads OpenType layout tables (`GSUB`, `GPOS`, `GDEF`). Fonts that shape only through Apple's `morx`
table — some macOS system fonts, such as Geeza Pro — are drawn unshaped.

## 🪷 Scripts of India

Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Tamil, Telugu, Kannada and Malayalam are written in
syllables, and what is written is not the order the glyphs are drawn in:

```csharp
FontManager.RegisterFont("NotoSansDevanagari-Regular.ttf");
container.Text("नमस्ते दुनिया").FontFamily("Noto Sans Devanagari");
```

Papira splits the text into syllables, finds the consonant each one is built around, and puts everything
else where it belongs before asking the font to draw it:

- a vowel sign written after its consonant is drawn before it (नि is written न ि);
- an initial Ra climbs onto the syllable as a reph, and lands where the script puts it;
- consonants joined by a virama become conjuncts (क + ् + ष becomes क्ष), half forms and subjoined forms;
- a vowel sign written as two characters is taken apart and drawn in two places;
- a zero-width non-joiner keeps letters that would otherwise join apart.

Because the glyphs end up in a different order than the characters, each reordered syllable also says what
it stands for (`/ActualText`), so a reader gets the text back as it was written.

The rules are those of the OpenType Indic script development specification, with the character properties
taken from the Unicode Character Database. The output was compared with HarfBuzz glyph by glyph: every word
of a page of real text in all nine scripts came out identical, as did 17,890 of 17,903 lines of generated
syllables — conjuncts, rephs and reordered vowel signs included.

## 😀 Colour emoji

Emoji are drawn in color from the font, whichever way it stores them:

| How the font stores them | Fonts that do |
| --- | --- |
| Layers of outlines (`COLR`/`CPAL`) | Segoe UI Emoji, on Windows |
| Drawings (the `SVG ` table) | Noto Color Emoji, the current build |
| Pictures (`sbix`) | Apple Color Emoji, on macOS |
| Pictures (`CBDT`/`CBLC`) | Noto Color Emoji, the Android build |

```csharp
FontManager.RegisterFont("NotoColorEmoji.ttf");
container.Text("Fatura onaylandı 🎉").FontFamily("Noto Color Emoji");
container.Text("Fatura onaylandı 🎉");   // or leave it to the fallback fonts
```

A flag, a skin tone or a family is several characters that the font joins into one picture, and Papira asks
it to do exactly that, through the same rules it uses for cursive scripts. The character itself is written
invisibly underneath, so the text can still be selected and searched. Fonts that compose only through
Apple's `morx` table — Apple Color Emoji among them — draw each emoji but leave such sequences apart.

## 🔤 Fonts

```csharp
FontManager.RegisterFont("fonts/Inter-Regular.ttf");        // .ttf, .otf, .ttc, .woff or .woff2, all faces
FontManager.RegisterFontsFromDirectory("fonts");
FontManager.RegisterFontWithCustomName("Brand", stream);

container.Text("Hello").FontFamily("Inter").SemiBold();
```

Font families are looked up in this order: fonts you registered, then fonts installed on the machine, then the default Lato. In markup, the families of a `font-family` list are tried in turn before Lato is; to have the same font on every machine, give Papira the font rather than relying on an installed one, or set `FontManager.UseSystemFonts = false`. System fonts are indexed once, the first time they're needed. If a family has no bold or italic face, Papira simulates it.

Web fonts are read as they are: a `.woff` or `.woff2` file is unpacked once, when it is registered, into the
font it was made from — the rewritten outlines and metrics of WOFF2 and its collections included.

### 🏢 Fonts for one document

`FontManager` is shared by the whole process. A font that only one document should see — the brand font of
one tenant, say — is given to that document instead, and two documents written at the same time may each
have their own font of the same name:

```csharp
Document.Create(compose)
    .WithFont("Brand", tenant.FontRegular)                  // under a name of your choosing
    .WithFont("Brand", tenant.FontBold)                     // the faces of a family, chosen by weight and slant
    .WithFont(File.ReadAllBytes("fonts/Inter.woff2"))       // or under the family its file names
    .GeneratePdf();

container.Html(html, options => options.Font("Brand", brandWoff2));   // only for this piece of markup
```

A family is looked up in the fonts of the markup first, then in those of the document, and only then among
the registered ones. A file handed over again and again is read once.

### 🧩 Fallback fonts

Characters that a font doesn't contain (for example Chinese, Arabic or symbols in a customer name) are taken from fallback fonts, character by character:

```csharp
// Per style: tried in order for characters "Inter" lacks.
container.Text(customerName).FontFamily("Inter", "Noto Sans SC", "Noto Sans Arabic");

// For all documents.
FontManager.FallbackFontFamilies = ["Noto Sans SC", "Noto Sans Symbols"];
```

After the style's fallbacks and the global list, the fonts of the markup and the document are tried, then every other registered font, so registering a font — or giving it to the document — is often enough.

Last of all comes the symbol font Papira bundles, `FontManager.SymbolFontFamily` ("Papira Symbols"), so
that ✓ or ★ needs no font of its own. It holds 1,890 symbols Lato lacks, taken from the Noto symbol fonts:
arrows, mathematical operators, technical signs such as ⌘ and ⏎, geometric shapes, box drawing and block
elements, the miscellaneous symbols and dingbats (★ ☎ ✓ ✗ ☐ ☑ ⚠ ✂), enclosed numbers and letters (⑴ ⓐ),
letterlike symbols (ℝ ℕ) and Roman numerals (Ⅻ). Any font you give the text that has a symbol draws it
instead, and naming the family puts it wherever you name it. It has one face, slanted and emboldened for
italic and bold text as any such font is; it is unpacked the first time a document needs it and, like
every font, embedded as a subset of the glyphs used, which a reader can copy and search. Emoji are not in
it: a character drawn as an emoji unless asked otherwise (✅ ⭐ ⚡) is left to an emoji font, see
[Colour emoji](#-colour-emoji). Characters found in no font are left out.

Both kinds of outline are supported: TrueType glyphs (`.ttf`, `.ttc`) and Compact Font Format charstrings
(`.otf`, and `.ttc` collections that hold them), in web fonts (`.woff`, `.woff2`) as well. Either way the font is embedded as a subset holding only
the glyphs the document uses, with the subroutines the outlines actually call.

## 🖼 Images

```csharp
var logo = Image.FromFile("logo.png");   // create once, reuse everywhere

container.Width(120).Image(logo);
container.Height(80).Image(logo).FitArea();
```

The PDF encoding of an image is computed once and cached on the `Image` instance, so a logo used in thousands of documents is only processed once. Opaque PNGs and JPEGs are embedded without being decoded.

A picture that has to be decoded — a PNG with transparency or interlacing, or a WebP — takes some five to
nine bytes a pixel while it is, so Papira decodes none larger than `Image.MaxDecodedPixels`: 64 million
pixels by default, and refused with `InvalidDataException` before any of it is decoded. Lower it for a
service that draws pictures it did not make, or raise it for large pictures you trust.

| Format | How it reaches the PDF |
| --- | --- |
| JPEG | Embedded untouched; PDF reads the same encoding |
| PNG | Opaque images are embedded untouched, transparent ones are decoded and their alpha becomes a soft mask |
| WebP | Decoded — PDF has no WebP — and written as compressed pixels, transparency included |

The WebP decoder is Papira's own, for both the lossless and the lossy variant, and was checked against
libwebp on 229 generated pictures of every size and quality: each one came out pixel for pixel identical.
Animated WebP files are refused, since a page shows one picture.

## ✏ SVG drawings

An SVG is translated into PDF vector operators, so it stays sharp at any size and adds no pixels to the file.

```csharp
var logo = SvgImage.FromFile("logo.svg");   // parse once, draw as often as you like

container.Width(150).Svg(logo);
container.Height(60).Svg(logo).FitHeight();
container.Svg(SvgImage.FromString("<svg viewBox='0 0 10 10'>…</svg>"));
```

Papira draws the part of SVG that logos, icons and charts are made of:

| Supported | Skipped |
| --- | --- |
| `path` (including arcs), `rect`, `circle`, `ellipse`, `line`, `polyline`, `polygon` | `text` — convert it to outlines before exporting |
| `g`, `a`, `switch`, `use`, `symbol`, `defs`, nested `svg` with its own viewport | `image` — draw bitmaps with `Image(...)` |
| `transform`: `matrix`, `translate`, `scale`, `rotate`, `skewX`, `skewY` | `filter` |
| `clip-path`, `mask` (in user space or the box of the element), `viewBox` with `preserveAspectRatio` | `animate`, scripting |
| `text` and `tspan`: `x`, `y`, `dx`, `dy` (one value or one per character), `text-anchor`, the font properties, `letter-spacing` | Text on a path, `textLength` |
| `pattern`, in user space or the box of the shape, with `patternTransform` and a `viewBox` | Patterns that paint a stroke |
| Linear and radial gradients, in both user space and object bounding box units, with `stop-opacity` | `spreadMethod="reflect"`/`"repeat"` (treated as `pad`) |
| Fill and stroke colors in every CSS notation, `currentColor`, `fill-rule`, `stroke-width`, `stroke-dasharray`, `stroke-linecap`, `stroke-linejoin`, `opacity`, `fill-opacity`, `stroke-opacity`, `display`, `visibility` | |
| Presentation attributes, a `style` attribute and a `<style>` element with tag, class, id and attribute selectors, descendant and child combinators, `@media` and `!important` | Pseudo-classes that depend on an element's place among its siblings, such as `:nth-child` |

`SvgImage` is immutable, so one instance can be shared between documents and threads. A malformed or hostile file
raises `InvalidDataException` rather than consuming memory: element count, nesting, path length and reference
depth are all bounded, and a `DOCTYPE` is skipped instead of resolved.

## ⚙ In production

**Threads.** A `Document` describes itself with a delegate that runs again on every generation, so the
same document may be written as often as you like and from as many threads at once as you like — as long
as that delegate can be. The font cache, the registry and every other piece of shared state are built for
it. For many documents at once, give each one `MaxDegreeOfParallelism = 1` and let your own threads do
the work.

**Containers.** Papira carries the font it draws with, so a scratch image with no fonts installed produces
the same file as your laptop. CI runs the whole test suite in a container with `/usr/share/fonts` deleted,
to make sure of it.

**Trimming and Native AOT.** Both are supported and checked on every build: CI publishes the samples as a
native binary, fails on the first trimming warning, and runs the binary to make sure the documents still
come out. A native build needs no .NET runtime on the machine and writes its first document in about
40 ms.

**Untrusted input.** Everything that comes from outside is read defensively: fonts, pictures and markup
are size-limited, bounded while they are decompressed, and validated before any offset in them is
followed. Markup is capped in length, in element count and in nesting depth, style sheets in the number
of rules, pictures decoded in memory by `Image.MaxDecodedPixels`, and a runaway layout stops at
`DocumentSettings.MaxPages`. Nothing is fetched over the network
unless `HtmlOptions.AllowRemoteImages`, `AllowRemoteStyleSheets` or `AllowRemoteFonts` says it may be, and
no cookie or credential of the process is ever sent with a request, and even then
addresses on the machine's own network are refused unless you allow them, redirections included. Files
are read only from inside `HtmlOptions.BaseDirectory`, and links inside it are followed to where they
lead before a file is read.

**Failures.** A document that cannot be built throws `DocumentComposeException`, and one that cannot be
laid out throws `DocumentLayoutException`. Content that merely does not fit does not throw: a box too
wide hangs over the edge and one too tall carries on over the page, as a browser lets them; what does not
fit in a box told how tall it is is cut off at its bottom; and a picture that cannot be read is left out
rather than taking the document with it.

**The same file twice.** With a fixed `CreationDate` the same input gives byte-identical output, so a
document can be cached, compared or checksummed.

## ⚡ Performance tips

- Reuse `Image` instances. Don't load the same file for every document.
- When you generate many documents in parallel yourself, set `new DocumentSettings { MaxDegreeOfParallelism = 1 }` so each document doesn't also parallelize internally.
- `PdfCompression.Fastest` trades slightly larger files for more throughput. `PdfCompression.None` skips compression entirely.
- `TotalPages()` makes Papira lay the document out twice. Documents that don't use it are laid out once.

```csharp
var pdf = Document.Create(Compose)
    .WithSettings(new DocumentSettings { Compression = PdfCompression.Fastest })
    .WithMetadata(new DocumentMetadata { Title = "Invoice #123", Author = "ACME" })
    .GeneratePdf();
```

## 📁 Samples

[`samples/Papira.Samples`](https://github.com/mertgundoganx/Papira/tree/main/samples/Papira.Samples) contains a multi-page invoice, a document that shows every feature, an archivable and an accessible document, a Factur-X e-invoice, a fillable form, a report laid out from an HTML template, a whole document printed from one HTML file with its `@page` rules, a page of charts, and a throughput benchmark:

```bash
dotnet run -c Release --project samples/Papira.Samples -- invoice
dotnet run -c Release --project samples/Papira.Samples -- features
dotnet run -c Release --project samples/Papira.Samples -- archive
dotnet run -c Release --project samples/Papira.Samples -- einvoice
dotnet run -c Release --project samples/Papira.Samples -- accessible
dotnet run -c Release --project samples/Papira.Samples -- form
dotnet run -c Release --project samples/Papira.Samples -- html
dotnet run -c Release --project samples/Papira.Samples -- pages
dotnet run -c Release --project samples/Papira.Samples -- charts
dotnet run -c Release --project samples/Papira.Samples -- bench 5000
```

## 🧭 Is Papira right for you?

**Reach for it when** you produce documents from your own data — invoices, reports, statements, labels,
tickets — and want them to come out the same on every machine, including a container with nothing
installed. When a browser in your image is a cost you would rather not pay. When the file has to be
archivable or accessible. When you already have HTML templates and would rather keep them than rewrite
them — pieces of a page laid out among your own elements, or whole documents with a print style sheet,
running headers and "page 3 of 7" in the margins. When you need a licence with no conditions attached.

Coming from PuppeteerSharp or another headless Chrome? See [Moving from PuppeteerSharp](https://mertgundoganx.github.io/Papira/migrating-from-puppeteersharp.html)
for each option and what to check in your templates.

**Look elsewhere when** you need to read, edit or merge PDFs that already exist — Papira only writes
them. When you need a whole browser: JavaScript, canvas, a page that measures itself. When you
need a designer your colleagues can drag boxes around in.

## 🚧 Limitations

These features are not implemented yet:

- Khmer, Myanmar, Tibetan and the scripts the Universal Shaping Engine covers (Javanese, Balinese and their
  relatives). The nine scripts of India are shaped; these have rules of their own that Papira does not have yet.
- Apple's own layout tables (`morx`, `kerx`). Fonts that carry OpenType tables as well are shaped from those;
  fonts that carry only Apple's are drawn unshaped.
- SVG filters, which need the drawing to be turned into pixels first. Text, masks and patterns are drawn;
  see the table above.
- A browser: JavaScript and the parts of CSS a page does not need are out of scope. Flexible boxes, grids, floats, multi-column boxes and elements placed against their container are laid out; see the HTML table above.
- Vertical text (`writing-mode`), `::first-letter` and `::first-line`, and hyphenation from a dictionary
  (`hyphens: auto` breaks only at soft hyphens).
- Text in an SVG drawing is set in the font the drawing names, or Lato, from left to right: characters that
  font lacks are not taken from fallback fonts, and Arabic or Hebrew in it is not reordered, as they are in
  the rest of the document.
- In a whole document from HTML: a page counter reset by an element rather than by an `@page` rule (Chrome
  ignores it too), counters other than the page's in `string-set`, and a line cut across two pages, which a
  page too small for one line of text would need.

Contributions are welcome. See the [issues](https://github.com/mertgundoganx/Papira/issues).

## 🗓 Versions and support

Papira follows [Semantic Versioning](https://semver.org/). Code written against any 1.x release builds and
runs against every later 1.x release: the public API only grows, and every package is checked against the
1.0 API before it is published.

- **Minor releases** (1.6, 1.7, …) bring new features. They are planned about twice a year, so you can
  update on a schedule rather than chasing one.
- **Patch releases** (1.6.1, …) come between them only to fix something: a security problem, a regression
  or a bug. They never add API or change how a document is laid out beyond the fix.
- **Security fixes** go to the latest release; see [SECURITY.md](https://github.com/mertgundoganx/Papira/blob/main/SECURITY.md).
- **Target frameworks** follow Microsoft's support: Papira builds for the long-term-support releases of
  .NET still supported when it is published, and is tested on the current release as well. A framework is
  dropped only in a minor release, and announced in the release before it. .NET 8 left Microsoft's support
  in November 2026; 1.6 still targets it, and the next minor release will not.
- **Output.** A minor release may move HTML layout closer to what Chrome prints, which is what most of its
  fixes are. A document built with the fluent API comes out laid out the same unless a bug is fixed, and
  the [changelog](https://github.com/mertgundoganx/Papira/blob/main/CHANGELOG.md) names every change of that kind.

## 🤝 Contributing

See [CONTRIBUTING.md](https://github.com/mertgundoganx/Papira/blob/main/CONTRIBUTING.md) for setup, project layout and guidelines. Please follow the [Code of Conduct](https://github.com/mertgundoganx/Papira/blob/main/CODE_OF_CONDUCT.md). Report security issues privately as described in [SECURITY.md](https://github.com/mertgundoganx/Papira/blob/main/SECURITY.md).

## 📄 License

Papira is licensed under the [MIT License](https://github.com/mertgundoganx/Papira/blob/main/LICENSE).

The bundled Lato font, and the symbol font made from the Noto fonts, are licensed under the SIL Open Font License 1.1. See [THIRD-PARTY-NOTICES.md](https://github.com/mertgundoganx/Papira/blob/main/THIRD-PARTY-NOTICES.md).
