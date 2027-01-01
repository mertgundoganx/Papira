---
title: Papira compared with QuestPDF, MigraDoc and PuppeteerSharp
description: Licences, prices, native dependencies and features of four ways to generate PDFs in .NET, and when each is the better choice.
---
# How Papira compares

This page belongs to the Papira project, so read it with that in mind. It was checked on 1 January 2027 against
each project's own site and packages. Prices and licences change; follow the links before you decide.

| | Papira 1.6 | QuestPDF 2026.9 | PDFsharp / MigraDoc 6.5 | PuppeteerSharp |
| --- | --- | --- | --- | --- |
| Licence | MIT | [Its own](https://www.questpdf.com/license/guide.html), source available | [AGPL or commercial](https://docs.pdfsharp.net/General/License/License.html); MIT up to 6.2.4 | MIT |
| Price | Free | Free below 1M USD yearly revenue, with exceptions; otherwise [from 1,999 USD a year](https://www.questpdf.com/pricing.html) | Free under AGPL; otherwise [750 EUR once](https://www.pdfsharp.com/Pricing) | Free |
| What it needs at run time | Nothing | Native libraries, in the package | Managed packages only | A Chrome or Firefox browser |
| How you describe a page | C#, or HTML and CSS | C# | C# | HTML, CSS and JavaScript |
| .NET versions | 8 and 10 | 5 and newer, .NET Framework 4.6.2 | 8, 9 and 10, .NET Framework 4.6.2 | 8 and 10, .NET Standard 2.0 |
| Opens, merges or splits existing PDFs | No | Merges, selects pages, overlays | Yes | No |
| PDF/A | 2b, 2u, 3b, 3u | 2a, 2b, 2u, 3a, 3b, 3u | Early support | No |
| PDF/UA | Yes | Yes | Marked up by hand in PDFsharp | Tagged output |
| Form fields | Yes | No, on its roadmap | Limited | No |
| Digital signatures | Yes | No, on its roadmap | Yes, existing files too | No |
| First release | September 2026 | November 2020 | 2005 | 2017 |

## When another library is the better choice

- **You need to open, edit or merge PDFs.** Papira cannot. PDFsharp does all of it and QuestPDF part of it.
- **You want a library with a long record.** Papira is a few months old and has one maintainer. QuestPDF and PDFsharp
  have years of use behind them.
- **You want a live preview while you design.** QuestPDF has one, the Companion App.
- **Your pages are built by JavaScript**, or have to look exactly as they do in a browser. Use PuppeteerSharp or
  Playwright.
- **You are on .NET Framework.** Papira has no build for it.

## When Papira fits

- You want one licence, without revenue limits, for every project and customer.
- You have HTML templates and do not want to run a browser on the server.
- You want C# layouts and HTML fragments in the same document.
- You need form fields, signatures, PDF/A, PDF/UA or Factur-X in a package with no native files.

## Speed

On one machine (Apple M2, .NET 10, warm) the invoice of the repository's benchmark takes Papira about 0.7 ms on one
core. You can run it yourself:

```bash
dotnet run -c Release --project samples/Papira.Samples -- bench 5000
```

Documents made from HTML take longer: the templates of the
[Chrome comparison](https://github.com/mertgundoganx/Papira/tree/main/tools/chrome-parity) took about 1 to 5 ms each on
the same machine. Measure with your own documents before you choose by speed.

## Moving over

There are guides for [MigraDoc and PDFsharp](migrating-from-migradoc.md), [QuestPDF](migrating-from-questpdf.md) and
[PuppeteerSharp](migrating-from-puppeteersharp.md). Found a mistake about another project?
[Open an issue](https://github.com/mertgundoganx/Papira/issues) and it will be corrected.
