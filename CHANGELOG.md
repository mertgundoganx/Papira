# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html):
from 1.0 on, the public API only changes in a way that breaks code in a major version.

## [1.6.1] - 2027-01-01

Two fixes to how style sheets are read, and documentation that compiles.

### Fixed

- **Every family of a `font-family` list is tried**, in order, before the text is set in Lato. Papira looked for the
  first one only, so `Inter, Arial, sans-serif` came out in Lato where Inter was missing, even with Arial at hand.
  Characters a family lacks are taken from the next ones in the list first. The same goes for text in an SVG drawing.
  A template that names an installed font further down its list will now be set in it; give Papira the font, or set
  `FontManager.UseSystemFonts = false`, to have the same file on every machine.
- **A shorthand undoes what was said of one side before it.** After `border-bottom: 1px solid`, a later
  `border: none` still drew the line; the same held for `margin`, `padding` and the parts of a border.
- A subscript or superscript in a font given to the document or the markup takes its size and place from that font.
- The first two examples of the readme and the main one of the PuppeteerSharp guide compile, and the links of the
  readme work on nuget.org.

### Added

- A [documentation site](https://mertgundoganx.github.io/Papira/) with a comparison with other libraries and guides
  for moving from MigraDoc, PDFsharp and QuestPDF.
- `tools/chrome-parity`, which compares Papira with Chrome word by word and can be run by anyone. It takes the place
  of the figures the readme gave before, which could not be checked from the repository.
- CI compiles the complete examples of the documentation and runs both bidirectional test files of Unicode, which
  were only run by hand before.

## [1.6.0] - 2026-12-13

Everything a browser-based HTML-to-PDF tool was still needed for. A whole document can be written from one
HTML file, with its page sizes, margins and running headers in CSS; the style sheet language is read in
full rather than in the part templates used to keep to; charts, e-invoices and web fonts are built in. A
second review of everything Papira reads from outside closed what the new features opened. The public API
only grows: code written for any 1.x release builds against this one unchanged.

### Added

- **Whole documents from HTML.** `Document.FromHtml(html)` and `Document.FromHtmlFile(path)` lay out a
  complete document from markup: `@page` sizes, margins, `:first`/`:left`/`:right`/`:blank` and named
  pages, the sixteen margin boxes with `counter(page)` and `counter(pages)`, `string-set` and `element()`
  for running headers, and an outline built from the headings (`HtmlOptions.Bookmarks`). `HtmlOptions`
  gains `PageSize` and `PageMargin` for markup that does not say. A file without `<!DOCTYPE html>` is laid
  out in quirks mode, as Chrome lays it out, so a legacy template prints as it always has in a browser.
- **Style sheets as browsers read them.** Attribute selectors with every operator, the `+` and `~`
  combinators, the structural pseudo-classes, `:not()`, `:is()`, `:where()`, `:has()`, `:lang()` and
  `:dir()`; `!important`, `@layer`, custom properties with `var()`, `@import` with media and layers,
  `@media` with the whole query syntax and `@supports`. The colours of CSS Color 4 — `hwb()`, `lab()`,
  `lch()`, `oklab()`, `oklch()` and `color()` in the predefined spaces — are read everywhere a colour is,
  SVG included.
- **Layout.** The whole of CSS grid (every track size, rows, named lines and areas, items that span tracks,
  `auto-fill`/`auto-fit`, dense packing), floats with text flowing around them line by line, multi-column boxes (and
  `MultiColumn(...)` in the fluent API), counters and `::marker`, `orphans` and `widows`, and flexible
  boxes rewritten to the CSS algorithm, with `order`, `align-content` and items as wide as
  their content. `position: fixed` repeats on every page of a whole document.
- **Tables** as CSS lays them out: column widths shared out as Chrome shares them, `border-collapse` with
  the borders of cells, rows, groups and columns resolved by the CSS rules, `col`/`colgroup`,
  `table-layout: fixed`, and rows split across pages. Backgrounds of every kind, gradients and pictures
  included, are painted from the table up to the cell, and a row's or a row group's gradient runs across
  it rather than starting again in every cell; cells take rounded corners and shadows.
- **Painting.** Linear, radial and conic gradients and their repeating forms, several background layers
  with size, position, repeat, origin and clip, borders in every style with elliptical radii, `outline`,
  `transform` in any combination, and in the fluent API `BackgroundLinearGradient`,
  `BackgroundRadialGradient`, `BackgroundImage(...)`, `Translate` and `Skew`.
- **Text.** Overlines, decoration colour, style (`solid`, `double`, `dotted`, `dashed`, `wavy`),
  thickness and underline offset, word spacing, subscript, superscript and baseline shift — in markup and
  on `TextStyle` and spans alike. Text from markup is drawn with the ligatures its font offers (fi, fl,
  ffi…), as browsers draw it, unless `font-variant-ligatures` or `font-feature-settings` turns them off,
  and pairs are kerned across the inline elements a word is split between; text extracted from the file
  still reads letter by letter.
- **Charts**: `BarChart`, `LineChart`, `AreaChart`, `PieChart` and `ScatterChart`, drawn as vectors, with
  stacked and percent forms, titles, legends, axis titles, data labels and number formats of any culture.
  A chart's `Alt` text makes it a figure in a tagged document.
- **Web fonts.** WOFF and WOFF2, `@font-face` from a file beside the markup, a data URI or, with
  `HtmlOptions.AllowRemoteFonts`, the network; `HtmlOptions.Font` and `Document.WithFont` give a document
  fonts of its own without registering them for the whole process. `HtmlOptions.WebFonts(false)` turns
  `@font-face` off for markup that should only use the fonts you gave it.
- **Symbols are built in.** Stars, check marks, crosses, triangles, ballot boxes, arrows, shapes, dingbats,
  mathematical and technical signs, box drawing and enclosed numbers — 1,890 symbols Lato lacks — are drawn
  from a font Papira bundles, made from the Noto symbol fonts (SIL OFL), where they used to be left out. It
  is tried after every font of the text, the markup, the document and the process, so a font you give that
  has a symbol still draws it, and it is the same font on every machine: what Chrome would take from
  whatever is installed comes out the same everywhere. Characters drawn as emoji unless asked otherwise
  stay with the emoji font. `FontManager.SymbolFontFamily` names the font. It is unpacked only when a
  document first needs it, and adds some 95 KB to the assembly.
- **Inline boxes.** A `<span>`, `<mark>`, `<a>` or any inline element draws its background, gradient,
  border, rounded corners and shadow around its text line by line, and its padding, border and margin take
  room on the line, as in a browser: badges, highlighted words and pills come out as Chrome prints them.
  A box broken over lines is sliced (`box-decoration-break: clone` repeats its edges on each piece), and
  `opacity` applies to it. In the fluent API, `TextSpanDescriptor.BackgroundColor(color)` highlights a span.
- **Right-to-left documents.** `direction`, the `dir` attribute (`auto` included), `<bdi>`, `<bdo>` and
  every value of `unicode-bidi` are read as Chrome reads them. A paragraph in Arabic or Hebrew starts on the
  right and `text-align: start`/`end` follow its direction; flexible boxes, grids, multi-column boxes and
  tables run from the right, list markers hang on the right, and narrow blocks and absolutely placed boxes
  stand against the right. The logical properties — `margin-inline`, `padding-block-start`, `inset-inline`,
  `inline-size`, `border-start-end-radius`, `float: inline-start` and the rest — are mapped to the sides
  the direction gives them. The fluent API's rows and tables still run from the left.
- **`<fieldset>` and `<legend>`**: the legend sits on the top border, which is broken behind it, as in a
  browser.
- **E-invoices.** `Document.WithElectronicInvoice(xml, profile)` writes a Factur-X / ZUGFeRD invoice in
  one call: the XML is attached under the name and relationship the profile asks for, the metadata
  declares it, and the document becomes PDF/A-3 if it was not already archival. `PdfStandard.PdfA2u` and
  `PdfA3u` are new, for archives that ask for text that can be extracted.
- `Image.MaxDecodedPixels` sets how large a picture may be once decoded.

### Security

- A font in markup could take a gigabyte of memory from a few kilobytes: a WOFF2 that unpacks to far more
  than it holds is refused before it is unpacked, the process font cache counts fonts at their unpacked
  size, and one document reads at most 128 MB of fonts and 1,024 font files. Only the faces of families
  the document names are read. A font that cannot be read is remembered as such, so the same broken file
  named a thousand times is read once.
- A grid of many auto-placed items, columns nested inside columns, and a style sheet that imports itself
  or imports one that imports it back each took minutes, or ran the process out of memory; each now takes
  well under a second. Every `@import` attempt counts toward the limit, whether it loads or not.
- A request for a picture, style sheet or font sends no cookie, credential or proxy credential of the
  process, and IPv6 addresses that carry an IPv4 one by translation (`::ffff:0:a.b.c.d`, `64:ff9b:1::/48`)
  and Teredo addresses count as private.
- A relative `url()` in a style sheet is resolved from where the sheet was read, as browsers resolve it,
  so a picture named by a sheet fetched from the network is checked against the network permission rather
  than read from the folder of the markup.
- Markup could not climb out of `HtmlOptions.BaseDirectory` before, and now cannot by way of a link inside
  the folder either; a path in markup is limited to 64 names.
- A colour bitmap font whose glyphs all point at one large picture decoded it again for every glyph.
- Markup nested as deep as it may go is laid out on a thread with a stack of its own once the calling
  thread's runs low, so a thread with a small stack — half a megabyte on macOS — cannot be ended by a
  stack overflow, which nothing can catch.

### Fixed

- **Inline-blocks and pictures in a line of text** stood in a row of their own rather than in the line:
  `text-align`, `<br>`, a negative `text-indent`, wrapping before and after them and floats beside them did
  not work as in a browser. They now stand in the paragraph's lines as words do, lined up as their
  `vertical-align` says, an inline-block on its last line, as Chrome lines it up.
- A `/` was taken as a place to break a line, so a date or a path could be split where Chrome keeps it
  whole.
- **`rem` was 12 points whatever the root said.** It is now the font size of `<html>`, in boxes, `calc()`,
  `@page` rules and margin boxes alike; a media query reads it as the initial 16 pixels, as CSS says. In a
  fragment of markup with no `<html>` of its own it is `HtmlOptions.FontSize`.
- **Boxes stretched to a height did not pass it on.** A sidebar beside the content of a row with a
  `min-height` or `height`, a column whose footer is pushed down with `margin-top: auto`, and cards in a grid
  with `justify-content: space-between` now reach the bottom of the row as in Chrome; a row with a height
  and a padding was as tall as both together.
- `margin-left: auto` alone did not push a block with a width, or a table, to the right, and a block centred
  with only a `max-width` or a percentage width was drawn half as wide as it should be.
- A table that grows in a flexible box, or is stretched by a column or a grid area, now fills its place.
- The `align` attribute of `div`, `td`, `th`, `tr` and the row groups, and `<center>`, place the blocks
  inside as well as their text, as browsers do; a `th` follows the alignment its row gives.
- An author's `margin: 0` did not take away the margin a browser gives `<dd>`, and a margin a style sheet
  gives a list inside a list was dropped.
- **Tables painted `rgba()` backgrounds and borders opaque**, and `border: … transparent` on a cell was drawn
  in the text colour.
- A border on some sides of a box only left a hairline along the others, and an `<hr>` with a border of its
  own was drawn twice as thick.
- **`z-index`** was not read: absolutely placed boxes are now painted in its order, and a fixed box with a
  negative one, such as a watermark, goes over the page's background and under the text.
- An inline `<svg>` ignored its `height` attribute and its `preserveAspectRatio`; `<img>` with a CSS
  `width` or `height` kept the size its attributes gave. Circles and ellipses in SVG started at the top, so
  a dash pattern began in the wrong place.
- Content nested deep enough to need more stack than the calling thread has — a thread of the pool on macOS
  has half a megabyte — ended the process; reading the markup, measuring, drawing and working out how narrow
  a box can be now carry on on a thread with a stack of its own.
- An element with `position: absolute` was placed against the outside of the border of the box it belongs
  to; it is now placed against the inside of that border, as CSS says, so a corner ornament or a signature
  row in a bordered frame lands where Chrome puts it.
- **The background of the body painted only the body's box**: a document with `body { background: … }`
  came out with a coloured band as tall as its content and white below it. As in a browser, the background
  of the root — or of the body, where the root has none — now fills the page area of every page, and a body
  that still paints a box of its own ends it where its content ends.
- **The `font` shorthand was ignored in markup**: `font: bold 24px serif` came out 12 points and upright. It
  is read as Chrome reads it — style, small capitals, weight and width, size, line height and families, the
  system fonts, `var()` and `inherit` — and puts back everything it does not name, `line-height` and the
  font features included, weighed against the longhands by importance, specificity and order. SVG text
  reads it in its `style` attribute and style sheets.
- `xx-small`, `x-small` and `small` were drawn larger than Chrome draws them, and `xxx-large` not at all.
  `font-variant-numeric`, `font-variant-caps` and `font-feature-settings` set inside an element added to
  what its parent asked for rather than replacing it, and `oblique` with an angle of less than 14 degrees
  was set in italic, where Chrome sets it upright.
- **Content was lost after an empty padding.** A padded element with nothing in it — an empty paragraph in
  markup, or `Padding(…)` with no content in the fluent API — asked for a page of its own when there was no
  room left, and the column it was in stopped drawing there: what followed it was not drawn at all.
- Margins collapse as CSS 2.1 says in every case: a parent with its first and last child, through empty
  blocks, and positive with negative ones. A margin at the top of a page that a break which was not asked
  for left there is dropped, as Chrome drops it, and the page area is rounded to whole pixels as Chrome
  rounds it. A document of paragraphs now breaks onto its pages on the same lines Chrome's print does,
  where it was some 20 points out by the third page.
- A paragraph that could not leave as many lines behind as `widows` asks for without leaving fewer than
  `orphans` moved to the next page whole; it now keeps its orphans and lets the widows go, as Chrome does.
- A flexible box sized to its content, such as one in a float or a table cell, took the whole width when
  it ran in a column, and did not count its items' `flex-basis`.
- **What `::before` and `::after` put in was drawn in the style of the element**, whatever their own rule
  said: a bold red "Note:" came out as plain text. It is now a box of its own, as in a browser, with its own
  font, colour, background, border and display; an empty `content: ""` makes a box too, which is how
  templates draw a short rule under a heading. A `::marker` inside its item takes its font and colour.
- An empty block with a border or a padding, such as `<div style="border-top:1px solid">`, took no room,
  so the line it draws sat on top of the text after it.
- Text in an SVG drawing did not take the font size, weight, style or family its group set; only its own
  attributes counted.
- A float written in running text disappeared when the document was laid out a second time, which a
  footer with `counter(pages)` and balanced columns both do.
- `font-kerning: none` also turned off the font's `dist` feature, which Tamil and other scripts need to
  place their letters at all.
- A box with `break-inside: avoid` that is taller than a page, or that contains a forced page break,
  stopped the document; it is now broken over the pages it needs, as Chrome breaks it.
- A float inside such a box could leave the layout repeating the same page until it reached the page
  limit.
- A forced page break inside a table cell, a grid item or a flexible item lost the content after it.
- A box told how tall it is, with more content than fits and no room for it on the page, stopped the
  document; what does not fit now runs into the room below, as a browser draws it.
- `display: none` beside a float stopped the document.
- Text written directly inside a `<table>` is drawn before the table, as browsers draw it, rather than
  being lost; `<caption>` closes an open row.
- `content(before)` in `string-set` counted wrong, and `:empty` matched an element that only held generated
  content.
- `var()` in `@page` rules and margin boxes was not resolved.
- A markup fragment's root element styles (on `<html>` or `:root`) were ignored.
- A WOFF2 font with a damaged compressed stream threw a compression exception rather than
  `InvalidDataException`; in markup the font is skipped and the document still written.
- Text set in an italic a font has no face for, which Papira slants itself, leaned to the left.
- `Translate` and `Skew` accepted NaN, infinity and right angles; `BackgroundImageDescriptor.Size`
  accepted sizes of zero.

### Changed

- **Text with symbols Lato lacks is laid out with them**, in the fluent API as in markup: a line that
  holds one is as wide as the symbols make it, and at the normal line height as tall as the symbol font
  asks for — a sixth of an em taller than a line of Lato alone, as a browser makes a line as tall as the
  fonts used on it. A line of a set height keeps it.
- **`vh` and `vw` are a share of the page inside its margins**, as Chrome measures them when it prints;
  they used to be a share of the whole sheet.
- **Lists are indented 40 pixels**, as browsers indent them, rather than 24.
- **`Image.MaxDecodedPixels` defaults to 64 million pixels.** 1.5 decoded a PNG up to 134 million; a
  picture larger than 64 million pixels (8,000 × 8,000) needs the limit raised.
- A font in `@font-face` is only read if the document names its family somewhere: in a `font-family` or
  `font` declaration, a custom property, a `face` attribute or `HtmlOptions.DefaultFontFamily`. A family
  named only by the `TextStyle` around a container of markup is no longer loaded from the markup's
  `@font-face`; register it with `HtmlOptions.Font` instead.
- Text from markup is broken into words that are shaped once and reused, and a table is planned once per
  page rather than at every measure. Plain text takes a shorter path through line breaking and shaping,
  and an element with no style of its own, as most cells of a table are, skips the cascade and the box
  around it. Text from the fluent API lays out about 18% faster than in 1.5, and three pages of markup
  paragraphs about 4% faster, though markup now does more: bidirectional text, inline boxes, the cascade
  of a browser. A table of 200 rows takes about 1.7 ms, some 10% longer than in 1.5, because its columns
  are now sized the way CSS sizes them, from the narrowest each can be as well as the widest. Each case
  allocates less memory than in 1.5.
- **Browser defaults follow Chrome's**: `<dt>` is no longer bold, links are #0000EE and only `a[href]` is
  one, a narrower `<hr>` is centred, `<dfn>` is italic, `<mark>` text black, `<nobr>` does not wrap and
  `abbr[title]` is underlined with dots.
- **`SvgImage.Width` and `Height`**: a percentage size in the drawing is no longer taken as its size in
  user units, and where only one of the two is given, the other follows from the `viewBox`.
- Where the root reads right to left, the page area is rounded to whole pixels from its right edge, as
  Chrome rounds it.
- The keyword values of CSS are read without regard to case after the cascade, as browsers read them.
- `size: A6` and the other paper sizes Chrome does not know are ignored in `@page`, as Chrome ignores them.

## [1.5.0] - 2026-12-13

A review of everything Papira reads from outside — markup, style sheets, pictures, fonts and the network —
and of what an encrypted or signed file holds. Most of what it found needed input written to do harm, which
is exactly what a template filled with someone else's data can be. Updating is recommended for anyone who
lays out markup, pictures or fonts they did not write themselves.

### Security

- An encrypted document with a user password but no owner password opened without either. A reader tries
  the empty password as the owner's before it asks for one, and an empty owner password was accepted as
  that, with every permission. A missing owner password is now a random one nobody knows, so the user
  password protects the file and the permissions hold.
- Markup could read any file on the machine: an absolute path or a `file:` address was read without a
  `BaseDirectory`, and a path with `..` climbed out of one. A file is now read only from inside
  `HtmlOptions.BaseDirectory`, by a path relative to it, and only up to a size: a device such as
  `/dev/zero`, which never ends, or a pipe, which never begins, is not opened. On Windows a path to another
  machine could have handed it the credentials of the process; it now names nothing. Markup that relied
  on absolute paths should set `BaseDirectory` or register its pictures with `Resource`.
- A picture or style sheet fetched over the network followed redirections without checking where they
  led, so an address outside could send the request to one inside the machine's own network. Every
  redirection is now checked like the address it came from, the address is checked again as the
  connection is made, which a name that resolves differently the second time cannot get past, and the
  shared address space of carrier-grade NAT, the benchmarking and multicast ranges, and IPv4 addresses
  carried inside IPv6 ones count as private.
- Input that ended the process with a stack overflow, which nothing can catch: a `calc()` nested in
  brackets a thousand deep, an SVG pattern that fills with itself, and a font whose contextual lookups call
  themselves.
- Input that took minutes or hours, or ran the process out of memory, from a few kilobytes: nested boxes
  with a padding, a margin or a border, nested rows of items as wide as their content, one CSS rule with
  many descendant selectors, a style sheet past its rule limit by way of commas, nested `repeat()` in a
  grid, many `<use>` of one large SVG group, markup made of ampersands, a row or column span of two
  billion, a lossy WebP or a PNG that states a size its data cannot fill, and fonts with repeated coverage
  tables, recursive CFF subroutines or a compressed SVG glyph that expands without end.
- A damaged picture, or a damaged table read late from a font, could stop the document with an exception
  of the wrong kind; each now fails as damaged input (`InvalidDataException`), and in markup a picture
  that is damaged past its header is left out like any other that cannot be read.

### Fixed

- An encrypted document wrote its language and the names of its attachments unencrypted, so a reader that
  decrypted them got nothing: the language was lost, and an attachment could no longer be found by name.
- A name in the file with a character beyond ASCII, such as the media type of an attachment, lost the
  character; names are written as UTF-8 now.
- A password typed as letters and accents apart, as some keyboards send them, did not open the file its
  composed form protected. Passwords are prepared with SASLprep, as readers prepare what is typed.
- A signature made in 2050 or later said 1950.
- A control character in the title or the other metadata made the XMP packet something no XML parser reads.
- The dates of the metadata, the information dictionary and the signature are one clock reading, so they
  agree to the second.
- A certificate chain too long for the room kept for the signature failed once the whole document had been
  written; the room is now sized from the chain, and a certificate without its private key is refused
  before the document is laid out.
- A box told how tall it is with more content than fits, such as a `<div style="height:20px">` of two
  lines, stopped the whole document as content that fits on no page. What does not fit is cut off at the
  bottom of the box.
- A coordinate too large for any page, such as a margin of `-1e20px`, wrote a broken page.
- `font-size: 0`, which markup uses to hide the space between inline blocks, stopped the document; a
  negative size is ignored, as a browser ignores it.
- A font size, page size or margin that is not a number — NaN or infinity — is refused where it is set,
  rather than laying out a page of no size or a paragraph of one letter a line.
- Allowing style sheets to be fetched also fetched the pictures, and set the limits the pictures were
  allowed with; each kind now keeps its own.

### Changed

- A long paragraph in an item as wide as its content is broken into lines once rather than at every
  measure, and the second pass of a document that prints its page count no longer shapes all its text
  again.
- A document holds each page at the size it came to rather than in a 16 KB buffer, which matters most to
  a layout that runs to the page limit.
- Encrypting reuses one cipher for the whole file, and the key is cleared once the file is written.
- Pictures fetched over the network are fetched eight at a time, and one document fetches at most 256 MB.
- Papira is tested on .NET 11 as well as .NET 8 and .NET 10. The package still targets .NET 8 and .NET 10,
  and runs on .NET 11 as it is.
- The tests use xUnit v3 on Microsoft.Testing.Platform, and the build uses the .NET 11 SDK. The actions the
  build runs on are pinned to the exact commit of each release.

## [1.4.2] - 2026-10-07

### Changed

- The sample documents are written in English, like everything else a newcomer reads. The one that shows every script Papira can draw keeps its Turkish, Arabic and Devanagari, which is the point of it.
- The readme shows what Papira produces at a size you can read it at: an invoice written in C# beside a report laid out from an HTML template, and the fillable form where forms are explained.
- The public API is now checked against the first release of this major line rather than the last one published, so the check cannot fail on a version that nuget.org has not finished indexing.

## [1.4.1] - 2026-10-07

### Changed

- The package now says what it has become: its description and its tags were still those of 1.0.0, and said nothing of HTML templates, PDF/A, accessible output, forms, signatures or Native AOT. The readme shows what Papira produces, and says plainly what it is not for.

### Fixed

- The top of the readme came out as text on nuget.org. It was written with a little HTML to centre the name and the logo, which GitHub honours and nuget.org, which allows no HTML in a readme, printed as it stood. The whole readme is Markdown now, and the page reads the same in both places.

## [1.4.0] - 2026-10-07

The style sheets a document links to, and the markup that used to stop a document being written. Five
real templates were laid out beside what Chrome prints from them, page by page.

### Added

- Style sheets the document links to (`<link rel="stylesheet">`): one beside the markup or given as a data URI is read as it stands, and one over the network once `HtmlOptions.AllowRemoteStyleSheets` says it may be.
- `@media`: the rules of a block are read where they apply to a printed page. What `print` and `all` ask for is given to the page and what `screen` asks for is not, as a browser does when it prints, and a block that asks how wide the page is is answered with how wide it is — `HtmlOptions.PageWidth` says how wide that is, and the zoom is taken into account by itself.
- A margin told to take whatever room is left (`margin: auto`) pushes an item of a flexible box across the line, which is how a single item is sent to one end of it.

### Fixed

- A picture that cannot be read is left out instead of stopping the document. A source that is empty, points at nothing, or holds something Papira cannot read is skipped, as a browser skips it — the address of a picture is often data, and data is often wrong.
- A box wider than the space it was given overflows it, as a browser lets it, instead of being moved to a page where it would not fit either. Markup as ordinary as a box with a width of 100% and a padding stopped the document being written.
- A box taller than the page carries on over the next one. A box of markup told how tall it is used to be moved whole to the next page, which left the rest of the page empty, and one taller than a page stopped the document altogether. A box built with the fluent API still moves as a whole, which is what someone who asks for a box of a given height means by it.
- An item of a flexible box is held inside the smallest and the largest size it says it may be, so an item that asks for the whole line and is given a largest width takes only that.
- An element placed against one side of its container is as wide as what it holds, which is the shrink-to-fit of CSS. A label held to a corner used to span the whole box.
- A single line of a flexible box told how thick it is fills that thickness, so its items are placed across the box rather than across the tallest of them.
- The rules inside a block Papira does not read — `@media screen`, `@supports`, `@keyframes` — no longer leak out of it and apply to everything.

### Changed

- Every public type now says what it is, so an editor has something to show for it.
- Trimming and Native AOT are checked on every build: the samples are published as a native binary, the first trimming warning fails the build, and the binary is run to make sure the documents still come out.
- The public API is compared with the last published version on every build, so a release cannot break the code of someone already using Papira without saying so.

## [1.3.0] - 2026-10-07

What was left over from the templates a browser prints: the shadows a box casts, and lines as tall as a
browser makes them.

### Added

- Shadows (`box-shadow`, and `IContainer.Shadow` for the fluent API): moved, softened and cast larger than the box, in as many layers as the markup states. A shadow with nothing to blur is drawn as a shape; a blurred one is laid down through a grey picture of its own softness, which is how a browser writes one into a PDF — the colour stays a colour and only the edge is a picture.
- Colours may say how much of them shows through: `rgba()`, `hsla()`, `#rgba` and `#rrggbbaa` are read wherever a colour is.

### Changed

- Text laid out from markup is measured the way a browser measures it: what the font says about its letters is rounded to whole screen pixels before a line is laid out. Line for line, Papira's lines are now exactly as tall as Chrome's, so a page of fifty table rows breaks where Chrome breaks it. Text laid out through the fluent API is measured as the font states it, as before.
- A picture used more than once in a template is read once and embedded once.

## [1.2.0] - 2026-10-07

The HTML templates a browser prints today. Everything here was compared with what Chrome prints from the
same markup, page by page and word by word.

### Added

- Flexible boxes (`display: flex`): the direction, wrapping, `justify-content` in all its forms, `align-items` and `align-self` — including lining items up on their text — `gap`, and `flex` with the sizes it grows and shrinks from. A column of items that only stacks is laid out as an ordinary column, so it goes on breaking over pages.
- Grids (`display: grid`), as far as a page needs them: `grid-template-columns` written in `fr`, in lengths, in percentages, with `repeat()` and `minmax()`, and the gaps between the tracks. The children fall into the columns a row at a time, and a grid taller than a page breaks between its rows.
- Elements placed against their container (`position: relative` and `absolute`): offsets from any edge, as a length or as a share of the box, negative ones that put the element outside it, and an element held to both edges of an axis spanning the distance between them. Such an element takes no room where it is written, as CSS says.
- Pictures fetched over the network (`HtmlOptions.AllowRemoteImages`). Every picture of a document is fetched at once rather than one after another, with a timeout and a size limit of their own, and a picture that does not arrive is left out instead of the document going unwritten. Addresses on the machine itself and on its own network are refused unless they are allowed, so that markup from elsewhere cannot read what only the machine can reach.
- Sizes that follow the space around them: percentages on any element, `min-width`, `max-width`, `min-height`, `max-height`, `box-sizing`, the sums `calc()` writes, and the viewport units `vh` and `vw`.
- Boxes that stand in a line of text (`display: inline-block`): they keep their own size, padding and background, sit on the line of the text around them, and wrap to the next line when the one they are on is full.
- The page number in the markup itself: an element of the class `pageNumber` or `totalPages` is drawn as the number of the page it ends up on, or as how many pages there are, so a footer written for a browser reads the same here.
- Magnifying a whole document (`HtmlOptions.Zoom`), as the scale of a print dialog does: the markup is laid out in a page that much narrower and drawn that much larger.
- Drawings written in the markup itself (`<svg>`), kept as they were written and drawn as vectors.
- Selectors that ask where an element stands — `:first-child`, `:last-child`, `:nth-child` (by number, `odd` and `even`), `:only-child`, `:not()` — and the text a rule may put before or after an element (`::before`, `::after` with `content`, including `attr()`).
- The features a font offers, by name or by their four-letter tags: `font-variant-numeric` (figures of equal width, oldstyle figures, a slashed zero), `font-variant`, `font-feature-settings`, and `TextStyle.FontFeatures` for the fluent API.
- `text-transform`, in the letters of the language the markup states: the capital of a Turkish `i` is `İ`, and of an English one `I`.
- `border-radius`, `object-fit` (`contain`, `cover`, `fill`), `transform: scale()`, and `display: table-header-group`, which repeats a group of rows at the top of every page.
- `IContainer.Decoration()` marks content as an artifact of the page, which a reader for the blind passes over. An `<img alt="">` is marked that way by itself, as the empty description asks.
- `ImageDescriptor.Stretch()` and `Cover()`, and `TableColumnsDescriptor.AutoColumn()` for a column as wide as what it holds.

### Changed

- A picture told nothing about its size is drawn at its own size, in the pixels it was made of, and shrunk to the page only where it is wider than the room it has. It used to be stretched to the width of whatever held it.
- A picture stands in the line of text around it instead of starting a block of its own, so a line may hold words and pictures together.
- The columns of a table that states no widths are as wide as what they hold, and such a table is as wide as its columns need. Tables that state a width, or widths for their columns, are laid out as before.
- A border takes room of its own in a document laid out from markup, as the box model says.
- The padding and the margins of a box that carries on over a page are drawn where the box begins and where it ends, and not again at the fold.
- The styles of `<html>` and `<body>` are applied to the document, and the body is given the margin a browser gives it. A template that sets `body { margin: 0 }` is unaffected; one that does not now stands where a browser puts it.

### Fixed

- A character no font of the document can draw is left out instead of being drawn as the glyph a font keeps for what it cannot draw. That glyph stands for no character at all, which left the reader a blank and made the file neither accessible nor archivable.
- Whether an element is a block is decided by everything that has a say in it, not only by its `style` attribute: `display` stated in a style sheet is now read.
- `margin: 0 auto` written as a shorthand centres the box, as the longhands already did, and a box is centred in the space it was given rather than inside its own width.

## [1.1.1] - 2026-09-27

### Added

- The scripts of India: Devanagari, Bengali, Gurmukhi, Gujarati, Oriya, Tamil, Telugu, Kannada and Malayalam. Text is split into syllables, the base consonant of each one is found and everything else is placed relative to it — conjuncts and half forms, an initial Ra that becomes a reph, vowel signs that are drawn before the consonant they are written after, and two-part vowel signs that are drawn in two places. A reordered syllable also says what it stands for (`/ActualText`), so the text still reads back as it was written. Compared with HarfBuzz glyph by glyph: every word of a page of real text in all nine scripts is identical, as are 17,890 of 17,903 lines of generated syllables.
- Mark attachment from the font's `GPOS` table: accents on their letters, marks on marks, the harakat of Arabic, and the joins of a cursive script (lookup types 1–9, with the context rules). Across 172 fonts of Latin text with accents and every Arabic and Hebrew font of a machine, Papira's positions agree with HarfBuzz's. A font that positions no marks itself has them centred over the letter by Papira instead.
- Accented text is drawn with the single glyph a font keeps for it where there is one, and with the letter and the mark where there is not — both ways round, as a browser does it.
- The ligatures a font offers of its own accord (fi, fl and the like), left out again when the letters are spaced apart.
- Signing (`DocumentSettings.Signature`): the document is signed with a certificate as it is written, with a detached CMS message Papira builds itself (RFC 5652, SHA-256, RSA or elliptic curve). OpenSSL verifies the result and reports it as broken as soon as a bit of the document changes. A signed document can be PDF/A.
- Radio buttons (`Radio`) and places to sign (`SignatureField`) in forms.
- SVG text (`text`, `tspan`, with the positions given one value or one per character, `text-anchor`, the font properties and letter spacing), masks (`mask`) and patterns (`pattern`, in user space or the box of the shape, with a transform and a view box).
- Style sheets understand descendant and child selectors, in SVG as well as in HTML.

### Fixed

- Text with a letter spacing no longer forms the ligatures that would undo it, which is what browsers do.
- A style sheet rule of one feature could be applied in place of another's: the plan of a script was cached by the script alone, so the same font shaped differently depending on what had been drawn before it.

## 1.1.0 - withdrawn

The package published under this version was built from the 1.0.0 commit by mistake. It is unlisted on NuGet and its tag was removed; 1.1.1 is the release these changes were meant to be.

## [1.0.0] - 2026-09-27

### Added

- Graphics: `CornerRadius` (rounded backgrounds, borders and clipped content), `Opacity`, `Rotate`, `RotateLeft`/`RotateRight`, `Scale`, and linear and radial gradient backgrounds.
- `Canvas` for custom vector drawing: paths, Bézier curves, rectangles, rounded rectangles, circles and lines, filled or stroked.
- QR codes (`QrCode`) with automatic version and mask selection and four error correction levels, and Code 128 barcodes (`Barcode`). The encoders were verified against an independent QR reader and barcode library.
- Attachments (`WithAttachment`), shown in the attachments panel and marked with their relationship, e.g. the machine-readable XML of an invoice.
- PDF/A-2b and PDF/A-3b output (`DocumentSettings.Standard`) with a generated sRGB output intent and XMP metadata. CI validates the output with veraPDF.
- Encryption with AES-256 (`DocumentSettings.Encryption`): user and owner passwords and permissions such as printing or copying.
- Right-to-left text: the Unicode bidirectional algorithm (UAX #9) resolves the direction of every character and reorders each line, mirroring brackets on the way. Both conformance files of the Unicode Character Database pass, 861,948 cases in all. `Direction`/`RightToLeft` override the direction a paragraph would take by itself.
- Arabic and the other cursive scripts: letters take their initial, medial, final and isolated forms and the ligatures the script requires, from the font's own `GSUB` rules (lookup types 1–7, with `GDEF` glyph classes and mark filtering). The output was compared glyph by glyph with HarfBuzz on two fonts and several thousand lines.
- A glyph that stands for several characters, such as a ligature, is mapped back to all of them in the `ToUnicode` map, so the text still extracts.
- Accessible documents (`DocumentSettings.Tagged`): the structure of the document is written beside its pages, with headings (`Heading`), paragraphs, lists, tables whose header cells say which column they head, figures with a description (`Alt`), links, and page furniture marked as decoration. `DocumentMetadata.Language` names the language. The output passes PDF/UA-1, on its own and together with PDF/A-3b; CI validates both with veraPDF.
- WebP images, both lossless (VP8L) and lossy (VP8), with transparency. PDF has no WebP, so the picture is decoded and embedded as pixels. The decoders were checked against libwebp on 229 generated pictures — every one identical, pixel for pixel.
- Colour emoji, from all four tables fonts use for them: layers of outlines (`COLR`/`CPAL`), drawings (`SVG `) and pictures (`sbix`, `CBDT`/`CBLC`). Flags, skin tones, keycaps and sequences joined by a zero width joiner are composed through the font's own rules, and the characters are written invisibly underneath so the text still extracts.
- Gradients can be transparent: the `stop-opacity` of an SVG gradient becomes a PDF soft mask, so a gradient that fades out no longer covers what is under it.
- OpenType fonts with Compact Font Format outlines (`.otf`, and collections that hold them). They are embedded as a CID-keyed subset, with unused glyphs and unreachable subroutines dropped and the remaining calls renumbered. Checked against 127 faces and 6,888 glyphs of a machine's font library: every outline came back identical to the original.
- HTML templates (`Html`, `HtmlFile`): headings, paragraphs, lists, tables with spans and column widths, pictures, preformatted text and links, styled by a `<style>` element, a `style` attribute or a style sheet passed beside the markup. Selectors by tag, class, id, descendant and child are matched with CSS specificity; margins collapse as CSS says. The markup becomes ordinary Papira elements, so it paginates and takes part in a tagged document. Block by block, the output agrees with what Chrome prints from the same markup to within a point.
- Links on part of a paragraph (`text.Span("...").Hyperlink(...)` and `.SectionLink(...)`), where a whole block used to be the smallest thing that could be clicked. In a tagged document each one becomes a `Link` element of its own, as PDF/UA asks.
- Fillable forms: text fields (`TextField`, single line or several, with a length limit), checkboxes (`Checkbox`) and dropdowns (`Dropdown`). Papira draws the appearance of every field itself, so a form looks and prints the same in every viewer — and stays valid as PDF/A, which does not allow leaving that to the reader. Fields carry what they are for (`Tooltip`), whether they have to be filled in (`Required`), and whether they can be (`ReadOnly`); in a tagged document each one also takes its place in the structure, and such a form passes PDF/UA-1.
- SVG drawings (`Svg`, `SvgImage`): paths with arcs, the basic shapes, groups, `use`/`symbol`, nested viewports, transforms, clip paths, linear and radial gradients, opacity and the stroke properties, styled by presentation attributes, a `style` attribute or a `<style>` element. The output was compared pixel by pixel with the SVG renderer of macOS.

### Changed

- The canvas keeps a full transform matrix instead of an offset, so text, images and shapes can be rotated and scaled.

### Fixed

- Line dashes, caps, joins, character spacing and the text render mode could leak out of a group: the canvas assumed a "Q" restored the PDF defaults instead of forgetting what it had cached.
- A tagged document with more than one annotation on a page wrote a number tree whose entries ran into one another, which made the file unreadable to strict parsers.
- A WebP picture was written with an empty name before its filter (`/Filter//FlateDecode`), which strict parsers complain about.
- A table cell of a tagged document that spanned several columns or rows did not say so, which left a reader — and PDF/UA-1 — with a table whose rows differed in width.

## [0.2.0] - 2026-09-22

### Added

- Bulleted and numbered lists (`List`, `NumberedList`) with custom markers, start numbers and nesting.
- Table cells spanning several rows (`RowSpan`). Rows connected by a row span are laid out and paginated as a group.
- Hyperlinks (`Hyperlink`), internal links to named sections (`Section`, `SectionLink`) and a document outline (`Bookmark`) shown in the bookmarks panel of PDF viewers. Links on content split across pages are clickable on every page.
- Per-character font fallback: `FontFamily(family, params fallbacks)`, the global `FontManager.FallbackFontFamilies` list, and automatic use of other registered fonts for characters the primary font lacks.
- Invisible formatting characters (zero-width joiners, variation selectors, byte order mark) are no longer drawn as `.notdef` boxes.
- Pair kerning from the OpenType GPOS `kern` feature (pair adjustment lookups, formats 1 and 2, including extension lookups) with a fallback to the legacy `kern` table. Kerned text is written with `TJ` position adjustments, so it stays selectable and searchable.

### Changed

- `ColumnSpan` returns `ITableCellContainer`, so it can be chained with `RowSpan`, and `FontFamily` accepts optional fallback families. Both changes are source compatible; code built against 0.1 must be recompiled.
- The sample benchmark warms up for two seconds before measuring, so the numbers reflect fully optimized code. The README now reports about 0.6 ms per invoice on one thread.

## [0.1.0] - 2026-09-22

First public release.

### Added

- PDF 1.7 writer with Flate compression and configurable compression level.
- Fluent layout API: `Column`, `Row`, `Table` (column spans, header repeated on every page), `Text`, `Image`, `LineHorizontal`/`LineVertical`, padding, borders, backgrounds, alignment, size constraints, `Extend`, `ShowEntire`, `EnsureSpace` and `PageBreak`.
- Automatic pagination with repeating page headers and footers, `Background`/`Foreground` page layers and multiple page sections.
- Rich text: spans with font family, size, weight, italic, color, underline, strikethrough, letter spacing and line height. Left, center, right and justified alignment. Current page number and total page count.
- TrueType (`.ttf`, `.ttc`) parser with font subsetting and ToUnicode maps, so text in generated files can be selected and searched.
- Bundled Lato font family as the default font, plus system font lookup and custom font registration.
- JPEG (pass-through) and PNG images: all color types and bit depths, transparency (soft masks) and interlacing.
- Multi-core output stage (content compression, font subsetting, image encoding). Documents can be generated concurrently.
- Document metadata (title, author, subject, keywords, creator, producer, creation date).
- Deterministic output: identical input (with a fixed `CreationDate`) produces byte-identical files.
- Hardened parsing of untrusted fonts and images: size limits, bounded decompression and validation of all offsets.

[1.6.1]: https://github.com/mertgundoganx/Papira/compare/v1.6.0...v1.6.1
[1.6.0]: https://github.com/mertgundoganx/Papira/compare/v1.5.0...v1.6.0
[1.5.0]: https://github.com/mertgundoganx/Papira/compare/v1.4.2...v1.5.0
[1.4.2]: https://github.com/mertgundoganx/Papira/compare/v1.4.1...v1.4.2
[1.4.1]: https://github.com/mertgundoganx/Papira/compare/v1.4.0...v1.4.1
[1.4.0]: https://github.com/mertgundoganx/Papira/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/mertgundoganx/Papira/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/mertgundoganx/Papira/compare/v1.1.1...v1.2.0
[1.1.1]: https://github.com/mertgundoganx/Papira/compare/v1.0.0...v1.1.1
[1.0.0]: https://github.com/mertgundoganx/Papira/compare/v0.2.0...v1.0.0
[0.2.0]: https://github.com/mertgundoganx/Papira/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/mertgundoganx/Papira/releases/tag/v0.1.0
