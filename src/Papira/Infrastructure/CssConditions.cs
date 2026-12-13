using System.Globalization;

namespace Papira.Infrastructure;

/// <summary>
/// Answers the conditions a style sheet puts on its rules: the queries of <c>@media</c> (and of
/// <c>@import</c>) about the page they are printed on, and the questions <c>@supports</c> asks about
/// what the reader understands. A printed page is answered as Chrome answers it when it prints: the
/// media type is <c>print</c>, the resolution 300 dots an inch, and so on.
/// </summary>
internal static class CssConditions
{
    /// <summary>The answer to part of a condition: CSS leaves a question it cannot read unanswered, neither true nor false.</summary>
    private enum Tri : byte
    {
        False,
        True,
        Unknown,
    }

    /// <summary>What Chrome prints at: 300 dots an inch, which is 3.125 dots for each CSS pixel.</summary>
    private const double PrintResolution = 300.0 / 96;

    /// <summary>
    /// Whether a list of media queries applies to a page <paramref name="width"/> CSS pixels wide and, if it
    /// is known, <paramref name="height"/> high. An empty list applies everywhere; a query that cannot be
    /// read applies nowhere and leaves the others of the list as they are, as CSS says.
    /// </summary>
    public static bool MediaMatches(string list, float width, float? height)
    {
        if (string.IsNullOrWhiteSpace(list))
            return true;

        var media = new Media(width, height);
        foreach (var query in CssText.SplitTopLevel(list, ','))
        {
            if (media.Query(query))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether an <c>@supports</c> condition holds. A declaration is supported where
    /// <paramref name="property"/> says the property is one the reader uses; custom properties always are,
    /// and <c>selector()</c> asks whether the selector can be read.
    /// </summary>
    public static bool Supports(string condition, Func<string, bool>? property)
    {
        var at = 0;
        var evaluator = new Support(property);
        var result = Parse(condition, ref at, allowOr: true, evaluator);
        CssText.SkipSpace(condition, ref at);
        return result == Tri.True && at == condition.Length;
    }

    // ---- conditions ----

    private interface IEvaluator
    {
        /// <summary>What a bracket that holds no condition of its own says: a feature, or a declaration. Null where it may not stand there.</summary>
        Tri? Bracket(string inner);

        /// <summary>What a function in the place of a bracket says, such as <c>selector()</c>.</summary>
        Tri Function(string name, string argument);
    }

    /// <summary>
    /// Reads "not A", "A and B and …" or "A or B or …" from <paramref name="at"/>, where each part is a
    /// bracket or a function. Null where the text is not a condition at all, which makes the query invalid.
    /// </summary>
    private static Tri? Parse(string text, ref int at, bool allowOr, IEvaluator evaluator, int depth = 0)
    {
        CssText.SkipSpace(text, ref at);
        if (Keyword(text, ref at, "not"))
            return Not(InParens(text, ref at, evaluator, depth));

        var result = InParens(text, ref at, evaluator, depth);
        if (result == null)
            return null;

        string? joiner = null;
        while (true)
        {
            var save = at;
            CssText.SkipSpace(text, ref at);
            if (at >= text.Length)
                return result;

            string? word = null;
            if (Keyword(text, ref at, "and"))
                word = "and";
            else if (Keyword(text, ref at, "or"))
                word = "or";

            if (word == null)
            {
                at = save;
                return result;
            }

            // "and" and "or" may not be mixed without brackets to say which comes first.
            if ((joiner != null && joiner != word) || (word == "or" && !allowOr))
                return null;

            joiner = word;
            var next = InParens(text, ref at, evaluator, depth);
            if (next == null)
                return null;

            result = word == "and" ? And(result.Value, next.Value) : Or(result.Value, next.Value);
        }
    }

    /// <summary>How deeply the brackets of a condition may be nested; a real one nests two or three.</summary>
    private const int MaxDepth = 32;

    private static Tri? InParens(string text, ref int at, IEvaluator evaluator, int depth)
    {
        CssText.SkipSpace(text, ref at);
        if (at >= text.Length || depth >= MaxDepth)
            return null;

        if (text[at] == '(')
        {
            var close = CssText.BlockEnd(text, at, text.Length);
            if (close >= text.Length)
                return null;

            var inner = text[(at + 1)..close];
            at = close + 1;

            // A bracket may hold a condition of its own, or the feature or declaration the condition is about.
            var start = 0;
            CssText.SkipSpace(inner, ref start);
            if (start < inner.Length && (inner[start] == '(' || StartsKeyword(inner, start, "not")))
            {
                var position = start;
                var nested = Parse(inner, ref position, allowOr: true, evaluator, depth + 1);
                CssText.SkipSpace(inner, ref position);
                if (nested != null && position == inner.Length)
                    return nested;
            }

            return evaluator.Bracket(inner) ?? Tri.Unknown;
        }

        if (!CssText.StartsName(text, at))
            return null;

        var name = CssText.ReadName(text, ref at).ToLowerInvariant();
        if (at >= text.Length || text[at] != '(')
            return null;

        var end = CssText.BlockEnd(text, at, text.Length);
        if (end >= text.Length)
            return null;

        var argument = text[(at + 1)..end];
        at = end + 1;
        return evaluator.Function(name, argument);
    }

    /// <summary>
    /// Reads a keyword that is followed by a space: "and(" is a function called "and", not the keyword,
    /// and makes the query invalid as it does in a browser.
    /// </summary>
    private static bool Keyword(string text, ref int at, string word)
    {
        if (!StartsKeyword(text, at, word))
            return false;

        at += word.Length;
        return true;
    }

    private static bool StartsKeyword(string text, int at, string word) =>
        at + word.Length < text.Length &&
        string.Compare(text, at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0 &&
        CssText.IsSpace(text[at + word.Length]);

    private static Tri? Not(Tri? value) => value switch
    {
        Tri.True => Tri.False,
        Tri.False => Tri.True,
        null => null,
        _ => Tri.Unknown,
    };

    private static Tri And(Tri first, Tri second) =>
        first == Tri.False || second == Tri.False ? Tri.False
        : first == Tri.Unknown || second == Tri.Unknown ? Tri.Unknown
        : Tri.True;

    private static Tri Or(Tri first, Tri second) =>
        first == Tri.True || second == Tri.True ? Tri.True
        : first == Tri.Unknown || second == Tri.Unknown ? Tri.Unknown
        : Tri.False;

    private static Tri Of(bool value) => value ? Tri.True : Tri.False;

    // ---- media ----

    private sealed class Media(float width, float? height) : IEvaluator
    {
        /// <summary>The words that cannot be a media type.</summary>
        private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal) { "not", "and", "or", "only", "layer" };

        public bool Query(string query)
        {
            var at = 0;
            CssText.SkipSpace(query, ref at);
            if (at >= query.Length)
                return false;

            // A query that starts with a bracket is a condition on its own, with no media type.
            if (query[at] == '(' || StartsKeyword(query, at, "not") && NextIsBracket(query, at + 3))
            {
                var condition = Parse(query, ref at, allowOr: true, this);
                CssText.SkipSpace(query, ref at);
                return condition == Tri.True && at == query.Length;
            }

            if (!CssText.StartsName(query, at))
                return false;

            var word = CssText.ReadName(query, ref at).ToLowerInvariant();
            string? modifier = null;
            if (word is "not" or "only")
            {
                modifier = word;
                CssText.SkipSpace(query, ref at);
                if (!CssText.StartsName(query, at))
                    return false;

                word = CssText.ReadName(query, ref at).ToLowerInvariant();
            }

            if (Reserved.Contains(word))
                return false;

            // A page that is printed is print media, and "all" includes it; every other type is something else.
            var result = Of(word is "print" or "all");
            CssText.SkipSpace(query, ref at);
            if (at < query.Length)
            {
                if (!Keyword(query, ref at, "and"))
                    return false;

                var condition = Parse(query, ref at, allowOr: false, this);
                CssText.SkipSpace(query, ref at);
                if (condition == null || at != query.Length)
                    return false;

                result = And(result, condition.Value);
            }

            if (modifier == "not")
                result = Not(result) ?? Tri.False;

            return result == Tri.True;
        }

        private static bool NextIsBracket(string text, int at)
        {
            CssText.SkipSpace(text, ref at);
            return at < text.Length && text[at] == '(';
        }

        public Tri Function(string name, string argument) => Tri.Unknown;

        public Tri? Bracket(string inner)
        {
            var text = inner.Trim();
            var colon = CssText.IndexOfTopLevel(text, ':', 0, text.Length);
            if (colon >= 0)
            {
                var name = text[..colon].Trim().ToLowerInvariant();
                var value = text[(colon + 1)..].Trim();
                if (value.Length == 0)
                    return Tri.Unknown;

                foreach (var (prefix, comparison) in (ReadOnlySpan<(string, string)>)[("min-", ">="), ("max-", "<="), ("-webkit-min-", ">="), ("-webkit-max-", "<=")])
                {
                    if (name.StartsWith(prefix, StringComparison.Ordinal) && Ranged(name[prefix.Length..]))
                        return Compare(name[prefix.Length..], comparison, value, reversed: false);
                }

                return Discrete(name, value);
            }

            if (text.AsSpan().IndexOfAny("<>=") >= 0)
                return Range(text);

            return CssText.StartsName(text, 0) ? Boolean(text.ToLowerInvariant()) : Tri.Unknown;
        }

        /// <summary>The features that are numbers along a range, which min-, max- and comparisons apply to.</summary>
        private static bool Ranged(string name) => name is "width" or "height" or "device-width" or "device-height" or
            "aspect-ratio" or "device-aspect-ratio" or "resolution" or "color" or "color-index" or "monochrome" or
            "device-pixel-ratio";

        /// <summary>The value of a ranged feature on the printed page, or null where it is not known.</summary>
        private double? Actual(string name) => name switch
        {
            "width" or "device-width" => width,
            "height" or "device-height" => height,
            "aspect-ratio" or "device-aspect-ratio" => height is > 0 ? width / height.Value : null,
            "resolution" or "device-pixel-ratio" => PrintResolution,
            "color" => 8,
            "color-index" or "monochrome" => 0,
            _ => null,
        };

        /// <summary>A value as it is written for a feature, in the units the feature is measured in.</summary>
        private static double? Value(string name, string text) => name switch
        {
            "width" or "height" or "device-width" or "device-height" => Length(text),
            "aspect-ratio" or "device-aspect-ratio" => Ratio(text),
            "resolution" => Resolution(text),
            _ => Number(text) is { } number && (name == "device-pixel-ratio" || number == Math.Floor(number)) ? number : null,
        };

        private Tri Compare(string name, string comparison, string text, bool reversed)
        {
            if (Value(name, text) is not { } expected)
                return Tri.Unknown;

            if (Actual(name) is not { } actual)
                return Tri.Unknown;

            // Pixels are compared with a little room, so that a page 793.7 pixels wide is as wide as 794px.
            const double Slack = 0.01;
            var (left, right) = reversed ? (expected, actual) : (actual, expected);
            return Of(comparison switch
            {
                ">=" => left >= right - Slack,
                "<=" => left <= right + Slack,
                ">" => left > right + Slack,
                "<" => left < right - Slack,
                _ => Math.Abs(left - right) <= Slack,
            });
        }

        /// <summary>The range syntax: "width >= 600px", "600px &lt; width", "400px &lt;= width &lt;= 800px".</summary>
        private Tri Range(string text)
        {
            var parts = new List<string>();
            var operators = new List<string>();
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] is not ('<' or '>' or '='))
                    continue;

                var op = text[i].ToString();
                if (text[i] != '=' && i + 1 < text.Length && text[i + 1] == '=')
                    op += "=";

                parts.Add(text[start..i].Trim());
                operators.Add(op);
                i += op.Length - 1;
                start = i + 1;
            }

            parts.Add(text[start..].Trim());
            if (parts.Exists(p => p.Length == 0))
                return Tri.Unknown;

            if (parts.Count == 2)
            {
                var left = parts[0].ToLowerInvariant();
                var right = parts[1].ToLowerInvariant();
                if (Ranged(left))
                    return Compare(left, operators[0], parts[1], reversed: false);

                return Ranged(right) ? Compare(right, operators[0], parts[0], reversed: true) : Tri.Unknown;
            }

            // "a < name < b" holds two comparisons that must point the same way.
            if (parts.Count == 3 && operators[0][0] == operators[1][0] && operators[0][0] != '=' && Ranged(parts[1].ToLowerInvariant()))
            {
                var name = parts[1].ToLowerInvariant();
                return And(Compare(name, operators[0], parts[0], reversed: true), Compare(name, operators[1], parts[2], reversed: false));
            }

            return Tri.Unknown;
        }

        /// <summary>The features that are words, and the ranged ones written without min- or max-.</summary>
        private Tri Discrete(string name, string value)
        {
            if (Ranged(name))
                return Compare(name, "=", value, reversed: false);

            var word = value.ToLowerInvariant();
            if (name == "orientation")
            {
                if (word is not ("portrait" or "landscape"))
                    return Tri.Unknown;

                // Where the height of the page is not known, it is taken to be upright, as paper mostly is.
                var portrait = height is not { } h || h >= width;
                return Of(word == (portrait ? "portrait" : "landscape"));
            }

            return Word(name) is { } actual ? Of(actual == word) : Tri.Unknown;
        }

        private Tri Boolean(string name)
        {
            if (Ranged(name))
                return Actual(name) is { } actual ? Of(actual != 0) : Tri.Unknown;

            if (name == "orientation")
                return Tri.True;

            return Word(name) is { } word ? Of(word is not ("none" or "no-preference")) : Tri.Unknown;
        }

        /// <summary>What the features that are answered with a word are on a page that is printed.</summary>
        private static string? Word(string name) => name switch
        {
            "grid" => "0",
            "scan" => "progressive",
            "hover" or "any-hover" => "hover",
            "pointer" or "any-pointer" => "fine",
            "update" => "none",
            "overflow-block" => "paged",
            "overflow-inline" => "none",
            "color-gamut" => "srgb",
            "dynamic-range" or "video-dynamic-range" => "standard",
            "forced-colors" or "inverted-colors" => "none",
            "prefers-color-scheme" => "light",
            "prefers-reduced-motion" or "prefers-reduced-transparency" or "prefers-reduced-data" or "prefers-contrast" => "no-preference",
            "scripting" => "enabled",
            "display-mode" => "browser",
            _ => null,
        };

        private static double? Number(string text) =>
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                ? number
                : null;

        /// <summary>A length in CSS pixels; a length needs a unit, unless it is nothing at all.</summary>
        private static double? Length(string text)
        {
            text = text.Trim().ToLowerInvariant();
            if (Number(text) is { } bare)
                return bare == 0 ? 0 : null;

            if (text.StartsWith("calc(", StringComparison.Ordinal))
            {
                // A sum is worked out like any length of the page; one that needs the page to be laid out is not a length here.
                // Its em and rem are the initial 16 pixels, as a lone one's are, whatever the root's text says.
                var before = Papira.Html.HtmlValues.EnterRoot(12);
                try
                {
                    return Papira.Html.HtmlValues.Measure(text, 12) is { IsAbsolute: true } sum ? sum.Points * 4 / 3 : null;
                }
                finally
                {
                    Papira.Html.HtmlValues.LeaveRoot(before);
                }
            }

            var unit = text.Length;
            while (unit > 0 && char.IsAsciiLetter(text[unit - 1]))
                unit--;

            if (Number(text[..unit]) is not { } value)
                return null;

            double? scale = text[unit..] switch
            {
                "px" => 1,
                "em" or "rem" => 16,
                "ex" or "ch" => 8,
                "pt" => 96.0 / 72,
                "pc" => 16,
                "in" => 96,
                "cm" => 96 / 2.54,
                "mm" => 96 / 25.4,
                "q" => 96 / 101.6,
                _ => null,
            };

            return value * scale;
        }

        private static double? Ratio(string text)
        {
            var slash = text.IndexOf('/', StringComparison.Ordinal);
            if (slash < 0)
                return Number(text) is > 0 and var single ? single : null;

            return Number(text[..slash]) is > 0 and var top && Number(text[(slash + 1)..]) is > 0 and var bottom ? top / bottom : null;
        }

        /// <summary>A resolution in dots for each CSS pixel.</summary>
        private static double? Resolution(string text)
        {
            text = text.Trim().ToLowerInvariant();
            var unit = text.Length;
            while (unit > 0 && char.IsAsciiLetter(text[unit - 1]))
                unit--;

            if (Number(text[..unit]) is not { } value)
                return null;

            return text[unit..] switch
            {
                "dppx" or "x" => value,
                "dpi" => value / 96,
                "dpcm" => value * 2.54 / 96,
                _ => null,
            };
        }
    }

    // ---- supports ----

    private sealed class Support(Func<string, bool>? property) : IEvaluator
    {
        public Tri? Bracket(string inner)
        {
            var colon = CssText.IndexOfTopLevel(inner, ':', 0, inner.Length);
            if (colon < 0)
                return Tri.False;

            var name = inner[..colon].Trim();
            var value = inner[(colon + 1)..].Trim();
            if (value.EndsWith("!important", StringComparison.OrdinalIgnoreCase))
                value = value[..^"!important".Length].TrimEnd();

            if (name.StartsWith("--", StringComparison.Ordinal))
                return Tri.True;

            var at = 0;
            if (!CssText.StartsName(name, at) || CssText.ReadName(name, ref at).Length != name.Length || value.Length == 0)
                return Tri.False;

            return Of(property != null && property(name.ToLowerInvariant()));
        }

        public Tri Function(string name, string argument)
        {
            if (name != "selector")
                return Tri.False;

            var list = new List<CssSelector>();
            return Of(CssSelector.TryParseList(argument.Trim(), list) && list.Count == 1);
        }
    }
}
