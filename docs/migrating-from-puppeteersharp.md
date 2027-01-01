---
title: Moving from PuppeteerSharp to Papira
description: Replace headless Chrome with a managed .NET library for print templates. Every PuppeteerSharp PDF option and its counterpart.
---
# Moving from PuppeteerSharp to Papira

PuppeteerSharp drives a real Chrome, so it prints whatever Chrome can show. Papira lays out the HTML itself, so
there is no browser to download, start, keep updated or keep alive in production. A document comes out the
same on every machine, including a container with no fonts installed, and a native build of your service
needs no .NET runtime.

The trade-off is that Papira is a document formatter, not a browser. It runs no JavaScript and does not load
web pages. If your templates are server-side rendered HTML with a print style sheet, and most invoice, report
and statement templates are, they move over with little or no change.

## The usual call

```csharp
// PuppeteerSharp
await new BrowserFetcher().DownloadAsync();
await using var browser = await Puppeteer.LaunchAsync(new LaunchOptions { Headless = true });
await using var page = await browser.NewPageAsync();
await page.SetContentAsync(html);
await page.PdfAsync("report.pdf", new PdfOptions
{
    Format = PaperFormat.A4,
    PrintBackground = true,
    MarginOptions = new MarginOptions { Top = "20mm", Bottom = "20mm", Left = "15mm", Right = "15mm" },
});
```

```csharp
// Papira
using Papira;

var html = File.ReadAllText("report.html");

Document.FromHtml(html, options => options
        .PageSize(PageSizes.A4)
        .PageMargin(Unit.Millimetre(15), Unit.Millimetre(20), Unit.Millimetre(15), Unit.Millimetre(20)))
    .GeneratePdf("report.pdf");
```

`GeneratePdf` also writes to a `Stream` or returns a `byte[]`. A `Document` can be written as many times as you
like and from as many threads at once: it is a description, not a browser tab.

## Options, one by one

| PuppeteerSharp | Papira |
| --- | --- |
| `SetContentAsync(html)` | `Document.FromHtml(html)` |
| `GoToAsync("file:///…/report.html")` | `Document.FromHtmlFile("report.html")`. Pictures, style sheets and fonts are read from the file's folder. |
| `GoToAsync("https://…")` | Not supported: Papira does not load web pages. Fetch the HTML yourself and pass it to `FromHtml`. Allow its pictures, style sheets and fonts with `AllowRemoteImages`, `AllowRemoteStyleSheets` and `AllowRemoteFonts`. |
| `Format`, `Width`, `Height` | `options.PageSize(...)`, or `@page { size: … }` in the style sheet |
| `Landscape = true` | `options.PageSize(PageSizes.A4.Landscape())`, or `@page { size: A4 landscape }` |
| `MarginOptions` | `options.PageMargin(...)` in points, or `@page { margin: … }` |
| `PreferCSSPageSize = true` | Always: an `@page` rule wins over the options, as it does in Chrome with this flag |
| `PrintBackground = true` | Always: backgrounds are drawn |
| `Scale` | `options.Zoom(factor)` |
| `DisplayHeaderFooter`, `HeaderTemplate`, `FooterTemplate` | The `@page` margin boxes, for example `@bottom-right { content: "Page " counter(page) " of " counter(pages); }`. Running headers use `string-set` and `position: running()` with `element()`. See [Whole documents from HTML](https://github.com/mertgundoganx/Papira/blob/main/README.md#-whole-documents-from-html). |
| `<span class="pageNumber">`, `<span class="totalPages">` in a template | `counter(page)` and `counter(pages)` in a margin box. In a header or footer built with the fluent API, the same `pageNumber` and `totalPages` classes work. |
| `Outline = true` | `options.Bookmarks()` |
| `Tagged = true` | `WithSettings(new DocumentSettings { Tagged = true })` writes a tagged, accessible file (PDF/UA) |
| `PageRanges` | Not supported; lay out only the content you need |
| `WaitUntil = NetworkIdle0` | Not needed: pictures, sheets and fonts are fetched before layout, all at once |
| `EmulateMediaTypeAsync(MediaType.Print)` | Always print: `@media print` applies and `@media screen` does not |
| `AddStyleTagAsync(...)` | `options.StyleSheet(css)` |
| `EvaluateFunctionAsync(...)` to fill in data | Fill the template before Papira sees it, with Razor, Scriban, Handlebars.Net or string interpolation |

## What to check in your templates

- **JavaScript is not run.** Anything a script builds, such as a chart drawn by Chart.js or a table filled by
  `fetch`, has to be in the markup already. For charts, Papira has its own (`BarChart`, `LineChart`,
  `PieChart` and others), drawn as vectors. An SVG made on the server also works.
- **Give it the fonts you want.** Papira looks for each family of a `font-family` list among the fonts it was
  given and then those installed on the machine, and sets the text in Lato, which it bundles, where it finds
  none. So that the file is the same on your machine and in a container, use `@font-face` in the template or
  `options.Font(family, bytes)`. Symbols such as ✓, ★ or ▲ that your
  fonts lack come from a symbol font Papira bundles (see [Fallback fonts](https://github.com/mertgundoganx/Papira/blob/main/README.md#-fallback-fonts)).
- **Files are read only from one folder.** Relative paths are read from `BaseDirectory`, which defaults to the
  HTML file's folder for `FromHtmlFile`. Absolute paths and `file:` addresses read nothing. Nothing is fetched
  over the network unless you allow it, and private addresses are refused even then.
- **A word too long for its line is broken.** Chrome lets it run past the edge.
- **Text is set horizontally.** Right-to-left templates (`dir="rtl"`) lay out as in Chrome, but vertical
  `writing-mode` is not supported.
- **`monospace` asks for Courier New**, which Papira does not bundle; Chrome picks a font of the system,
  such as Menlo on macOS. Give the monospaced font you want with `@font-face` if code or figures in it matter.
- What is supported and what is not is listed in the [HTML table](https://github.com/mertgundoganx/Papira/blob/main/README.md#-html-templates) of the readme.

## What you can remove

- The Chrome download step and its cache folder, and the `--no-sandbox` flags of your container.
- The fonts you installed in the image only so that Chrome could find them. Give them to Papira instead.
- Browser pooling, restart-on-crash logic and timeouts around `PdfAsync`.
- `async` all the way down, unless you want it. `GeneratePdf` is synchronous and safe to run on a thread-pool
  thread.

## What you gain

- **PDF/A** (`PdfA2b`, `PdfA2u`, `PdfA3b`, `PdfA3u`) for archives, and **Factur-X / ZUGFeRD** e-invoices with
  `WithElectronicInvoice`.
- **PDF/UA** tagged output, with headings, lists and tables kept from the markup.
- **Encryption, signatures, attachments and form fields**, which Chrome's printer does not write.
- **The same file every time**: with a fixed `CreationDate` the output is identical byte for byte, so it can be
  cached and compared.
- **A mix of HTML and code**: a fragment of HTML can be placed anywhere in a page laid out with the fluent API
  (`container.Html(...)`), next to tables, charts and barcodes written in C#.
