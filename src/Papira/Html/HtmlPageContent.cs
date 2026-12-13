using System.Globalization;
using System.Text;

namespace Papira.Html;

/// <summary>
/// What the <c>content</c> of a page margin box and the <c>string-set</c> of an element are written in: a
/// list of strings, counters, named strings and running elements. It is read once, into parts, and the
/// parts are worked out again on every page, since a page number differs from one page to the next.
/// </summary>
internal static class CssContent
{
    /// <summary>How many parts one list may have. A header holds a handful; more is someone testing the limits.</summary>
    private const int MaxParts = 64;

    /// <summary>How many characters one string may run to before the rest of it is dropped.</summary>
    private const int MaxString = 4096;

    public enum Kind
    {
        /// <summary>A string written out.</summary>
        Text,

        /// <summary><c>counter(page)</c>: the number of the page.</summary>
        Page,

        /// <summary><c>counter(pages)</c>: how many pages there are.</summary>
        Pages,

        /// <summary>A counter a page knows nothing of, which CSS counts as nought.</summary>
        Counter,

        /// <summary><c>string(name)</c>: a string an element set with <c>string-set</c>.</summary>
        String,

        /// <summary><c>element(name)</c>: an element taken out of the flow with <c>position: running(name)</c>.</summary>
        Element,

        /// <summary><c>content()</c> in a <c>string-set</c>: some part of what the element holds.</summary>
        Content,

        /// <summary><c>attr(name)</c> in a <c>string-set</c>: an attribute of the element.</summary>
        Attribute,
    }

    /// <summary>One part of a list: its kind, the text or name it is about, and what it is asked for in, where it says.</summary>
    public readonly record struct Part(Kind Kind, string Value, string? Argument = null);

    /// <summary>
    /// The parts of a <c>content</c> value, or null where it generates no box at all: <c>none</c>,
    /// <c>normal</c>, or nothing that could be read.
    /// </summary>
    public static List<Part>? Parse(string? content)
    {
        if (content is null)
            return null;

        var text = content.Trim();
        if (text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase) || text.Equals("normal", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = new List<Part>();
        var position = 0;
        Read(text, ref position, parts, stopAtComma: false);
        return parts;
    }

    /// <summary>
    /// The names a <c>string-set</c> sets and what each is set to, as parts still to be worked out against the
    /// element: <c>string-set: chapter "Chapter " content(), title attr(title)</c>.
    /// </summary>
    public static List<(string Name, List<Part> Parts)> StringSets(string value)
    {
        var sets = new List<(string, List<Part>)>();
        var text = value.Trim();
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase))
            return sets;

        var position = 0;
        while (position < text.Length && sets.Count < MaxParts)
        {
            SkipSpace(text, ref position);
            var name = ReadName(text, ref position);
            if (name.Length == 0)
                break;

            var parts = new List<Part>();
            Read(text, ref position, parts, stopAtComma: true);
            if (parts.Count > 0)
                sets.Add((name, parts));

            // Past the comma that ends this name's list.
            position++;
        }

        return sets;
    }

    private static void Read(string text, ref int position, List<Part> parts, bool stopAtComma)
    {
        while (position < text.Length && parts.Count < MaxParts)
        {
            var c = text[position];
            if (char.IsWhiteSpace(c))
            {
                position++;
                continue;
            }

            if (c == ',' && stopAtComma)
                return;

            if (c is '"' or '\'')
            {
                parts.Add(new Part(Kind.Text, ReadString(text, ref position)));
                continue;
            }

            var name = ReadName(text, ref position).ToLowerInvariant();
            if (name.Length == 0)
            {
                // Something no list is written with is stepped over, as CSS steps over what it cannot read.
                position++;
                continue;
            }

            if (position >= text.Length || text[position] != '(')
                continue;

            var arguments = ReadArguments(text, ref position);
            var first = arguments.Count > 0 ? arguments[0] : string.Empty;
            switch (name)
            {
                case "counter" or "counters":
                    // counters() takes the string it joins the levels with before the style.
                    var style = arguments.Count > (name == "counter" ? 1 : 2) ? arguments[name == "counter" ? 1 : 2] : null;
                    var kind = first switch
                    {
                        "page" => Kind.Page,
                        "pages" => Kind.Pages,
                        _ => Kind.Counter,
                    };
                    if (first.Length > 0)
                        parts.Add(new Part(kind, first, style?.ToLowerInvariant()));

                    break;

                case "string" when first.Length > 0:
                    parts.Add(new Part(Kind.String, first, arguments.Count > 1 ? arguments[1].ToLowerInvariant() : null));
                    break;

                case "element" when first.Length > 0:
                    parts.Add(new Part(Kind.Element, first, arguments.Count > 1 ? arguments[1].ToLowerInvariant() : null));
                    break;

                case "content":
                    parts.Add(new Part(Kind.Content, first.Length > 0 ? first.ToLowerInvariant() : "text"));
                    break;

                case "attr" when first.Length > 0:
                    parts.Add(new Part(Kind.Attribute, first.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0].ToLowerInvariant()));
                    break;

                default:
                    break;
            }
        }
    }

    private static void SkipSpace(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
            position++;
    }

    private static string ReadName(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '-' or '_' || text[position] > 0x7F))
            position++;

        return text[start..position];
    }

    /// <summary>The arguments of a function, split at the commas between them, strings taken out of their quotes.</summary>
    private static List<string> ReadArguments(string text, ref int position)
    {
        var arguments = new List<string>();
        var current = new StringBuilder();
        var depth = 0;

        // Past the opening parenthesis.
        position++;
        while (position < text.Length)
        {
            var c = text[position];
            if (c is '"' or '\'' && depth == 0)
            {
                current.Append(ReadString(text, ref position));
                continue;
            }

            position++;
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                if (depth-- == 0)
                    break;
            }
            else if (c == ',' && depth == 0)
            {
                arguments.Add(current.ToString().Trim());
                current.Clear();
                continue;
            }

            if (current.Length < MaxString)
                current.Append(c);
        }

        arguments.Add(current.ToString().Trim());
        return arguments;
    }

    /// <summary>
    /// A quoted string, its escapes read as CSS reads them: a backslash and up to six hexadecimal digits
    /// stand for that character (<c>"\A"</c> is a line break, <c>"\2014"</c> a dash), a backslash before a
    /// line break joins the lines, and one before anything else stands for that character.
    /// </summary>
    private static string ReadString(string text, ref int position)
    {
        var quote = text[position++];
        var builder = new StringBuilder();
        while (position < text.Length && text[position] != quote)
        {
            var c = text[position++];
            if (c != '\\')
            {
                if (builder.Length < MaxString)
                    builder.Append(c);

                continue;
            }

            if (position >= text.Length)
                break;

            var hex = 0;
            var digits = 0;
            while (digits < 6 && position < text.Length && Uri.IsHexDigit(text[position]))
            {
                hex = (hex * 16) + int.Parse(text.AsSpan(position, 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                position++;
                digits++;
            }

            if (digits > 0)
            {
                // One space after the digits belongs to the escape.
                if (position < text.Length && text[position] is ' ' or '\t' or '\n')
                    position++;

                if (builder.Length < MaxString)
                    builder.Append(hex is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(hex) : "�");
            }
            else if (text[position] == '\n')
            {
                position++;
            }
            else if (builder.Length < MaxString)
            {
                builder.Append(text[position++]);
            }
            else
            {
                position++;
            }
        }

        // Past the closing quote, where there is one.
        position++;
        return builder.ToString();
    }

    /// <summary>A counter's value in the style <c>counter()</c> asks for it in, decimal where it names none Papira knows.</summary>
    public static string Format(long value, string? style)
    {
        return style switch
        {
            "none" => string.Empty,
            "disc" => "•",
            "circle" => "◦",
            "square" => "▪",
            "decimal-leading-zero" when value is >= 0 and < 10 => "0" + value.ToString(CultureInfo.InvariantCulture),
            "lower-roman" when value is > 0 and < 4000 => Roman(value).ToLowerInvariant(),
            "upper-roman" when value is > 0 and < 4000 => Roman(value),
            "lower-alpha" or "lower-latin" when value > 0 => Alphabetic(value, "abcdefghijklmnopqrstuvwxyz"),
            "upper-alpha" or "upper-latin" when value > 0 => Alphabetic(value, "ABCDEFGHIJKLMNOPQRSTUVWXYZ"),
            "lower-greek" when value > 0 => Alphabetic(value, "αβγδεζηθικλμνξοπρστυφχψω"),
            _ => value.ToString(CultureInfo.InvariantCulture),
        };
    }

    private static string Alphabetic(long value, string letters)
    {
        var builder = new StringBuilder();
        while (value > 0)
        {
            value--;
            builder.Insert(0, letters[(int)(value % letters.Length)]);
            value /= letters.Length;
        }

        return builder.ToString();
    }

    private static string Roman(long value)
    {
        ReadOnlySpan<int> values = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] letters = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var builder = new StringBuilder();
        for (var i = 0; i < values.Length; i++)
        {
            while (value >= values[i])
            {
                builder.Append(letters[i]);
                value -= values[i];
            }
        }

        return builder.ToString();
    }
}
