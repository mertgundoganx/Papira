using System.Globalization;
using Papira.Fonts;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// The fonts the style sheets of the markup declare with <c>@font-face</c>, added to the fonts only the
/// markup sees. Each rule's sources are tried in the order they are written, as a browser tries them: a
/// source in a format Papira cannot read is passed over without being read, and one that cannot be had or
/// is not a font gives way to the next.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>How many of the sources of one rule are tried. A rule names a few; a list of thousands is passed over after these.</summary>
    private const int MaxFontSources = 32;

    /// <summary>How many fonts one document may fetch over the network.</summary>
    private const int MaxFontFetches = 256;

    /// <summary>
    /// How many times the sources still wanted are fetched, one round for every source that did not arrive
    /// and was followed by another on the network.
    /// </summary>
    private const int MaxFontRounds = 4;

    /// <summary>
    /// How many bytes the fonts of one document may unpack to in all, every font that is read counted at
    /// what its file says it unpacks to, whether it then turns out to be a font or not. A web font of a few
    /// hundred bytes may unpack to tens of megabytes, so a sheet of such rules could otherwise hold gigabytes.
    /// Four weights of a whole CJK family, the largest fonts in use, come to some eighty megabytes; a
    /// document of Latin text needs a few.
    /// </summary>
    private const long MaxFontBytes = 128L << 20;

    /// <summary>How many font files one document may read: a family split by alphabet and weight comes to a few hundred.</summary>
    private const int MaxFontReads = 1024;

    /// <summary>How many words of a name in a <c>font</c> or <c>font-family</c> declaration are taken as a family a rule may declare.</summary>
    private const int MaxFamilyWords = 8;

    /// <summary>What each source read so far came to: the font, or null where it was none.</summary>
    private readonly Dictionary<string, TrueTypeFont?> _fontFiles = new(StringComparer.Ordinal);

    private long _fontBytes;
    private int _fontReads;

    /// <summary>A source of a rule: a file or address, or the name of a font Papira already knows.</summary>
    private readonly record struct FontOrigin(string? Location, string? Local);

    /// <summary>One <c>@font-face</c> rule: the face it declares, where it may come from, and the font it came to.</summary>
    private sealed class Face
    {
        public required string Family { get; init; }

        public required (int Low, int High) Weight { get; init; }

        public required bool Italic { get; init; }

        /// <summary>Whether the rule's <c>unicode-range</c>, if it has one, covers the Latin alphabet.</summary>
        public required bool Latin { get; init; }

        public required List<FontOrigin> Sources { get; init; }

        /// <summary>The source to try next.</summary>
        public int Next { get; set; }

        /// <summary>Whether the source to try next is on the network and has been asked for.</summary>
        public bool Requested { get; set; }

        public TrueTypeFont? Font { get; set; }
    }

    /// <summary>
    /// Reads the <c>@font-face</c> rules, fetches what they name over the network together with the
    /// pictures the style sheets put behind boxes, and adds the fonts to those of the markup.
    /// </summary>
    private void FontFaces(HtmlNode root)
    {
        var faces = new List<Face>();
        var addresses = new HashSet<string>(StringComparer.Ordinal);

        // A browser reads the font of a rule only when text asks for its family. Which text asks for what is
        // only known once the document is laid out, so a family is read here when anything in the document
        // names it in a font family — which leaves out the rules nothing names, such as the rest of a font
        // service's sheet.
        var named = options.WebFontsEnabled && _sheet.FontFaces.Count > 0 ? NamedFamilies(root) : null;
        foreach (var rule in named != null ? _sheet.FontFaces : [])
        {
            if (ReadFace(rule, addresses) is { } face && Named(face.Family, named!))
                faces.Add(face);
        }

        var fetches = 0;
        for (var round = 0; round <= MaxFontRounds; round++)
        {
            var wanted = new List<string>();
            foreach (var face in faces)
                Advance(face, wanted, ref fetches);

            // The first round fetches the pictures as well, so that nothing waits on anything else; a
            // font's own address is not a picture, and is not fetched as one.
            if (options.Remote is { } fetcher && (round == 0 || wanted.Count > 0))
                fetcher.Fetch(round == 0 ? HtmlPaint.Addresses(PictureDeclarations(root)).Where(address => !addresses.Contains(address)) : [], [], wanted);

            if (wanted.Count == 0)
                break;
        }

        // What the last round fetched is tried as well, and a source after it that would have to be fetched
        // in a round of its own is passed over for the next, which may be a font already at hand.
        foreach (var face in faces)
            Advance(face, null, ref fetches);

        // A family is often split into several rules that each cover part of the alphabet. Papira keeps one
        // face of a family for each weight and slant, and keeps the one that covers the Latin letters.
        var latin = new Dictionary<(string Family, int Weight, bool Italic), bool>();
        foreach (var face in faces)
        {
            if (face.Font is not { } font)
                continue;

            // A rule that gives a range of weights is a variable font, which Papira draws at the weight its
            // file states; heavier text is then made bold from it, which is closer than drawing it light.
            var weight = Math.Clamp(font.Info.Weight, face.Weight.Low, face.Weight.High);
            var key = (face.Family.ToLowerInvariant(), weight, face.Italic);
            if (latin.TryGetValue(key, out var covered) && covered && !face.Latin)
                continue;

            latin[key] = face.Latin;
            options.Fonts.Add(face.Family, (FontWeight)weight, face.Italic, font);
        }
    }

    /// <summary>
    /// Tries the sources of a face from where it stopped, until one is a font or one has to be fetched first;
    /// with nowhere to note what is <paramref name="wanted"/>, a source that would have to be fetched is passed over.
    /// </summary>
    private void Advance(Face face, List<string>? wanted, ref int fetches)
    {
        while (face.Font == null && face.Next < face.Sources.Count)
        {
            var source = face.Sources[face.Next];
            if (source.Local is { } local)
            {
                face.Next++;
                face.Font = Local(local, face);
                continue;
            }

            var location = source.Location!;
            if (RemoteImages.IsRemote(location) && !face.Requested)
            {
                if (wanted != null && options.Remote?.Fonts != null && fetches < MaxFontFetches)
                {
                    face.Requested = true;
                    fetches++;
                    wanted.Add(location);
                    return;
                }

                face.Next++;
                continue;
            }

            face.Requested = false;
            face.Next++;
            face.Font = ReadFont(location);
        }
    }

    /// <summary>
    /// The font a source names, read once however many rules name it. Every file read is counted against
    /// what the document may read in all, at the size it says it unpacks to, before it is unpacked; past
    /// that, sources are passed over as if they could not be had.
    /// </summary>
    private TrueTypeFont? ReadFont(string location)
    {
        if (_fontFiles.TryGetValue(location, out var known))
            return known;

        TrueTypeFont? font = null;
        if (_fontReads < MaxFontReads && options.LoadFont(location) is { } data)
        {
            var size = WoffDecoder.ClaimedSize(data);
            if (_fontBytes + size <= MaxFontBytes)
            {
                _fontReads++;
                _fontBytes += size;
                try
                {
                    font = FontCache.Load(data)[0];
                }
                catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
                {
                    // A file that is not a font Papira can draw gives way to the next source, as in a browser.
                }
            }
        }

        _fontFiles[location] = font;
        return font;
    }

    /// <summary>
    /// Every name the document gives in a font family: in the <c>font-family</c> and <c>font</c>
    /// declarations of its sheets and style attributes outside <c>@font-face</c>, in custom properties that
    /// may stand for them, in <c>face</c> and <c>font-family</c> attributes, and in its options. The words of
    /// a <c>font</c> shorthand are taken from the end, since the family comes after the size.
    /// </summary>
    private HashSet<string> NamedFamilies(HtmlNode root)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (options.FontFamily is { } start)
            AddFamilies(start, names);

        foreach (var text in StyleText(root))
        {
            var fontFace = false;
            var from = 0;
            char quote = '\0';
            for (var i = 0; i <= text.Length; i++)
            {
                var c = i < text.Length ? text[i] : ';';
                if (quote != '\0')
                {
                    if (c == quote)
                        quote = '\0';

                    continue;
                }

                if (c is '"' or '\'')
                {
                    quote = c;
                    continue;
                }

                if (c is not (';' or '{' or '}'))
                    continue;

                var piece = text.AsSpan(from, i - from).Trim();
                from = i + 1;
                if (c == '{')
                {
                    fontFace = piece.StartsWith("@font-face", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                var colon = piece.IndexOf(':');
                if (!fontFace && colon > 0)
                {
                    var property = piece[..colon].Trim();
                    if (property.Equals("font-family", StringComparison.OrdinalIgnoreCase) ||
                        property.Equals("font", StringComparison.OrdinalIgnoreCase) || property.StartsWith("--", StringComparison.Ordinal))
                    {
                        AddFamilies(piece[(colon + 1)..].ToString(), names);
                    }
                }

                if (c == '}')
                    fontFace = false;
            }
        }

        var pending = new Stack<HtmlNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.IsText)
                continue;

            foreach (var attribute in (string[])["face", "font-family"])
            {
                if (node.Attribute(attribute) is { Length: > 0 } value)
                    AddFamilies(value, names);
            }

            foreach (var child in node.Children)
                pending.Push(child);
        }

        return names;
    }

    /// <summary>Adds each name of a list of families, and the last few words of each, which is where a <c>font</c> shorthand puts it.</summary>
    private static void AddFamilies(string value, HashSet<string> names)
    {
        foreach (var part in value.Split([',', '(', ')', '!']))
        {
            var words = part.Replace('"', ' ').Replace('\'', ' ').Split((char[])[' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries);
            for (var count = 1; count <= Math.Min(words.Length, MaxFamilyWords); count++)
                names.Add(string.Join(' ', words, words.Length - count, count));
        }
    }

    /// <summary>Whether a family a rule declares is among those the document names; one of very many words is taken to be.</summary>
    private static bool Named(string family, HashSet<string> names)
    {
        var words = family.Split((char[])[' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length > MaxFamilyWords || names.Contains(string.Join(' ', words));
    }

    /// <summary>
    /// A font <c>local()</c> names, among the fonts registered with <see cref="FontManager"/> and those of
    /// the system: a family, or a family followed by the name of its face, as in "Arial Bold Italic" or
    /// "Arial-BoldItalicMT".
    /// </summary>
    private TrueTypeFont? Local(string name, Face face)
    {
        name = name.Trim().Trim('"', '\'').Trim();
        if (name.Length == 0)
            return null;

        var weight = (FontWeight)Math.Clamp(face.Weight.Low, 100, 900);
        if (options.Fonts.TryResolve(name, weight, face.Italic, out var scoped) ||
            FontManager.TryResolveFamily(name, weight, face.Italic, out scoped))
        {
            return scoped.Font;
        }

        // The name of a face is its family's followed by words that say its weight and slant.
        var cut = name.LastIndexOfAny([' ', '-']);
        while (cut > 0)
        {
            var (family, style) = (name[..cut].Trim(), name[(cut + 1)..].Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant());
            if (FaceStyle(style) is { } named && FontManager.TryResolveFamily(family, named.Weight, named.Italic, out var resolved) && !resolved.FakeBold)
                return resolved.Font;

            cut = name.LastIndexOfAny([' ', '-'], cut - 1);
        }

        return null;
    }

    /// <summary>The weight and slant the name of a face says, from words such as "Bold", "SemiBoldItalic" or "BoldMT".</summary>
    private static (FontWeight Weight, bool Italic)? FaceStyle(string words)
    {
        if (words.EndsWith("mt", StringComparison.Ordinal))
            words = words[..^2];

        var italic = words.EndsWith("italic", StringComparison.Ordinal) || words.EndsWith("oblique", StringComparison.Ordinal);
        if (italic)
            words = words[..^(words.EndsWith("italic", StringComparison.Ordinal) ? 6 : 7)];

        FontWeight? weight = words switch
        {
            "" or "regular" or "normal" or "book" or "roman" => italic || words.Length > 0 ? FontWeight.Normal : null,
            "thin" or "hairline" => FontWeight.Thin,
            "extralight" or "ultralight" => FontWeight.ExtraLight,
            "light" => FontWeight.Light,
            "medium" => FontWeight.Medium,
            "semibold" or "demibold" => FontWeight.SemiBold,
            "bold" => FontWeight.Bold,
            "extrabold" or "ultrabold" => FontWeight.ExtraBold,
            "black" or "heavy" => FontWeight.Black,
            _ => null,
        };

        return weight is { } found ? (found, italic) : null;
    }

    /// <summary>The face a rule declares, or null where it names no family or no source.</summary>
    private static Face? ReadFace(CssFontFace rule, HashSet<string> addresses)
    {
        var descriptors = rule.Declarations;
        if (descriptors.GetValueOrDefault("font-family")?.Trim().Trim('"', '\'').Trim() is not { Length: > 0 } family ||
            descriptors.GetValueOrDefault("src") is not { } src)
        {
            return null;
        }

        var sources = new List<FontOrigin>();
        foreach (var entry in SplitTopLevel(src))
        {
            var text = entry.Trim();
            if (text.StartsWith("local(", StringComparison.OrdinalIgnoreCase))
            {
                if (sources.Count < MaxFontSources)
                    sources.Add(new FontOrigin(null, Inside(text, 5)));

                continue;
            }

            if (!text.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
                continue;

            var address = Inside(text, 3);
            addresses.Add(address);
            if (sources.Count < MaxFontSources && Readable(text) && ResolveStyleSheet(address, rule.Location) is { } location)
                sources.Add(new FontOrigin(location, null));
        }

        if (sources.Count == 0)
            return null;

        return new Face
        {
            Family = family,
            Weight = FaceWeight(descriptors.GetValueOrDefault("font-weight")),
            Italic = descriptors.GetValueOrDefault("font-style")?.Trim().ToLowerInvariant() is { } style &&
                (style == "italic" || style.StartsWith("oblique", StringComparison.Ordinal)),
            Latin = CoversLatin(descriptors.GetValueOrDefault("unicode-range")),
            Sources = sources,
        };
    }

    /// <summary>
    /// Whether the <c>format()</c> a source states, if any, is one Papira reads: TrueType, OpenType, a
    /// collection, WOFF or WOFF2. An SVG font or an Embedded OpenType one is passed over unread.
    /// </summary>
    private static bool Readable(string source)
    {
        var at = source.IndexOf("format(", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return true;

        foreach (var format in SplitTopLevel(Inside(source[at..], 6)))
        {
            var name = format.Trim().Trim('"', '\'').Trim().ToLowerInvariant();
            if (name.EndsWith("-variations", StringComparison.Ordinal))
                name = name[..^"-variations".Length];

            if (name is "woff" or "woff2" or "truetype" or "opentype" or "collection")
                return true;
        }

        return false;
    }

    /// <summary>The weights a rule covers: one, or a range of two, which <c>auto</c> makes all of them.</summary>
    private static (int Low, int High) FaceWeight(string? text)
    {
        var words = text == null ? [] : HtmlValues.SplitWords(text.Trim().ToLowerInvariant());
        if (words.Count == 1 && words[0] == "auto")
            return (1, 1000);

        var weights = new List<int>();
        foreach (var word in words)
        {
            int? weight = word switch
            {
                "normal" => 400,
                "bold" => 700,
                _ when float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 1000 =>
                    (int)MathF.Round(number),
                _ => null,
            };

            if (weight is not { } value || weights.Count == 2)
                return (400, 400);

            weights.Add(value);
        }

        return weights.Count switch
        {
            1 => (weights[0], weights[0]),
            2 => (Math.Min(weights[0], weights[1]), Math.Max(weights[0], weights[1])),
            _ => (400, 400),
        };
    }

    /// <summary>Whether a <c>unicode-range</c> covers the letter A, which is to say the Latin alphabet; no range covers everything.</summary>
    private static bool CoversLatin(string? ranges)
    {
        if (string.IsNullOrWhiteSpace(ranges))
            return true;

        foreach (var range in ranges.Split(','))
        {
            var text = range.Trim();
            if (!text.StartsWith("u+", StringComparison.OrdinalIgnoreCase))
                continue;

            text = text[2..];
            var dash = text.IndexOf('-', StringComparison.Ordinal);
            var (from, to) = dash >= 0
                ? (text[..dash], text[(dash + 1)..])
                : (text.Replace('?', '0'), text.Replace('?', 'F'));

            if (int.TryParse(from, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var low) &&
                int.TryParse(to, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var high) &&
                low <= 'A' && 'A' <= high)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What stands between the parentheses of a function whose name is <paramref name="name"/> characters long, out of its quotes.</summary>
    private static string Inside(string text, int name)
    {
        var end = text.IndexOf(')', name);
        var inner = end > name ? text[(name + 1)..end] : text[Math.Min(text.Length, name + 1)..];
        return inner.Trim().Trim('"', '\'').Trim();
    }

    /// <summary>The parts of a list separated by commas outside parentheses and quotes.</summary>
    private static List<string> SplitTopLevel(string text)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        char quote = '\0';
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';
                else if (c == '\\')
                    i++;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (c == ',' && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }

        parts.Add(text[start..]);
        return parts;
    }
}
