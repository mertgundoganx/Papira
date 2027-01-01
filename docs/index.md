---
title: Papira, PDF generation for .NET
description: Build PDFs in C# or from HTML templates, with no browser, no native libraries and no dependencies. MIT licensed for everyone.
---
# Build PDFs in C#, or from the HTML templates you have

Papira is a .NET library that writes PDF documents. You describe a page with a fluent C# API, or hand it HTML and
CSS, and it lays the document out itself. There is no browser to install, no native library and no other package,
and the MIT licence is the same for a hobby project and a large company.

```bash
dotnet add package Papira
```

```csharp
using Papira;

Document.Create(document => document.Page(page =>
{
    page.Size(PageSizes.A4).Margin(40);
    page.Content().Text("Hello, world!").FontSize(24).Bold();
}))
.GeneratePdf("hello.pdf");
```

From HTML it is one call:

```csharp
using Papira;

var html = "<h1>Invoice 123</h1><p>Thank you for your order.</p>";

Document.FromHtml(html).GeneratePdf("invoice.pdf");
```

![An invoice written in C# and a report laid out from an HTML template](assets/samples.png)

## What it is for

Invoices, reports, statements, certificates and letters made from your own data, on a server, in a container or in
a native build. It also writes the files that have to meet a standard: PDF/A for archives, PDF/UA for screen
readers and Factur-X / ZUGFeRD e-invoices. Each of these is checked with an outside validator on every build.

## What it is not for

Papira only writes PDFs. It cannot open, edit, merge or split files that already exist. It is not a browser
either: it runs no JavaScript and loads no web pages. It is also young: the first version was published in
September 2026 and one person maintains it. The [comparison](comparison.md) says where another library is the
better choice.

## Where to go next

- [HTML to PDF without a browser](html-to-pdf.md): templates, page headers, fonts and pictures.
- [How Papira compares](comparison.md) with QuestPDF, MigraDoc and PuppeteerSharp.
- Moving from [MigraDoc or PDFsharp](migrating-from-migradoc.md), [QuestPDF](migrating-from-questpdf.md) or
  [PuppeteerSharp](migrating-from-puppeteersharp.md).
- [The full reference](https://github.com/mertgundoganx/Papira/blob/main/README.md) and
  [the samples](https://github.com/mertgundoganx/Papira/tree/main/samples/Papira.Samples).
