# Security Policy

## Supported versions

Security fixes are released only for the latest published version.

| Version | Supported |
|---------|-----------|
| 1.x (the latest release) | Yes |
| Any earlier 1.x release  | No — update to the latest; 1.x keeps the public API compatible, so an update needs no change to your code |
| < 1.0   | No        |

## Reporting a vulnerability

**Please do not report security vulnerabilities through public GitHub issues, discussions or pull requests.**

Report them privately with GitHub's [private vulnerability reporting](https://github.com/mertgundoganx/Papira/security/advisories/new) (the **Security** tab of the repository, then **Report a vulnerability**).

Please include:

- the affected version,
- a description of the issue and its impact,
- steps to reproduce, ideally a minimal program and any input file (font, image) that triggers the problem.

You can expect an acknowledgement within 7 days. Once the issue is confirmed, a fix will be prepared and released, and the advisory will be published with credit to you, unless you prefer to stay anonymous.

## Scope and threat model

Papira runs inside your process and parses the fonts and images you give it. Areas where security matters most:

- **Parsing untrusted input.** The font parsers (TrueType, CFF, OpenType layout and colour tables), the PNG, JPEG and WebP decoders, and the HTML, CSS and SVG parsers process data that may come from users.
- **Markup from templates.** HTML is often a template filled with data from anyone. Reading a file outside `HtmlOptions.BaseDirectory` (through a link inside it, too), fetching over the network without `AllowRemoteImages`/`AllowRemoteStyleSheets`/`AllowRemoteFonts`, reaching the machine's own network without `allowPrivateNetworks` (through a redirection or a name that resolves differently, too), or one document's requests carrying what another document's server sent (cookies) are all in scope.
- **Fonts named by markup.** An `@font-face` rule hands its font to the font parsers: a font given as a data URI or as a file inside `HtmlOptions.BaseDirectory` needs no permission, so whoever writes the markup reaches the TrueType, CFF, WOFF and WOFF2 readers. A document reads only the fonts of families its styles name, at most 1,024 font files and 128 MB of unpacked font data in all (each file counted at the size it says it unpacks to, before it is unpacked); fonts that unpack to more are left out. Markup that does not need fonts of its own can have its `@font-face` rules ignored with `HtmlOptions.WebFonts(false)`.
- **Encryption.** Papira encrypts with AES-256 (revision 6). Weaknesses in key derivation, permission handling or the use of randomness are in scope. Malformed input should fail with an exception (`InvalidDataException`, `NotSupportedException`). Crashes, hangs, unbounded memory use or out-of-bounds access caused by crafted input are all in scope.
- **Resource exhaustion.** Layouts that make the engine loop without progress should hit `DocumentSettings.MaxPages` or throw `DocumentLayoutException`. A PNG or WebP picture that has to be decoded is refused before decoding when its header states more pixels than `Image.MaxDecodedPixels` (64 million by default; decoding takes some five to nine bytes a pixel at its peak); memory use beyond that for a picture within the limit is in scope. The pictures of markup are decoded at most eight at a time, and no more side by side than about 256 MB of decoding allows.
- **E-invoice XML.** The XML given to `Document.WithElectronicInvoice` is read with document type definitions refused and nothing outside it resolved; an entity expansion or an external entity that is read is in scope.

Out of scope:

- Content that you put into a document yourself (Papira does not sanitize text; a PDF is not an HTML context).
- Vulnerabilities in PDF viewers that open files produced by Papira.

If you accept fonts or images from untrusted users in a server application, also enforce your own limits on upload size and request time, and consider lowering `Image.MaxDecodedPixels` to what your documents need: it applies to the whole process.

`Document.FromHtmlFile` and `IContainer.HtmlFile` make the folder of the HTML file its `BaseDirectory`: everything in that folder and below it can be read by the markup. Do not write markup from others into a folder shared with other files, such as the system's temporary folder; give it a folder of its own, or use `FromHtml` with a `BaseDirectory` of your choosing.

Links inside `HtmlOptions.BaseDirectory` are followed to where they lead when a file is read, and a file whose final target is outside the folder is not read. The check and the opening of the file are two steps, so a process that can create or change links inside the folder while documents are written can still race them; keep the folder writable only by those you trust.
