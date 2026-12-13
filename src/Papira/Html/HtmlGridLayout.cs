using System.Globalization;
using Papira.Elements;
using Papira.Infrastructure;

namespace Papira.Html;

/// <summary>
/// The grid of CSS: the tracks a style sheet states for the rows and the columns, the areas it names, and
/// where each item asks to be placed — all read here and handed to a <see cref="GridElement"/>, which
/// sizes the tracks and places the items once it knows how much room it has.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>How many tracks one list may state, however its repeats are written.</summary>
    private const int MaxGridTracks = GridElement.MaxLine;

    private void Grid(IContainer container, HtmlNode node, HtmlStyle style, Dictionary<string, string> declarations, in HtmlBox box)
    {
        var groups = Cells(node);
        if (groups.Count == 0)
            return;

        var size = style.FontSize;
        var (rowGap, columnGap) = Gaps(declarations, size);
        var element = new GridElement
        {
            RowGap = rowGap,
            ColumnGap = columnGap,
            ShrinkWrap = declarations.GetValueOrDefault("display") == "inline-grid",
            RightToLeft = style.RightToLeft,
        };

        Template(element, declarations, size);

        var (alignItems, justifyItems) = Pair(declarations, "place-items", "align-items", "justify-items");
        element.AlignItems = SelfAlign(alignItems, horizontal: false) ?? GridAlign.Stretch;
        element.JustifyItems = SelfAlign(Sided(justifyItems, style.RightToLeft), horizontal: true) ?? GridAlign.Stretch;

        var (alignContent, justifyContent) = Pair(declarations, "place-content", "align-content", "justify-content");
        element.AlignContent = ContentAlign(alignContent);
        element.JustifyContent = ContentAlign(Sided(justifyContent, style.RightToLeft));

        // The rows share out the height the grid was given for what it holds, where it was given one.
        var inset = new CssLength(box.Padding.Top + box.Padding.Bottom + box.Border.Top + box.Border.Bottom);
        if (box.Height is { } height)
            element.Height = height - inset;

        if (box.MinHeight is { } least)
            element.MinHeight = least - inset;

        foreach (var group in groups)
        {
            if (group.Block is { } block)
            {
                Through(group, style, inner => GridCell(element, block, inner));
            }
            else
            {
                var item = new GridItem();
                element.Items.Add(item);
                Through(group, style, inner => Paragraph(item, group.Inline!, inner, heading: 0));
            }
        }

        container.Assign(element);
    }

    /// <summary>One item of a grid, with the lines it asks to be placed between and how it sits in its area.</summary>
    private void GridCell(GridElement element, HtmlNode node, HtmlStyle parent)
    {
        Push(node);
        try
        {
            var declarations = Declarations(node);
            var style = Inherit(parent, declarations, node);
            var box = Box(declarations, style, node);
            if (box.Hidden)
                return;

            // An item placed against its container is taken out of the grid altogether.
            if (box.Absolute && _anchors.Count > 0)
            {
                var anchored = Anchored(box, parent);
                _anchors[^1].Children.Add(anchored);
                Fill(anchored, node, style, box, declarations, root: true);
                return;
            }

            var item = new GridItem { Order = Order(declarations) };
            Placement(item, declarations);

            var (alignSelf, justifySelf) = Pair(declarations, "place-self", "align-self", "justify-self");
            item.AlignSelf = SelfAlign(alignSelf, horizontal: false);
            item.JustifySelf = SelfAlign(Sided(justifySelf, parent.RightToLeft), horizontal: true);

            // A margin told to take whatever room is left pushes the item to the other side of its area,
            // and two of them opposite one another centre it there. The right is where a grid that reads
            // right to left starts.
            var auto = HtmlValues.AutoMargins(declarations);
            if (auto.Left || auto.Right)
                item.JustifySelf = auto.Left && auto.Right ? GridAlign.Center : auto.Left != parent.RightToLeft ? GridAlign.End : GridAlign.Start;

            if (auto.Top || auto.Bottom)
                item.AlignSelf = auto.Top && auto.Bottom ? GridAlign.Center : auto.Top ? GridAlign.End : GridAlign.Start;

            element.Items.Add(item);
            if (box.Height == null && (item.AlignSelf ?? element.AlignItems) == GridAlign.Stretch)
                _stretched = node;

            // A table stretched across its area fills it.
            if (node.Tag == "table" && box.Width == null && (item.JustifySelf ?? element.JustifyItems) == GridAlign.Stretch)
                _filled = node;

            FillItem(item, node, style, box with { Align = null }, declarations);
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>The <c>order</c> an item is placed in, which a flexible box and a grid both read.</summary>
    private static int Order(Dictionary<string, string> declarations) =>
        int.TryParse(declarations.GetValueOrDefault("order"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var order)
            ? Math.Clamp(order, -1_000_000, 1_000_000)
            : 0;

    /// <summary>
    /// A shorthand that states two properties at once — <c>place-items: center start</c> — with what the
    /// longhands themselves say on top. A single value stands for both.
    /// </summary>
    private static (string? First, string? Second) Pair(Dictionary<string, string> declarations, string shorthand, string first, string second)
    {
        string? a = null, b = null;
        if (declarations.TryGetValue(shorthand, out var both))
        {
            var words = AlignmentWords(both);
            if (words.Count > 0)
            {
                a = words[0];
                b = words.Count > 1 ? words[1] : words[0];
            }
        }

        return (declarations.GetValueOrDefault(first) ?? a, declarations.GetValueOrDefault(second) ?? b);
    }

    /// <summary>
    /// Splits an alignment shorthand into its two values, keeping together the words that make one —
    /// "first baseline", "safe center".
    /// </summary>
    private static List<string> AlignmentWords(string text)
    {
        var words = new List<string>(2);
        string? prefix = null;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var lower = word.ToLowerInvariant();
            if (lower is "first" or "last" or "safe" or "unsafe" or "legacy")
            {
                prefix = prefix == null ? lower : prefix + " " + lower;
                continue;
            }

            words.Add(prefix == null ? lower : prefix + " " + lower);
            prefix = null;
        }

        return words;
    }

    /// <summary>How an item sits in its area, or null where it leaves that to the grid (<c>auto</c>).</summary>
    private static GridAlign? SelfAlign(string? value, bool horizontal)
    {
        if (value == null)
            return null;

        var words = value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word is not ("safe" or "unsafe" or "legacy")).ToArray();

        return words switch
        {
            ["normal"] or ["stretch"] => GridAlign.Stretch,
            ["start"] or ["self-start"] or ["flex-start"] => GridAlign.Start,
            ["end"] or ["self-end"] or ["flex-end"] => GridAlign.End,
            ["left"] when horizontal => GridAlign.Start,
            ["right"] when horizontal => GridAlign.End,
            ["center"] => GridAlign.Center,
            ["baseline"] or ["first", "baseline"] => GridAlign.Baseline,
            ["last", "baseline"] => GridAlign.End,
            _ => null,
        };
    }

    private static ContentDistribution ContentAlign(string? value)
    {
        if (value == null)
            return ContentDistribution.Normal;

        var words = value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word is not ("safe" or "unsafe")).ToArray();

        return words switch
        {
            ["start"] or ["flex-start"] or ["left"] => ContentDistribution.Start,
            ["end"] or ["flex-end"] or ["right"] => ContentDistribution.End,
            ["center"] => ContentDistribution.Center,
            ["space-between"] => ContentDistribution.SpaceBetween,
            ["space-around"] => ContentDistribution.SpaceAround,
            ["space-evenly"] => ContentDistribution.SpaceEvenly,
            ["stretch"] => ContentDistribution.Stretch,
            _ => ContentDistribution.Normal,
        };
    }

    // ---- the template ----

    /// <summary>
    /// What the grid states about its tracks: the shorthands <c>grid</c> and <c>grid-template</c> first,
    /// then the properties they stand for, each of which overrides what a shorthand said of it.
    /// </summary>
    private static void Template(GridElement element, Dictionary<string, string> declarations, float fontSize)
    {
        if (declarations.TryGetValue("grid", out var grid))
            GridShorthand(element, grid, fontSize);

        if (declarations.TryGetValue("grid-template", out var template))
            TemplateShorthand(element, template, fontSize);

        if (declarations.TryGetValue("grid-template-areas", out var areas))
            Areas(element, areas);

        if (declarations.TryGetValue("grid-template-columns", out var columns) && TrackList(columns, fontSize) is { } columnList)
            element.Columns = columnList;

        if (declarations.TryGetValue("grid-template-rows", out var rows) && TrackList(rows, fontSize) is { } rowList)
            element.Rows = rowList;

        if (declarations.TryGetValue("grid-auto-columns", out var autoColumns) && AutoTracks(autoColumns, fontSize) is { } autoColumnList)
            element.AutoColumns = autoColumnList;

        if (declarations.TryGetValue("grid-auto-rows", out var autoRows) && AutoTracks(autoRows, fontSize) is { } autoRowList)
            element.AutoRows = autoRowList;

        if (declarations.TryGetValue("grid-auto-flow", out var flow))
            AutoFlow(element, flow);
    }

    private static void AutoFlow(GridElement element, string value)
    {
        var words = value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Any(word => word is not ("row" or "column" or "dense")))
            return;

        element.ColumnFlow = words.Contains("column");
        element.Dense = words.Contains("dense");
    }

    /// <summary>
    /// <c>grid</c>: a whole template, or the tracks along one axis with the items filling the other —
    /// "auto-flow 40px / 1fr 1fr" fills rows of 40 pixels across two columns.
    /// </summary>
    private static void GridShorthand(GridElement element, string value, float fontSize)
    {
        var slash = TopLevelSlash(value);
        if (slash < 0 || !value.Contains("auto-flow", StringComparison.OrdinalIgnoreCase))
        {
            TemplateShorthand(element, value, fontSize);
            return;
        }

        var (rows, columns) = (value[..slash].Trim(), value[(slash + 1)..].Trim());
        var rowsFlow = rows.Contains("auto-flow", StringComparison.OrdinalIgnoreCase);
        var flowSide = rowsFlow ? rows : columns;
        var other = rowsFlow ? columns : rows;

        var words = flowSide.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        var dense = words.RemoveAll(word => word.Equals("dense", StringComparison.OrdinalIgnoreCase)) > 0;
        words.RemoveAll(word => word.Equals("auto-flow", StringComparison.OrdinalIgnoreCase));
        var auto = words.Count > 0 ? AutoTracks(string.Join(' ', words), fontSize) : null;
        if (TrackList(other, fontSize) is not { } stated)
            return;

        element.ColumnFlow = !rowsFlow;
        element.Dense = dense;
        if (rowsFlow)
        {
            element.Columns = stated;
            element.Rows = [];
            element.AutoRows = auto ?? [GridTrack.Auto];
        }
        else
        {
            element.Rows = stated;
            element.Columns = [];
            element.AutoColumns = auto ?? [GridTrack.Auto];
        }
    }

    /// <summary>
    /// <c>grid-template</c>: the rows and the columns either side of a slash, or the areas written out as
    /// strings, each row's size after its string, with the columns after the slash.
    /// </summary>
    private static void TemplateShorthand(GridElement element, string value, float fontSize)
    {
        value = value.Trim();
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            element.Rows = [];
            element.Columns = [];
            element.Areas = null;
            element.AreaRows = element.AreaColumns = 0;
            return;
        }

        var slash = TopLevelSlash(value);
        var rowsText = slash < 0 ? value : value[..slash];
        var columnsText = slash < 0 ? null : value[(slash + 1)..];

        if (!rowsText.Contains('"', StringComparison.Ordinal) && !rowsText.Contains('\'', StringComparison.Ordinal))
        {
            if (slash < 0)
                return;

            if (TrackList(rowsText, fontSize) is { } rows && TrackList(columnsText, fontSize) is { } columns)
                (element.Rows, element.Columns) = (rows, columns);

            return;
        }

        // The rows are the strings of the areas, each with the size written after it.
        var entries = new List<GridTemplateEntry>();
        var strings = new List<string>();
        var expectSize = false;
        foreach (var token in GridTokens(rowsText))
        {
            if (token[0] is '"' or '\'')
            {
                if (expectSize)
                    entries.Add(new GridTemplateEntry(null, GridTrack.Auto, null));

                strings.Add(token[1..^1]);
                expectSize = true;
                continue;
            }

            if (token[0] == '[')
            {
                if (expectSize && entries.Count > 0 && entries[^1].Names != null)
                    return;

                entries.Add(new GridTemplateEntry(LineNames(token), null, null));
                continue;
            }

            if (!expectSize || TrackSize(token, fontSize) is not { } track)
                return;

            entries.Add(new GridTemplateEntry(null, track, null));
            expectSize = false;
        }

        if (expectSize)
            entries.Add(new GridTemplateEntry(null, GridTrack.Auto, null));

        // Line names written after a string stand before its size in the list; put each track after the
        // names that came before its string.
        var ordered = new List<GridTemplateEntry>();
        List<GridTemplateEntry> pending = [];
        foreach (var entry in entries)
        {
            if (entry.Track == null)
            {
                pending.Add(entry);
                continue;
            }

            ordered.AddRange(pending);
            pending.Clear();
            ordered.Add(entry);
        }

        ordered.AddRange(pending);

        if (!AreaMap(strings, out var areas, out var areaRows, out var areaColumns))
            return;

        var columnList = columnsText == null ? [] : TrackList(columnsText, fontSize, allowAutoRepeat: false);
        if (columnList == null)
            return;

        element.Rows = [.. ordered];
        element.Columns = columnList;
        (element.Areas, element.AreaRows, element.AreaColumns) = (areas, areaRows, areaColumns);
    }

    private static int TopLevelSlash(string value)
    {
        var depth = 0;
        var quote = '\0';
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';

                continue;
            }

            switch (c)
            {
                case '"' or '\'':
                    quote = c;
                    break;
                case '(' or '[':
                    depth++;
                    break;
                case ')' or ']' when depth > 0:
                    depth--;
                    break;
                case '/' when depth == 0:
                    return i;
                default:
                    break;
            }
        }

        return -1;
    }

    /// <summary><c>grid-template-areas</c>: rows of names, each name standing for one cell, "." for a cell of no area.</summary>
    private static void Areas(GridElement element, string value)
    {
        if (value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            element.Areas = null;
            element.AreaRows = element.AreaColumns = 0;
            return;
        }

        var strings = new List<string>();
        foreach (var token in GridTokens(value))
        {
            // Anything but strings makes the whole value one CSS ignores.
            if (token[0] is not ('"' or '\''))
                return;

            strings.Add(token[1..^1]);
        }

        if (AreaMap(strings, out var areas, out var rows, out var columns))
            (element.Areas, element.AreaRows, element.AreaColumns) = (areas, rows, columns);
    }

    /// <summary>
    /// Reads the strings of named areas into the rectangles they cover. Every row must have as many cells
    /// as the first, and every name must cover a rectangle; otherwise CSS ignores the declaration.
    /// </summary>
    private static bool AreaMap(List<string> strings, out Dictionary<string, (int Row, int Column, int RowEnd, int ColumnEnd)>? areas, out int rows, out int columns)
    {
        areas = null;
        (rows, columns) = (0, 0);
        if (strings.Count == 0 || strings.Count > MaxGridTracks)
            return false;

        var cells = new List<string?[]>();
        foreach (var text in strings)
        {
            var row = new List<string?>();
            var i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    i++;
                    continue;
                }

                var start = i;
                if (text[i] == '.')
                {
                    while (i < text.Length && text[i] == '.')
                        i++;

                    row.Add(null);
                    continue;
                }

                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '.')
                    i++;

                row.Add(text[start..i]);
                if (row.Count > MaxGridTracks)
                    return false;
            }

            if (row.Count == 0 || (cells.Count > 0 && row.Count != cells[0].Length))
                return false;

            cells.Add([.. row]);
        }

        var found = new Dictionary<string, (int Row, int Column, int RowEnd, int ColumnEnd)>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var r = 0; r < cells.Count; r++)
        {
            for (var c = 0; c < cells[r].Length; c++)
            {
                if (cells[r][c] is not { } name)
                    continue;

                counts[name] = counts.GetValueOrDefault(name) + 1;
                found[name] = found.TryGetValue(name, out var area)
                    ? (Math.Min(area.Row, r), Math.Min(area.Column, c), Math.Max(area.RowEnd, r + 1), Math.Max(area.ColumnEnd, c + 1))
                    : (r, c, r + 1, c + 1);
            }
        }

        foreach (var (name, area) in found)
        {
            if ((area.RowEnd - area.Row) * (area.ColumnEnd - area.Column) != counts[name])
                return false;
        }

        areas = found;
        (rows, columns) = (cells.Count, cells[0].Length);
        return true;
    }

    /// <summary>
    /// A list of tracks: sizes, line names in brackets, <c>repeat()</c> a number of times or as often as
    /// the room allows. Null where CSS would not read the value; <c>none</c> is no tracks at all.
    /// </summary>
    private static GridTemplateEntry[]? TrackList(string? text, float fontSize, bool allowAutoRepeat = true)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        text = text.Trim();
        if (text.Equals("none", StringComparison.OrdinalIgnoreCase) || text.StartsWith("subgrid", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("masonry", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var entries = new List<GridTemplateEntry>();
        var tracks = 0;
        var autoRepeat = false;
        foreach (var token in GridTokens(text))
        {
            if (token[0] == '[')
            {
                entries.Add(new GridTemplateEntry(LineNames(token), null, null));
                continue;
            }

            if (token.StartsWith("repeat(", StringComparison.OrdinalIgnoreCase) && token.EndsWith(')'))
            {
                var inner = token[7..^1];
                var comma = inner.IndexOf(',', StringComparison.Ordinal);
                if (comma < 0)
                    return null;

                var countText = inner[..comma].Trim().ToLowerInvariant();
                var list = RepeatedTracks(inner[(comma + 1)..], fontSize);
                if (list == null || !list.Exists(entry => entry.Track != null))
                    return null;

                if (countText is "auto-fill" or "auto-fit")
                {
                    // Only one list may repeat itself to fill the room, and not where the shorthand forbids it.
                    if (!allowAutoRepeat || autoRepeat)
                        return null;

                    autoRepeat = true;
                    entries.Add(new GridTemplateEntry(null, null, [.. list], countText == "auto-fit"));
                    continue;
                }

                if (!int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var times) || times < 1)
                    return null;

                var perRepeat = list.Count(entry => entry.Track != null);
                for (var i = 0; i < times && tracks < MaxGridTracks; i++)
                {
                    entries.AddRange(list);
                    tracks += perRepeat;
                }

                continue;
            }

            if (TrackSize(token, fontSize) is not { } track)
                return null;

            if (tracks < MaxGridTracks)
            {
                entries.Add(new GridTemplateEntry(null, track, null));
                tracks++;
            }
        }

        return [.. entries];
    }

    /// <summary>What a <c>repeat()</c> repeats: sizes and line names, but no repeat of its own.</summary>
    private static List<GridTemplateEntry>? RepeatedTracks(string text, float fontSize)
    {
        var list = new List<GridTemplateEntry>();
        foreach (var token in GridTokens(text))
        {
            if (token[0] == '[')
            {
                list.Add(new GridTemplateEntry(LineNames(token), null, null));
                continue;
            }

            if (TrackSize(token, fontSize) is not { } track)
                return null;

            list.Add(new GridTemplateEntry(null, track, null));
            if (list.Count > MaxGridTracks)
                return null;
        }

        return list;
    }

    /// <summary><c>grid-auto-rows</c> and <c>grid-auto-columns</c>: sizes, taken in turn by the tracks the template does not state.</summary>
    private static GridTrack[]? AutoTracks(string text, float fontSize)
    {
        var tracks = new List<GridTrack>();
        foreach (var token in GridTokens(text))
        {
            if (TrackSize(token, fontSize) is not { } track)
                return null;

            if (tracks.Count < MaxGridTracks)
                tracks.Add(track);
        }

        return tracks.Count > 0 ? [.. tracks] : null;
    }

    private static string[] LineNames(string token) =>
        token.Trim('[', ']').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>One track: a size, <c>minmax()</c> of two, or <c>fit-content()</c>.</summary>
    private static GridTrack? TrackSize(string token, float fontSize)
    {
        if (token.StartsWith("minmax(", StringComparison.OrdinalIgnoreCase) && token.EndsWith(')'))
        {
            var inner = token[7..^1];
            var comma = TopLevelComma(inner);
            if (comma < 0)
                return null;

            var min = Breadth(inner[..comma].Trim(), fontSize);
            var max = Breadth(inner[(comma + 1)..].Trim(), fontSize);

            // A share of what is left cannot be the least a track is.
            if (min is not { } low || max is not { } high || low.Kind == GridSizeKind.Flex)
                return null;

            return new GridTrack(low, high);
        }

        if (token.StartsWith("fit-content(", StringComparison.OrdinalIgnoreCase) && token.EndsWith(')'))
        {
            var limit = HtmlValues.Measure(token[12..^1], fontSize);
            if (limit is not { } length || length.Points < 0 || length.Percent < 0)
                return null;

            return new GridTrack(GridSize.Auto, new GridSize(GridSizeKind.FitContent, length));
        }

        if (Breadth(token, fontSize) is not { } size)
            return null;

        // A share of what is left is at least as large as what its content needs.
        return size.Kind == GridSizeKind.Flex ? new GridTrack(GridSize.Auto, size) : new GridTrack(size, size);
    }

    private static int TopLevelComma(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(')
                depth++;
            else if (text[i] == ')' && depth > 0)
                depth--;
            else if (text[i] == ',' && depth == 0)
                return i;
        }

        return -1;
    }

    /// <summary>A size on its own: a length, a percentage, a share of what is left, or a keyword for the content.</summary>
    private static GridSize? Breadth(string text, float fontSize)
    {
        var lower = text.Trim().ToLowerInvariant();
        switch (lower)
        {
            case "auto":
                return GridSize.Auto;
            case "min-content":
                return new GridSize(GridSizeKind.MinContent);
            case "max-content":
                return new GridSize(GridSizeKind.MaxContent);
            default:
                break;
        }

        if (lower.EndsWith("fr", StringComparison.Ordinal))
        {
            return float.TryParse(lower[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var share) && share >= 0 && float.IsFinite(share)
                ? new GridSize(GridSizeKind.Flex, default, share)
                : null;
        }

        if (HtmlValues.Measure(lower, fontSize) is not { } length || length.Points < 0 || length.Percent < 0 ||
            !float.IsFinite(length.Points) || !float.IsFinite(length.Percent))
        {
            return null;
        }

        return new GridSize(GridSizeKind.Fixed, length);
    }

    /// <summary>Splits a value of the grid on the spaces outside brackets and strings, keeping "[a b]" and "repeat(…)" whole.</summary>
    private static List<string> GridTokens(string text)
    {
        var tokens = new List<string>();
        var depth = 0;
        var quote = '\0';
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var c = i < text.Length ? text[i] : ' ';
            if (quote != '\0')
            {
                if (c == quote || i == text.Length)
                {
                    quote = '\0';
                    if (i < text.Length)
                    {
                        tokens.Add(text[start..(i + 1)]);
                        start = -1;
                    }
                }

                continue;
            }

            if (c is '"' or '\'' && depth == 0)
            {
                if (start >= 0)
                    tokens.Add(text[start..i]);

                quote = c;
                start = i;
                continue;
            }

            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']' && depth > 0)
                depth--;

            if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (start >= 0)
                    tokens.Add(text[start..i]);

                start = -1;
                continue;
            }

            if (start < 0)
                start = i;
        }

        return tokens;
    }

    // ---- where an item goes ----

    /// <summary>
    /// The lines an item asks to start and end at: <c>grid-area</c>, then <c>grid-row</c> and
    /// <c>grid-column</c>, then the four properties they stand for, each overriding what came before.
    /// </summary>
    private static void Placement(GridItem item, Dictionary<string, string> declarations)
    {
        if (declarations.TryGetValue("grid-area", out var area))
        {
            var parts = area.Split('/');
            var lines = parts.Select(part => Line(part)).ToArray();
            if (lines.Length > 0)
            {
                // A value left out is the name of the one opposite where that is a name, and nothing otherwise.
                item.RowStart = lines[0];
                item.ColumnStart = lines.Length > 1 ? lines[1] : NameOf(lines[0]);
                item.RowEnd = lines.Length > 2 ? lines[2] : NameOf(lines[0]);
                item.ColumnEnd = lines.Length > 3 ? lines[3] : NameOf(item.ColumnStart);
            }
        }

        if (declarations.TryGetValue("grid-row", out var row))
            (item.RowStart, item.RowEnd) = Lines(row);

        if (declarations.TryGetValue("grid-column", out var column))
            (item.ColumnStart, item.ColumnEnd) = Lines(column);

        if (declarations.TryGetValue("grid-row-start", out var rowStart))
            item.RowStart = Line(rowStart);
        if (declarations.TryGetValue("grid-row-end", out var rowEnd))
            item.RowEnd = Line(rowEnd);
        if (declarations.TryGetValue("grid-column-start", out var columnStart))
            item.ColumnStart = Line(columnStart);
        if (declarations.TryGetValue("grid-column-end", out var columnEnd))
            item.ColumnEnd = Line(columnEnd);

        static (GridLine, GridLine) Lines(string value)
        {
            var slash = value.IndexOf('/', StringComparison.Ordinal);
            if (slash >= 0)
                return (Line(value[..slash]), Line(value[(slash + 1)..]));

            var start = Line(value);
            return (start, NameOf(start));
        }

        static GridLine NameOf(GridLine line) =>
            line is { Number: 0, Name: { } name, Span: false } ? new GridLine(0, name, false) : default;
    }

    /// <summary>
    /// One line: <c>auto</c>, a number counted from the start (or from the end where it is negative),
    /// a name, the n-th line of a name, or <c>span</c> with a count, a name or both.
    /// </summary>
    private static GridLine Line(string value)
    {
        var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 3)
            return default;

        var span = false;
        int? number = null;
        string? name = null;
        foreach (var word in words)
        {
            if (word.Equals("span", StringComparison.OrdinalIgnoreCase))
            {
                if (span)
                    return default;

                span = true;
                continue;
            }

            if (int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
            {
                if (number != null)
                    return default;

                number = parsed;
                continue;
            }

            // A count that overflows an integer is still a count, only a very large one.
            if (word.Length > 0 && word.TrimStart('-', '+').All(char.IsAsciiDigit) && word.TrimStart('-', '+').Length > 0)
            {
                if (number != null)
                    return default;

                number = word.StartsWith('-') ? -GridElement.MaxLine : GridElement.MaxLine;
                continue;
            }

            if (word.Equals("auto", StringComparison.OrdinalIgnoreCase) || name != null)
                return default;

            name = word;
        }

        if (span)
        {
            // A span covers at least one track, and never a negative number of them.
            if (number is <= 0)
                return default;

            return new GridLine(Math.Clamp(number ?? 1, 1, GridElement.MaxLine), name, true);
        }

        if (number == 0)
            return default;

        if (number is { } line)
            return new GridLine(Math.Clamp(line, -GridElement.MaxLine, GridElement.MaxLine), name, false);

        return name != null ? new GridLine(0, name, false) : default;
    }
}
