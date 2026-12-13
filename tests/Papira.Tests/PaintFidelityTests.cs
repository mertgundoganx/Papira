using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// What a page of markup paints, as Chrome paints it: colours that let what is behind them show through in
/// the parts of a table, borders that draw nothing along the sides that have none, boxes stacked in the
/// order of their z-index, drawings sized by their width and height attributes, and circles whose dashes
/// start where SVG starts them. Each page was printed by Chrome with a 40 point page margin beside Papira;
/// the numbers asserted are where both put the paint, in PDF points from the bottom of the page.
/// </summary>
public class PaintFidelityTests
{
    private const string Head =
        "<!DOCTYPE html><html><head><style>@page { size: A4; margin: 40pt } body { font-family: Lato; font-size: 14px; margin: 0 } p { margin: 0 }";

    private static PdfInspector Document(string style, string body) =>
        Inspect(Papira.Document.FromHtml($"{Head}{style}</style></head><body>{body}</body></html>")
            .WithMetadata(new DocumentMetadata { CreationDate = CreationDate })
            .GeneratePdf());

    private static string Page(PdfInspector pdf) => pdf.PageContents()[0];

    /// <summary>Where the run of text that holds <paramref name="text"/> starts on the first page: its left edge and its baseline.</summary>
    private static (float X, float Y) Place(PdfInspector pdf, string text)
    {
        var run = pdf.TextRuns().Find(r => r.Page == 0 && r.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(run.Text != null, $"'{text}' was not drawn.");
        return (run.X, run.Y);
    }

    /// <summary>
    /// Every filled shape of a page, as the box its points span and the colour it is filled with. A shape is
    /// what one path that ends in a fill holds, made of rectangles, lines and curves.
    /// </summary>
    private static List<(float Left, float Bottom, float Right, float Top, string Color)> Fills(string page)
    {
        var fills = new List<(float, float, float, float, string)>();
        var color = string.Empty;
        var points = new List<(float X, float Y)>();
        var numbers = new List<float>();
        foreach (Match token in Regex.Matches(page, @"-?\d+(\.\d+)?|[A-Za-z*]+"))
        {
            var word = token.Value;
            if (float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                numbers.Add(number);
                continue;
            }

            switch (word)
            {
                case "rg":
                    color = string.Join(' ', numbers.Select(n => n.ToString(CultureInfo.InvariantCulture)));
                    break;
                case "m" or "l" when numbers.Count >= 2:
                    points.Add((numbers[^2], numbers[^1]));
                    break;
                case "c" when numbers.Count >= 6:
                    for (var i = numbers.Count - 6; i < numbers.Count; i += 2)
                        points.Add((numbers[i], numbers[i + 1]));
                    break;
                case "re" when numbers.Count >= 4:
                    var (x, y, w, h) = (numbers[^4], numbers[^3], numbers[^2], numbers[^1]);
                    points.Add((x, y));
                    points.Add((x + w, y + h));
                    break;
                case "f" or "f*" when points.Count > 0:
                    fills.Add((points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y), color));
                    points.Clear();
                    break;
                case "S" or "n" or "W" or "W*" or "Q" or "BT":
                    points.Clear();
                    break;
                default:
                    break;
            }

            numbers.Clear();
        }

        return fills;
    }

    private static void Near(float expected, float actual, float tolerance = 0.1f) =>
        Assert.InRange(actual, expected - tolerance, expected + tolerance);

    private static string SvgData(string markup) =>
        "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(markup));

    // ---- colours that let what is behind them show through ----

    [Fact]
    public void A_striped_cell_tints_its_row_rather_than_covering_it()
    {
        // Bootstrap's striped table: a cell five percent black over white, its text still to be read.
        var pdf = Document(
            "table { border-collapse: collapse; width: 300px } td { padding: 4px } .s td { background-color: rgba(0,0,0,.05) }",
            "<table><tr class='s'><td>Striped</td></tr></table>");
        var page = Page(pdf);

        // Chrome fills the cell, 300 by 25 pixels, in black at an opacity of 0.05.
        var cell = Assert.Single(Fills(page));
        Assert.Equal("0 0 0", cell.Color);
        Near(39.75f, cell.Left);
        Near(225f, cell.Right - cell.Left);
        Near(18.75f, cell.Top - cell.Bottom);
        Assert.Matches(@"q /GS\d+ gs\s+0 0 0 rg\s+[\d. ]+ re f\s+Q", page);
        Assert.Contains("/ca 0.05", pdf.Raw, StringComparison.Ordinal);
        Near(42.75f, Place(pdf, "Striped").X);
    }

    [Fact]
    public void The_translucent_colours_of_rows_groups_columns_and_tables_let_the_page_show_through()
    {
        var pdf = Document(
            "table { border-collapse: collapse; width: 300px } td { padding: 4px } col.c { background: rgba(0,128,0,.3) } " +
            "thead { background: rgba(255,0,0,.2) } tr.r { background: rgba(0,0,255,.4) } table.t { background: rgba(0,0,0,.1) }",
            "<table class='t'><colgroup><col class='c'><col></colgroup><thead><tr><td>Head</td><td>x</td></tr></thead>" +
            "<tbody><tr class='r'><td>Row</td><td>y</td></tr></tbody></table>");

        // None of them is painted solid: each colour is drawn at the opacity it was given — the table once,
        // and the column, the group and the row in each of their cells.
        foreach (var opacity in (string[])["0.3", "0.2", "0.4", "0.1"])
            Assert.Contains($"/ca {opacity}", pdf.Raw, StringComparison.Ordinal);

        var page = Page(pdf);
        Assert.Equal(7, Fills(page).Count);
        Assert.Equal(7, Regex.Count(page, @"q /GS\d+ gs"));
    }

    [Fact]
    public void A_transparent_cell_border_takes_its_room_and_paints_nothing()
    {
        var pdf = Document(
            "table { border-collapse: collapse; width: 300px } td { padding: 4px; border: 2px solid transparent }",
            "<table><tr><td>Clear</td><td>X</td></tr></table>");

        // Chrome: the text stands inside the 2 pixel border, and the border is not drawn in the colour of the text.
        Near(44.25f, Place(pdf, "Clear").X);
        Near(787.17f, Place(pdf, "Clear").Y);
        Near(198.02f, Place(pdf, "X").X);
        Assert.Empty(Fills(Page(pdf)));
    }

    [Fact]
    public void A_translucent_cell_border_is_drawn_at_its_opacity()
    {
        var pdf = Document(
            "table { border-collapse: collapse; width: 300px } td { padding: 4px; border: 2px solid rgba(255,0,0,.4) }",
            "<table><tr><td>Faint</td><td>Y</td></tr></table>");

        Assert.Contains("/ca 0.4", pdf.Raw, StringComparison.Ordinal);
        Assert.All(Fills(Page(pdf)), fill => Assert.Equal("1 0 0", fill.Color));
        Near(44.25f, Place(pdf, "Faint").X);
        Near(787.17f, Place(pdf, "Faint").Y);
    }

    // ---- borders on some sides ----

    [Fact]
    public void A_border_on_one_side_draws_nothing_along_the_others()
    {
        // Two sides that share an edge leave a hairline in a reader that smooths its edges; Chrome's border
        // is the one stripe, 200 by 2 pixels, and so is this one.
        var page = Page(Document("div { width: 200px; height: 40px } .top { border-top: 2px solid #111827 }", "<div class='top'></div>"));

        var stripe = Assert.Single(Fills(page));
        Near(39.75f, stripe.Left);
        Near(189.75f, stripe.Right);
        Near(800.67f, stripe.Bottom);
        Near(802.17f, stripe.Top);
        Assert.DoesNotContain(" re ", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Borders_on_two_sides_are_one_shape_that_turns_the_corner()
    {
        // Chrome: a left border 3 points wide and 33 tall, and a top one 153 long, meeting at the corner.
        var page = Page(Document("div { width: 200px; height: 40px } .corner { border-left: 4px solid #080; border-top: 4px solid #080 }", "<div class='corner'></div>"));

        var shape = Assert.Single(Fills(page));
        Near(39.75f, shape.Left);
        Near(192.75f, shape.Right);
        Near(802.17f, shape.Top);
        Near(33f, shape.Top - shape.Bottom);

        // Six corners, an L: nothing runs down the right side or along the bottom.
        Assert.Matches(@"39\.75 \d+\.\d+ m 39\.75 \d+\.\d+ l 192\.75 \d+\.\d+ l 192\.75 \d+\.\d+ l 42\.75 \d+\.\d+ l 42\.75 \d+\.\d+ l h f", page);
    }

    [Fact]
    public void A_top_border_with_rounded_corners_bends_into_them_and_stops()
    {
        // Chrome clips the top border to the 10 pixel corners: below them, down the sides, nothing is drawn.
        var page = Page(Document("div { width: 200px; height: 40px } .round { border-top: 4px solid #333; border-radius: 10px }", "<div class='round'></div>"));

        var shape = Assert.Single(Fills(page));
        Near(150f, shape.Right - shape.Left);
        Near(7.5f, shape.Top - shape.Bottom);
        Near(802.17f, shape.Top);
    }

    [Fact]
    public void Top_and_bottom_borders_of_their_own_colours_leave_the_sides_bare()
    {
        var page = Page(Document("div { width: 200px; height: 40px } .two { border-top: 3px solid #f00; border-bottom: 2px solid #00f }", "<div class='two'></div>"));

        var fills = Fills(page);
        Assert.Equal(2, fills.Count);

        // Chrome: a red stripe 2.25 points tall and a blue one 1.5 tall, 30 points apart, each 150 long.
        var red = Assert.Single(fills, fill => fill.Color == "1 0 0");
        var blue = Assert.Single(fills, fill => fill.Color == "0 0 1");
        Near(2.25f, red.Top - red.Bottom);
        Near(1.5f, blue.Top - blue.Bottom);
        Near(150f, red.Right - red.Left);
        Near(150f, blue.Right - blue.Left);
        Near(30f, red.Bottom - blue.Top);
    }

    [Fact]
    public void A_double_border_on_one_side_is_two_lines_and_nothing_more()
    {
        var page = Page(Document("div { width: 200px; height: 40px } .dbl { border-top: 6px double #333 }", "<div class='dbl'></div>"));

        // Chrome: two lines 1.5 points tall, 1.5 apart.
        var fills = Fills(page);
        Assert.Equal(2, fills.Count);
        Assert.All(fills, fill => Near(1.5f, fill.Top - fill.Bottom));
        Assert.All(fills, fill => Near(150f, fill.Right - fill.Left));
        Near(1.5f, fills[0].Bottom - fills[1].Top);
    }

    [Fact]
    public void A_rule_with_a_border_of_its_own_is_that_border_once()
    {
        var pdf = Document("hr { border: 0; border-top: 1px solid #dee2e6; margin: 16px 0 }", "<p>Above</p><hr><p>Below</p>");

        // Chrome: one line 0.75 points tall, and the paragraph below it 37.5 points under the one above.
        var rule = Assert.Single(Fills(Page(pdf)));
        Near(0.75f, rule.Top - rule.Bottom);
        Near(Place(pdf, "Above").Y - 15f, rule.Bottom);
        Near(37.5f, Place(pdf, "Above").Y - Place(pdf, "Below").Y);
    }

    [Fact]
    public void A_rule_told_it_has_no_border_draws_only_its_background()
    {
        var pdf = Document("hr { height: 1px; background: #ccc; border: none; margin: 10px 0 }", "<p>A</p><hr><p>B</p>");

        // Chrome: the grey of the background, 0.75 points tall, and no line of the rule's own over it.
        var rule = Assert.Single(Fills(Page(pdf)));
        Assert.Equal("0.8 0.8 0.8", rule.Color);
        Near(0.75f, rule.Top - rule.Bottom);
        Near(28.5f, Place(pdf, "A").Y - Place(pdf, "B").Y);
    }

    // ---- stacking ----

    [Fact]
    public void A_watermark_fixed_beneath_the_content_is_painted_before_it()
    {
        const string Style =
            ".wm { position: fixed; top: 0; left: 0; font-size: 60px; color: #f00; z-index: -1 } .band { background: #ccc; height: 40px; margin-top: 30px }";
        const string Body = "<p>Over</p><div class='wm'>DRAFT</div><div class='band'>Band</div>";

        foreach (var root in (string[])["", "body { background: #fff }"])
        {
            var page = Page(Document(Style + root, Body));

            // Chrome paints the watermark over the background of the root and under everything else: the
            // band's grey covers it, and the text over it is drawn after it.
            var mark = page.IndexOf("1 0 0 rg", StringComparison.Ordinal);
            var band = page.IndexOf("0.8 0.8 0.8 rg", StringComparison.Ordinal);
            Assert.True(mark >= 0 && mark < band, page);
            if (root.Length > 0)
                Assert.True(page.IndexOf("1 1 1 rg", StringComparison.Ordinal) < mark, page);
        }
    }

    [Fact]
    public void Boxes_placed_against_their_container_are_painted_in_the_order_of_their_z_index()
    {
        var page = Page(Document(
            ".rel { position: relative; height: 120px } .p { position: absolute; width: 100px; height: 60px } " +
            ".a { top: 0; left: 0; background: #00f; z-index: 3 } .b { top: 20px; left: 20px; background: #0f0; z-index: 2 } " +
            ".c { top: 40px; left: 40px; background: #f0f } .d { top: 10px; left: 10px; background: #ff0; z-index: -1 } " +
            ".in { background: #0ff; width: 150px; height: 40px; margin: 30px 0 0 30px }",
            "<div class='rel'><div class='p a'></div><div class='p b'></div><div class='p c'></div><div class='p d'></div><div class='in'></div></div>"));

        // As Chrome stacks them: below zero under the content, then the content, then auto and zero in the
        // order they were written, then the rest from the lowest up.
        var order = Fills(page).Select(fill => fill.Color).ToList();
        Assert.Equal(["1 1 0", "0 1 1", "1 0 1", "0 1 0", "0 0 1"], order);
    }

    // ---- the size of a drawing ----

    [Fact]
    public void A_drawing_as_wide_as_its_container_is_as_tall_as_its_height_attribute()
    {
        var pdf = Document(
            "body { width: 300px } svg { display: block }",
            "<p>A</p><svg viewBox='0 0 160 110' width='100%' height='110' preserveAspectRatio='xMidYMid slice'><rect width='160' height='110' fill='#fde68a'/></svg>" +
            "<p>B</p><svg viewBox='0 0 160 110' width='100%' height='60'><rect width='160' height='110' fill='#bfdbfe'/></svg><p>C</p>");
        var fills = Fills(Page(pdf));

        // Chrome: the boxes are 110 and 60 pixels tall. The first covers its box and is cut off at it; the
        // second fits inside its box and is centred in it.
        Near(696.42f, Place(pdf, "B").Y);
        Near(638.67f, Place(pdf, "C").Y);
        var slice = fills[0];
        Near(225f, slice.Right - slice.Left);
        Near(154.69f, slice.Top - slice.Bottom);
        Near(670.83f, slice.Bottom);
        Assert.Matches(@"q\s+39\.75 \d+\.\d+ 225 82\.5 re W n", Page(pdf));

        var meet = fills[1];
        Near(119.52f, meet.Left);
        Near(65.45f, meet.Right - meet.Left);
        Near(45f, meet.Top - meet.Bottom);
    }

    [Fact]
    public void A_drawing_given_one_size_takes_the_other_from_its_view_box()
    {
        var pdf = Document(
            "svg { display: block }",
            "<p>A</p><svg viewBox='0 0 160 110' height='60'><rect width='160' height='110' fill='#bbf7d0'/></svg><p>B</p>");

        // Chrome: 60 pixels tall and as wide as the view box's shape makes it, 87.3 pixels.
        var fill = Assert.Single(Fills(Page(pdf)));
        Near(39.75f, fill.Left);
        Near(65.45f, fill.Right - fill.Left);
        Near(45f, fill.Top - fill.Bottom);
        Near(Place(pdf, "A").Y - 57.75f, Place(pdf, "B").Y);
    }

    [Fact]
    public void A_view_box_is_placed_in_its_box_as_preserve_aspect_ratio_says()
    {
        var pdf = Document(
            "svg { display: block }",
            "<svg viewBox='0 0 160 110' width='200' height='60' preserveAspectRatio='xMinYMin meet'><rect width='160' height='110' fill='#ddd6fe'/></svg>");

        // Chrome: at the left of the 200 pixel box, not in the middle of it.
        var fill = Assert.Single(Fills(Page(pdf)));
        Near(39.75f, fill.Left);
        Near(65.45f, fill.Right - fill.Left);
        Near(802.17f, fill.Top);
    }

    [Fact]
    public void A_style_sheet_size_puts_the_attributes_of_a_drawing_aside()
    {
        var pdf = Document(
            "svg, img { display: block } .cw { width: 150px; height: auto }",
            $"<p>A</p><svg viewBox='0 0 160 110' width='300' height='100' class='cw'><rect width='160' height='110' fill='#fed7aa'/></svg>" +
            $"<p>B</p><img src='{SvgData("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 160 110' width='160' height='110'><rect width='160' height='110' fill='#fca5a5'/></svg>")}' width='300' height='100' class='cw'><p>C</p>");
        var fills = Fills(Page(pdf));

        // Chrome: the drawing is 150 pixels wide and as tall as its attributes' shape makes it, 50 pixels,
        // with the view box centred in it; the picture is 150 wide and as tall as its own shape, 103.
        Near(68.73f, fills[0].Left);
        Near(54.55f, fills[0].Right - fills[0].Left);
        Near(37.5f, fills[0].Top - fills[0].Bottom);
        Near(Place(pdf, "A").Y - 50.25f, Place(pdf, "B").Y);
        Near(112.5f, fills[1].Right - fills[1].Left);
        Near(77.25f, fills[1].Top - fills[1].Bottom, 0.15f);
        Near(Place(pdf, "B").Y - 90f, Place(pdf, "C").Y, 0.15f);
    }

    // ---- where a dashed circle starts ----

    [Fact]
    public void A_circle_starts_at_three_o_clock_and_goes_round_towards_the_bottom()
    {
        // A progress ring: a quarter of the circle dashed. SVG starts a circle at its rightmost point, so
        // Chrome draws the dash from three o'clock down to six.
        var page = Page(Document(
            string.Empty,
            "<svg width='200' height='200' viewBox='0 0 200 200'><circle cx='100' cy='100' r='70' fill='none' stroke='#2563eb' stroke-width='30' stroke-dasharray='110 330'/></svg>"));

        Assert.Contains("[82.5 247.5] 0 d", page, StringComparison.Ordinal);
        Assert.Matches(@"167\.25 (?<y>[\d.]+) m 167\.25 [\d.]+ [\d.]+ (?<bottom>[\d.]+) 114\.75 \k<bottom> c", page);
        var start = Regex.Match(page, @"(?<x>[\d.]+) (?<y>[\d.]+) m (?<x1>[\d.]+) (?<y1>[\d.]+) (?<x2>[\d.]+) (?<y2>[\d.]+) (?<x3>[\d.]+) (?<y3>[\d.]+) c");
        Assert.True(float.Parse(start.Groups["y3"].Value, CultureInfo.InvariantCulture) < float.Parse(start.Groups["y"].Value, CultureInfo.InvariantCulture), "The circle goes down the page from its start.");
    }

    [Fact]
    public void An_ellipse_starts_at_its_rightmost_point_too()
    {
        var page = Page(Document(
            string.Empty,
            "<svg width='200' height='100' viewBox='0 0 200 100'><ellipse cx='100' cy='50' rx='80' ry='40' fill='none' stroke='#000' stroke-width='2'/></svg>"));

        // 180 pixels across from the left of the drawing is 135 points; the middle of it is 37.5 points down.
        Assert.Contains(" 174.75 764.64 m ", page, StringComparison.Ordinal);
    }
}
