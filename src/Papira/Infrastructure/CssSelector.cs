using System.Text;

namespace Papira.Infrastructure;

/// <summary>
/// An element as a selector sees it: its name, its id, classes and attributes, and where it stands
/// among the elements around it. The positions count elements only, from one; zero means the position
/// is not known, and a rule that asks about it then does not apply.
/// </summary>
internal interface IStyledElement
{
    /// <summary>The tag name, in lower case.</summary>
    string Tag { get; }

    string? Id { get; }

    /// <summary>The classes of the element, each once.</summary>
    string[] ClassList { get; }

    bool HasClass(string name);

    /// <summary>The value of an attribute, or null where the element has none of that name.</summary>
    string? Attribute(string name);

    IStyledElement? ParentElement { get; }

    IStyledElement? PreviousElement { get; }

    IStyledElement? NextElement { get; }

    IStyledElement? FirstChildElement { get; }

    /// <summary>Which element of its parent this is, counting from one, and how many there are in all.</summary>
    int ElementIndex { get; }

    int ElementCount { get; }

    /// <summary>Which element of its name this is among its siblings, and how many of that name there are.</summary>
    int TypeIndex { get; }

    int TypeCount { get; }

    /// <summary>True where the element holds no element and no text, not even a space.</summary>
    bool IsEmpty { get; }

    /// <summary>True for the element at the top of the document.</summary>
    bool IsRoot { get; }

    /// <summary>
    /// True for an element of an HTML document, whose attribute names — and the values of some of its
    /// attributes, such as <c>type</c> — are matched without regard to case.
    /// </summary>
    bool IsHtml { get; }
}

/// <summary>How two compound selectors are joined.</summary>
internal enum CssCombinator : byte
{
    Descendant,
    Child,
    Adjacent,
    Sibling,
}

/// <summary>
/// A complex selector — compound selectors joined by combinators — read from a style sheet, with its
/// specificity and the pseudo element it gives the element, if any. Matching runs from the right, the
/// way browsers match, and keeps to time that grows with the size of the document rather than with
/// the number of ways a selector could be fitted onto it.
/// </summary>
internal sealed class CssSelector
{
    /// <summary>How many compound selectors one complex selector may join; real ones join a handful.</summary>
    public const int MaxCompounds = 32;

    /// <summary>How deeply <c>:is()</c>, <c>:not()</c> and the like may be nested inside one another.</summary>
    public const int MaxNesting = 8;

    /// <summary>How many selectors the list of one <c>:is()</c> or <c>:not()</c> may hold.</summary>
    public const int MaxArguments = 256;

    /// <summary>How long one complex selector may be; the longest a framework writes is a few hundred characters.</summary>
    public const int MaxLength = 16 * 1024;

    private CssSelector(Compound[] compounds, CssCombinator[] combinators, string? pseudoElement, bool never)
    {
        Compounds = compounds;
        Combinators = combinators;
        PseudoElement = pseudoElement;
        Never = never;
        Specificity = ComputeSpecificity();
    }

    /// <summary>The compound selectors from left to right.</summary>
    internal Compound[] Compounds { get; }

    /// <summary>The combinator left of each compound selector; the first is not used.</summary>
    internal CssCombinator[] Combinators { get; }

    /// <summary>"before" or "after" for a rule that gives the element something around what it holds, "marker" for the marker of a list item.</summary>
    public string? PseudoElement { get; }

    /// <summary>
    /// True for a selector that is valid CSS but can never match a printed page: one that asks whether
    /// the pointer is over an element, or names a part of it Papira does not draw, such as <c>::first-line</c>.
    /// </summary>
    public bool Never { get; }

    /// <summary>The specificity packed into one number: ids, then classes, then type names, ten bits each.</summary>
    public int Specificity { get; }

    /// <summary>The compound the element itself must match, which is what rules are filed under.</summary>
    internal Compound Subject => Compounds[^1];

    /// <summary>
    /// Reads a selector list. Returns false where the list is invalid, which drops the whole rule as a
    /// browser drops it; a selector that is valid but cannot match is returned and marked as such.
    /// </summary>
    /// <remarks>
    /// A list longer than <paramref name="maxCount"/> is cut there: what follows is not read at all, so a
    /// list of a million selectors costs no more than one of a few thousand.
    /// </remarks>
    public static bool TryParseList(string text, List<CssSelector> into, int maxCount = int.MaxValue) =>
        TryParseList(text, 0, text.Length, into, depth: 0, relative: false, forgiving: false, maxCount, truncate: true);

    private static bool TryParseList(string text, int start, int end, List<CssSelector> into, int depth, bool relative, bool forgiving, int maxCount, bool truncate)
    {
        var i = start;
        while (true)
        {
            var next = CssText.IndexOfTopLevel(text, ',', i, end);
            var stop = next < 0 ? end : next;
            if (into.Count >= maxCount)
                return truncate;

            var parser = new Parser(text, i, stop, depth, relative);
            if (stop - i <= MaxLength && parser.TryParseComplex(out var selector))
                into.Add(selector);
            else if (!forgiving)
                return false;

            if (next < 0)
                return true;

            i = next + 1;
        }
    }

    private int ComputeSpecificity()
    {
        var total = 0;
        foreach (var compound in Compounds)
            total = Add(total, compound.Specificity);

        return PseudoElement != null ? Add(total, 1) : total;
    }

    /// <summary>Adds two packed specificities, each count stopping at the most ten bits can hold.</summary>
    internal static int Add(int first, int second)
    {
        var ids = Math.Min(1023, (first >> 20) + (second >> 20));
        var classes = Math.Min(1023, ((first >> 10) & 1023) + ((second >> 10) & 1023));
        var types = Math.Min(1023, (first & 1023) + (second & 1023));
        return (ids << 20) | (classes << 10) | types;
    }

    internal const int ClassWeight = 1 << 10;
    internal const int IdWeight = 1 << 20;

    /// <summary>True where the selector matches the element.</summary>
    public bool Matches(IStyledElement element, CssMatchContext context) =>
        !Never && Match(element, context, anchor: null) == Result.Matches;

    /// <summary>What matching from one compound selector found, which tells the caller where it is still worth looking.</summary>
    internal enum Result : byte
    {
        Matches,

        /// <summary>This element does not match; another one might.</summary>
        FailsLocally,

        /// <summary>No later sibling of this element would match either.</summary>
        FailsAllSiblings,

        /// <summary>No element further up would match either, so the search can stop.</summary>
        FailsCompletely,
    }

    /// <summary>
    /// How many steps a match may take before what it has learnt is written down. A selector a person
    /// writes never comes near; one built to make the search branch at every combinator does, and from
    /// then on each element is tried at most once for each part of the selector.
    /// </summary>
    private const int StepsBeforeMemo = 4096;

    /// <summary>What one match keeps as it goes: the element a relative selector starts from, and what it has learnt.</summary>
    private struct Run
    {
        public IStyledElement? Anchor;

        public int Steps;

        public Dictionary<(int Part, IStyledElement Element), Result>? Memo;
    }

    internal Result Match(IStyledElement element, CssMatchContext context, IStyledElement? anchor)
    {
        var run = new Run { Anchor = anchor };
        return MatchFrom(Compounds.Length - 1, element, context, ref run);
    }

    private Result MatchFrom(int part, IStyledElement element, CssMatchContext context, ref Run run)
    {
        if (++run.Steps > StepsBeforeMemo)
        {
            var memo = run.Memo ??= new Dictionary<(int, IStyledElement), Result>(ReferenceKeyComparer.Instance);
            if (memo.TryGetValue((part, element), out var known))
                return known;

            var result = Compute(part, element, context, ref run);
            memo[(part, element)] = result;
            return result;
        }

        return Compute(part, element, context, ref run);
    }

    private Result Compute(int part, IStyledElement element, CssMatchContext context, ref Run run)
    {
        var compound = Compounds[part];
        if (compound.IsAnchor ? !ReferenceEquals(element, run.Anchor) : !compound.Matches(element, context))
            return Result.FailsLocally;

        if (part == 0)
            return Result.Matches;

        switch (Combinators[part])
        {
            case CssCombinator.Child:
            {
                if (element.ParentElement is not { } parent)
                    return Result.FailsCompletely;

                var result = MatchFrom(part - 1, parent, context, ref run);
                return result is Result.Matches or Result.FailsCompletely ? result : Result.FailsAllSiblings;
            }

            case CssCombinator.Adjacent:
                return element.PreviousElement is { } previous
                    ? MatchFrom(part - 1, previous, context, ref run)
                    : Result.FailsAllSiblings;

            case CssCombinator.Sibling:
                for (var sibling = element.PreviousElement; sibling != null; sibling = sibling.PreviousElement)
                {
                    var result = MatchFrom(part - 1, sibling, context, ref run);
                    if (result != Result.FailsLocally)
                        return result;
                }

                return Result.FailsAllSiblings;

            default:
                for (var ancestor = element.ParentElement; ancestor != null; ancestor = ancestor.ParentElement)
                {
                    var result = MatchFrom(part - 1, ancestor, context, ref run);
                    if (result is Result.Matches or Result.FailsCompletely)
                        return result;
                }

                return Result.FailsCompletely;
        }
    }

    /// <summary>
    /// For a selector inside <c>:has()</c>: whether some element in the right place around
    /// <paramref name="anchor"/> matches it, the anchor standing for its leftmost part.
    /// </summary>
    internal bool MatchesRelative(IStyledElement anchor, CssMatchContext context)
    {
        if (Never)
            return false;

        var leading = Combinators[1];
        var deep = false;
        for (var i = 2; i < Combinators.Length; i++)
            deep |= Combinators[i] is CssCombinator.Descendant or CssCombinator.Child;

        switch (leading)
        {
            case CssCombinator.Child when !deep:
                for (var child = anchor.FirstChildElement; child != null; child = child.NextElement)
                {
                    if (Try(child))
                        return true;
                }

                return false;

            case CssCombinator.Descendant or CssCombinator.Child:
                return Subtree(anchor.FirstChildElement);

            case CssCombinator.Adjacent when Combinators.Length == 2:
                return anchor.NextElement is { } next && Try(next);

            default:
                for (var sibling = anchor.NextElement; sibling != null; sibling = sibling.NextElement)
                {
                    if (Try(sibling) || (deep && Subtree(sibling.FirstChildElement)))
                        return true;
                }

                return false;
        }

        // Every element under the parent of the first one given, from that one on, without recursion: a
        // document may be deeper than the stack is willing to go.
        bool Subtree(IStyledElement? first)
        {
            var boundary = first?.ParentElement;
            var current = first;
            while (current != null)
            {
                if (Try(current))
                    return true;

                if (current.FirstChildElement is { } down)
                {
                    current = down;
                    continue;
                }

                while (current != null && !ReferenceEquals(current, boundary) && current.NextElement == null)
                    current = current.ParentElement;

                if (current == null || ReferenceEquals(current, boundary))
                    return false;

                current = current.NextElement;
            }

            return false;
        }

        bool Try(IStyledElement candidate) =>
            context.Spend() && Match(candidate, context, anchor) == Result.Matches;
    }

    // ---- parts of a selector ----

    /// <summary>A compound selector: a type, an id, classes, attribute tests and pseudo classes, all of which must hold.</summary>
    internal sealed class Compound
    {
        public string? Tag { get; init; }

        public string? Id { get; init; }

        public string[] Classes { get; init; } = [];

        public AttributeTest[] Attributes { get; init; } = [];

        public PseudoClass[] Pseudos { get; init; } = [];

        /// <summary>The leftmost part of a selector inside <c>:has()</c>, which stands for the element it is asked of.</summary>
        public bool IsAnchor { get; init; }

        public int Specificity
        {
            get
            {
                var total = (Id != null ? CssSelector.IdWeight : 0) + ((Classes.Length + Attributes.Length) * ClassWeight) + (Tag != null ? 1 : 0);
                foreach (var pseudo in Pseudos)
                    total = Add(total, pseudo.Specificity);

                return total;
            }
        }

        public bool Matches(IStyledElement element, CssMatchContext context)
        {
            if (Tag != null && !string.Equals(Tag, element.Tag, StringComparison.Ordinal))
                return false;

            if (Id != null && !string.Equals(Id, element.Id, StringComparison.Ordinal))
                return false;

            foreach (var name in Classes)
            {
                if (!element.HasClass(name))
                    return false;
            }

            foreach (var test in Attributes)
            {
                if (!test.Matches(element))
                    return false;
            }

            foreach (var pseudo in Pseudos)
            {
                if (!pseudo.Matches(element, context))
                    return false;
            }

            return true;
        }
    }

    internal enum AttributeOperator : byte
    {
        Exists,
        Equals,
        Includes,
        DashMatch,
        Prefix,
        Suffix,
        Substring,
    }

    /// <summary>An attribute selector, such as <c>[type="checkbox" i]</c>.</summary>
    internal sealed class AttributeTest
    {
        /// <summary>
        /// The attributes of HTML whose values are matched without regard to case unless the selector says
        /// otherwise: <c>[type=TEXT]</c> matches <c>type="text"</c> in a browser.
        /// </summary>
        private static readonly HashSet<string> CaseInsensitiveValues = new(StringComparer.Ordinal)
        {
            "accept", "accept-charset", "align", "alink", "axis", "bgcolor", "charset", "checked", "clear", "codetype",
            "color", "compact", "declare", "defer", "dir", "direction", "disabled", "enctype", "face", "frame",
            "hreflang", "http-equiv", "lang", "language", "link", "media", "method", "multiple", "nohref", "noresize",
            "noshade", "nowrap", "readonly", "rel", "rev", "rules", "scope", "scrolling", "selected", "shape",
            "target", "text", "type", "valign", "valuetype", "vlink",
        };

        public required string Name { get; init; }

        public required string LowerName { get; init; }

        public AttributeOperator Operator { get; init; }

        public string Value { get; init; } = string.Empty;

        /// <summary>True for the <c>i</c> flag; null where the selector gives none and the attribute decides.</summary>
        public bool? IgnoreCase { get; init; }

        public bool Matches(IStyledElement element)
        {
            var actual = element.Attribute(element.IsHtml ? LowerName : Name);
            if (actual == null)
                return false;

            if (Operator == AttributeOperator.Exists)
                return true;

            var comparison = IgnoreCase ?? (element.IsHtml && CaseInsensitiveValues.Contains(LowerName))
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            return Operator switch
            {
                AttributeOperator.Equals => string.Equals(actual, Value, comparison),
                AttributeOperator.Includes => Value.Length > 0 && !Value.AsSpan().ContainsAny(" \t\n\r\f") && ContainsWord(actual, Value, comparison),
                AttributeOperator.DashMatch => string.Equals(actual, Value, comparison) ||
                    (actual.Length > Value.Length && actual[Value.Length] == '-' && actual.StartsWith(Value, comparison)),
                AttributeOperator.Prefix => Value.Length > 0 && actual.StartsWith(Value, comparison),
                AttributeOperator.Suffix => Value.Length > 0 && actual.EndsWith(Value, comparison),
                _ => Value.Length > 0 && actual.Contains(Value, comparison),
            };
        }

        private static bool ContainsWord(string list, string word, StringComparison comparison)
        {
            foreach (var part in list.Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.Equals(part, word, comparison))
                    return true;
            }

            return false;
        }
    }

    internal enum PseudoKind : byte
    {
        /// <summary>A state a printed page is never in, such as <c>:hover</c>.</summary>
        Never,
        NthChild,
        NthLastChild,
        NthOfType,
        NthLastOfType,
        OnlyChild,
        OnlyOfType,
        Empty,
        Root,
        Is,
        Not,
        Has,
        Lang,
        Direction,
        Link,
        Checked,
        Disabled,
        Enabled,
        Required,
        Optional,
        ReadOnly,
        ReadWrite,
        PlaceholderShown,
        Always,
    }

    /// <summary>A pseudo class, with what it was given in brackets.</summary>
    internal sealed class PseudoClass
    {
        public PseudoKind Kind { get; init; }

        /// <summary>The A and B of <c>An+B</c>, for the pseudo classes that count.</summary>
        public int A { get; init; }

        public int B { get; init; }

        /// <summary>The selectors given to <c>:is()</c>, <c>:not()</c>, <c>:has()</c>, or after "of" in <c>:nth-child()</c>.</summary>
        public CssSelector[]? Arguments { get; init; }

        /// <summary>The languages of <c>:lang()</c>, or the direction of <c>:dir()</c>.</summary>
        public string[]? Words { get; init; }

        /// <summary>True for <c>:where()</c>, which adds nothing to the specificity of the selector around it.</summary>
        public bool Weightless { get; init; }

        /// <summary>
        /// True where the selectors given join compound selectors with combinators: what they find for an
        /// element is then remembered, because finding it again for every rule and ancestor could take
        /// time that grows with each level of nesting.
        /// </summary>
        public bool Remembered { get; init; }

        public int Specificity
        {
            get
            {
                if (Weightless)
                    return 0;

                var most = 0;
                if (Arguments != null)
                {
                    foreach (var argument in Arguments)
                        most = Math.Max(most, argument.Specificity);
                }

                return Kind switch
                {
                    PseudoKind.Is or PseudoKind.Not or PseudoKind.Has => most,
                    PseudoKind.NthChild or PseudoKind.NthLastChild => Add(ClassWeight, most),
                    _ => ClassWeight,
                };
            }
        }

        public bool Matches(IStyledElement element, CssMatchContext context)
        {
            switch (Kind)
            {
                case PseudoKind.Never:
                    return false;
                case PseudoKind.Always:
                    return true;
                case PseudoKind.Empty:
                    return element.IsEmpty;
                case PseudoKind.Root:
                    return element.IsRoot;
                case PseudoKind.NthChild or PseudoKind.NthLastChild:
                {
                    var (index, count) = Arguments == null
                        ? (element.ElementIndex, element.ElementCount)
                        : context.IndexAmong(this, element);
                    if (index <= 0)
                        return false;

                    return Fits(Kind == PseudoKind.NthChild ? index : count - index + 1);
                }

                case PseudoKind.OnlyChild:
                    return element.ElementIndex == 1 && element.ElementCount == 1;
                case PseudoKind.OnlyOfType:
                    return element.TypeIndex == 1 && element.TypeCount == 1;
                case PseudoKind.NthOfType or PseudoKind.NthLastOfType:
                    return element.TypeIndex > 0 &&
                        Fits(Kind == PseudoKind.NthOfType ? element.TypeIndex : element.TypeCount - element.TypeIndex + 1);
                case PseudoKind.Is or PseudoKind.Not or PseudoKind.Has:
                    return Remembered ? context.Remember(this, element) : Evaluate(element, context);
                case PseudoKind.Lang:
                    return Language(element);
                case PseudoKind.Direction:
                    return string.Equals(Direction(element), Words![0], StringComparison.Ordinal);
                default:
                    return element.IsHtml && Form(element);
            }
        }

        /// <summary>What <c>:is()</c>, <c>:not()</c> and <c>:has()</c> find, worked out afresh.</summary>
        internal bool Evaluate(IStyledElement element, CssMatchContext context)
        {
            if (!context.Enter())
                return false;

            try
            {
                foreach (var argument in Arguments!)
                {
                    var hit = Kind == PseudoKind.Has
                        ? argument.MatchesRelative(element, context)
                        : argument.Matches(element, context);
                    if (hit)
                        return Kind != PseudoKind.Not;
                }

                return Kind == PseudoKind.Not;
            }
            finally
            {
                context.Leave();
            }
        }

        /// <summary>Whether the position fits <c>An+B</c> for some n that is zero or more.</summary>
        private bool Fits(int position)
        {
            if (A == 0)
                return position == B;

            var steps = position - B;
            return steps % A == 0 && steps / A >= 0;
        }

        private bool Language(IStyledElement element)
        {
            string? language = null;
            for (var current = element; current != null && language == null; current = current.ParentElement)
                language = current.Attribute("lang") ?? current.Attribute("xml:lang");

            if (language == null)
                return false;

            foreach (var range in Words!)
            {
                // Chrome matches no range that starts with a wildcard, "*-CH" included, and neither does Papira.
                if (range.StartsWith('*'))
                    continue;

                if (range.Length == 0)
                {
                    if (language.Length == 0)
                        return true;

                    continue;
                }

                if (language.StartsWith(range, StringComparison.OrdinalIgnoreCase) &&
                    (language.Length == range.Length || language[range.Length] == '-'))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The direction of the text an element holds: what its own or an ancestor's <c>dir</c> says.</summary>
        private static string Direction(IStyledElement element)
        {
            for (var current = element; current != null; current = current.ParentElement)
            {
                switch (current.Attribute("dir")?.Trim().ToLowerInvariant())
                {
                    case "rtl":
                        return "rtl";
                    case "ltr":
                        return "ltr";
                    default:
                        break;
                }
            }

            return "ltr";
        }

        /// <summary>The pseudo classes that ask about links and the fields of a form, answered from the markup.</summary>
        private bool Form(IStyledElement element)
        {
            var tag = element.Tag;
            var type = element.Attribute("type")?.Trim().ToLowerInvariant();
            var field = tag is "input" or "select" or "textarea" or "button" or "optgroup" or "option" or "fieldset";
            switch (Kind)
            {
                case PseudoKind.Link:
                    return tag is "a" or "area" && element.Attribute("href") != null;
                case PseudoKind.Checked:
                    return (tag == "input" && type is "checkbox" or "radio" && element.Attribute("checked") != null) ||
                        (tag == "option" && element.Attribute("selected") != null);
                case PseudoKind.Disabled:
                    return field && Disabled(element);
                case PseudoKind.Enabled:
                    return field && !Disabled(element);
                case PseudoKind.Required:
                    return tag is "input" or "select" or "textarea" && element.Attribute("required") != null;
                case PseudoKind.Optional:
                    return tag is "input" or "select" or "textarea" && element.Attribute("required") == null;
                case PseudoKind.ReadWrite:
                    return Writable(element, tag, type);
                case PseudoKind.ReadOnly:
                    return !Writable(element, tag, type);
                default:
                    // A placeholder is shown in a field that holds nothing yet.
                    if (element.Attribute("placeholder") is not { Length: > 0 })
                        return false;

                    return tag == "input" ? string.IsNullOrEmpty(element.Attribute("value")) : tag == "textarea" && element.IsEmpty;
            }
        }

        private static bool Disabled(IStyledElement element)
        {
            if (element.Attribute("disabled") != null)
                return true;

            // A field inside a disabled fieldset is disabled with it, as an option is inside a disabled group.
            for (var parent = element.ParentElement; parent != null; parent = parent.ParentElement)
            {
                if (parent.Tag is "fieldset" or "optgroup" && parent.Attribute("disabled") != null)
                    return true;
            }

            return false;
        }

        private static bool Writable(IStyledElement element, string tag, string? type)
        {
            if (tag == "textarea" || (tag == "input" && type is null or "" or "text" or "search" or "url" or "tel" or "email" or
                "password" or "date" or "month" or "week" or "time" or "datetime-local" or "number"))
            {
                return element.Attribute("readonly") == null && !Disabled(element);
            }

            return element.Attribute("contenteditable") is { } editable &&
                !editable.Equals("false", StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- reading ----

    /// <summary>The pseudo classes a page that is printed is never in, which a selector may name all the same.</summary>
    private static readonly HashSet<string> NeverPseudoClasses = new(StringComparer.Ordinal)
    {
        "hover", "active", "focus", "focus-visible", "focus-within", "visited", "target", "target-within",
        "current", "past", "future", "playing", "paused", "seeking", "buffering", "stalled", "muted",
        "volume-locked", "fullscreen", "modal", "picture-in-picture", "popover-open", "autofill",
        "-webkit-autofill", "user-invalid", "user-valid", "local-link", "host", "-webkit-full-screen",
        "-webkit-full-screen-ancestor", "-webkit-drag", "window-inactive", "open", "closed",
        // Whether a field holds what it should is only known as someone fills it in; a printed template
        // is not filled in, so these are left unanswered rather than answered for an empty form.
        "valid", "invalid", "in-range", "out-of-range", "indeterminate", "default", "blank",
    };

    /// <summary>The pseudo elements Papira does not draw, which a selector may name all the same.</summary>
    private static readonly HashSet<string> NeverPseudoElements = new(StringComparer.Ordinal)
    {
        "first-line", "first-letter", "selection", "placeholder", "backdrop", "file-selector-button",
        "cue", "grammar-error", "spelling-error", "target-text", "search-text", "details-content",
    };

    private ref struct Parser(string text, int start, int end, int depth, bool relative)
    {
        private readonly string _text = text;
        private readonly int _end = end;
        private int _i = start;

        public bool TryParseComplex(out CssSelector selector)
        {
            selector = null!;
            var compounds = new List<Compound>(4);
            var combinators = new List<CssCombinator>(4);
            CssCombinator? pending = null;
            string? pseudoElement = null;
            var never = false;

            // A selector inside :has() starts from the element it is asked of, which stands in its first place.
            if (relative)
            {
                compounds.Add(new Compound { IsAnchor = true });
                combinators.Add(CssCombinator.Descendant);
            }

            while (true)
            {
                var spaced = SkipSpace();
                if (_i >= _end)
                    break;

                var c = _text[_i];
                if (c is '>' or '+' or '~')
                {
                    if (compounds.Count == 0 || pending != null || pseudoElement != null)
                        return false;

                    pending = c switch
                    {
                        '>' => CssCombinator.Child,
                        '+' => CssCombinator.Adjacent,
                        _ => CssCombinator.Sibling,
                    };
                    _i++;
                    continue;
                }

                if (compounds.Count > 0 && pending == null)
                {
                    if (!(relative && compounds.Count == 1) && !spaced)
                        return false;

                    pending = CssCombinator.Descendant;
                }

                // Nothing may follow a pseudo element but the states it may be in.
                if (pseudoElement != null || compounds.Count >= MaxCompounds + (relative ? 1 : 0))
                    return false;

                if (!TryParseCompound(out var compound, ref pseudoElement, ref never))
                    return false;

                combinators.Add(pending ?? CssCombinator.Descendant);
                compounds.Add(compound);
                pending = null;
            }

            if (pending != null || compounds.Count == (relative ? 1 : 0))
                return false;

            selector = new CssSelector([.. compounds], [.. combinators], pseudoElement, never);
            return true;
        }

        private bool SkipSpace()
        {
            var before = _i;
            while (_i < _end && CssText.IsSpace(_text[_i]))
                _i++;

            return _i > before;
        }

        private bool TryParseCompound(out Compound compound, ref string? pseudoElement, ref bool never)
        {
            compound = null!;
            string? tag = null, id = null;
            var classes = new List<string>();
            var attributes = new List<AttributeTest>();
            var pseudos = new List<PseudoClass>();
            var any = false;

            // The type comes first, if there is one, and may carry a namespace: only "any namespace" and "no
            // namespace" can be read without an @namespace rule, and Papira's documents have but one.
            if (_i < _end && (_text[_i] == '*' || _text[_i] == '|' || CssText.StartsName(_text, _i)))
            {
                if (!TryParseType(out tag))
                    return false;

                any = true;
            }

            while (_i < _end)
            {
                var c = _text[_i];
                if (c == '#')
                {
                    // "#123" is a colour, not an id: an id selector is a name.
                    _i++;
                    if (pseudoElement != null || !CssText.StartsName(_text, _i))
                        return false;

                    var name = CssText.ReadName(_text, ref _i);
                    if (id != null && id != name)
                        never = true; // an element has one id

                    id = name;
                }
                else if (c == '.')
                {
                    _i++;
                    if (pseudoElement != null || !CssText.StartsName(_text, _i))
                        return false;

                    classes.Add(CssText.ReadName(_text, ref _i));
                }
                else if (c == '[')
                {
                    if (pseudoElement != null || !TryParseAttribute(out var test))
                        return false;

                    attributes.Add(test);
                }
                else if (c == ':')
                {
                    if (_i + 1 < _end && _text[_i + 1] == ':')
                    {
                        _i += 2;
                        if (pseudoElement != null || !TryParsePseudoElement(ref pseudoElement, ref never))
                            return false;
                    }
                    else
                    {
                        _i++;
                        if (!TryParsePseudoClass(pseudos, ref pseudoElement, ref never))
                            return false;
                    }
                }
                else
                {
                    break;
                }

                any = true;
            }

            if (!any)
                return false;

            compound = new Compound
            {
                Tag = tag,
                Id = id,
                Classes = [.. classes],
                Attributes = [.. attributes],
                Pseudos = [.. pseudos],
            };
            return true;
        }

        private bool TryParseType(out string? tag)
        {
            tag = null;
            string? first = null;
            var star = false;
            if (_text[_i] == '*')
            {
                star = true;
                _i++;
            }
            else if (_text[_i] != '|')
            {
                first = CssText.ReadName(_text, ref _i);
            }

            if (_i < _end && _text[_i] == '|' && !(_i + 1 < _end && _text[_i + 1] == '='))
            {
                // A namespace prefix: "*|" and "|" are understood; a named one needs @namespace, which is not read.
                if (first != null)
                    return false;

                _i++;
                if (_i < _end && _text[_i] == '*')
                {
                    _i++;
                    return true;
                }

                if (!CssText.StartsName(_text, _i))
                    return false;

                tag = CssText.ReadName(_text, ref _i).ToLowerInvariant();
                return true;
            }

            if (star)
                return true;

            tag = first?.ToLowerInvariant();
            return tag is { Length: > 0 };
        }

        private bool TryParseAttribute(out AttributeTest test)
        {
            test = null!;
            var close = CssText.BlockEnd(_text, _i, _end);
            if (close >= _end)
                return false;

            var inner = _text[(_i + 1)..close];
            _i = close + 1;

            var at = 0;
            CssText.SkipSpace(inner, ref at);

            // A namespace before the name: only "any" and "none" can be read here.
            if (at < inner.Length && inner[at] == '*' && at + 1 < inner.Length && inner[at + 1] == '|')
                at += 2;
            else if (at < inner.Length && inner[at] == '|' && !(at + 1 < inner.Length && inner[at + 1] == '='))
                at++;

            if (!CssText.StartsName(inner, at))
                return false;

            var name = CssText.ReadName(inner, ref at);
            CssText.SkipSpace(inner, ref at);
            if (at >= inner.Length)
            {
                test = new AttributeTest { Name = name, LowerName = name.ToLowerInvariant() };
                return true;
            }

            AttributeOperator op;
            if (inner[at] == '=')
            {
                op = AttributeOperator.Equals;
                at++;
            }
            else if (at + 1 < inner.Length && inner[at + 1] == '=')
            {
                op = inner[at] switch
                {
                    '~' => AttributeOperator.Includes,
                    '|' => AttributeOperator.DashMatch,
                    '^' => AttributeOperator.Prefix,
                    '$' => AttributeOperator.Suffix,
                    '*' => AttributeOperator.Substring,
                    _ => AttributeOperator.Exists,
                };
                if (op == AttributeOperator.Exists)
                    return false;

                at += 2;
            }
            else
            {
                return false;
            }

            CssText.SkipSpace(inner, ref at);
            string value;
            if (at < inner.Length && inner[at] is '"' or '\'')
            {
                // A string that is not closed before the bracket is not a value.
                if (CssText.StringEnd(inner, at) is var stringEnd && (stringEnd > inner.Length || inner[stringEnd - 1] != inner[at] || stringEnd == at + 1))
                    return false;

                value = CssText.ReadString(inner, ref at);
            }
            else if (CssText.StartsName(inner, at))
            {
                value = CssText.ReadName(inner, ref at);
            }
            else
            {
                return false;
            }

            var spaced = at;
            CssText.SkipSpace(inner, ref at);
            bool? ignoreCase = null;
            if (at < inner.Length)
            {
                if (at == spaced && inner[at - 1] is not ('"' or '\''))
                    return false;

                // Only "i" is read: Chrome does not know the "s" flag, and drops a rule that uses it.
                if (!CssText.ReadName(inner, ref at).Equals("i", StringComparison.OrdinalIgnoreCase))
                    return false;

                ignoreCase = true;

                CssText.SkipSpace(inner, ref at);
                if (at < inner.Length)
                    return false;
            }

            test = new AttributeTest { Name = name, LowerName = name.ToLowerInvariant(), Operator = op, Value = value, IgnoreCase = ignoreCase };
            return true;
        }

        private bool TryParsePseudoElement(ref string? pseudoElement, ref bool never)
        {
            if (!CssText.StartsName(_text, _i))
                return false;

            var name = CssText.ReadName(_text, ref _i).ToLowerInvariant();
            if (_i < _end && _text[_i] == '(')
            {
                // ::part(), ::slotted(), ::highlight() and the like belong to parts of a page Papira has none of.
                var close = CssText.BlockEnd(_text, _i, _end);
                if (close >= _end || name is not ("part" or "slotted" or "highlight" or "cue" or "picker" or "view-transition-group" or
                    "view-transition-image-pair" or "view-transition-old" or "view-transition-new"))
                {
                    return false;
                }

                _i = close + 1;
                pseudoElement = name;
                never = true;
                return true;
            }

            if (name is "before" or "after" or "marker")
            {
                pseudoElement = name;
                return true;
            }

            // Chrome reads every pseudo element of its own prefix, known or not, so that a sheet written for
            // it is not thrown away; that is followed here.
            if (NeverPseudoElements.Contains(name) || name.StartsWith("-webkit-", StringComparison.Ordinal))
            {
                pseudoElement = name;
                never = true;
                return true;
            }

            return false;
        }

        private bool TryParsePseudoClass(List<PseudoClass> pseudos, ref string? pseudoElement, ref bool never)
        {
            if (!CssText.StartsName(_text, _i))
                return false;

            var name = CssText.ReadName(_text, ref _i).ToLowerInvariant();
            string? argument = null;
            if (_i < _end && _text[_i] == '(')
            {
                var close = CssText.BlockEnd(_text, _i, _end);
                if (close >= _end)
                    return false;

                argument = _text[(_i + 1)..close];
                _i = close + 1;
            }

            // After a pseudo element only the states of the pointer may follow, and they never hold here.
            if (pseudoElement != null)
            {
                if (argument != null || !NeverPseudoClasses.Contains(name))
                    return false;

                never = true;
                return true;
            }

            if (argument == null)
            {
                // The pseudo elements of CSS 2 were written with one colon, and still may be.
                if (name is "before" or "after")
                {
                    pseudoElement = name;
                    return true;
                }

                if (name is "first-line" or "first-letter")
                {
                    pseudoElement = name;
                    never = true;
                    return true;
                }

                var kind = Simple(name);
                if (kind == null)
                    return false;

                pseudos.Add(kind);
                return true;
            }

            var functional = Functional(name, argument);
            if (functional == null)
                return false;

            pseudos.Add(functional);
            return true;
        }

        private static PseudoClass? Simple(string name) => name switch
        {
            "first-child" => new PseudoClass { Kind = PseudoKind.NthChild, B = 1 },
            "last-child" => new PseudoClass { Kind = PseudoKind.NthLastChild, B = 1 },
            "only-child" => new PseudoClass { Kind = PseudoKind.OnlyChild },
            "first-of-type" => new PseudoClass { Kind = PseudoKind.NthOfType, B = 1 },
            "last-of-type" => new PseudoClass { Kind = PseudoKind.NthLastOfType, B = 1 },
            "only-of-type" => new PseudoClass { Kind = PseudoKind.OnlyOfType },
            "empty" => new PseudoClass { Kind = PseudoKind.Empty },
            "root" or "scope" => new PseudoClass { Kind = PseudoKind.Root },
            "link" or "any-link" or "-webkit-any-link" => new PseudoClass { Kind = PseudoKind.Link },
            "checked" => new PseudoClass { Kind = PseudoKind.Checked },
            "disabled" => new PseudoClass { Kind = PseudoKind.Disabled },
            "enabled" => new PseudoClass { Kind = PseudoKind.Enabled },
            "required" => new PseudoClass { Kind = PseudoKind.Required },
            "optional" => new PseudoClass { Kind = PseudoKind.Optional },
            "read-only" => new PseudoClass { Kind = PseudoKind.ReadOnly },
            "read-write" => new PseudoClass { Kind = PseudoKind.ReadWrite },
            "placeholder-shown" => new PseudoClass { Kind = PseudoKind.PlaceholderShown },
            "defined" => new PseudoClass { Kind = PseudoKind.Always },
            _ => NeverPseudoClasses.Contains(name) ? new PseudoClass { Kind = PseudoKind.Never } : null,
        };

        private readonly PseudoClass? Functional(string name, string argument)
        {
            switch (name)
            {
                case "nth-child" or "nth-last-child" or "nth-of-type" or "nth-last-of-type":
                {
                    var kind = name switch
                    {
                        "nth-child" => PseudoKind.NthChild,
                        "nth-last-child" => PseudoKind.NthLastChild,
                        "nth-of-type" => PseudoKind.NthOfType,
                        _ => PseudoKind.NthLastOfType,
                    };

                    // ":nth-child(2n+1 of .row)" counts only the siblings that match the selectors after "of".
                    var formula = argument;
                    CssSelector[]? of = null;
                    var ofAt = OfKeyword(argument);
                    if (ofAt >= 0)
                    {
                        if (kind is not (PseudoKind.NthChild or PseudoKind.NthLastChild) || depth + 1 > MaxNesting)
                            return null;

                        var list = new List<CssSelector>();
                        if (!TryParseList(argument, ofAt + 2, argument.Length, list, depth + 1, relative: false, forgiving: false, MaxArguments, truncate: false) ||
                            list.Count == 0 || list.Exists(s => s.PseudoElement != null))
                        {
                            return null;
                        }

                        of = [.. list];
                        formula = argument[..ofAt];
                    }

                    if (!TryParseNth(formula, out var a, out var b))
                        return null;

                    return new PseudoClass { Kind = kind, A = a, B = b, Arguments = of, Remembered = of != null && Complex(of) };
                }

                case "not" or "is" or "where" or "matches" or "-webkit-any" or "has":
                {
                    if (depth + 1 > MaxNesting)
                        return null;

                    var has = name == "has";

                    // :is() and :where() forgive what they cannot read, and only drop that selector; :not()
                    // and :has() are invalid as a whole, which drops the rule.
                    var forgiving = name is "is" or "where" or "matches" or "-webkit-any";
                    var list = new List<CssSelector>();
                    if (!TryParseList(argument, 0, argument.Length, list, depth + 1, relative: has, forgiving, MaxArguments, truncate: forgiving))
                        return null;

                    if (!forgiving && list.Count == 0)
                        return null;

                    // A pseudo element is not an element, and :has() may not hold another :has().
                    if (list.Exists(s => s.PseudoElement != null && !s.Never) || (has && list.Exists(ContainsHas)))
                        return null;

                    list.RemoveAll(s => s.PseudoElement != null);
                    return new PseudoClass
                    {
                        Kind = has ? PseudoKind.Has : name == "not" ? PseudoKind.Not : PseudoKind.Is,
                        Arguments = [.. list],
                        Weightless = name == "where",
                        Remembered = has || Complex(list),
                    };
                }

                case "lang":
                {
                    var ranges = new List<string>();
                    foreach (var part in argument.Split(','))
                    {
                        var range = part.Trim();
                        if (range.Length >= 2 && range[0] is '"' or '\'')
                        {
                            var at = 0;
                            range = CssText.ReadString(range, ref at);
                        }
                        else
                        {
                            var at = 0;
                            if (!CssText.StartsName(range, at))
                                return null;

                            var word = CssText.ReadName(range, ref at);
                            if (at != range.Length)
                                return null;

                            range = word;
                        }

                        ranges.Add(range);
                    }

                    return new PseudoClass { Kind = PseudoKind.Lang, Words = [.. ranges] };
                }

                case "dir":
                {
                    var direction = argument.Trim().ToLowerInvariant();
                    return direction is "ltr" or "rtl" ? new PseudoClass { Kind = PseudoKind.Direction, Words = [direction] } : null;
                }

                case "state" or "host" or "host-context" or "active-view-transition-type":
                    return new PseudoClass { Kind = PseudoKind.Never };

                default:
                    return null;
            }
        }

        private static bool ContainsHas(CssSelector selector)
        {
            foreach (var compound in selector.Compounds)
            {
                foreach (var pseudo in compound.Pseudos)
                {
                    if (pseudo.Kind == PseudoKind.Has || (pseudo.Arguments != null && Array.Exists(pseudo.Arguments, ContainsHas)))
                        return true;
                }
            }

            return false;
        }

        private static bool Complex(IEnumerable<CssSelector> list)
        {
            foreach (var selector in list)
            {
                if (selector.Compounds.Length > 1)
                    return true;

                foreach (var pseudo in selector.Compounds[0].Pseudos)
                {
                    if (pseudo.Remembered)
                        return true;
                }
            }

            return false;
        }

        /// <summary>Where the word "of" stands in the argument of <c>:nth-child()</c>, or -1.</summary>
        private static int OfKeyword(string argument)
        {
            for (var i = 1; i + 2 < argument.Length; i++)
            {
                if (CssText.IsSpace(argument[i - 1]) && (argument[i] | 0x20) == 'o' && (argument[i + 1] | 0x20) == 'f' &&
                    CssText.IsSpace(argument[i + 2]))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    /// <summary>Reads the <c>An+B</c> of the pseudo classes that count: "odd", "even", "3", "-n+3", "2n + 1".</summary>
    internal static bool TryParseNth(string text, out int a, out int b)
    {
        a = 0;
        b = 0;
        var formula = text.Trim().ToLowerInvariant();
        switch (formula)
        {
            case "odd":
                a = 2;
                b = 1;
                return true;
            case "even":
                a = 2;
                return true;
            case "":
                return false;
            default:
                break;
        }

        var n = formula.IndexOf('n', StringComparison.Ordinal);
        if (n < 0)
            return TryInteger(formula, allowSpace: false, out b);

        var coefficient = formula[..n];
        if (coefficient.Length > 0 && CssText.IsSpace(coefficient[^1]))
            return false;

        if (coefficient is "" or "+")
            a = 1;
        else if (coefficient == "-")
            a = -1;
        else if (!TryInteger(coefficient, allowSpace: false, out a))
            return false;

        var rest = formula[(n + 1)..].Trim();
        if (rest.Length == 0)
            return true;

        // The sign of B may stand apart from its digits, but the digits may not carry a sign of their own then.
        if (rest[0] is not ('+' or '-'))
            return false;

        var negative = rest[0] == '-';
        var digits = rest[1..].TrimStart();
        if (digits.Length == 0 || !char.IsAsciiDigit(digits[0]) || !TryInteger(digits, allowSpace: false, out b))
            return false;

        if (negative)
            b = -b;

        return true;

        static bool TryInteger(string value, bool allowSpace, out int result)
        {
            result = 0;
            if (value.Length == 0 || (!allowSpace && value.AsSpan().ContainsAny(" \t\n\r\f")))
                return false;

            var span = value.AsSpan();
            var sign = 1;
            if (span[0] is '+' or '-')
            {
                sign = span[0] == '-' ? -1 : 1;
                span = span[1..];
            }

            if (span.Length == 0 || span.Length > 9)
                return false;

            foreach (var c in span)
            {
                if (!char.IsAsciiDigit(c))
                    return false;

                result = (result * 10) + (c - '0');
            }

            result *= sign;
            return true;
        }
    }

    /// <summary>Compares the keys of what a match remembers by the identity of the element, not by its value.</summary>
    private sealed class ReferenceKeyComparer : IEqualityComparer<(int Part, IStyledElement Element)>
    {
        public static readonly ReferenceKeyComparer Instance = new();

        public bool Equals((int Part, IStyledElement Element) x, (int Part, IStyledElement Element) y) =>
            x.Part == y.Part && ReferenceEquals(x.Element, y.Element);

        public int GetHashCode((int Part, IStyledElement Element) obj) =>
            HashCode.Combine(obj.Part, System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Element));
    }
}

/// <summary>
/// What matching remembers between one element and the next: the positions <c>:nth-child(… of S)</c>
/// counts, what <c>:is()</c> and <c>:has()</c> found for an element, and how much work <c>:has()</c>
/// may still do. One belongs to one style sheet; the document it is matched against does not change.
/// </summary>
internal sealed class CssMatchContext
{
    /// <summary>
    /// How many elements <c>:has()</c> may look at for one style sheet. Looking under every element for
    /// another is cheap for the selectors templates use and dear for ones built to be; past this, it
    /// matches nothing more, as if the rule were not there.
    /// </summary>
    private const int MaxRelativeSteps = 20_000_000;

    private readonly Dictionary<(CssSelector.PseudoClass, IStyledElement), (int Index, int Count)> _positions = new(PairComparer.Instance);
    private readonly Dictionary<(CssSelector.PseudoClass, IStyledElement), bool> _results = new(PairComparer.Instance);
    private int _relativeSteps;
    private int _depth;

    /// <summary>Counts one more element looked at by <c>:has()</c>; false once it may look at no more.</summary>
    public bool Spend() => ++_relativeSteps <= MaxRelativeSteps;

    /// <summary>
    /// Guards against matching that calls itself through a chain of pseudo classes deeper than the parser
    /// allows; it cannot happen with what the parser builds, so this only keeps the stack safe.
    /// </summary>
    public bool Enter()
    {
        if (_depth >= (CssSelector.MaxNesting * 2) + 4)
            return false;

        _depth++;
        return true;
    }

    public void Leave() => _depth--;

    public bool Remember(CssSelector.PseudoClass pseudo, IStyledElement element)
    {
        if (_results.TryGetValue((pseudo, element), out var known))
            return known;

        var result = pseudo.Evaluate(element, this);
        _results[(pseudo, element)] = result;
        return result;
    }

    /// <summary>
    /// Where the element stands among those of its siblings that match the selectors after "of", and how
    /// many of them there are. All the siblings are counted at once, the first time one of them is asked about.
    /// </summary>
    public (int Index, int Count) IndexAmong(CssSelector.PseudoClass pseudo, IStyledElement element)
    {
        if (_positions.TryGetValue((pseudo, element), out var known))
            return known;

        var first = element.ParentElement?.FirstChildElement ?? element;
        var matching = new List<IStyledElement>();
        for (var sibling = first; sibling != null; sibling = element.ParentElement == null ? null : sibling.NextElement)
        {
            foreach (var argument in pseudo.Arguments!)
            {
                if (argument.Matches(sibling, this))
                {
                    matching.Add(sibling);
                    break;
                }
            }

            _positions[(pseudo, sibling)] = (0, 0);
        }

        for (var i = 0; i < matching.Count; i++)
            _positions[(pseudo, matching[i])] = (i + 1, matching.Count);

        return _positions.GetValueOrDefault((pseudo, element));
    }

    private sealed class PairComparer : IEqualityComparer<(CssSelector.PseudoClass, IStyledElement)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((CssSelector.PseudoClass, IStyledElement) x, (CssSelector.PseudoClass, IStyledElement) y) =>
            ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);

        public int GetHashCode((CssSelector.PseudoClass, IStyledElement) obj) => HashCode.Combine(
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Item1),
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Item2));
    }
}
