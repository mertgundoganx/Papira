# Comparing Papira with Chrome

This tool lays out the same HTML with Papira and with headless Chrome, reads the words back out of both PDFs,
and measures how far apart they stand. The last results are in [RESULTS.md](RESULTS.md).

It is run by hand. It is not part of `Papira.slnx`, and continuous integration does not build it.

## What you need

- The .NET SDK named in `global.json`, and the .NET 10 runtime.
- Google Chrome or Chromium. The usual places on macOS, Linux and Windows are tried; otherwise pass `--chrome`
  or set `CHROME_PATH`. It has been run on macOS only.
- Network access the first time, to restore [PdfPig](https://github.com/UglyToad/PdfPig) from NuGet.

## Running it

From the root of the repository:

```bash
dotnet run -c Release --project tools/chrome-parity
```

The table is printed. The HTML and both PDFs of each template are left in `tools/chrome-parity/output`, so that
you can open them side by side.

| Option | |
| --- | --- |
| `--chrome <path>` | The browser to run |
| `--templates <folder>` | Your own `.html` files instead of the ones here |
| `--output <folder>` | Where the HTML and the PDFs go |
| `--results <file.md>` | Also writes the report to a file |
| `--worst <count>` | Lists the words of each template that stand furthest apart |

To write `RESULTS.md` again:

```bash
dotnet run -c Release --project tools/chrome-parity -- --results tools/chrome-parity/RESULTS.md
```

For your own templates, put `<!-- fonts -->` in the `<head>` and use `font-family: Lato`; the tool notes any other
font a PDF uses. Set a page size with `@page { size: A4 }`: without one, Papira takes A4 and Chrome takes its own
default, which was US Letter here.

## How it measures

- **Same file, same font.** The four Lato files Papira bundles are written into the HTML as `@font-face` rules
  with data URIs, in place of `<!-- fonts -->`. Chrome and Papira then read that one file. Neither takes a font
  from the machine.
- **An independent reader.** PdfPig reads both PDFs, in the same way. No Papira code is used to read them.
- **Words.** Letters are joined in the order they are drawn. A word ends at a space, on another baseline, or at a
  gap clearly wider than the letter-spacing around it. Ligatures count as their letters.
- **Position.** Where the baseline of the first letter starts, in points from the top left corner of the page.
- **Matching.** The first "the" in reading order goes with the first "the", the second with the second, and so on.
  If one file has a word more often than the other, the closest ones on a page are paired and the rest is
  listed as unmatched.
- **Another page.** A pair on two different pages is counted in its own column and left out of the distances.
- **Distances.** Absolute values. The 95th percentile and the maximum are words that were measured, not
  interpolated.

It looks at text only. Colours, borders, backgrounds and pictures are not compared, and a table of eight
templates says nothing about CSS they do not use.

## The templates

Eight documents written for this comparison, with invented people, companies and figures: an invoice, a bank
statement, a payslip, a report with grid and flexible boxes, a landscape certificate, a letter, a stock list over
several pages, and a till receipt. They were written before the first run and have not been changed to bring the
numbers closer.

Papira 1.6.0 stood up to 1.85 pt off on the invoice: a `border: none` did not undo an earlier `border-bottom`. This
comparison found that, and 1.6.1 fixes it.

## What the differences are

As of 2027-01-01, with Papira 1.6.1 and Chrome 159:

- **`payslip`, up to 17.55 pt up.** Two tables of different heights stand side by side in a grid. Chrome
  stretches the shorter one to the height of the row and shares the extra space among its rows; Papira leaves
  it at its own height. The same happens in a flexible box. With `align-items: start` nothing is
  stretched, and the two agree.
- **`letter` and `report`, up to about a point down.** At some combinations of font size and line height, such
  as 8.5pt at 1.5, text stands about one CSS pixel (0.75 pt) lower within its line. The lines themselves are as
  tall as in Chrome.
- **`letter`, spaces.** In justified lines Papira moves the pen instead of writing a space character; Chrome
  writes one. The words stand in the same places, and PDF readers usually infer the space from the gap.
- **`statement`, 0.74 pt across.** The page number in the bottom right margin.
- **Page size.** Chrome writes A4 as 594.96 x 841.92 pt, Papira as 595.28 x 841.89 pt.
