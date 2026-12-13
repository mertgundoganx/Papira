namespace Papira.Infrastructure;

/// <summary>
/// The <c>font</c> shorthand, read as CSS Fonts 4 and Chrome read it: a style, a small-caps variant, a
/// weight and a width in any order, then the size, a line height after a slash, and the families. It is
/// written out as the longhands it stands for where the declaration is read, every one of them, the ones it
/// does not name put back to where they start: a <c>font</c> after a <c>line-height</c> undoes the line
/// height, and a <c>font-weight</c> after a <c>font</c> is weighed against it as one longhand against another.
/// </summary>
internal static class CssFont
{
    /// <summary>
    /// The longhands the shorthand sets, as Chrome sets them, and <c>font-variant</c>, which Papira reads as
    /// it is written rather than as the longhands it stands for, and which the shorthand puts back as well.
    /// </summary>
    public static readonly string[] Longhands =
    [
        "font-style", "font-variant-caps", "font-variant-ligatures", "font-variant-numeric", "font-variant-east-asian",
        "font-variant-alternates", "font-size-adjust", "font-language-override", "font-kerning", "font-optical-sizing",
        "font-feature-settings", "font-variation-settings", "font-variant-position", "font-variant-emoji", "font-weight",
        "font-stretch", "font-size", "line-height", "font-family", "font-variant",
    ];

    /// <summary>Where each longhand starts, in the order of <see cref="Longhands"/>.</summary>
    private static readonly string[] Initial =
    [
        "normal", "normal", "normal", "normal", "normal",
        "normal", "none", "normal", "auto", "auto",
        "normal", "normal", "normal", "normal", "normal",
        "normal", "medium", "normal", "", "normal",
    ];

    private const int Style = 0, Caps = 1, Weight = 14, Stretch = 15, Size = 16, LineHeight = 17, Family = 18;

    /// <summary>
    /// Marks the value of a longhand set by a shorthand that holds a <c>var()</c>: what it stands for is only
    /// known once the custom properties of the element are, and the shorthand is read again then. A value a
    /// sheet writes does not start with a NUL; one that did would only be read as a <c>font</c> after all.
    /// </summary>
    private const string PendingMark = "\0font:";

    /// <summary>
    /// The longhands a <c>font</c> declaration stands for, in the order of <see cref="Longhands"/>, or null
    /// where CSS would not accept the declaration. A value with a <c>var()</c> in it is passed to every
    /// longhand as it is, marked, to be read once the custom properties are known (<see cref="Settle"/>).
    /// </summary>
    public static string[]? Expand(string value)
    {
        if (CssText.HasVariable(value))
        {
            var pending = PendingMark + value;
            var all = new string[Longhands.Length];
            Array.Fill(all, pending);
            return all;
        }

        return Read(value);
    }

    /// <summary>Whether a longhand's value is one a shorthand with a <c>var()</c> left to be read later.</summary>
    public static bool IsPending(string value) => value.StartsWith(PendingMark, StringComparison.Ordinal);

    /// <summary>The shorthand a pending longhand was set by, its <c>var()</c> still in it.</summary>
    public static string PendingShorthand(string value) => value[PendingMark.Length..];

    /// <summary>
    /// The value of the longhand <paramref name="name"/> in a shorthand read with its <c>var()</c> replaced,
    /// or null where it is not one CSS accepts, which leaves the longhand unset.
    /// </summary>
    public static string? Settle(string name, string[]? longhands)
    {
        var index = Array.IndexOf(Longhands, name);
        return longhands == null || index < 0 ? null : longhands[index];
    }

    /// <summary>The longhands of a shorthand that holds no <c>var()</c>, or null where it is not one CSS accepts.</summary>
    public static string[]? Read(string value)
    {
        var text = value.Trim();
        if (text.Length == 0)
            return null;

        // "inherit" and the rest stand for themselves in every longhand.
        if (IsWideKeyword(text))
        {
            var keyword = text.ToLowerInvariant();
            var all = new string[Longhands.Length];
            Array.Fill(all, keyword);
            return all;
        }

        var longhands = (string[])Initial.Clone();

        // The fonts of the system's own controls. Chrome prints every one of them in Arial at its default
        // size, upright and of normal weight, whatever the text around it is set in.
        if (IsSystemFont(text))
        {
            longhands[Size] = "16px";
            longhands[Family] = "Arial";
            return longhands;
        }

        // Up to four words before the size say the style, the variant, the weight and the width, each at
        // most once and in any order; "normal" says nothing and counts as any of them.
        var at = 0;
        string? style = null, caps = null, weight = null, stretch = null;
        var words = 0;
        string size;
        while (true)
        {
            var word = Word(text, ref at);
            if (word == null)
                return null;

            var lower = word.ToLowerInvariant();
            if (words < 4 && Prefix(lower, text, ref at, ref style, ref caps, ref weight, ref stretch) is { } taken)
            {
                if (!taken)
                    return null;

                words++;
                continue;
            }

            if (!IsSize(lower))
                return null;

            size = lower;
            break;
        }

        string? lineHeight = null;
        CssText.SkipSpace(text, ref at);
        if (at < text.Length && text[at] == '/')
        {
            at++;
            if (Word(text, ref at)?.ToLowerInvariant() is not { } height || !IsLineHeight(height))
                return null;

            lineHeight = height;
        }

        var family = text[at..].Trim();
        if (!IsFamilyList(family))
            return null;

        longhands[Style] = style ?? longhands[Style];
        longhands[Caps] = caps ?? longhands[Caps];
        longhands[Weight] = weight ?? longhands[Weight];
        longhands[Stretch] = stretch ?? longhands[Stretch];
        longhands[Size] = size;
        longhands[LineHeight] = lineHeight ?? longhands[LineHeight];
        longhands[Family] = family;
        return longhands;
    }

    /// <summary>True for the keywords every property takes, which a shorthand passes to each of its longhands.</summary>
    private static bool IsWideKeyword(string word) =>
        word.Equals("inherit", StringComparison.OrdinalIgnoreCase) || word.Equals("initial", StringComparison.OrdinalIgnoreCase) ||
        word.Equals("unset", StringComparison.OrdinalIgnoreCase) || word.Equals("revert", StringComparison.OrdinalIgnoreCase) ||
        word.Equals("revert-layer", StringComparison.OrdinalIgnoreCase);

    private static bool IsSystemFont(string word) =>
        word.Equals("caption", StringComparison.OrdinalIgnoreCase) || word.Equals("icon", StringComparison.OrdinalIgnoreCase) ||
        word.Equals("menu", StringComparison.OrdinalIgnoreCase) || word.Equals("message-box", StringComparison.OrdinalIgnoreCase) ||
        word.Equals("small-caption", StringComparison.OrdinalIgnoreCase) || word.Equals("status-bar", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Takes a word that may stand before the size: true where it is one, false where it says again what
    /// another word already said, which makes the declaration invalid, and null where it is not one at all.
    /// </summary>
    private static bool? Prefix(string word, string text, ref int at, ref string? style, ref string? caps, ref string? weight, ref string? stretch)
    {
        switch (word)
        {
            case "normal":
                return true;
            case "italic":
                return Take(ref style, word);
            case "oblique":
            {
                // An oblique style may say how far it leans.
                var after = at;
                if (Word(text, ref after) is { } angle && IsAngle(angle.ToLowerInvariant()))
                {
                    at = after;
                    return Take(ref style, "oblique " + angle.ToLowerInvariant());
                }

                return Take(ref style, word);
            }
            case "small-caps":
                return Take(ref caps, word);
            case "bold" or "bolder" or "lighter":
                return Take(ref weight, word);
            case "ultra-condensed" or "extra-condensed" or "condensed" or "semi-condensed" or "semi-expanded" or "expanded" or
                "extra-expanded" or "ultra-expanded":
                return Take(ref stretch, word);
            default:
                // A weight may be written as a number from 1 to 1000; a size of nothing is "0" and is not one.
                if (Number(word, out var length) == word.Length && float.TryParse(word, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var number) && length > 0)
                {
                    return number is >= 1 and <= 1000 ? Take(ref weight, word) : null;
                }

                return null;
        }

        static bool Take(ref string? slot, string value)
        {
            if (slot != null)
                return false;

            slot = value;
            return true;
        }
    }

    /// <summary>
    /// The next word of the value: up to a space, a slash or a comma that stands outside brackets and strings;
    /// null where there is none, or where it is a string, which only a family can be.
    /// </summary>
    private static string? Word(string text, ref int at)
    {
        CssText.SkipSpace(text, ref at);
        var start = at;
        while (at < text.Length)
        {
            var c = text[at];
            if (CssText.IsSpace(c) || c is '/' or ',')
                break;

            if (c is '"' or '\'')
                return null;

            if (c == '(')
                at = CssText.BlockEnd(text, at, text.Length);

            at++;
        }

        return at > start ? text[start..Math.Min(at, text.Length)] : null;
    }

    /// <summary>A size: a keyword, a length or a percentage that is not below nothing, or a sum <c>calc()</c> works out.</summary>
    private static bool IsSize(string word) =>
        word is "xx-small" or "x-small" or "small" or "medium" or "large" or "x-large" or "xx-large" or "xxx-large" or "larger" or "smaller" ||
        IsLength(word, unitless: false) || IsMath(word);

    /// <summary>A line height: "normal", a factor, or a length or percentage that is not below nothing.</summary>
    private static bool IsLineHeight(string word) => word == "normal" || IsLength(word, unitless: true) || IsMath(word);

    private static bool IsMath(string word) =>
        word.EndsWith(')') && (word.StartsWith("calc(", StringComparison.Ordinal) || word.StartsWith("min(", StringComparison.Ordinal) ||
            word.StartsWith("max(", StringComparison.Ordinal) || word.StartsWith("clamp(", StringComparison.Ordinal));

    private static readonly HashSet<string> LengthUnits = new(StringComparer.Ordinal)
    {
        "px", "pt", "pc", "cm", "mm", "q", "in", "em", "rem", "ex", "rex", "ch", "rch", "cap", "rcap", "ic", "ric", "lh", "rlh",
        "vw", "vh", "vi", "vb", "vmin", "vmax", "svw", "svh", "lvw", "lvh", "dvw", "dvh", "%",
    };

    /// <summary>
    /// A length or a percentage that is not below nothing; <paramref name="unitless"/> lets a bare number stand
    /// too, as a line height's factor. Without it only nothing may go without a unit.
    /// </summary>
    private static bool IsLength(string word, bool unitless)
    {
        var end = Number(word, out var digits);
        if (end == 0 || digits == 0 || word[0] == '-')
            return false;

        if (end == word.Length)
        {
            return unitless || float.TryParse(word, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var zero) && zero == 0;
        }

        return LengthUnits.Contains(word[end..]);
    }

    private static bool IsAngle(string word)
    {
        if (IsMath(word))
            return true;

        var end = Number(word, out var digits);
        return digits > 0 && end < word.Length && word[end..] is "deg" or "grad" or "rad" or "turn";
    }

    /// <summary>Where the number at the start of a word ends, and how many digits it has.</summary>
    private static int Number(string word, out int digits)
    {
        digits = 0;
        var at = 0;
        if (at < word.Length && word[at] is '+' or '-')
            at++;

        while (at < word.Length && char.IsAsciiDigit(word[at]))
        {
            at++;
            digits++;
        }

        if (at < word.Length - 1 && word[at] == '.' && char.IsAsciiDigit(word[at + 1]))
        {
            at++;
            while (at < word.Length && char.IsAsciiDigit(word[at]))
            {
                at++;
                digits++;
            }
        }

        // An exponent belongs to the number only where digits follow it; "1em" is a number and a unit.
        if (digits > 0 && at < word.Length - 1 && word[at] is 'e' or 'E')
        {
            var next = at + 1;
            if (word[next] is '+' or '-')
                next++;

            if (next < word.Length && char.IsAsciiDigit(word[next]))
            {
                at = next;
                while (at < word.Length && char.IsAsciiDigit(word[at]))
                    at++;
            }
        }

        return at;
    }

    /// <summary>
    /// A list of families as CSS accepts it: names separated by commas, each a string or words that are
    /// names, and none of them a keyword every property takes or "default", which CSS keeps for itself.
    /// </summary>
    private static bool IsFamilyList(string text)
    {
        if (text.Length == 0)
            return false;

        foreach (var part in CssText.SplitTopLevel(text, ','))
        {
            var family = part.Trim();
            if (family.Length == 0)
                return false;

            if (family[0] is '"' or '\'')
            {
                var end = CssText.StringEnd(family, 0);
                if (end != family.Length || family[end - 1] != family[0] || end == 1)
                    return false;

                continue;
            }

            var at = 0;
            var names = 0;
            while (at < family.Length)
            {
                if (!CssText.StartsName(family, at))
                    return false;

                var name = CssText.ReadName(family, ref at);
                names++;
                if (names == 1 && at >= family.Length && (IsWideKeyword(name) || name.Equals("default", StringComparison.OrdinalIgnoreCase)))
                    return false;

                if (at < family.Length && !CssText.IsSpace(family[at]))
                    return false;

                CssText.SkipSpace(family, ref at);
            }
        }

        return true;
    }
}
