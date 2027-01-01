---
title: HTML to PDF in C# without a browser
description: Convert HTML and CSS templates to PDF in .NET with no Chrome and no native libraries, with page numbers, running headers, web fonts and PDF/A output.
---
# HTML to PDF in C# without a browser

Most ways of turning HTML into a PDF from .NET start a copy of Chrome. Papira reads the HTML and the CSS and lays
the pages out itself, inside your process. That suits print templates filled in on the server. It does not suit
pages that need JavaScript, because Papira runs none.

## A whole document

The page size, the margins and the page numbers come from the style sheet:

```csharp
using Papira;

var html = """
    <!DOCTYPE html>
    <html lang="en">
    <head>
    <title>Invoice 123</title>
    <style>
      @page {
        size: A4;
        margin: 20mm 15mm;
        @bottom-right { content: "Page " counter(page) " of " counter(pages); }
      }
      body { font-family: Lato, sans-serif; font-size: 10pt; }
      .top { display: flex; justify-content: space-between; align-items: center; }
      table { width: 100%; border-collapse: collapse; }
      th, td { padding: 6pt; border-bottom: 1px solid #ccc; text-align: left; }
      .amount { text-align: right; }
    </style>
    </head>
    <body>
      <div class="top"><h1>Invoice 123</h1><p>1 March 2027</p></div>
      <table>
        <thead><tr><th>Item</th><th class="amount">Price</th></tr></thead>
        <tbody>
          <tr><td>Notebook</td><td class="amount">12.50</td></tr>
          <tr><td>Pen</td><td class="amount">1.20</td></tr>
        </tbody>
      </table>
    </body>
    </html>
    """;

Document.FromHtml(html).GeneratePdf("invoice.pdf");
```

The table header repeats on every page the table runs to. `Document.FromHtmlFile("invoice.html")` does the same for
a file and reads its pictures, style sheets and fonts from the folder the file is in.

To fill the template with data, use what you use today: Razor, Scriban, Handlebars.Net or string interpolation.
Encode the values, as you would for a web page.

## A piece of HTML in a page written in C#

```csharp
using Papira;

var terms = "<h3>Terms</h3><ul><li>Payment within 30 days</li><li>Prices exclude VAT</li></ul>";

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A4).Margin(40);
    page.Content().Column(column =>
    {
        column.Spacing(12);
        column.Item().Text("Invoice 123").FontSize(20).Bold();
        column.Item().Width(90).QrCode("https://example.com/invoice/123");
        column.Item().Html(terms);
    });
}))
.GeneratePdf("invoice.pdf");
```

## Fonts

Papira bundles Lato. Give it any other font you use, so that the file looks the same on your machine and in a
container:

```css
@font-face { font-family: Inter; src: url(fonts/Inter.woff2) format("woff2"); }
body { font-family: Inter, Arial, sans-serif; }
```

The families of a list are tried in order, first among the fonts you gave Papira and then among those installed on
the machine. Where none is found the text is set in Lato.

## Pictures and the network

Files are read only from the folder of the template. Nothing is fetched over the network unless you ask for it with
`AllowRemoteImages`, `AllowRemoteStyleSheets` or `AllowRemoteFonts`, and addresses inside your own network are
refused even then.

## How close it is to Chrome

The repository holds [a comparison you can run yourself](https://github.com/mertgundoganx/Papira/tree/main/tools/chrome-parity):
it prints the same templates with Chrome and with Papira, reads both files with a separate program and measures how
far apart the words are. The [latest results](https://github.com/mertgundoganx/Papira/blob/main/tools/chrome-parity/RESULTS.md)
are next to it.

What is supported and what is not is listed in
[the HTML table of the reference](https://github.com/mertgundoganx/Papira/blob/main/README.md#-html-templates).
