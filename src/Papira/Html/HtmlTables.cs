using System.Globalization;
using Papira.Elements;
using Papira.Infrastructure;
using Papira.Rendering;
using Papira.Svg;

namespace Papira.Html;

/// <summary>
/// Tables of markup, laid out as a browser lays them out: the header and the footer, the caption, the
/// columns and their groups, the spacing between cells or the borders they share, and where the content
/// of each cell stands in its row.
/// </summary>
internal sealed partial class HtmlComposer
{
    /// <summary>A row of the table, with the section it sits in so that style rules can name both.</summary>
    private readonly record struct Row(HtmlNode? Section, HtmlNode Node);

    /// <summary>The width of a border a browser draws when it is told nothing: <c>medium</c>, three pixels.</summary>
    private const float MediumBorder = 2.25f;

    /// <summary>
    /// The box a table is drawn in by what stands around it: its margins and its size. Its border, padding and
    /// background belong to the table itself, which draws them around its rows and not around its caption,
    /// and a height is the least the table is, not a box that cuts off its rows.
    /// </summary>
    private static HtmlBox TableFrame(HtmlNode node, in HtmlBox box, Dictionary<string, string> declarations, float fontSize)
    {
        var frame = box with
        {
            Border = default,
            Padding = default,
            Background = null,

            // The table paints its own colour and borders around its rows; what else the box paints — a
            // shadow, an outline, pictures — still falls around the whole of it.
            Paint = box.Paint is { } paint
                ? paint with { BackgroundColor = null, Left = default, Top = default, Right = default, Bottom = default, Padding = default }
                : null,
            Height = null,
            MinHeight = box.Height ?? box.MinHeight,
        };

        if (frame.Width == null && HtmlValues.Measure(node.Attribute("width"), fontSize) is { } width)
            frame = frame with { Width = width };

        // A table is as wide as its columns, so margins that take what is left over centre it, whether it was
        // told a width or not; so does the align attribute of older markup.
        var align = node.Attribute("align")?.Trim().ToLowerInvariant();
        if (frame.Align == null && AutoAlign(declarations, frame.Margin) is ({ } side, var margin))
            frame = frame with { Align = side, Margin = margin };
        else if (frame.Align == null && align == "center")
            frame = frame with { Align = HorizontalAlignment.Center, Margin = frame.Margin with { Left = 0, Right = 0 } };
        else if (frame.Align == null && align == "right")
            frame = frame with { Align = HorizontalAlignment.Right };

        return frame;
    }

    private void Table(IContainer container, HtmlNode node, HtmlStyle style, in HtmlBox box, Dictionary<string, string> declarations)
    {
        var header = new List<Row>();
        var body = new List<Row>();
        var footer = new List<Row>();
        CollectRows(node, header, body, footer, out var caption);

        // Rows of header cells at the top of a table are its header, whether they sit in a <thead> or not.
        var declared = header.Count > 0;
        while (!declared && body.Count > 1 && body[0].Node.Children.Any(IsCell) &&
            body[0].Node.Children.All(cell => cell.Tag != "td"))
        {
            header.Add(body[0]);
            body.RemoveAt(0);
        }

        // Counting the columns settles the style of every cell, which laying the cells out reads again.
        var cellStyles = new Dictionary<HtmlNode, Dictionary<string, string>>();
        var columns = Math.Max(1, Math.Max(GridColumns(header, cellStyles), Math.Max(GridColumns(body, cellStyles), GridColumns(footer, cellStyles))));
        var fontSize = style.FontSize;
        var color = style.Color ?? Colors.Black;

        var collapse = declarations.GetValueOrDefault("border-collapse")?.Trim().Equals("collapse", StringComparison.OrdinalIgnoreCase) == true;
        var (spacingX, spacingY) = Spacing(declarations, node, fontSize);

        // A border="1" of older markup draws a raised border around the table and a sunk one around every
        // cell, where no style sheet says otherwise.
        var attribute = node.Attribute("border") is { } text
            ? text.Trim().Length == 0 ? 0.75f : HtmlValues.Length(text, fontSize) ?? 0
            : (float?)null;

        var border = HasBorder(declarations) || attribute is not { } outline
            ? Sides(declarations, fontSize, color)
            : Uniform(Snap(outline), TableBorderStyle.Outset, color);

        var table = new TableElement
        {
            Css = true,
            Collapse = collapse,
            FixedLayout = declarations.GetValueOrDefault("table-layout")?.Trim().Equals("fixed", StringComparison.OrdinalIgnoreCase) == true,
            HorizontalSpacing = spacingX,
            VerticalSpacing = spacingY,
            RightToLeft = style.RightToLeft,
            Border = border,
            Background = box.Background,
            BackgroundAlpha = BackgroundAlpha(box),

            // A table told how wide it is fills that width; one told nothing is as wide as its columns need.
            Stretch = declarations.ContainsKey("width") || node.Attribute("width") != null || _filled == node,
        };

        // The padding of the table stands between its border and its cells, which share their borders
        // with it instead where borders collapse.
        if (!collapse)
            (table.PaddingLeft, table.PaddingTop, table.PaddingRight, table.PaddingBottom) = (box.Padding.Left, box.Padding.Top, box.Padding.Right, box.Padding.Bottom);

        Columns(table, node, columns, style);

        var settings = new TableSettings(
            HtmlValues.Length(node.Attribute("cellpadding"), fontSize),
            attribute > 0,
            declarations.GetValueOrDefault("empty-cells"));

        Rows(table.HeaderCells, table.HeaderRows, header, columns, style, settings, cellStyles);
        Rows(table.Cells, table.BodyRows, body, columns, style, settings, cellStyles);
        Rows(table.FooterCells, table.FooterRows, footer, columns, style, settings, cellStyles);

        if (caption != null)
            Caption(table, caption, style, declarations);

        container.Assign(table);
    }

    /// <summary>What the table says that each of its cells needs to know.</summary>
    private readonly record struct TableSettings(float? CellPadding, bool Outlined, string? EmptyCells);

    /// <summary>
    /// Sorts the rows of the table into its header, its body and its footer, as their tags or a display that
    /// names a part of a table say. The first header and the first footer of a table are its header and its
    /// footer; any further one is a group of the body, as a browser treats it.
    /// </summary>
    private void CollectRows(HtmlNode node, List<Row> header, List<Row> body, List<Row> footer, out HtmlNode? caption)
    {
        caption = null;
        bool headed = false, footed = false;
        foreach (var child in node.Children)
        {
            if (child.IsText)
                continue;

            var declared = Display(child);
            if (declared == "none" || child.Attributes?.ContainsKey("hidden") == true)
                continue;

            var section = declared != null && declared.StartsWith("table-", StringComparison.Ordinal)
                ? declared
                : child.Tag switch
                {
                    "thead" => "table-header-group",
                    "tbody" => "table-row-group",
                    "tfoot" => "table-footer-group",
                    "tr" => "table-row",
                    "caption" => "table-caption",
                    _ => null,
                };

            switch (section)
            {
                case "table-row":
                    body.Add(new Row(null, child));
                    break;
                case "table-header-group" when !headed:
                    headed = true;
                    header.AddRange(Rows(child));
                    break;
                case "table-footer-group" when !footed:
                    footed = true;
                    footer.AddRange(Rows(child));
                    break;
                case "table-header-group" or "table-row-group" or "table-footer-group":
                    body.AddRange(Rows(child));
                    break;
                case "table-caption":
                    caption ??= child;
                    break;
                default:
                    break;
            }
        }

        IEnumerable<Row> Rows(HtmlNode section) =>
            section.Children.Where(row => row.Tag == "tr" && Display(row) != "none" && row.Attributes?.ContainsKey("hidden") != true)
                .Select(row => new Row(section, row));
    }

    /// <summary>
    /// How many columns the rows need: a cell goes to the first place no span from above has taken, so a
    /// row under cells that reach down through it can need more columns than it has cells, as a browser
    /// lays it out. The declarations of each cell are kept in <paramref name="cellStyles"/>.
    /// </summary>
    private int GridColumns(List<Row> rows, Dictionary<HtmlNode, Dictionary<string, string>> cellStyles)
    {
        var occupied = new List<int>();
        var columns = 0;
        for (var r = 0; r < rows.Count; r++)
        {
            // A span ends with the group of rows it began in.
            if (r > 0 && rows[r - 1].Section != rows[r].Section)
                occupied.Clear();

            var column = 0;
            foreach (var cell in rows[r].Node.Children)
            {
                if (!IsCell(cell))
                    continue;

                var declarations = Declarations(cell);
                cellStyles[cell] = declarations;
                if (declarations.GetValueOrDefault("display") == "none")
                    continue;

                while (column < occupied.Count && occupied[column] > r)
                    column++;

                var span = Math.Min(Number(cell.Attribute("colspan"), MaxColumnSpan), MaxColumns - column);
                if (span <= 0)
                    break;

                var rowSpan = cell.Attribute("rowspan")?.Trim() == "0" ? rows.Count : Number(cell.Attribute("rowspan"), MaxRowSpan);
                for (var c = column; c < column + span; c++)
                {
                    if (c == occupied.Count)
                        occupied.Add(0);

                    occupied[c] = r + rowSpan;
                }

                column += span;
                columns = Math.Max(columns, column);
            }
        }

        return columns;
    }

    private static bool IsCell(HtmlNode node) => node.Tag is "td" or "th";

    /// <summary>
    /// A span a cell asks for, held within what HTML allows: 1000 columns and 65534 rows. A span of two
    /// billion rows used to run the process out of memory, and one of two billion columns overflowed.
    /// </summary>
    private static int Number(string? text, int largest) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, 1, largest) : 1;

    private const int MaxColumnSpan = 1000;

    private const int MaxRowSpan = 65534;

    /// <summary>
    /// The most columns a table has; cells past them are dropped. No page shows a fraction of this many,
    /// and every row fills the columns it leaves empty, so without a limit a few cells that span a thousand
    /// columns each made every short row below them cost megabytes.
    /// </summary>
    private const int MaxColumns = 8192;

    /// <summary><c>border-spacing</c>, or the <c>cellspacing</c> of older markup; two pixels where neither is given.</summary>
    private static (float X, float Y) Spacing(Dictionary<string, string> declarations, HtmlNode node, float fontSize)
    {
        if (declarations.TryGetValue("border-spacing", out var text))
        {
            var parts = Tokens(text);
            var x = parts.Count > 0 ? HtmlValues.Length(parts[0], fontSize) : null;
            var y = parts.Count > 1 ? HtmlValues.Length(parts[1], fontSize) : x;
            if (x is { } horizontal && y is { } vertical && horizontal >= 0 && vertical >= 0)
                return (horizontal, vertical);
        }

        if (HtmlValues.Length(node.Attribute("cellspacing"), fontSize) is { } spacing && spacing >= 0)
            return (spacing, spacing);

        return (1.5f, 1.5f);
    }

    /// <summary>
    /// The columns of the table, from its &lt;col&gt; and &lt;colgroup&gt; elements: the width each asks for,
    /// and the backgrounds and borders they give the cells in them.
    /// </summary>
    private void Columns(TableElement table, HtmlNode node, int columns, HtmlStyle style)
    {
        var bands = new List<(string? Width, TableBand Band)>();
        foreach (var child in node.Children)
        {
            if (child.Tag == "col")
            {
                Column(child, null, null);
                continue;
            }

            if (child.Tag != "colgroup" || Display(child) == "none")
                continue;

            Push(child);
            try
            {
                var declarations = Declarations(child);
                var groupStyle = Inherit(style, declarations, child);
                var groupBox = Box(declarations, groupStyle, child);
                var group = new TableBand
                {
                    Border = Sides(declarations, groupStyle.FontSize, groupStyle.Color ?? Colors.Black),
                    Background = groupBox.Background,
                    BackgroundAlpha = BackgroundAlpha(groupBox),
                };

                var first = bands.Count;
                var cols = child.Children.Where(col => col.Tag == "col").ToList();
                if (cols.Count == 0)
                {
                    // A group without columns of its own stands for as many columns as its span says.
                    var width = declarations.GetValueOrDefault("width") ?? child.Attribute("width");
                    for (var i = Number(child.Attribute("span"), MaxColumnSpan); i > 0 && bands.Count < columns; i--)
                        bands.Add((width, Grouped(new TableBand(), group)));
                }

                foreach (var col in cols)
                    Column(col, group, groupStyle);

                if (bands.Count > first)
                {
                    bands[first].Band.GroupStart = true;
                    bands[^1].Band.GroupEnd = true;
                }
            }
            finally
            {
                Pop();
            }

            if (bands.Count >= columns)
                break;
        }

        for (var i = 0; i < columns; i++)
        {
            var (width, band) = i < bands.Count ? bands[i] : (null, new TableBand());
            table.ColumnBands.Add(band);

            var length = HtmlValues.Measure(width, style.FontSize);
            if (length is { IsAbsolute: true, Points: > 0 } fixedWidth)
                table.Columns.Add(new TableColumn(TableColumnKind.Constant, fixedWidth.Points));
            else if (length is { Points: 0, Percent: > 0 } share)
                table.Columns.Add(new TableColumn(TableColumnKind.Percent, share.Percent));
            else
                table.Columns.Add(new TableColumn(TableColumnKind.Content, 0));
        }

        void Column(HtmlNode col, TableBand? group, HtmlStyle? groupStyle)
        {
            Push(col);
            try
            {
                var declarations = Declarations(col);
                var colStyle = Inherit(groupStyle ?? style, declarations, col);
                var width = declarations.GetValueOrDefault("width") ?? col.Attribute("width");
                var colBox = Box(declarations, colStyle, col);
                for (var i = Number(col.Attribute("span"), MaxColumnSpan); i > 0 && bands.Count < columns; i--)
                {
                    var band = new TableBand
                    {
                        Border = Sides(declarations, colStyle.FontSize, colStyle.Color ?? Colors.Black),
                        Background = colBox.Background,
                        BackgroundAlpha = BackgroundAlpha(colBox),
                        Paint = BandPaint(colBox.Paint),
                    };

                    bands.Add((width, group != null ? Grouped(band, group) : band));
                }
            }
            finally
            {
                Pop();
            }
        }

        static TableBand Grouped(TableBand band, TableBand group)
        {
            band.GroupBorder = group.Border;
            band.GroupBackground = group.Background;
            band.GroupBackgroundAlpha = group.BackgroundAlpha;
            return band;
        }
    }

    /// <summary>
    /// Writes the cells of the rows in the order the table expects them, filling the places a short row
    /// leaves empty so that the columns still line up, and says what each row and its group look like.
    /// </summary>
    private void Rows(
        List<TableCell> cells, List<TableBand> bands, List<Row> rows, int columns, HtmlStyle style, in TableSettings settings,
        Dictionary<HtmlNode, Dictionary<string, string>> cellStyles)
    {
        var group = default(RowGroup);
        var occupied = new int[columns];
        var groupEnd = 0;

        for (var r = 0; r < rows.Count; r++)
        {
            var (section, node) = rows[r];
            var groupStart = r == 0 || rows[r - 1].Section != section;
            if (groupStart)
            {
                // A span ends with the group of rows it began in.
                groupEnd = r;
                while (groupEnd + 1 < rows.Count && rows[groupEnd + 1].Section == section)
                    groupEnd++;
            }

            // A group of rows and a row pass on what they say to their cells, as any element passes on what
            // it says about the text; where the content stands in the row is passed on as well, which is
            // what a browser's own style sheet says of every part of a table. What the group says is the
            // same for each of its rows, so it is read once, at the first of them.
            if (section != null)
                Push(section);

            if (groupStart)
            {
                group = section == null
                    ? new RowGroup(Empty, style, CellAlignment.Middle, default, null, 1, null)
                    : Group(section, style);
            }

            Push(node);
            try
            {
                var groupStyle = group.Style;
                var declarations = Declarations(node);
                var rowStyle = Inherit(groupStyle, declarations, node);
                var rowBox = Box(declarations, rowStyle, node);

                var rowAlign = Alignment(declarations, node) ?? group.Align;

                var band = new TableBand
                {
                    Border = Sides(declarations, rowStyle.FontSize, rowStyle.Color ?? Colors.Black),
                    Background = rowBox.Background,
                    BackgroundAlpha = BackgroundAlpha(rowBox),
                    Paint = BandPaint(rowBox.Paint),
                    GroupStart = groupStart,
                    GroupEnd = r == groupEnd,
                    Height = Math.Max(0, HtmlValues.Length(declarations.GetValueOrDefault("height") ?? node.Attribute("height"), rowStyle.FontSize) ?? 0),
                    KeepTogether = rowBox.KeepTogether,
                };

                if (section != null)
                {
                    band.GroupBorder = group.Border;
                    band.GroupBackground = group.Background;
                    band.GroupBackgroundAlpha = group.BackgroundAlpha;

                    // The pictures behind a group are read for each of its rows, as each row was always given
                    // its own; there are none behind most groups.
                    band.GroupPaint = group.Paint != null ? BandPaint(Box(group.Declarations, groupStyle, section).Paint) : null;
                }

                bands.Add(band);

                var column = 0;
                foreach (var child in node.Children)
                {
                    if (!IsCell(child))
                        continue;

                    // The style of the cell is settled once, for whether it is displayed and for the cell itself.
                    var cellDeclarations = cellStyles.TryGetValue(child, out var settled) ? settled : Declarations(child);
                    if (cellDeclarations.GetValueOrDefault("display") == "none")
                        continue;

                    while (column < columns && occupied[column] > r)
                        column++;

                    if (column >= columns)
                        break;

                    var columnSpan = Math.Min(Number(child.Attribute("colspan"), MaxColumnSpan), columns - column);

                    // A span of none reaches to the end of the group, as HTML says.
                    var rowSpan = child.Attribute("rowspan")?.Trim() == "0"
                        ? groupEnd - r + 1
                        : Math.Min(Number(child.Attribute("rowspan"), MaxRowSpan), groupEnd - r + 1);

                    var cell = new TableCell { ColumnSpan = columnSpan, RowSpan = rowSpan };
                    Cell(cell, child, cellDeclarations, rowStyle, rowAlign, settings);
                    cells.Add(cell);

                    for (var c = column; c < column + columnSpan; c++)
                        occupied[c] = r + rowSpan;

                    column += columnSpan;
                }

                // The places left over in this row, which the table would otherwise fill with the next row.
                // No cell stands there, so nothing is drawn there either, as a browser leaves them.
                // A run of such places is a single filler, however many columns it takes.
                while (column < columns)
                {
                    if (occupied[column] > r)
                    {
                        column++;
                        continue;
                    }

                    var start = column;
                    for (; column < columns && occupied[column] <= r; column++)
                        occupied[column] = r + 1;

                    cells.Add(new TableCell { Missing = true, ColumnSpan = column - start });
                }
            }
            finally
            {
                Pop();
                if (section != null)
                    Pop();
            }
        }
    }

    private static readonly Dictionary<string, string> Empty = new(StringComparer.Ordinal);

    /// <summary>
    /// What a group of rows says to each of its rows: its declarations, the style it passes on, where it
    /// stands the content of its cells, its border and background, and the pictures behind it, if any.
    /// </summary>
    private readonly record struct RowGroup(
        Dictionary<string, string> Declarations, HtmlStyle Style, CellAlignment Align, TableBorders Border, Color? Background, float BackgroundAlpha, BoxPaint? Paint);

    private RowGroup Group(HtmlNode section, HtmlStyle style)
    {
        var declarations = Declarations(section);
        var groupStyle = Inherit(style, declarations, section);
        var box = Box(declarations, groupStyle, section);
        return new RowGroup(
            declarations,
            groupStyle,
            Alignment(declarations, section) ?? CellAlignment.Middle,
            Sides(declarations, groupStyle.FontSize, groupStyle.Color ?? Colors.Black),
            box.Background,
            BackgroundAlpha(box),
            BandPaint(box.Paint));
    }

    /// <summary>
    /// How much of the background colour of a part of a table shows: a colour such as <c>rgba(0,0,0,.05)</c>
    /// tints what lies behind it, as the stripes of a striped table do, rather than covering it.
    /// </summary>
    private static float BackgroundAlpha(in HtmlBox box) => box.Paint?.BackgroundAlpha ?? 1;

    /// <summary>
    /// The pictures and gradients of a row, a group or a column, which a browser lays out over the whole of
    /// it; null where it has none. Its colour, borders and shadows are painted as they always were.
    /// </summary>
    private static BoxPaint? BandPaint(BoxPaint? paint) =>
        paint is { Layers.Length: > 0 }
            ? paint with { Left = default, Top = default, Right = default, Bottom = default, Radii = default, Shadows = [], InsetShadows = [], Outline = default }
            : null;

    private void Cell(TableCell cell, HtmlNode node, Dictionary<string, string> declarations, HtmlStyle parent, CellAlignment rowAlign, in TableSettings settings)
    {
        Push(node);
        try
        {
            var style = Inherit(parent, declarations, node);
            var box = Box(declarations, style, node);
            var color = style.Color ?? Colors.Black;

            cell.Header = node.Tag == "th";
            cell.Alignment = Alignment(declarations, node) ?? rowAlign;
            cell.Background = box.Background;
            cell.BackgroundAlpha = BackgroundAlpha(box);
            cell.Paint = box.Paint is { } paint && (paint.Layers.Length > 0 || paint.Radii.Any || paint.Shadows.Length > 0 || paint.InsetShadows.Length > 0)
                ? paint
                : null;
            cell.Border = settings.Outlined && !HasBorder(declarations)
                ? Uniform(0.75f, TableBorderStyle.Inset, color)
                : Sides(declarations, style.FontSize, color);

            // A cell is padded by a pixel on every side unless the table or a style sheet says otherwise.
            var fallback = settings.CellPadding ?? 0.75f;
            var padding = declarations.ContainsKey("padding")
                ? box.Padding
                : new Edges(
                    Padding("padding-left", box.Padding.Left),
                    Padding("padding-top", box.Padding.Top),
                    Padding("padding-right", box.Padding.Right),
                    Padding("padding-bottom", box.Padding.Bottom));

            cell.PaddingWidth = padding.Left + padding.Right;
            cell.PaddingHeight = padding.Top + padding.Bottom;
            cell.BorderBox = declarations.GetValueOrDefault("box-sizing") == "border-box";
            cell.Width = HtmlValues.Measure(declarations.GetValueOrDefault("width") ?? node.Attribute("width"), style.FontSize);
            cell.Height = Math.Max(0, HtmlValues.Length(declarations.GetValueOrDefault("height") ?? node.Attribute("height"), style.FontSize) ?? 0);

            var emptyCells = declarations.GetValueOrDefault("empty-cells") ?? settings.EmptyCells;
            cell.HideWhenEmpty = emptyCells?.Trim().Equals("hide", StringComparison.OrdinalIgnoreCase) == true &&
                !node.Children.Exists(child => !child.IsText || !child.Text.AsSpan().Trim().IsEmpty);

            var container = ((IContainer)cell)
                .Padding(padding.Left, padding.Top, padding.Right, padding.Bottom)
                .PadAtTheEnds();

            container = box.Align switch
            {
                HorizontalAlignment.Center when style.Align == null => container.AlignCenter(),
                HorizontalAlignment.Right when style.Align == null => container.AlignRight(),
                _ => container,
            };

            // A cell lays out what it holds in a formatting context of its own, which holds its floats.
            var area = OpenArea(ref container);
            var itemStart = _itemStart;
            _itemStart = _placed;
            try
            {
                Blocks(container, node, style);
            }
            finally
            {
                _itemStart = itemStart;
                CloseArea(area);
            }

            float Padding(string property, float value) =>
                declarations.ContainsKey(property) ? value : fallback;
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>The caption of the table: a block of its own, centred unless it says otherwise, above or below the table.</summary>
    private void Caption(TableElement table, HtmlNode node, HtmlStyle parent, Dictionary<string, string> tableDeclarations)
    {
        Push(node);
        try
        {
            var declarations = Declarations(node);
            var style = Inherit(parent, declarations, node);
            if (!declarations.ContainsKey("text-align"))
                style.Align = TextAlignment.Center;

            var box = Box(declarations, style, node);
            var slot = new Slot();
            Fill(slot, node, style, box, declarations, root: true);

            var side = declarations.GetValueOrDefault("caption-side") ?? tableDeclarations.GetValueOrDefault("caption-side");
            table.Caption = slot;
            table.CaptionBelow = side?.Trim().Equals("bottom", StringComparison.OrdinalIgnoreCase) == true;
        }
        finally
        {
            Pop();
        }
    }

    /// <summary>
    /// Where the content of a cell stands in its row, from <c>vertical-align</c> or the <c>valign</c> of older
    /// markup. A cell told to line up on its text is drawn at the top of its row: that is what Chrome prints,
    /// which lines up no two cells on their text, whatever sizes their text is in or however they are padded.
    /// </summary>
    private static CellAlignment? Alignment(Dictionary<string, string> declarations, HtmlNode? node)
    {
        var text = declarations.GetValueOrDefault("vertical-align") ?? node?.Attribute("valign");
        if (string.IsNullOrWhiteSpace(text))
            return null;

        return text.Trim().ToLowerInvariant() switch
        {
            "top" => CellAlignment.Top,
            "middle" or "center" => CellAlignment.Middle,
            "bottom" => CellAlignment.Bottom,
            "inherit" or "initial" or "unset" => null,
            _ => CellAlignment.Top,
        };
    }

    // ---- borders ----

    private static bool HasBorder(Dictionary<string, string> declarations)
    {
        foreach (var property in declarations.Keys)
        {
            if (property.StartsWith("border", StringComparison.Ordinal) &&
                property is not ("border-collapse" or "border-spacing" or "border-radius") &&
                !property.EndsWith("-radius", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static TableBorders Uniform(float width, TableBorderStyle style, Color color)
    {
        var side = new TableBorder(width, style, color);
        return new TableBorders(side, side, side, side);
    }

    private static readonly string[] SideNames = ["left", "top", "right", "bottom"];

    /// <summary>
    /// The four sides of a border as CSS states them: a width, a style and a colour each, from the shorthand,
    /// the shorthand of each side and the properties of each. A border is only drawn where it has a style,
    /// and is as wide as <c>medium</c> and the colour of the text where nothing says otherwise.
    /// </summary>
    private static TableBorders Sides(Dictionary<string, string> declarations, float fontSize, Color current)
    {
        // Nothing declared, nothing drawn: every side is as it is when nothing is said of it.
        if (declarations.Count == 0)
            return Uniform(MediumBorder, TableBorderStyle.None, current);

        Span<float> widths = [MediumBorder, MediumBorder, MediumBorder, MediumBorder];
        Span<TableBorderStyle> styles = [TableBorderStyle.None, TableBorderStyle.None, TableBorderStyle.None, TableBorderStyle.None];
        Span<Color> colors = [current, current, current, current];
        Span<float> alphas = [1, 1, 1, 1];

        if (declarations.TryGetValue("border", out var all))
        {
            for (var side = 0; side < 4; side++)
                Shorthand(all, side, widths, styles, colors, alphas);
        }

        for (var side = 0; side < 4; side++)
        {
            if (declarations.TryGetValue(BorderSides[side], out var text))
                Shorthand(text, side, widths, styles, colors, alphas);
        }

        if (declarations.TryGetValue("border-width", out var widthText))
        {
            var parts = Four(widthText);
            for (var side = 0; side < 4 && parts != null; side++)
                widths[side] = BorderWidth(parts[side], fontSize) ?? widths[side];
        }

        if (declarations.TryGetValue("border-style", out var styleText))
        {
            var parts = Four(styleText);
            for (var side = 0; side < 4 && parts != null; side++)
                styles[side] = BorderStyle(parts[side]) ?? styles[side];
        }

        if (declarations.TryGetValue("border-color", out var colorText))
        {
            var parts = Four(colorText);
            for (var side = 0; side < 4 && parts != null; side++)
            {
                if (BorderColor(parts[side], current) is { } color)
                    (colors[side], alphas[side]) = color;
            }
        }

        for (var side = 0; side < 4; side++)
        {
            if (declarations.TryGetValue(BorderSideWidths[side], out var width))
                widths[side] = BorderWidth(width, fontSize) ?? widths[side];
            if (declarations.TryGetValue(BorderSideStyles[side], out var style))
                styles[side] = BorderStyle(style) ?? styles[side];
            if (declarations.TryGetValue(BorderSideColors[side], out var sideColor) && BorderColor(sideColor, current) is { } color)
                (colors[side], alphas[side]) = color;
        }

        return new TableBorders(
            new TableBorder(widths[0], styles[0], colors[0], alphas[0]),
            new TableBorder(widths[1], styles[1], colors[1], alphas[1]),
            new TableBorder(widths[2], styles[2], colors[2], alphas[2]),
            new TableBorder(widths[3], styles[3], colors[3], alphas[3]));

        // A shorthand sets all three of a side, the ones it leaves out to what they are when nothing is said.
        void Shorthand(string text, int side, Span<float> widths, Span<TableBorderStyle> styles, Span<Color> colors, Span<float> alphas)
        {
            widths[side] = MediumBorder;
            styles[side] = TableBorderStyle.None;
            colors[side] = current;
            alphas[side] = 1;
            foreach (var part in Tokens(text))
            {
                if (BorderStyle(part) is { } style)
                    styles[side] = style;
                else if (BorderWidth(part, fontSize) is { } width)
                    widths[side] = width;
                else if (BorderColor(part, current) is { } color)
                    (colors[side], alphas[side]) = color;
            }
        }
    }

    private static TableBorderStyle? BorderStyle(string text) => text.Trim().ToLowerInvariant() switch
    {
        "none" => TableBorderStyle.None,
        "hidden" => TableBorderStyle.Hidden,
        "dotted" => TableBorderStyle.Dotted,
        "dashed" => TableBorderStyle.Dashed,
        "solid" => TableBorderStyle.Solid,
        "double" => TableBorderStyle.Double,
        "groove" => TableBorderStyle.Groove,
        "ridge" => TableBorderStyle.Ridge,
        "inset" => TableBorderStyle.Inset,
        "outset" => TableBorderStyle.Outset,
        _ => null,
    };

    private static float? BorderWidth(string text, float fontSize)
    {
        var width = text.Trim().ToLowerInvariant() switch
        {
            "thin" => 0.75f,
            "medium" => MediumBorder,
            "thick" => 3.75f,
            _ => text.Length > 0 && (char.IsAsciiDigit(text[0]) || text[0] == '.') ? HtmlValues.Length(text, fontSize) : null,
        };

        return width is { } value && value >= 0 && float.IsFinite(value) ? Snap(value) : null;
    }

    /// <summary>
    /// A border width as a browser draws it: in whole pixels, rounded down, and at least one pixel where it
    /// is any width at all.
    /// </summary>
    private static float Snap(float points)
    {
        var pixels = points / 0.75f;
        return pixels <= 0 ? 0 : pixels < 1 ? 0.75f : MathF.Floor(pixels + 0.001f) * 0.75f;
    }

    /// <summary>A border colour and how much of it shows; <c>transparent</c> and <c>rgba()</c> say so.</summary>
    private static (Color Color, float Alpha)? BorderColor(string text, Color current) =>
        text.Trim().Equals("currentcolor", StringComparison.OrdinalIgnoreCase) ? (current, 1)
        : SvgValues.TryColor(text, out var color, out var alpha) ? (color, Math.Clamp(alpha, 0, 1))
        : null;

    /// <summary>The one to four values of a property of the four sides, each side given its own as CSS spreads them.</summary>
    private static string[]? Four(string text)
    {
        var parts = Tokens(text);
        return parts.Count switch
        {
            1 => [parts[0], parts[0], parts[0], parts[0]],
            2 => [parts[1], parts[0], parts[1], parts[0]],
            3 => [parts[1], parts[0], parts[1], parts[2]],
            >= 4 => [parts[3], parts[0], parts[1], parts[2]],
            _ => null,
        };
    }

    /// <summary>The words of a value, where a colour such as <c>rgb(0, 0, 0)</c> is one word.</summary>
    private static List<string> Tokens(string text)
    {
        var tokens = new List<string>();
        var depth = 0;
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var end = i == text.Length;
            var ch = end ? ' ' : text[i];
            if (ch == '(')
                depth++;
            else if (ch == ')')
                depth = Math.Max(0, depth - 1);

            if (char.IsWhiteSpace(ch) && (depth == 0 || end))
            {
                if (start >= 0)
                    tokens.Add(text[start..i]);
                start = -1;
            }
            else if (start < 0)
            {
                start = i;
            }
        }

        return tokens;
    }
}
