using System.Globalization;
using System.Text;

namespace Papira.Infrastructure;

/// <summary>
/// The pieces of CSS syntax that every part of a style sheet is read with: comments, quoted strings,
/// escapes, and the brackets a block or a function is closed with. A browser reads a sheet token by
/// token; these follow the same rules where they decide where something ends, so that a semicolon in
/// a string or a brace in an escape does not end a rule early, and a bracket left open swallows what
/// follows it as it does in a browser.
/// </summary>
internal static class CssText
{
    /// <summary>
    /// The sheet without its comments. A comment between two pieces of a name or a number would join
    /// them; a space is left there instead, so that <c>1px/**/solid</c> stays two words while
    /// <c>div/**/.note</c> stays one selector.
    /// </summary>
    public static string StripComments(string css)
    {
        var start = css.IndexOf("/*", StringComparison.Ordinal);
        if (start < 0)
            return css;

        var builder = new StringBuilder(css.Length);
        var i = 0;
        while (i < css.Length)
        {
            var c = css[i];
            if (c is '"' or '\'')
            {
                var end = StringEnd(css, i);
                builder.Append(css, i, end - i);
                i = end;
                continue;
            }

            if (c == '\\' && i + 1 < css.Length)
            {
                builder.Append(css, i, 2);
                i += 2;
                continue;
            }

            if (c == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                var close = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                var after = close < 0 ? css.Length : close + 2;
                if (builder.Length > 0 && IsNameChar(builder[^1]) && after < css.Length && IsNameChar(css[after]))
                    builder.Append(' ');

                i = after;
                continue;
            }

            builder.Append(c);
            i++;
        }

        return builder.ToString();
    }

    /// <summary>Where the string that opens at <paramref name="start"/> ends: after its quote, or at the end of its line.</summary>
    public static int StringEnd(string text, int start)
    {
        var quote = text[start];
        for (var i = start + 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == quote)
                return i + 1;

            if (c == '\\')
            {
                i++;
                continue;
            }

            // A string may not run over a line; one that does is cut there, as a browser cuts it.
            if (c is '\n' or '\r' or '\f')
                return i;
        }

        return text.Length;
    }

    /// <summary>
    /// Where the bracket that opens at <paramref name="open"/> is closed, counting the brackets inside it:
    /// the index of the closing one, or <paramref name="end"/> where it is never closed. A closing bracket
    /// of another kind is not one of its own and is stepped over, as CSS steps over it.
    /// </summary>
    public static int BlockEnd(string text, int open, int end)
    {
        Span<char> stack = stackalloc char[64];
        var depth = 0;
        var overflow = 0;
        for (var i = open; i < end; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '"' or '\'':
                    i = StringEnd(text, i) - 1;
                    break;
                case '\\':
                    i++;
                    break;
                case '{' or '(' or '[':
                    var closer = c == '{' ? '}' : c == '(' ? ')' : ']';
                    if (depth < stack.Length)
                        stack[depth++] = closer;
                    else
                        overflow++; // past the depth anyone writes, only the count is kept
                    break;
                case '}' or ')' or ']':
                    if (overflow > 0)
                    {
                        overflow--;
                    }
                    else if (depth > 0 && stack[depth - 1] == c)
                    {
                        if (--depth == 0)
                            return i;
                    }

                    break;
                default:
                    break;
            }
        }

        return end;
    }

    /// <summary>
    /// The index of the first <paramref name="target"/> in the range that stands outside every string and
    /// bracket, or -1. Used to find where a declaration or a selector of a list ends.
    /// </summary>
    public static int IndexOfTopLevel(string text, char target, int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            var c = text[i];
            if (c == target)
                return i;

            switch (c)
            {
                case '"' or '\'':
                    i = StringEnd(text, i) - 1;
                    break;
                case '\\':
                    i++;
                    break;
                case '{' or '(' or '[':
                    i = BlockEnd(text, i, end);
                    break;
                default:
                    break;
            }
        }

        return -1;
    }

    /// <summary>Splits the text at every <paramref name="separator"/> that stands outside strings and brackets.</summary>
    public static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        var start = 0;
        while (true)
        {
            var next = IndexOfTopLevel(text, separator, start, text.Length);
            if (next < 0)
            {
                parts.Add(text[start..]);
                return parts;
            }

            parts.Add(text[start..next]);
            start = next + 1;
        }
    }

    /// <summary>True for a character that may stand in a name without an escape.</summary>
    public static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' || c >= 0x80;

    /// <summary>True for a character a name may start with.</summary>
    public static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_' || c >= 0x80;

    /// <summary>
    /// Reads the escape that starts with the backslash at <paramref name="i"/> and appends the character it
    /// stands for: up to six hexadecimal digits and the one space after them, or the character itself.
    /// <paramref name="i"/> is left on the last character of the escape.
    /// </summary>
    public static void ReadEscape(string text, ref int i, StringBuilder into)
    {
        var start = i + 1;
        if (start >= text.Length)
        {
            into.Append('�');
            return;
        }

        var end = start;
        while (end < text.Length && end - start < 6 && char.IsAsciiHexDigit(text[end]))
            end++;

        if (end == start)
        {
            into.Append(text[start]);
            i = start;
            return;
        }

        var code = int.Parse(text.AsSpan(start, end - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (code == 0 || code > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF)
            into.Append('�');
        else
            into.Append(char.ConvertFromUtf32(code));

        // One space after the digits belongs to the escape: it is how "\31 23" ends the number before "23".
        if (end < text.Length && text[end] is ' ' or '\t' or '\n' or '\f')
            end++;
        else if (end + 1 < text.Length && text[end] == '\r' && text[end + 1] == '\n')
            end += 2;
        else if (end < text.Length && text[end] == '\r')
            end++;

        i = end - 1;
    }

    /// <summary>
    /// Reads a name — an identifier with its escapes resolved — that starts at <paramref name="i"/>, and
    /// leaves <paramref name="i"/> after it. Empty where no name starts there.
    /// </summary>
    public static string ReadName(string text, ref int i)
    {
        var start = i;
        StringBuilder? builder = null;
        while (i < text.Length)
        {
            var c = text[i];
            if (IsNameChar(c))
            {
                builder?.Append(c);
                i++;
                continue;
            }

            if (c == '\\' && i + 1 < text.Length && text[i + 1] is not ('\n' or '\r' or '\f'))
            {
                builder ??= new StringBuilder().Append(text, start, i - start);
                ReadEscape(text, ref i, builder);
                i++;
                continue;
            }

            break;
        }

        return builder?.ToString() ?? text[start..i];
    }

    /// <summary>True where an identifier starts at <paramref name="i"/>, as CSS defines it.</summary>
    public static bool StartsName(string text, int i)
    {
        if (i >= text.Length)
            return false;

        var c = text[i];
        if (IsNameStart(c) || IsEscape(text, i))
            return true;

        if (c != '-' || i + 1 >= text.Length)
            return false;

        var next = text[i + 1];
        return IsNameStart(next) || next == '-' || IsEscape(text, i + 1);
    }

    private static bool IsEscape(string text, int i) =>
        text[i] == '\\' && i + 1 < text.Length && text[i + 1] is not ('\n' or '\r' or '\f');

    /// <summary>The content of a quoted string that starts at <paramref name="i"/>, escapes resolved; <paramref name="i"/> is left after it.</summary>
    public static string ReadString(string text, ref int i)
    {
        var quote = text[i];
        var builder = new StringBuilder();
        i++;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == quote)
            {
                i++;
                break;
            }

            if (c is '\n' or '\r' or '\f')
                break;

            if (c == '\\')
            {
                // An escaped line break continues the string on the next line and stands for nothing.
                if (i + 1 < text.Length && text[i + 1] is '\n' or '\r' or '\f')
                {
                    i += 2;
                    continue;
                }

                ReadEscape(text, ref i, builder);
                i++;
                continue;
            }

            builder.Append(c);
            i++;
        }

        return builder.ToString();
    }

    /// <summary>How long a value may grow as <c>var()</c> is replaced; past this it is invalid, as it is in a browser.</summary>
    public const int MaxSubstitutedLength = 64 * 1024;

    /// <summary>How deeply the fallbacks of <c>var()</c> may be nested inside one another.</summary>
    private const int MaxFallbackDepth = 32;

    /// <summary>True where the value holds a <c>var()</c> to replace.</summary>
    public static bool HasVariable(string value) => IndexOfVariable(value, 0) >= 0;

    /// <summary>
    /// The value with every <c>var(--name, fallback)</c> replaced by what <paramref name="lookup"/> gives for
    /// the name, or by its fallback where it gives nothing. Null where a name has neither, which makes the
    /// declaration invalid where it is used. <paramref name="budget"/> is what may still be written in all,
    /// so that properties built from properties cannot grow a document's work without end.
    /// </summary>
    public static string? Substitute(string value, Func<string, string?> lookup, ref long budget, int depth = 0)
    {
        var next = IndexOfVariable(value, 0);
        if (next < 0)
            return value;

        if (depth > MaxFallbackDepth)
            return null;

        var builder = new StringBuilder(value.Length);
        var position = 0;
        while (next >= 0)
        {
            builder.Append(value, position, next - position);
            var open = next + 3;
            var close = BlockEnd(value, open, value.Length);
            if (close >= value.Length)
                return null;

            var comma = IndexOfTopLevel(value, ',', open + 1, close);
            var name = value[(open + 1)..(comma < 0 ? close : comma)].Trim();
            if (!name.StartsWith("--", StringComparison.Ordinal))
                return null;

            var replacement = lookup(name);
            if (replacement == null)
            {
                if (comma < 0)
                    return null;

                replacement = Substitute(value[(comma + 1)..close].Trim(), lookup, ref budget, depth + 1);
                if (replacement == null)
                    return null;
            }

            builder.Append(replacement);
            budget -= replacement.Length;
            if (builder.Length > MaxSubstitutedLength || budget < 0)
                return null;

            position = close + 1;
            next = IndexOfVariable(value, position);
        }

        builder.Append(value, position, value.Length - position);
        return builder.Length > MaxSubstitutedLength ? null : builder.ToString();
    }

    /// <summary>Where the next <c>var(</c> outside a string starts, or -1.</summary>
    private static int IndexOfVariable(string value, int start)
    {
        for (var i = start; i + 3 < value.Length; i++)
        {
            var c = value[i];
            if (c is '"' or '\'')
            {
                i = StringEnd(value, i) - 1;
                continue;
            }

            if (c == '\\')
            {
                i++;
                continue;
            }

            if ((c | 0x20) == 'v' && (value[i + 1] | 0x20) == 'a' && (value[i + 2] | 0x20) == 'r' && value[i + 3] == '(' &&
                (i == 0 || !IsNameChar(value[i - 1])))
            {
                return i;
            }
        }

        return -1;
    }

    public static void SkipSpace(string text, ref int i)
    {
        while (i < text.Length && IsSpace(text[i]))
            i++;
    }

    public static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';
}
