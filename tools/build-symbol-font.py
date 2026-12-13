#!/usr/bin/env python3
"""Builds src/Papira/Resources/Fonts/PapiraSymbols.woff2, the symbol font Papira falls back to last.

Papira draws only with the fonts it was given, so that a document comes out the same everywhere. Lato,
the default font, has no stars, check marks, triangles or boxes, which templates use all the time; this
font has them. It is made from four fonts of the Noto project, all under the SIL Open Font License 1.1:
the symbol blocks templates use are taken from them, the characters Lato already draws and those that are
emoji by default (which belong to an emoji font) are left out, and the rest is put into one font without
hinting or layout tables. It is stored as WOFF2, which Papira unpacks the first time a symbol is needed,
so that it adds as little as possible to the assembly and the package. The Noto fonts reserve no font
name, so the result is named "Papira Symbols" and cannot be mistaken for a Noto font installed on the
machine. The same sources make the same file, byte for byte.

Requires fontTools and brotli (pip install fonttools brotli). Usage:

    mkdir noto && cd noto
    base=https://raw.githubusercontent.com/google/fonts/97b86ff6f36da243cc5de16185f9e82eebec2970/ofl
    curl -o NotoSansSymbols2-Regular.ttf $base/notosanssymbols2/NotoSansSymbols2-Regular.ttf
    curl -o NotoSansSymbols.ttf "$base/notosanssymbols/NotoSansSymbols%5Bwght%5D.ttf"
    curl -o NotoSansMath-Regular.ttf $base/notosansmath/NotoSansMath-Regular.ttf
    curl -o NotoSansMono.ttf "$base/notosansmono/NotoSansMono%5Bwdth,wght%5D.ttf"
    curl -O https://www.unicode.org/Public/18.0.0/ucd/emoji/emoji-data.txt
    cd .. && python3 tools/build-symbol-font.py noto src/Papira/Resources/Fonts
"""

import sys
import tempfile
from pathlib import Path

from fontTools import subset
from fontTools.merge import Merger
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

FAMILY = "Papira Symbols"
POSTSCRIPT = "PapiraSymbols-Regular"
VERSION = "1.000"

SYMBOLS_2 = "NotoSansSymbols2-Regular.ttf"
SYMBOLS = "NotoSansSymbols.ttf"
MATH = "NotoSansMath-Regular.ttf"
MONO = "NotoSansMono.ttf"

# The blocks taken, each from the first of its fonts that has a character. The symbol fonts are designed
# for symbols and come first; the box drawing and block elements, which only line up with each other when
# they come from one design, are taken whole from the monospaced font that has all of them.
DEFAULT_ORDER = [SYMBOLS_2, SYMBOLS, MATH]
BLOCKS = [
    (0x2000, 0x206F, DEFAULT_ORDER),     # General Punctuation (the leaders, bullets and marks Lato lacks)
    (0x20A0, 0x20CF, DEFAULT_ORDER),     # Currency Symbols
    (0x2100, 0x214F, DEFAULT_ORDER),     # Letterlike Symbols
    (0x2150, 0x218F, DEFAULT_ORDER),     # Number Forms
    (0x2190, 0x21FF, DEFAULT_ORDER),     # Arrows
    (0x2200, 0x22FF, DEFAULT_ORDER),     # Mathematical Operators
    (0x2300, 0x23FF, DEFAULT_ORDER),     # Miscellaneous Technical
    (0x2460, 0x24FF, DEFAULT_ORDER),     # Enclosed Alphanumerics
    (0x2500, 0x257F, [MONO]),            # Box Drawing
    (0x2580, 0x259F, [MONO]),            # Block Elements
    (0x25A0, 0x25FF, DEFAULT_ORDER),     # Geometric Shapes
    (0x2600, 0x26FF, DEFAULT_ORDER),     # Miscellaneous Symbols
    (0x2700, 0x27BF, DEFAULT_ORDER),     # Dingbats
    (0x27C0, 0x27EF, DEFAULT_ORDER),     # Miscellaneous Mathematical Symbols-A
    (0x27F0, 0x27FF, DEFAULT_ORDER),     # Supplemental Arrows-A
    (0x2900, 0x297F, DEFAULT_ORDER),     # Supplemental Arrows-B
    (0x2B00, 0x2BFF, DEFAULT_ORDER),     # Miscellaneous Symbols and Arrows
]

# How far the font reaches above and below the baseline. A browser makes a line of the normal height as
# tall as every font used on it asks for, so this is what a symbol adds to such a line: these are the
# metrics of Noto Sans, the text face the Noto symbols are drawn to stand beside, moved down by a unit so
# that their middle is where Lato's is. A line of a set height centres each font's letters on it, and
# with the middles level a symbol never makes such a line taller than Lato's own letters do.
ASCENT = 1068
DESCENT = -294

LATO = ["Lato-Regular.ttf", "Lato-Bold.ttf", "Lato-Italic.ttf", "Lato-BoldItalic.ttf"]


def emoji_presentation(path):
    """The characters drawn as emoji unless asked otherwise: those are left to an emoji font."""
    result = set()
    for line in path.read_text(encoding="utf-8").splitlines():
        fields = [field.strip() for field in line.split("#")[0].split(";")]
        if len(fields) != 2 or fields[1] != "Emoji_Presentation":
            continue
        start, _, end = fields[0].partition("..")
        result.update(range(int(start, 16), int(end or start, 16) + 1))
    return result


def load(path):
    font = TTFont(path)
    if "fvar" in font:
        # The default instance: regular weight, normal width.
        font = instantiateVariableFont(font, {axis.axisTag: axis.defaultValue for axis in font["fvar"].axes})
    return font


def subset_font(font, codepoints):
    options = subset.Options()
    options.hinting = False
    options.layout_features = []
    options.drop_tables += ["GSUB", "GPOS", "GDEF", "MATH", "vhea", "vmtx", "STAT", "gasp", "DSIG"]
    options.name_IDs = []
    options.glyph_names = False
    options.notdef_outline = True
    subsetter = subset.Subsetter(options)
    subsetter.populate(unicodes=sorted(codepoints))
    subsetter.subset(font)
    return font


def main():
    sources = Path(sys.argv[1])
    output = Path(sys.argv[2])

    lato = None
    for name in LATO:
        cmap = set(TTFont(output / name).getBestCmap())
        lato = cmap if lato is None else lato & cmap
    excluded = lato | emoji_presentation(sources / "emoji-data.txt")

    fonts = {name: load(sources / name) for name in [SYMBOLS_2, SYMBOLS, MATH, MONO]}
    dates = fonts[SYMBOLS_2]["head"].created, fonts[SYMBOLS_2]["head"].modified
    cmaps = {name: font.getBestCmap() for name, font in fonts.items()}
    chosen = {name: set() for name in fonts}
    for low, high, order in BLOCKS:
        for code in range(low, high + 1):
            if code in excluded:
                continue
            source = next((name for name in order if code in cmaps[name]), None)
            if source:
                chosen[source].add(code)

    # The merger reads its fonts from files.
    with tempfile.TemporaryDirectory() as directory:
        parts = []
        for name, codes in chosen.items():
            if codes:
                path = Path(directory) / name
                subset_font(fonts[name], codes).save(path)
                parts.append(str(path))
        merged = Merger().merge(parts)

    head = merged["head"]
    head.fontRevision = float(VERSION)
    head.created, head.modified = dates
    hhea = merged["hhea"]
    hhea.ascent, hhea.descent, hhea.lineGap = ASCENT, DESCENT, 0
    os2 = merged["OS/2"]
    os2.sTypoAscender, os2.sTypoDescender, os2.sTypoLineGap = ASCENT, DESCENT, 0
    os2.usWinAscent, os2.usWinDescent = ASCENT, -DESCENT
    os2.usWeightClass = 400
    os2.fsType = 0
    os2.fsSelection = (os2.fsSelection & ~0b1100001) | 0b1000000    # regular, not italic or bold
    os2.achVendID = "NONE"
    head.macStyle = 0
    os2.recalcUnicodeRanges(merged)

    copyright = "Copyright 2022 The Noto Project Authors (https://github.com/notofonts/symbols, " \
                "https://github.com/notofonts/math, https://github.com/notofonts/latin-greek-cyrillic)"
    description = "Symbols from Noto Sans Symbols, Noto Sans Symbols 2, Noto Sans Math and Noto Sans Mono, " \
                  "subset and merged for Papira."
    license = "This Font Software is licensed under the SIL Open Font License, Version 1.1. " \
              "This license is available with a FAQ at: https://openfontlicense.org"
    names = {
        0: copyright,
        1: FAMILY,
        2: "Regular",
        3: f"{VERSION};NONE;{POSTSCRIPT}",
        4: f"{FAMILY} Regular",
        5: f"Version {VERSION}",
        6: POSTSCRIPT,
        10: description,
        13: license,
        14: "https://openfontlicense.org",
    }
    name = merged["name"]
    name.names = []
    for name_id, text in names.items():
        name.setName(text, name_id, 3, 1, 0x409)

    # The same sources make the same file, byte for byte: the dates are those of Noto Sans Symbols 2.
    merged.recalcTimestamp = False
    merged.flavor = "woff2"
    path = output / "PapiraSymbols.woff2"
    merged.save(path)

    covered = sorted(merged.getBestCmap())
    print(f"{path}: {len(covered)} characters, {len(merged.getGlyphOrder())} glyphs, "
          f"{path.stat().st_size} bytes; " +
          ", ".join(f"{Path(source).stem} {len(codes)}" for source, codes in chosen.items()))


if __name__ == "__main__":
    main()
