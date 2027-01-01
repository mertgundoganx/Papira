using System.Globalization;
using System.Text;
using Papira.Elements;
using Papira.Infrastructure;
using Papira.Rendering;

namespace Papira.Html;

internal sealed partial class HtmlComposer
{
    /// <summary>
    /// The pages of a document written as markup, worked out one at a time while it is laid out: which
    /// <c>@page</c> rules apply to each — the first page, a left or a right one, a blank one, one of a
    /// named part of the document — and so how large it is, how wide its margins are, what is painted
    /// behind it and what its margin boxes show. What the margins repeat — the number of the page, a
    /// string set by a heading, an element running into them — is looked up from what the content has
    /// placed on the pages so far, which is why the margins are drawn after the content of each page.
    /// </summary>
    internal sealed class Paged(HtmlComposer composer, PageSize size, Edges margin, bool rightToLeft) : PageMaster
    {
        /// <summary>
        /// The margins Chrome prints with where nothing says otherwise: a centimetre, which it takes in whole
        /// points — 28 of them. The page area then starts 37 CSS pixels in, as <see cref="Snap"/> works out.
        /// </summary>
        public static readonly Edges ChromeMargins = new(28, 28, 28, 28);

        /// <summary>The largest page, in points, that a PDF reader is required to show: two hundred inches.</summary>
        private const float MaxPage = 14_400;

        /// <summary>How many kinds of page are worked out and kept; past this a page is worked out each time.</summary>
        private const int MaxStyles = 1024;

        /// <summary>The sixteen margin boxes, around the page from its top left corner.</summary>
        private static readonly string[] BoxNames =
        [
            "top-left-corner", "top-left", "top-center", "top-right", "top-right-corner",
            "right-top", "right-middle", "right-bottom",
            "bottom-right-corner", "bottom-right", "bottom-center", "bottom-left", "bottom-left-corner",
            "left-bottom", "left-middle", "left-top",
        ];

        /// <summary>The sizes CSS names for <c>size</c>, in millimetres or inches.</summary>
        private static readonly Dictionary<string, PageSize> NamedSizes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["a5"] = Millimetres(148, 210),
            ["a4"] = Millimetres(210, 297),
            ["a3"] = Millimetres(297, 420),
            ["b5"] = Millimetres(176, 250),
            ["b4"] = Millimetres(250, 353),
            ["jis-b5"] = Millimetres(182, 257),
            ["jis-b4"] = Millimetres(257, 364),
            ["letter"] = new(612, 792),
            ["legal"] = new(612, 1008),
            ["ledger"] = new(792, 1224),
        };

        private static readonly HtmlNode MarginNode = HtmlNode.Element("div");

        /// <summary>The break the document starts with: the name of its first pages, and the side of the first.</summary>
        public PageTurn Start { get; } = new();

        /// <summary>The elements fixed to the page, drawn on every page against its page area.</summary>
        public List<AnchoredChild> Fixed { get; } = [];

        /// <summary>
        /// Whether the root of the document paints a background, over which the elements fixed beneath the
        /// content are drawn by the root itself rather than with the page's own background.
        /// </summary>
        public bool RootPaints { get; set; }

        /// <summary>
        /// The background of the document as a whole — the root's, or the body's where the root has none —
        /// which CSS paints over the page area of every page rather than over the box it was given to.
        /// </summary>
        public BoxDecorationElement? Canvas { get; set; }

        /// <summary>Whether any element is fixed to the page beneath the content, with a z-index below zero.</summary>
        public bool AnyFixedBelow => Fixed.Exists(child => child.Layer < 0);

        private readonly Dictionary<string, List<Element>> _running = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Arrival<int>>> _runningAt = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Arrival<string>>> _strings = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Name, bool First, bool Left, bool Blank), PageStyle> _styles = [];
        private IReadOnlyList<CssPageRule> _rules = [];
        private HtmlStyle _root = new();
        private Computed? _rootComputed;

        private PageTurn? _pending;
        private string _name = string.Empty;
        private int _index;
        private bool _blanked;
        private bool _firstLeft;
        private long _counter;

        /// <summary>What the page being laid out is.</summary>
        public PageStyle? Current { get; private set; }

        /// <summary>The number of the page being laid out.</summary>
        private int Number { get; set; }

        /// <summary>A place an assignment was reached: the page it is on, whether at the top of its page area, and what it set.</summary>
        private readonly record struct Arrival<T>(int Page, bool AtTop, T Value);

        private static PageSize Millimetres(float width, float height) => new(Unit.Millimetre(width), Unit.Millimetre(height));

        /// <summary>
        /// The page rules of the document and the style of its root, which the pages inherit from, with what
        /// was settled for the root: the <c>var()</c> of a page rule stand for the root's custom properties.
        /// </summary>
        public void Prepare(IReadOnlyList<CssPageRule> rules, HtmlStyle root, Computed? rootComputed)
        {
            _rules = rules;
            _root = root;
            _rootComputed = rootComputed;
        }

        /// <summary>Keeps one occurrence of a running element, and returns which it is.</summary>
        public int AddRunning(string name, Element element)
        {
            if (!_running.TryGetValue(name, out var list))
                _running[name] = list = [];

            list.Add(element);
            return list.Count - 1;
        }

        /// <summary>A break to a new page was drawn: the page after it is what it asks for.</summary>
        public void Turned(PageTurn turn) => _pending = turn;

        public void Reached(string name, int occurrence, LayoutContext context) =>
            Add(_runningAt, name, new Arrival<int>(context.PageNumber, AtTop(context), occurrence));

        public void Reached(List<(string Name, string Value)> sets, LayoutContext context)
        {
            var top = AtTop(context);
            foreach (var (name, value) in sets)
                Add(_strings, name, new Arrival<string>(context.PageNumber, top, value));
        }

        private static void Add<T>(Dictionary<string, List<Arrival<T>>> map, string name, Arrival<T> reached)
        {
            if (!map.TryGetValue(name, out var list))
                map[name] = list = [];

            list.Add(reached);
        }

        /// <summary>Whether what is being drawn starts at the top of the page area, which is what <c>start</c> asks about.</summary>
        private bool AtTop(LayoutContext context)
        {
            if (Current is not { } page)
                return false;

            var (_, y) = context.Canvas.ToPdf(0, 0);
            return Math.Abs(y - (page.Size.Height - page.Frame.Top)) < 0.5f;
        }

        public override void Reset()
        {
            _runningAt.Clear();
            _strings.Clear();
            _pending = null;
            _name = string.Empty;
            _index = 0;
            _blanked = false;
            _counter = 0;
            Current = null;
        }

        public override PageFrame Begin(LayoutContext context)
        {
            var blank = false;
            if (_index == 0)
            {
                // The first page is a right-hand page, unless the document is written right to left or
                // asks, with a break before its first content, for it to be a left one.
                _name = Start.Name ?? string.Empty;
                _firstLeft = WantsLeft(Start.Side) ?? rightToLeft;
            }
            else if (_pending is { } turn)
            {
                _name = turn.Name ?? _name;
                if (!_blanked && WantsLeft(turn.Side) is { } left && left != IsLeft(_index))
                    blank = true;
                else
                    _pending = null;
            }

            _blanked = blank;
            var style = Style(_name, _index == 0, IsLeft(_index), blank);

            // Every page counts, a blank one too; a page rule may set the count anew or step it by more than one.
            _counter = style.Reset ?? Math.Clamp(_counter + style.Increment, int.MinValue, int.MaxValue);
            _index++;
            Current = style;
            Number = context.PageNumber;
            return style.Frame with { Blank = blank };
        }

        private bool? WantsLeft(PageSide side) => side switch
        {
            PageSide.Left => true,
            PageSide.Right => false,
            PageSide.Recto => rightToLeft,
            PageSide.Verso => !rightToLeft,
            _ => null,
        };

        private bool IsLeft(int index) => index % 2 == 0 ? _firstLeft : !_firstLeft;

        // ---- page rules ----

        private PageStyle Style(string name, bool first, bool left, bool blank)
        {
            var key = (name, first, left, blank);
            if (_styles.TryGetValue(key, out var known))
                return known;

            // A page is worked out while the document is laid out, after it was composed: its rem are the
            // root's all the same.
            PageStyle style;
            var before = HtmlValues.EnterRoot(_root.FontSize);
            try
            {
                style = Resolve(name, first, left, blank);
            }
            finally
            {
                HtmlValues.LeaveRoot(before);
            }

            if (_styles.Count < MaxStyles)
                _styles[key] = style;

            return style;
        }

        /// <summary>
        /// What the rules that apply to a page say about it, weighed as CSS weighs page rules: by how specific
        /// their selector is, then by the order they were written in.
        /// </summary>
        private PageStyle Resolve(string name, bool first, bool left, bool blank)
        {
            var declarations = new Dictionary<string, string>(StringComparer.Ordinal);
            var boxes = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            var sizes = new List<string>();

            var matching = _rules
                .Where(rule => (rule.Name == null || rule.Name == name) && rule.PseudoClasses.All(pseudo => pseudo switch
                {
                    "first" => first,
                    "left" => left,
                    "right" => !left,
                    "blank" => blank,
                    _ => false,
                }))
                .OrderBy(rule => rule.Specificity)
                .ThenBy(rule => rule.Order);

            foreach (var rule in matching)
            {
                foreach (var (property, value) in rule.Declarations)
                {
                    if (property == "size")
                        sizes.Add(value);
                    else
                        StyleSheet.Write(declarations, property, value);
                }

                foreach (var (box, own) in rule.MarginBoxes)
                {
                    if (!boxes.TryGetValue(box, out var into))
                        boxes[box] = into = new Dictionary<string, string>(StringComparer.Ordinal);

                    foreach (var (property, value) in own)
                        StyleSheet.Write(into, property, value);
                }
            }

            // A page is not an element and has no custom properties of its own: Chrome answers the var() of
            // its rules, and of its margin boxes, with those of the root of the document.
            Substitute(declarations);
            foreach (var own in boxes.Values)
                Substitute(own);

            // The page inherits from the root of the document, and its margin boxes inherit from the page.
            var style = Inherit(_root, declarations);
            var fontSize = style.FontSize;

            // A size that cannot be read is passed over for the one before it, as any declaration CSS cannot read.
            var pageSize = size;
            foreach (var text in sizes)
            {
                var read = CssText.HasVariable(text) ? composer.Substitute(_rootComputed, text) : text;
                if (read != null && Size(read, fontSize) is { } stated)
                    pageSize = stated;
            }

            var edges = Margins(declarations, pageSize, fontSize);
            var (border, _) = Borders(declarations, fontSize);
            var padding = Sides(declarations, "padding", fontSize);
            var frame = new PageFrame(pageSize,
                edges.Left + border.Left + padding.Left, edges.Top + border.Top + padding.Top,
                edges.Right + border.Right + padding.Right, edges.Bottom + border.Bottom + padding.Bottom, Blank: false);

            // Margins that leave the page no room for its content are not margins a page can have; the
            // page is given the default ones instead, or none where even those leave no room.
            if (!Roomy(frame))
            {
                edges = margin;
                frame = new PageFrame(pageSize, margin.Left, margin.Top, margin.Right, margin.Bottom, Blank: false);
                if (!Roomy(frame))
                    (edges, frame) = (default, new PageFrame(pageSize, 0, 0, 0, 0, Blank: false));

                (border, padding) = (default, default);
            }

            return new PageStyle
            {
                Size = pageSize,
                Margin = edges,
                Frame = Snap(frame, _rootComputed?.RightToLeft == true),
                Style = style,
                Reset = Counter(declarations, "counter-reset", 0) ?? Counter(declarations, "counter-set", 0),
                Increment = Counter(declarations, "counter-increment", 1) ?? 1,
                Background = Paint(declarations, style, property => property.StartsWith("background", StringComparison.Ordinal), default, default),
                Border = Paint(declarations, style, property => property.StartsWith("border", StringComparison.Ordinal) ||
                    property.StartsWith("outline", StringComparison.Ordinal) || property == "box-shadow", border, padding),
                Boxes = boxes,
            };

            // Chrome lays the page area out in whole CSS pixels: its corner where the left and top margins end,
            // rounded, and its size what the margins leave of the page, rounded up. A line that just fits the
            // width of an A4 page in Chrome must fit here too, and a page must break after the same line. A
            // document whose root reads right to left is laid out from the right instead: the area ends where
            // the right margin begins, rounded, and the part of a pixel it was rounded up by is on its left.
            static PageFrame Snap(PageFrame frame, bool rightToLeft)
            {
                const float Pixel = 0.75f;
                var width = MathF.Ceiling(((frame.Size.Width - frame.Left - frame.Right) / Pixel) - 0.01f) * Pixel;
                var height = MathF.Ceiling(((frame.Size.Height - frame.Top - frame.Bottom) / Pixel) - 0.01f) * Pixel;
                var left = rightToLeft
                    ? frame.Size.Width - (MathF.Round(frame.Right / Pixel, MidpointRounding.AwayFromZero) * Pixel) - width
                    : MathF.Round(frame.Left / Pixel, MidpointRounding.AwayFromZero) * Pixel;
                var top = MathF.Round(frame.Top / Pixel, MidpointRounding.AwayFromZero) * Pixel;
                return frame with { Left = left, Top = top, Right = frame.Size.Width - left - width, Bottom = frame.Size.Height - top - height };
            }

            static bool Roomy(PageFrame frame) =>
                frame.Size.Width - frame.Left - frame.Right >= 1 && frame.Size.Height - frame.Top - frame.Bottom >= 1 &&
                float.IsFinite(frame.Left + frame.Right + frame.Top + frame.Bottom);
        }

        /// <summary>
        /// Replaces the <c>var()</c> of a page rule's declarations; one with nothing to stand for is invalid,
        /// and is passed over as CSS passes over what it cannot read.
        /// </summary>
        private void Substitute(Dictionary<string, string> declarations)
        {
            List<(string Property, string? Value)>? changes = null;
            foreach (var (property, value) in declarations)
            {
                if (CssText.HasVariable(value))
                    (changes ??= []).Add((property, composer.Substitute(_rootComputed, property, value)));
            }

            foreach (var (property, value) in changes ?? [])
            {
                if (value == null)
                    declarations.Remove(property);
                else
                    declarations[property] = value;
            }
        }

        /// <summary>
        /// The size <c>size</c> gives the page: <c>auto</c>, one length for a square page, two for its width
        /// and height, or a named size, either of the last two turned to <c>landscape</c> or <c>portrait</c>.
        /// </summary>
        private PageSize? Size(string text, float fontSize)
        {
            var words = HtmlValues.SplitWords(text.Trim());
            if (words.Count is 0 or > 2)
                return null;

            PageSize? named = null;
            string? orientation = null;
            var lengths = new List<float>();
            foreach (var word in words)
            {
                var lower = word.ToLowerInvariant();
                if (lower is "landscape" or "portrait" && orientation == null)
                    orientation = lower;
                else if (NamedSizes.TryGetValue(word, out var found) && named == null && lengths.Count == 0)
                    named = found;
                else if (lower == "auto" && words.Count == 1)
                    return size;
                else if (!word.Contains('%', StringComparison.Ordinal) && HtmlValues.Length(word, fontSize) is { } length &&
                    length > 0 && float.IsFinite(length) && named == null && orientation == null)
                    lengths.Add(Math.Min(length, MaxPage));
                else
                    return null;
            }

            if (lengths.Count > 0)
                return orientation == null ? new PageSize(lengths[0], lengths.Count > 1 ? lengths[1] : lengths[0]) : null;

            var page = named ?? size;
            return orientation switch
            {
                "landscape" => page.Landscape(),
                "portrait" => page.Portrait(),
                _ => page,
            };
        }

        /// <summary>
        /// The margins of the page: those of the options or Chrome's where the rules say none, a share of the
        /// page's width for the sides and of its height for the top and the bottom.
        /// </summary>
        private Edges Margins(Dictionary<string, string> declarations, PageSize page, float fontSize)
        {
            var (left, top, right, bottom) = (margin.Left, margin.Top, margin.Right, margin.Bottom);
            if (declarations.TryGetValue("margin", out var shorthand))
            {
                var words = HtmlValues.SplitWords(shorthand.Trim());
                if (words.Count is >= 1 and <= 4)
                {
                    var (t, r, b, l) = words.Count switch
                    {
                        1 => (words[0], words[0], words[0], words[0]),
                        2 => (words[0], words[1], words[0], words[1]),
                        3 => (words[0], words[1], words[2], words[1]),
                        _ => (words[0], words[1], words[2], words[3]),
                    };

                    top = Length(t, page.Height) ?? top;
                    right = Length(r, page.Width) ?? right;
                    bottom = Length(b, page.Height) ?? bottom;
                    left = Length(l, page.Width) ?? left;
                }
            }

            top = Length(declarations.GetValueOrDefault("margin-top"), page.Height) ?? top;
            right = Length(declarations.GetValueOrDefault("margin-right"), page.Width) ?? right;
            bottom = Length(declarations.GetValueOrDefault("margin-bottom"), page.Height) ?? bottom;
            left = Length(declarations.GetValueOrDefault("margin-left"), page.Width) ?? left;
            return new Edges(left, top, right, bottom);

            float? Length(string? text, float basis) =>
                HtmlValues.Length(text, fontSize, basis) is { } length && float.IsFinite(length) ? Math.Clamp(length, -MaxPage, MaxPage) : null;
        }

        /// <summary>The value a page rule gives the page counter with <c>counter-reset</c>, <c>-set</c> or <c>-increment</c>.</summary>
        private static long? Counter(Dictionary<string, string> declarations, string property, long fallback)
        {
            if (!declarations.TryGetValue(property, out var text))
                return null;

            var words = HtmlValues.SplitWords(text.Trim());
            for (var i = 0; i < words.Count; i++)
            {
                if (words[i] != "page")
                    continue;

                if (i + 1 < words.Count && long.TryParse(words[i + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
                    return Math.Clamp(value, int.MinValue, int.MaxValue);

                // A number too large to read is clamped rather than dropped, as a browser clamps it.
                if (i + 1 < words.Count && words[i + 1].Length > 0 && words[i + 1].TrimStart('-', '+').All(char.IsAsciiDigit))
                    return words[i + 1].StartsWith('-') ? int.MinValue : int.MaxValue;

                return fallback;
            }

            return null;
        }

        /// <summary>What a page rule paints, of the properties <paramref name="include"/> picks.</summary>
        private BoxDecorationElement? Paint(Dictionary<string, string> declarations, HtmlStyle style, Func<string, bool> include, Edges border, Edges padding)
        {
            var picked = declarations.Where(pair => include(pair.Key)).ToDictionary(StringComparer.Ordinal);
            if (picked.Count == 0 || HtmlPaint.Box(picked, style, border, padding, composer.BackgroundSource) is not { } paint)
                return null;

            return new BoxDecorationElement(paint) { Child = new FillElement() };
        }

        // ---- margin boxes ----

        /// <summary>The margin boxes a page has, made the first time a page of its kind is drawn.</summary>
        public List<MarginBox> Boxes(PageStyle page)
        {
            if (page.Built is { } built)
                return built;

            built = [];
            var before = HtmlValues.EnterRoot(_root.FontSize);
            try
            {
                foreach (var name in BoxNames)
                {
                    if (page.Boxes.TryGetValue(name, out var declarations) && CssContent.Parse(declarations.GetValueOrDefault("content")) is { } parts)
                        built.Add(Box(name, declarations, parts, page.Style));
                }
            }
            finally
            {
                HtmlValues.LeaveRoot(before);
            }

            page.Built = built;
            return built;
        }

        private MarginBox Box(string name, Dictionary<string, string> declarations, List<CssContent.Part> parts, HtmlStyle page)
        {
            var style = Inherit(page, declarations);
            var box = composer.Box(declarations, style, MarginNode) with
            {
                Width = null, Height = null, MinWidth = null, MaxWidth = null, MinHeight = null, MaxHeight = null,
                Align = null, KeepTogether = false, Absolute = false, Positioned = false,
            };

            // The box is as large as its place in the margin; what it holds is set in it as its alignment says.
            var root = new Slot();
            var inner = Decorate(root, box).Extend().Assign(new AlignmentElement { Vertical = VerticalAlign(name, declarations) });

            var result = new MarginBox
            {
                Name = name,
                Root = root,
                InsetX = box.Margin.Left + box.Margin.Right + box.Border.Left + box.Border.Right + box.Padding.Left + box.Padding.Right,
                InsetY = box.Margin.Top + box.Margin.Bottom + box.Border.Top + box.Border.Bottom + box.Padding.Top + box.Padding.Bottom,
            };

            if (parts.FindIndex(part => part.Kind == CssContent.Kind.Element) is var running and >= 0)
            {
                result.Running = parts[running];
                result.Content = inner.Assign(new SwitchElement());
                return result;
            }

            var element = inner.Assign(new TextElement());
            var text = new TextDescriptor(element);
            _ = (style.Align ?? TextAlign(name)) switch
            {
                TextAlignment.Center => text.AlignCenter(),
                TextAlignment.Right => text.AlignRight(),
                TextAlignment.Justify => text.Justify(),
                _ => text.AlignLeft(),
            };

            var textStyle = style.ToTextStyle();
            text.Paragraph(textStyle, default, style.AlignLast, style.Ellipsis);
            text.Dynamic(context => Evaluate(parts, context)).Style(textStyle);
            result.Content = element;
            return result;
        }

        /// <summary>How a margin box aligns its text where it does not say: towards the page area, or centred.</summary>
        private static TextAlignment TextAlign(string name) => name switch
        {
            "top-left" or "bottom-left" or "top-right-corner" or "bottom-right-corner" => TextAlignment.Left,
            "top-right" or "bottom-right" or "top-left-corner" or "bottom-left-corner" => TextAlignment.Right,
            _ => TextAlignment.Center,
        };

        private static VerticalAlignment VerticalAlign(string name, Dictionary<string, string> declarations) =>
            declarations.GetValueOrDefault("vertical-align")?.Trim().ToLowerInvariant() switch
            {
                "top" or "baseline" or "text-top" => VerticalAlignment.Top,
                "middle" => VerticalAlignment.Middle,
                "bottom" or "text-bottom" => VerticalAlignment.Bottom,
                _ => name switch
                {
                    "left-top" or "right-top" => VerticalAlignment.Top,
                    "left-bottom" or "right-bottom" => VerticalAlignment.Bottom,
                    _ => VerticalAlignment.Middle,
                },
            };

        /// <summary>The text of a margin box on the page being drawn.</summary>
        private string Evaluate(List<CssContent.Part> parts, LayoutContext context)
        {
            var builder = new StringBuilder();
            foreach (var part in parts)
            {
                switch (part.Kind)
                {
                    case CssContent.Kind.Text:
                        builder.Append(part.Value);
                        break;

                    case CssContent.Kind.Page:
                        builder.Append(CssContent.Format(_counter, part.Argument));
                        break;

                    case CssContent.Kind.Pages:
                        context.TotalPagesRequested = true;
                        builder.Append(CssContent.Format(context.TotalPages, part.Argument));
                        break;

                    case CssContent.Kind.Counter:
                        builder.Append(CssContent.Format(0, part.Argument));
                        break;

                    case CssContent.Kind.String when Pick(_strings, part.Value, part.Argument, out var value):
                        builder.Append(value);
                        break;

                    default:
                        break;
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// What a named string or a running element stands for on the page being drawn. <c>first</c>, the
        /// default, is the first assignment on the page; <c>start</c> is that one only where it stands at the
        /// very top of the page; <c>last</c> is the last one on it; <c>first-except</c> is nothing on a page
        /// that has one. Where they find none, they are the last assignment of the pages before.
        /// </summary>
        private bool Pick<T>(Dictionary<string, List<Arrival<T>>> map, string name, string? keyword, out T? value)
        {
            value = default;
            if (!map.TryGetValue(name, out var list) || list.Count == 0)
                return false;

            var from = Before(list, Number);
            var to = Before(list, Number + 1);
            var any = to > from;
            var hasEntry = from > 0;

            switch (keyword)
            {
                case "last" when any:
                    value = list[to - 1].Value;
                    return true;
                case "start" when any && list[from].AtTop:
                case null or "first" when any:
                    value = list[from].Value;
                    return true;
                case "first-except" when any:
                    return false;
                default:
                    if (hasEntry)
                        value = list[from - 1].Value;

                    return hasEntry;
            }

            // The first place reached on a page at or after the one given.
            static int Before(List<Arrival<T>> list, int page)
            {
                int low = 0, high = list.Count;
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (list[middle].Page < page)
                        low = middle + 1;
                    else
                        high = middle;
                }

                return low;
            }
        }

        /// <summary>Draws the margin boxes of the page being laid out, each sized as CSS sizes them.</summary>
        public void DrawMargins(List<MarginBox> boxes, PageStyle page, LayoutContext context)
        {
            var byName = new Dictionary<string, MarginBox>(StringComparer.Ordinal);
            foreach (var box in boxes)
            {
                if (box.Content is SwitchElement running)
                {
                    running.Current = Pick(_runningAt, box.Running.Value, box.Running.Argument, out var occurrence) &&
                        _running.TryGetValue(box.Running.Value, out var list) ? list[occurrence] : null;
                }

                box.Root.Reset();
                byName[box.Name] = box;
            }

            var (width, height) = (page.Size.Width, page.Size.Height);
            var m = page.Margin;
            Corner("top-left-corner", 0, 0, m.Left, m.Top);
            Corner("top-right-corner", width - m.Right, 0, m.Right, m.Top);
            Corner("bottom-right-corner", width - m.Right, height - m.Bottom, m.Right, m.Bottom);
            Corner("bottom-left-corner", 0, height - m.Bottom, m.Left, m.Bottom);

            Side("top", across: true, m.Left, width - m.Left - m.Right, 0, m.Top);
            Side("bottom", across: true, m.Left, width - m.Left - m.Right, height - m.Bottom, m.Bottom);
            Side("left", across: false, m.Top, height - m.Top - m.Bottom, 0, m.Left);
            Side("right", across: false, m.Top, height - m.Top - m.Bottom, width - m.Right, m.Right);

            void Corner(string name, float x, float y, float w, float h)
            {
                if (byName.TryGetValue(name, out var box))
                    Draw(box, x, y, w, h);
            }

            // The three boxes of a side share its length: the one in the middle stays centred, and each takes
            // a share in proportion to how much it holds. Along the top and the bottom that is how wide what
            // it holds is unbroken — or, where that is more than there is room for, how far each can give
            // way before it breaks a word; along the sides, how tall it is at the width of the margin.
            void Side(string side, bool across, float start, float length, float offset, float thickness)
            {
                string[] names = across ? [side + "-left", side + "-center", side + "-right"] : [side + "-top", side + "-middle", side + "-bottom"];
                var a = byName.GetValueOrDefault(names[0]);
                var b = byName.GetValueOrDefault(names[1]);
                var c = byName.GetValueOrDefault(names[2]);
                if (a == null && b == null && c == null)
                    return;

                var (sizeA, sizeB, sizeC) = (Natural(a), Natural(b), Natural(c));
                float lengthA, lengthB, lengthC;
                if (b == null)
                {
                    lengthB = 0;
                    (lengthA, lengthC) = (a, c) switch
                    {
                        (null, _) => (0f, length),
                        (_, null) => (length, 0f),
                        _ => Share(length, sizeA, sizeC),
                    };
                }
                else if (a == null && c == null)
                {
                    (lengthA, lengthB, lengthC) = (0, length, 0);
                }
                else
                {
                    // The middle box shares the side with one twice as wide as the wider of its neighbours,
                    // which is what keeps it in the middle.
                    var sides = (2 * Math.Max(sizeA.Min, sizeC.Min), 2 * Math.Max(sizeA.Max, sizeC.Max));
                    (lengthB, _) = Share(length, sizeB, sides);
                    lengthA = lengthC = (length - lengthB) / 2;
                }

                Place(a, start, lengthA);
                Place(b, start + lengthA, lengthB);
                Place(c, start + length - lengthC, lengthC);

                (float Min, float Max) Natural(MarginBox? box)
                {
                    if (box == null)
                        return (0, 0);

                    if (across)
                    {
                        // Measured in the whole side rather than in endless room, which what fills whatever
                        // room it is given would take all of.
                        var room = Math.Max(0, length - box.InsetX);
                        var unbroken = box.Content.Measure(new Size(room, ContentWidth.Unbounded), context);
                        var widest = unbroken.HasContent ? unbroken.Width : 0;
                        var narrowest = Math.Min(widest, ContentWidth.Min(box.Content, context));

                        // Such content — a line that holds a picture is laid out as a flexible box, say — is as
                        // wide as what it holds, which is the width a browser shrinks such a box to.
                        if (unbroken.HasContent && widest >= room - 0.5f)
                            widest = Math.Min(widest, Math.Max(narrowest, ContentWidth.Max(box.Content, context)));

                        return (narrowest + box.InsetX, widest + box.InsetX);
                    }

                    var plan = box.Content.Measure(new Size(Math.Max(0, thickness - box.InsetX), ContentWidth.Unbounded), context);
                    var tall = (plan.HasContent ? plan.Height : 0) + box.InsetY;
                    return (tall, tall);
                }

                void Place(MarginBox? box, float from, float extent)
                {
                    if (box == null)
                        return;

                    if (across)
                        Draw(box, from, offset, extent, thickness);
                    else
                        Draw(box, offset, from, thickness, extent);
                }
            }

            // Two boxes share a length as CSS Paged Media has them share it: in proportion to how wide each is
            // unbroken where both fit so; else each gives way from that towards its narrowest in proportion to
            // how far it can; else, narrower than both can be, in proportion to their narrowest.
            static (float First, float Second) Share(float length, (float Min, float Max) first, (float Min, float Max) second)
            {
                var widest = first.Max + second.Max;
                if (widest <= length)
                    return widest > 0 ? (length * first.Max / widest, length * second.Max / widest) : (length / 2, length / 2);

                var narrowest = first.Min + second.Min;
                if (narrowest < length)
                {
                    var give = (length - narrowest) / (widest - narrowest);
                    return (first.Min + ((first.Max - first.Min) * give), second.Min + ((second.Max - second.Min) * give));
                }

                return narrowest > 0 ? (length * first.Min / narrowest, length * second.Min / narrowest) : (length / 2, length / 2);
            }

            void Draw(MarginBox box, float x, float y, float w, float h)
            {
                if (!(w > 0 && h > 0))
                    return;

                // What does not fit its box hangs out of it, as an overflowing box does in CSS.
                var needed = box.Content.Measure(new Size(Math.Max(0, w - box.InsetX), ContentWidth.Unbounded), context);
                var tall = Math.Max(h, (needed.HasContent ? needed.Height : 0) + box.InsetY);

                context.Canvas.Translate(x, y);
                box.Root.Draw(new Size(w, tall), context);
                context.Canvas.Translate(-x, -y);
            }
        }
    }

    /// <summary>A kind of page: its size, its margins, what is painted on it and the declarations of its margin boxes.</summary>
    internal sealed class PageStyle
    {
        public required PageSize Size { get; init; }

        /// <summary>The margins alone, which the margin boxes stand in.</summary>
        public required Edges Margin { get; init; }

        /// <summary>The size and the edges of the page area: the margins with the page's border and padding.</summary>
        public required PageFrame Frame { get; init; }

        /// <summary>The style of the page itself, which its margin boxes inherit.</summary>
        public required HtmlStyle Style { get; init; }

        public long? Reset { get; init; }

        public long Increment { get; init; } = 1;

        /// <summary>The background of the page, which covers it whole, margins and all.</summary>
        public Element? Background { get; init; }

        /// <summary>The border of the page, which stands around the page area and its padding, inside the margins.</summary>
        public Element? Border { get; init; }

        public required Dictionary<string, Dictionary<string, string>> Boxes { get; init; }

        public List<MarginBox>? Built { get; set; }
    }

    /// <summary>One margin box: what draws it, what it holds, and how much its own edges take.</summary>
    internal sealed class MarginBox
    {
        public required string Name { get; init; }

        public required Slot Root { get; init; }

        public Element Content { get; set; } = EmptyElement.Instance;

        public float InsetX { get; init; }

        public float InsetY { get; init; }

        /// <summary>The <c>element()</c> the box shows, where it shows one.</summary>
        public CssContent.Part Running { get; set; }
    }
}

/// <summary>A break to a new page that also says what the next page is to be.</summary>
internal sealed class PageTurnElement(PageTurn turn, HtmlComposer.Paged? pages) : Element
{
    private bool _done;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) =>
        _done ? SpacePlan.Empty : SpacePlan.Partial(0, 0);

    internal override void DrawCore(Size available, LayoutContext context)
    {
        _done = true;
        pages?.Turned(turn);
    }

    internal override void Reset() => _done = false;
}

/// <summary>Where an element running into the margins stood, which decides the pages that show it.</summary>
internal sealed class RunningMark(HtmlComposer.Paged pages, string name, int occurrence) : Element
{
    private bool _reached;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) =>
        _reached ? SpacePlan.Empty : SpacePlan.Full(0, 0);

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (_reached)
            return;

        _reached = true;
        pages.Reached(name, occurrence, context);
    }

    internal override void Reset() => _reached = false;
}

/// <summary>Where a block that sets named strings begins: the page it begins on is the page that has them.</summary>
internal sealed class StringMark(HtmlComposer.Paged pages, List<(string Name, string Value)> sets) : ContainerElement
{
    private bool _reached;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (!_reached && Child.Measure(available, context).HasContent)
        {
            _reached = true;
            pages.Reached(sets, context);
        }

        Child.Draw(available, context);
    }

    internal override void Reset()
    {
        _reached = false;
        base.Reset();
    }
}

/// <summary>
/// A block that may not be parted from the block after it: where nothing of the next would fit below it on
/// this page, it goes on to the next page with it.
/// </summary>
internal sealed class KeepWithNextElement(Element next) : ContainerElement
{
    /// <summary>How long a chain of blocks kept together is followed; a longer one is measured this far.</summary>
    private const int MaxChain = 32;

    [ThreadStatic]
    private static int t_depth;

    private bool _started;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context)
    {
        var mark = context.Floats?.Mark() ?? 0;
        var plan = Child.Measure(available, context);
        if (_started || context.RelaxKeepTogether || plan.Kind != SpacePlanKind.Full || t_depth >= MaxChain)
            return plan;

        t_depth++;
        try
        {
            var following = next.Measure(new Size(available.Width, Math.Max(0, available.Height - plan.Height)), context);
            if (!following.IsWrap)
                return plan;

            // The floats written in the block go to the next page with it.
            context.Floats?.Undo(mark);
            return SpacePlan.Wrap;
        }
        finally
        {
            t_depth--;
        }
    }

    internal override void DrawCore(Size available, LayoutContext context)
    {
        _started = true;
        Child.Draw(available, context);
    }

    internal override void Reset()
    {
        _started = false;
        base.Reset();
    }
}

/// <summary>Nothing, as large as the room it is given: what a page's background and border are drawn around.</summary>
internal sealed class FillElement : Element
{
    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => SpacePlan.Full(available.Width, available.Height);

    internal override void DrawCore(Size available, LayoutContext context)
    {
    }
}

/// <summary>Draws whichever element it is told to — the occurrence of a running element a page shows.</summary>
internal sealed class SwitchElement : Element
{
    public Element? Current { get; set; }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) =>
        Current?.Measure(available, context) ?? SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context) => Current?.Draw(available, context);

    internal override void Reset() => Current?.Reset();
}

/// <summary>
/// What a page rule paints behind the page: its background over the whole page, and its border inside the
/// margins; then, where the root of the document paints nothing that would cover them, the elements fixed to
/// the page beneath the content.
/// </summary>
internal sealed class PageBackdrop(HtmlComposer.Paged pages, float zoom) : Element
{
    private readonly FixedPlane _below = new(pages, zoom, below: true);

    private bool DrawsFixed => !pages.RootPaints && pages.AnyFixedBelow;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) =>
        pages.Current is { } page && (page.Background != null || page.Border != null || pages.Canvas != null || DrawsFixed) ? SpacePlan.Full(available.Width, available.Height) : SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (pages.Current is not { } page)
            return;

        if (page.Background is { } background)
        {
            background.Reset();
            background.Draw(new Size(page.Size.Width, page.Size.Height), context);
        }

        // The document's own background covers the page area, inside the margins, as Chrome prints it.
        if (pages.Canvas is { } canvas)
        {
            var f = page.Frame;
            canvas.Reset();
            context.Canvas.Translate(f.Left, f.Top);
            canvas.Draw(new Size(f.Size.Width - f.Left - f.Right, f.Size.Height - f.Top - f.Bottom), context);
            context.Canvas.Translate(-f.Left, -f.Top);
        }

        if (page.Border is { } border)
        {
            var m = page.Margin;
            border.Reset();
            context.Canvas.Translate(m.Left, m.Top);
            border.Draw(new Size(page.Size.Width - m.Left - m.Right, page.Size.Height - m.Top - m.Bottom), context);
            context.Canvas.Translate(-m.Left, -m.Top);
        }

        if (DrawsFixed)
            _below.Draw(available, context);
    }
}

/// <summary>
/// The elements fixed to the page beneath its content, drawn by the root of the document before what it
/// holds: over the root's own background, which CSS paints first of all, and under everything else.
/// </summary>
internal sealed class FixedUnderlay(HtmlComposer.Paged pages, float zoom) : Element
{
    private readonly FixedPlane _below = new(pages, zoom, below: true);

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (!pages.AnyFixedBelow)
            return;

        // Wherever the root stands on the page, what is fixed is placed against the page itself, and is part
        // of the page's furniture rather than of the text.
        var canvas = context.Canvas;
        var artifact = context.Artifact;
        canvas.PushTransform();
        canvas.SetTransform(canvas.PageTransform);
        context.Artifact = true;
        _below.Draw(available, context);
        context.Artifact = artifact;
        canvas.PopTransform();
    }
}

/// <summary>
/// The elements fixed to the page in one plane — beneath the content or over it — placed against the page
/// area, which is what a browser's viewport is in print. Drawn with the page's own coordinates.
/// </summary>
internal sealed class FixedPlane : Element
{
    private readonly HtmlComposer.Paged _pages;
    private readonly Slot _fixed = new();

    public FixedPlane(HtmlComposer.Paged pages, float zoom, bool below)
    {
        _pages = pages;

        // What is fixed to the page is part of the document, and is magnified with it.
        var layer = zoom != 1 ? _fixed.Scale(zoom) : _fixed;
        layer.Assign(new FixedLayer(pages.Fixed, below));
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (_pages.Current is not { } page || _pages.Fixed.Count == 0)
            return;

        var frame = page.Frame;
        var area = new Size(page.Size.Width - frame.Left - frame.Right, page.Size.Height - frame.Top - frame.Bottom);
        _fixed.Reset();
        context.Canvas.Translate(frame.Left, frame.Top);
        _fixed.Draw(area, context);
        context.Canvas.Translate(-frame.Left, -frame.Top);
    }
}

/// <summary>What is drawn on every page over its content: the margin boxes, and the elements fixed to the page.</summary>
internal sealed class PageFurniture : Element
{
    private readonly HtmlComposer.Paged _pages;
    private readonly FixedPlane _over;

    public PageFurniture(HtmlComposer.Paged pages, float zoom)
    {
        _pages = pages;
        _over = new FixedPlane(pages, zoom, below: false);
    }

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) =>
        _pages.Current is { } page && (_pages.Fixed.Count > 0 || _pages.Boxes(page).Count > 0)
            ? SpacePlan.Full(available.Width, available.Height)
            : SpacePlan.Empty;

    internal override void DrawCore(Size available, LayoutContext context)
    {
        if (_pages.Current is not { } page)
            return;

        if (_pages.Boxes(page) is { Count: > 0 } boxes)
            _pages.DrawMargins(boxes, page, context);

        _over.Draw(available, context);
    }
}

/// <summary>
/// The elements fixed to the page in one plane, each placed against the page area as its offsets say: those
/// with a z-index below zero, or the rest, in the order of their z-index and then as they were written.
/// </summary>
internal sealed class FixedLayer(List<AnchoredChild> children, bool below) : Element
{
    private AnchoredChild[]? _order;

    internal override SpacePlan MeasureCore(Size available, LayoutContext context) => SpacePlan.Full(available.Width, available.Height);

    internal override void DrawCore(Size available, LayoutContext context)
    {
        _order ??= AnchoredChild.InPaintOrder(children);
        foreach (var child in _order)
        {
            if (child.Layer < 0 == below)
                child.DrawAgainst(available, context);
        }
    }

    internal override void Reset()
    {
        foreach (var child in children)
            child.Reset();
    }
}
