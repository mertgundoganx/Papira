using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Papira.Tests;

/// <summary>Minimal structural PDF checks used by the tests (independent of the writer's code).</summary>
internal sealed partial class PdfInspector
{
    private readonly byte[] _data;
    private readonly string _text;

    public PdfInspector(byte[] data)
    {
        _data = data;
        _text = Encoding.Latin1.GetString(data);
    }

    public int PageCount => PageRegex().Count(_text);

    /// <summary>Validates header, trailer and that every xref entry points at the right object.</summary>
    public void AssertValidStructure()
    {
        Assert.StartsWith("%PDF-1.7", _text);
        Assert.EndsWith("%%EOF\n", _text);

        var startXref = int.Parse(Regex.Match(_text, @"startxref\n(\d+)\n%%EOF\n$").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n", _text[startXref..]);

        var header = Regex.Match(_text[startXref..], @"^xref\n0 (\d+)\n");
        var count = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
        var entries = startXref + header.Length;

        for (var i = 1; i < count; i++)
        {
            var entry = _text.Substring(entries + i * 20, 20);
            Assert.Matches(@"^\d{10} 00000 n\r\n$", entry);
            var offset = int.Parse(entry[..10], CultureInfo.InvariantCulture);
            Assert.StartsWith($"{i} 0 obj", _text[offset..]);
        }

        Assert.Contains($"/Size {count}", _text);
    }

    /// <summary>All stream contents, inflated when Flate-compressed.</summary>
    public IEnumerable<string> Streams()
    {
        foreach (Match match in StreamRegex().Matches(_text))
        {
            var length = int.Parse(match.Groups["len"].Value, CultureInfo.InvariantCulture);
            var start = match.Index + match.Length;
            var raw = _data.AsSpan(start, length).ToArray();
            if (match.Value.Contains("/Filter/FlateDecode"))
            {
                using var zlib = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                raw = output.ToArray();
            }

            yield return Encoding.Latin1.GetString(raw);
        }
    }

    public string Raw => _text;

    /// <summary>Content streams of the pages, in page order, resolved through each page's /Contents reference.</summary>
    public IReadOnlyList<string> PageContents()
    {
        var streams = ObjectStreams();
        return PageContentRegex().Matches(_text)
            .Select(m => streams[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)])
            .ToList();
    }

    /// <summary>Stream contents by object number, inflated when Flate-compressed.</summary>
    private Dictionary<int, string> ObjectStreams()
    {
        var result = new Dictionary<int, string>();
        foreach (Match match in ObjectStreamRegex().Matches(_text))
        {
            var length = int.Parse(match.Groups["len"].Value, CultureInfo.InvariantCulture);
            var start = match.Index + match.Length;
            var raw = _data.AsSpan(start, length).ToArray();
            if (match.Value.Contains("/Filter/FlateDecode"))
            {
                using var zlib = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                raw = output.ToArray();
            }

            result[int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture)] = Encoding.Latin1.GetString(raw);
        }

        return result;
    }

    /// <summary>
    /// Text of every glyph run (one line per run), decoded through the ToUnicode map of the font the run
    /// is drawn in. Where the document says what a piece of drawing stands for (<c>/ActualText</c>, which
    /// the scripts that reorder their syllables need), that is what a reader is given instead of the
    /// glyphs. The text of a form the page draws (text drawn see-through, say) is read where it is drawn.
    /// </summary>
    public string ExtractText()
    {
        var builder = new StringBuilder();
        foreach (var (content, resources) in Pages())
            Read(content, resources, builder, null, forms: true, depth: 0);

        return builder.ToString();
    }

    /// <summary>
    /// Glyph runs with their page index and start position (PDF coordinates), in drawing order. Only the
    /// page's own content is read: a run inside a form has a position in the form's space, not the page's.
    /// </summary>
    public List<(int Page, float X, float Y, string Text)> TextRuns()
    {
        var runs = new List<(int, float, float, string)>();
        var pages = Pages();

        for (var p = 0; p < pages.Count; p++)
        {
            var found = new List<(float X, float Y, string Text)>();
            Read(pages[p].Content, pages[p].Resources, new StringBuilder(), found, forms: false, depth: 0);
            runs.AddRange(found.Select(run => (p, run.X, run.Y, run.Text)));
        }

        return runs;
    }

    /// <summary>
    /// Every string of the file, decoded: the ones written as text in parentheses and the ones written
    /// as UTF-16 hex. Used to look for names, tooltips and the options of a dropdown.
    /// </summary>
    public List<string> ExtractStrings()
    {
        var strings = new List<string>();
        foreach (Match match in Regex.Matches(_text, @"\((?<literal>(?:\\.|[^()\\])*)\)|<FEFF(?<hex>[0-9A-F]*)>"))
        {
            if (match.Groups["hex"].Success)
            {
                var hex = match.Groups["hex"].Value;
                var chars = new char[hex.Length / 4];
                for (var i = 0; i < chars.Length; i++)
                    chars[i] = (char)Convert.ToUInt16(hex.Substring(i * 4, 4), 16);
                strings.Add(new string(chars));
            }
            else
            {
                strings.Add(Regex.Replace(match.Groups["literal"].Value, @"\\(.)", "$1"));
            }
        }

        return strings;
    }

    /// <summary>The text of the glyph runs of one stream — the appearance of a form field, say.</summary>
    public string TextIn(string stream)
    {
        // The stream is found among the objects of the file, for the fonts its own resources name.
        var id = ObjectStreams().FirstOrDefault(entry => entry.Value == stream).Key;
        var resources = id > 0 && Dictionaries().TryGetValue(id, out var dictionary) ? Entry(dictionary, "Resources") : null;

        var builder = new StringBuilder();
        var runs = new List<(float X, float Y, string Text)>();
        Read(stream, resources, builder, runs, forms: false, depth: 0);
        return string.Concat(runs.Select(run => run.Text));
    }

    /// <summary>
    /// Reads the text of a content stream in drawing order: each run is decoded with the font the last
    /// <c>Tf</c> before it chose, looked up in the resources of the stream. A run whose font cannot be
    /// found is decoded with every font's map at once, as a last resort.
    /// </summary>
    private void Read(string content, string? resources, StringBuilder builder, List<(float X, float Y, string Text)>? runs, bool forms, int depth)
    {
        var fonts = Names(resources, "Font");
        Dictionary<string, string>? map = null;
        var hidden = -1;

        foreach (Match match in ContentRegex().Matches(content))
        {
            if (match.Groups["font"].Success)
            {
                map = fonts.TryGetValue(match.Groups["font"].Value, out var font) ? FontMap(font) : null;
                continue;
            }

            // What a span stands for is read instead of the glyphs inside it.
            if (match.Index < hidden)
                continue;

            if (match.Groups["actual"].Success)
            {
                // The byte order mark is taken off as a whole; trimming its letters took the start of a
                // character such as U+E000 with it.
                var hex = match.Groups["actual"].Value;
                if (hex.StartsWith("FEFF", StringComparison.Ordinal))
                    hex = hex[4..];

                // The text the span stands for, written as UTF-16.
                for (var i = 0; i + 4 <= hex.Length; i += 4)
                    builder.Append((char)Convert.ToUInt16(hex.Substring(i, 4), 16));

                builder.Append('\n');
                var close = content.IndexOf("EMC", match.Index + match.Length, StringComparison.Ordinal);
                hidden = close < 0 ? content.Length : close + 3;
                continue;
            }

            if (match.Groups["xobject"].Success)
            {
                if (forms && depth < 8 && Names(resources, "XObject").TryGetValue(match.Groups["xobject"].Value, out var id) &&
                    Dictionaries().TryGetValue(id, out var form) && form.Contains("/Subtype/Form", StringComparison.Ordinal) &&
                    ObjectStreams().TryGetValue(id, out var formContent))
                {
                    Read(formContent, Entry(form, "Resources") ?? resources, builder, runs, forms, depth + 1);
                }

                continue;
            }

            var text = new StringBuilder();
            var glyphs = map ?? ToUnicodeMap();
            foreach (Match segment in HexStringRegex().Matches(match.Groups["glyphs"].Value))
            {
                var hex = segment.Groups[1].Value;
                for (var i = 0; i + 4 <= hex.Length; i += 4)
                    text.Append(glyphs.TryGetValue(hex.Substring(i, 4), out var decoded) ? decoded : "\uFFFD");
            }

            builder.Append(text).Append('\n');
            runs?.Add((
                float.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture),
                float.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture),
                text.ToString()));
        }
    }

    /// <summary>The content of each page with the resources it draws with, in page order.</summary>
    private List<(string Content, string? Resources)> Pages()
    {
        var streams = ObjectStreams();
        var pages = new List<(string, string?)>();
        foreach (Match match in PageContentRegex().Matches(_text))
        {
            var start = _text.LastIndexOf(" 0 obj\n", match.Index, StringComparison.Ordinal);
            var end = _text.IndexOf("\nendobj", match.Index, StringComparison.Ordinal);
            var page = start < 0 || end < 0 ? match.Value : _text[start..end];
            pages.Add((streams[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)], Entry(page, "Resources")));
        }

        return pages;
    }

    /// <summary>
    /// The dictionary each object of the file starts with, by object number, found through the cross
    /// reference table. A stream's is the one in front of its data.
    /// </summary>
    private Dictionary<int, string> Dictionaries()
    {
        if (_dictionaries != null)
            return _dictionaries;

        _dictionaries = [];
        var startXref = Regex.Match(_text, @"startxref\n(\d+)\n%%EOF\n$");
        if (!startXref.Success)
            return _dictionaries;

        var table = int.Parse(startXref.Groups[1].Value, CultureInfo.InvariantCulture);
        var header = Regex.Match(_text[table..], @"^xref\n0 (\d+)\n");
        if (!header.Success)
            return _dictionaries;

        var count = int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
        for (var i = 1; i < count; i++)
        {
            var entry = table + header.Length + i * 20;
            if (entry + 10 > _text.Length || !int.TryParse(_text.AsSpan(entry, 10), CultureInfo.InvariantCulture, out var offset))
                continue;

            var body = _text.IndexOf("obj\n", offset, StringComparison.Ordinal);
            if (body < 0)
                continue;

            body += 4;
            var end = _text.IndexOf("\nendobj", body, StringComparison.Ordinal);
            var stream = _text.IndexOf(">>\nstream\n", body, StringComparison.Ordinal);
            if (stream >= 0 && (end < 0 || stream < end))
                end = stream + 2;

            if (end > body)
                _dictionaries[i] = _text[body..end];
        }

        return _dictionaries;
    }

    private Dictionary<int, string>? _dictionaries;
    private readonly Dictionary<int, Dictionary<string, string>> _fontMaps = [];

    /// <summary>
    /// The value of an entry of a dictionary that is itself a dictionary: written in place, or a reference
    /// to an object, which is then looked up.
    /// </summary>
    private string? Entry(string dictionary, string key)
    {
        var match = Regex.Match(dictionary, "/" + key + @"(?![A-Za-z])\s*(?:(?<id>\d+) 0 R|(?<open><<))");
        if (!match.Success)
            return null;

        if (match.Groups["id"].Success)
            return Dictionaries().GetValueOrDefault(int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture));

        // The dictionary written in place runs to the >> that closes its <<.
        var start = match.Groups["open"].Index;
        var depth = 0;
        for (var i = start; i + 1 < dictionary.Length; i++)
        {
            if (dictionary[i] == '<' && dictionary[i + 1] == '<')
            {
                depth++;
                i++;
            }
            else if (dictionary[i] == '>' && dictionary[i + 1] == '>')
            {
                depth--;
                i++;
                if (depth == 0)
                    return dictionary[start..(i + 1)];
            }
        }

        return null;
    }

    /// <summary>The names a resource dictionary gives the fonts or forms it holds, with their object numbers.</summary>
    private Dictionary<string, int> Names(string? resources, string kind)
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        if (resources == null || Entry(resources, kind) is not { } entries)
            return names;

        foreach (Match match in Regex.Matches(entries, @"/(?<name>[^\s/<>\[\]()]+)\s*(?<id>\d+) 0 R"))
            names[match.Groups["name"].Value] = int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture);

        return names;
    }

    /// <summary>The ToUnicode map of one font, by the font's object number.</summary>
    private Dictionary<string, string>? FontMap(int font)
    {
        if (_fontMaps.TryGetValue(font, out var cached))
            return cached;

        if (!Dictionaries().TryGetValue(font, out var dictionary))
            return null;

        var reference = Regex.Match(dictionary, @"/ToUnicode (\d+) 0 R");
        if (!reference.Success || !ObjectStreams().TryGetValue(int.Parse(reference.Groups[1].Value, CultureInfo.InvariantCulture), out var cmap))
            return null;

        return _fontMaps[font] = ParseCMap(cmap);
    }

    private Dictionary<string, string> ToUnicodeMap()
    {
        if (_allFonts != null)
            return _allFonts;

        var map = new Dictionary<string, string>();
        foreach (var cmap in Streams().Where(s => s.Contains("begincmap")))
        {
            foreach (var entry in ParseCMap(cmap))
                map[entry.Key] = entry.Value;
        }

        return _allFonts = map;
    }

    private Dictionary<string, string>? _allFonts;

    private static Dictionary<string, string> ParseCMap(string cmap)
    {
        var map = new Dictionary<string, string>();
        var index = cmap.IndexOf("beginbfchar", StringComparison.Ordinal);
        if (index < 0)
            return map;

        foreach (Match m in CMapEntryRegex().Matches(cmap[index..]))
        {
            var hex = m.Groups[2].Value;
            var chars = new char[hex.Length / 4];
            for (var i = 0; i < chars.Length; i++)
                chars[i] = (char)Convert.ToUInt16(hex.Substring(i * 4, 4), 16);
            map[m.Groups[1].Value] = new string(chars);
        }

        return map;
    }

    [GeneratedRegex(@"<([0-9A-F]{4})><([0-9A-F]+)>")]
    private static partial Regex CMapEntryRegex();

    [GeneratedRegex(@"1 0 0(?:\.2)? 1 (?<x>-?[\d.]+) (?<y>-?[\d.]+) Tm (?<glyphs><[0-9A-F]*> Tj|\[[^\]]*\] TJ)")]
    private static partial Regex GlyphRunRegex();

    /// <summary>What reading the text of a content stream looks at: fonts chosen, spans that stand for text, glyph runs and forms drawn.</summary>
    [GeneratedRegex(@"/(?<font>[^\s/<>\[\]()]+)\s+-?[\d.]+\s+Tf|/Span<</ActualText<(?<actual>[0-9A-F]*)>>>BDC|1 0 0(?:\.2)? 1 (?<x>-?[\d.]+) (?<y>-?[\d.]+) Tm (?<glyphs><[0-9A-F]*> Tj|\[[^\]]*\] TJ)|/(?<xobject>[^\s/<>\[\]()]+)\s+Do\b")]
    private static partial Regex ContentRegex();

    [GeneratedRegex(@"<([0-9A-F]*)>")]
    private static partial Regex HexStringRegex();

    [GeneratedRegex(@"/Type/Page/")]
    private static partial Regex PageRegex();

    [GeneratedRegex(@"<</Length (?<len>\d+)[^\n]*>>\nstream\n")]
    private static partial Regex StreamRegex();

    [GeneratedRegex(@"(?<id>\d+) 0 obj\n<</Length (?<len>\d+)[^\n]*>>\nstream\n")]
    private static partial Regex ObjectStreamRegex();

    [GeneratedRegex(@"/Type/Page/[^>]*?/Contents (\d+) 0 R")]
    private static partial Regex PageContentRegex();
}
