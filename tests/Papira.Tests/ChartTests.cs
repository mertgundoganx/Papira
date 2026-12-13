using System.Globalization;
using System.Text.RegularExpressions;
using Papira.Infrastructure;
using Papira.Rendering;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Charts drawn by Papira itself. The tests read what ends up in the page: the filled and stroked
/// shapes with their colours and coordinates, and the text runs with their positions. Coordinates in
/// the page are PDF's, with y growing upwards.
/// </summary>
public partial class ChartTests
{
    private static readonly Color Red = new(255, 0, 0);
    private static readonly Color Green = new(0, 128, 0);
    private static readonly Color Blue = new(0, 0, 255);
    private static readonly string[] Greek = ["Alpha", "Beta", "Gamma"];
    private static readonly double[] RoundSteps = [1, 2, 5];

    // ---- Bars ------------------------------------------------------------------------------------

    [Fact]
    public void A_bar_chart_draws_a_bar_for_every_value_in_the_colour_of_its_series()
    {
        var shapes = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("Q1", "Q2", "Q3")
            .Series("2025", [12, 18, 9], Red)
            .Series("2026", [15, 21, 14], Blue)
            .Legend(LegendPosition.None))));

        Assert.Equal(3, shapes.Count(shape => shape.Fill == Red));
        Assert.Equal(3, shapes.Count(shape => shape.Fill == Blue));
    }

    [Fact]
    public void Series_without_a_colour_take_the_palette_in_order()
    {
        var shapes = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A")
            .Series("One", 1)
            .Series("Two", 2))));

        Assert.Contains(shapes, shape => shape.Fill == new Color(0x25, 0x7D, 0xE0));
        Assert.Contains(shapes, shape => shape.Fill == new Color(0xF4, 0x72, 0x30));
    }

    [Fact]
    public void Bars_are_as_tall_as_their_values()
    {
        var bars = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A", "B")
            .Series("S", [10, 40], Red)
            .ValueRange(0, 50))))
            .Where(shape => shape.Fill == Red)
            .OrderBy(shape => shape.Left)
            .ToList();

        Assert.Equal(2, bars.Count);
        Assert.Equal(bars[0].Bottom, bars[1].Bottom, 2);
        Assert.Equal(4, bars[1].Height / bars[0].Height, 2);
    }

    [Fact]
    public void Stacked_bars_reach_as_high_as_the_sum_of_their_values()
    {
        var stacked = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A")
            .Series("Low", [30], Red)
            .Series("High", [50], Blue)
            .Stacked()
            .ValueRange(0, 100)
            .Legend(LegendPosition.None))));

        var single = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A")
            .Series("Total", [80], Green)
            .Stacked()
            .ValueRange(0, 100)
            .Legend(LegendPosition.None))));

        var low = Assert.Single(stacked, shape => shape.Fill == Red);
        var high = Assert.Single(stacked, shape => shape.Fill == Blue);
        var total = Assert.Single(single, shape => shape.Fill == Green);

        // The lower segment stands on the baseline, the upper one on the lower, and the stack is as tall as the whole.
        Assert.Equal(total.Bottom, low.Bottom, 2);
        Assert.Equal(total.Top, high.Top, 2);
        Assert.InRange(high.Bottom - low.Top, 0, 1.5f);   // the thin gap between segments
        Assert.Equal(30.0 / 80, low.Height / total.Height, 0.005);
        Assert.Equal(low.Left, high.Left, 2);
    }

    [Fact]
    public void Bars_stacked_to_a_hundred_percent_all_reach_the_top()
    {
        var shapes = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A", "B")
            .Series("One", [10, 300], Red)
            .Series("Two", [30, 100], Blue)
            .StackedPercent()
            .Legend(LegendPosition.None))));

        var tops = shapes.Where(shape => shape.Fill == Blue).Select(shape => shape.Top).ToList();
        Assert.Equal(2, tops.Count);
        Assert.Equal(tops[0], tops[1], 2);

        var reds = shapes.Where(shape => shape.Fill == Red).OrderBy(shape => shape.Left).ToList();
        Assert.Equal(0.25 / 0.75, reds[0].Height / reds[1].Height, 1);

        var text = Text(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A").Series("One", 1).Series("Two", 3).StackedPercent())));
        Assert.Contains("100%", text);
        Assert.Contains("50%", text);
    }

    [Fact]
    public void A_negative_value_hangs_below_the_zero_line()
    {
        var bars = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("Up", "Down")
            .Series("S", [10, -5], Red)
            .ValueRange(-10, 10))))
            .Where(shape => shape.Fill == Red)
            .OrderBy(shape => shape.Left)
            .ToList();

        var (up, down) = (bars[0], bars[1]);
        Assert.Equal(up.Bottom, down.Top, 2);
        Assert.Equal(0.5, down.Height / up.Height, 2);
    }

    [Fact]
    public void A_horizontal_bar_chart_lists_its_categories_down_the_left()
    {
        var pdf = Generate(c => c.Height(200).BarChart(chart => chart
            .Horizontal()
            .Categories("North", "South")
            .Series("S", [10, 20], Red)));

        var bars = Shapes(pdf).Where(shape => shape.Fill == Red).OrderByDescending(shape => shape.Top).ToList();
        Assert.Equal(2, bars[1].Width / bars[0].Width, 2);
        Assert.Equal(bars[0].Left, bars[1].Left, 2);

        var north = Run(pdf, "North");
        var south = Run(pdf, "South");
        Assert.True(north.Y > south.Y, "the first category is the top one");
        Assert.True(north.X < bars[0].Left && south.X < bars[0].Left);
    }

    [Fact]
    public void A_line_series_on_a_bar_chart_is_drawn_over_the_bars()
    {
        var shapes = Shapes(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A", "B", "C")
            .Series("Sales", [5, 6, 7], Red)
            .LineSeries("Target", [6, 6, 6], Blue)
            .Legend(LegendPosition.None))));

        Assert.Equal(3, shapes.Count(shape => shape.Fill == Red));
        var line = Assert.Single(shapes, shape => shape.Stroke == Blue && shape.Fill is null && shape.Width > 50);
        Assert.Equal(line.Top, line.Bottom, 2);
        Assert.True(shapes.IndexOf(line) > shapes.FindLastIndex(shape => shape.Fill == Red));
    }

    // ---- Lines and areas -------------------------------------------------------------------------

    [Fact]
    public void A_missing_value_breaks_the_line()
    {
        var shapes = Shapes(Generate(c => c.Height(200).LineChart(chart => chart
            .Categories("A", "B", "C", "D", "E")
            .Series("S", [1, 2, null, 4, 5], Red))));

        var strokes = shapes.Where(shape => shape.Stroke == Red && shape.Fill is null).ToList();
        Assert.Equal(2, strokes.Count);
        Assert.All(strokes, stroke => Assert.Equal(2, stroke.Points.Count));
    }

    [Fact]
    public void A_value_alone_between_gaps_is_marked_with_a_dot()
    {
        var shapes = Shapes(Generate(c => c.Height(200).LineChart(chart => chart
            .Categories("A", "B", "C")
            .Series("S", [null, 2, null], Red))));

        Assert.Single(shapes, shape => shape.Fill == Red);
    }

    [Fact]
    public void Markers_put_a_dot_on_every_value()
    {
        var shapes = Shapes(Generate(c => c.Height(200).LineChart(chart => chart
            .Categories("A", "B", "C", "D")
            .Series("S", [1, 3, 2, 4], Red)
            .Markers())));

        Assert.Equal(4, shapes.Count(shape => shape.Fill == Red && shape.Curves == 4));
    }

    [Fact]
    public void A_smooth_line_never_overshoots_the_points_it_passes_through()
    {
        var shapes = Shapes(Generate(c => c.Height(200).LineChart(chart => chart
            .Categories("A", "B", "C", "D", "E", "F")
            .Series("S", [1, 8, 2, 2, 9, 3], Red)
            .Smooth())));

        var line = Assert.Single(shapes, shape => shape.Stroke == Red && shape.Fill is null);
        Assert.Equal(5, line.Curves);

        // Each curve goes from a point to the next; its control points stay between the two in height.
        for (var k = 1; k + 2 < line.Points.Count; k += 3)
        {
            var (start, end) = (line.Points[k - 1].Y, line.Points[k + 2].Y);
            var (low, high) = (Math.Min(start, end) - 0.01f, Math.Max(start, end) + 0.01f);
            Assert.InRange(line.Points[k].Y, low, high);
            Assert.InRange(line.Points[k + 1].Y, low, high);
        }
    }

    [Fact]
    public void Stacked_areas_lie_on_top_of_one_another()
    {
        var shapes = Shapes(Generate(c => c.Height(200).AreaChart(chart => chart
            .Categories("A", "B", "C")
            .Series("Low", [10, 10, 10], Red)
            .Series("High", [20, 20, 20], Blue)
            .Stacked()
            .ValueRange(0, 30)
            .Legend(LegendPosition.None))));

        var low = Assert.Single(shapes, shape => shape.Fill == Red);
        var high = Assert.Single(shapes, shape => shape.Fill == Blue);
        Assert.Equal(low.Top, high.Bottom, 2);
        Assert.Equal(2, high.Height / low.Height, 2);

        // Each area is a wash of its colour; its edge is drawn over it in full colour.
        Assert.Contains(shapes, shape => shape.Stroke == Blue && shape.Fill is null);
        Assert.Matches(@"/GS\d+ gs", Page(Generate(c => c.Height(200).AreaChart(chart => chart.Categories("A", "B").Series("S", 1, 2)))));
    }

    // ---- Pies ------------------------------------------------------------------------------------

    [Fact]
    public void The_slices_of_a_pie_go_once_round_clockwise_from_the_top_in_proportion_to_their_values()
    {
        var shapes = Shapes(Generate(c => c.Height(200).PieChart(chart => chart
            .Slice("A", 1, Red)
            .Slice("B", 1, Green)
            .Slice("C", 2, Blue)
            .Labels(PieLabels.None)
            .Legend(LegendPosition.None))));

        var slices = new[] { Red, Green, Blue }.Select(color => Assert.Single(shapes, shape => shape.Fill == color)).ToList();
        var center = slices[0].Points[0];
        Assert.All(slices, slice => Assert.Equal(center, slice.Points[0]));

        // The angle of the start of each slice, clockwise from the top.
        double Angle((float X, float Y) point) =>
            (Math.Atan2(point.X - center.X, point.Y - center.Y) * 180 / Math.PI + 360) % 360;

        Assert.Equal(0, Angle(slices[0].Points[1]), 1);
        Assert.Equal(90, Angle(slices[1].Points[1]), 1);
        Assert.Equal(180, Angle(slices[2].Points[1]), 1);

        // The last slice ends where the first began: the slices add up to a full turn.
        var end = slices[2].Points[^1];
        Assert.Equal(slices[0].Points[1].X, end.X, 1);
        Assert.Equal(slices[0].Points[1].Y, end.Y, 1);
    }

    [Fact]
    public void A_pie_labels_its_slices_with_their_shares_and_a_donut_has_a_hole()
    {
        var pdf = Generate(c => c.Height(200).PieChart(chart => chart
            .Slice("Apples", 3)
            .Slice("Pears", 1)
            .Donut()));

        var text = Text(pdf);
        Assert.Contains("75%", text);
        Assert.Contains("25%", text);
        Assert.Contains("Apples", text);   // in the legend

        var ring = Shapes(pdf).First(shape => shape.Fill == new Color(0x25, 0x7D, 0xE0) && shape.Curves > 0);
        var (left, right) = (ring.Points.Min(point => point.X), ring.Points.Max(point => point.X));
        var middle = (left + right) / 2;
        Assert.DoesNotContain(ring.Points, point => Math.Abs(point.X - middle) < 1 && Math.Abs(point.Y - ring.Bottom - ring.Height / 2) < 1);
    }

    [Fact]
    public void Pie_labels_can_name_their_slices_and_give_their_values()
    {
        var text = Text(Generate(c => c.Height(200).PieChart(chart => chart
            .Slice("Rent", 1200)
            .Slice("Food", 800)
            .Labels(PieLabels.Name | PieLabels.Value | PieLabels.Percent))));

        Assert.Contains("Rent", text);
        Assert.Contains("1,200 · 60%", text);
        Assert.Contains("800 · 40%", text);
    }

    [Fact]
    public void A_pie_with_nothing_to_divide_draws_its_outline()
    {
        var shapes = Shapes(Generate(c => c.Height(200).PieChart(chart => chart.Slice("Nothing", 0))));
        Assert.DoesNotContain(shapes, shape => shape.Fill is not null && shape.Fill != new Color(255, 255, 255) && shape.Curves > 0 && shape.Width > 50);
        Assert.Contains(shapes, shape => shape.Stroke is not null && shape.Curves == 4 && shape.Width > 50);
    }

    // ---- Scatter ---------------------------------------------------------------------------------

    [Fact]
    public void A_scatter_chart_draws_a_dot_for_every_point_inside_its_range()
    {
        var shapes = Shapes(Generate(c => c.Height(200).ScatterChart(chart => chart
            .Series("S", [(1, 1), (2, 4), (3, 9), (40, 1)], Red)
            .XRange(0, 10))));

        var dots = shapes.Where(shape => shape.Fill == Red).OrderBy(shape => shape.Left).ToList();
        Assert.Equal(3, dots.Count);
        Assert.True(dots[0].Top < dots[1].Top && dots[1].Top < dots[2].Top);
    }

    // ---- Text ------------------------------------------------------------------------------------

    [Fact]
    public void Labels_titles_and_the_legend_are_real_text()
    {
        var pdf = Generate(c => c.Height(220).BarChart(chart => chart
            .Title("Revenue")
            .Categories("Q1", "Q2", "Q3")
            .Series("2025", 12, 18, 9)
            .Series("2026", 15, 21, 14)
            .ValueAxisTitle("Euros")
            .CategoryAxisTitle("Quarter")));

        var text = Text(pdf).Split('\n');
        foreach (var expected in new[] { "Revenue", "Q1", "Q2", "Q3", "2025", "2026", "0", "10", "20", "Quarter" })
            Assert.Contains(expected, text);

        // The title of the value axis runs up beside it, turned a quarter to the left.
        Assert.Matches(@"\b0 1 -1 0 [-\d.]+ [-\d.]+ Tm", Page(pdf));
    }

    [Fact]
    public void Category_labels_sit_under_their_bars_and_ticks_beside_the_axis()
    {
        var pdf = Generate(c => c.Height(200).BarChart(chart => chart
            .Categories(Greek)
            .Series("S", [10, 20, 30], Red)
            .ValueRange(0, 30)));

        var bars = Shapes(pdf).Where(shape => shape.Fill == Red).OrderBy(shape => shape.Left).ToList();
        var names = Greek.Select(name => Run(pdf, name)).ToList();
        for (var i = 0; i < 3; i++)
        {
            var width = TextWidth(names[i].Text, 9.6f);
            Assert.Equal((bars[i].Left + bars[i].Right) / 2, names[i].X + width / 2, 0);
            Assert.True(names[i].Y < bars[i].Bottom, "the name is below the bar");
        }

        var zero = Run(pdf, "0");
        var thirty = Run(pdf, "30");
        Assert.True(zero.X < bars[0].Left && thirty.Y > zero.Y);
    }

    [Fact]
    public void The_title_is_on_top_and_the_legend_goes_where_it_is_asked()
    {
        var bottom = Generate(c => c.Height(220).BarChart(chart => chart
            .Title("Title").Categories("Q1").Series("First", 1).Series("Second", 2)));
        Assert.True(Run(bottom, "Title").Y > Run(bottom, "Q1").Y);
        Assert.True(Run(bottom, "First").Y < Run(bottom, "Q1").Y, "the legend is below the categories by default");

        var top = Generate(c => c.Height(220).BarChart(chart => chart
            .Title("Title").Categories("Q1").Series("First", 1).Series("Second", 2).Legend(LegendPosition.Top)));
        Assert.True(Run(top, "First").Y < Run(top, "Title").Y && Run(top, "First").Y > Run(top, "Q1").Y);

        var right = Generate(c => c.Height(220).BarChart(chart => chart
            .Categories("Q1").Series("First", 1).Series("Second", 2).Legend(LegendPosition.Right)));
        Assert.True(Run(right, "First").X > Run(right, "Q1").X);
        Assert.True(Run(right, "Second").Y < Run(right, "First").Y);
    }

    [Fact]
    public void One_series_has_no_legend_unless_asked_for()
    {
        Assert.DoesNotContain("Only", Text(Generate(c => c.Height(200).BarChart(chart => chart.Categories("A").Series("Only", 1)))).Split('\n'));
        Assert.Contains("Only", Text(Generate(c => c.Height(200).BarChart(chart => chart.Categories("A").Series("Only", 1).Legend(LegendPosition.Bottom)))).Split('\n'));
    }

    [Fact]
    public void Data_labels_write_the_values_only_when_asked_for()
    {
        Assert.DoesNotContain("17", Text(Generate(c => c.Height(200).BarChart(chart => chart.Categories("A").Series("S", 17)))).Split('\n'));
        Assert.Contains("17", Text(Generate(c => c.Height(200).BarChart(chart => chart.Categories("A").Series("S", 17).DataLabels()))).Split('\n'));
        Assert.Contains("17", Text(Generate(c => c.Height(200).LineChart(chart => chart.Categories("A", "B").Series("S", 17, 3).DataLabels()))).Split('\n'));
    }

    [Fact]
    public void Numbers_are_written_in_the_invariant_culture_unless_another_is_given()
    {
        var invariant = Text(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A").Series("S", 1234.5).DataLabels().ValueFormat("N1"))));
        Assert.Contains("1,234.5", invariant);

        var german = Text(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A").Series("S", 1234.5).DataLabels().ValueFormat("N1").Culture(new CultureInfo("de-DE")))));
        Assert.Contains("1.234,5", german);
        Assert.DoesNotContain("1,234.5", german);
    }

    [Theory]
    [InlineData(0.3, 0.87)]
    [InlineData(118, 3)]
    [InlineData(-42, 1250)]
    [InlineData(0.0004, 0.0021)]
    public void Ticks_fall_on_round_steps_of_one_two_or_five(double first, double second)
    {
        var ticks = Text(Generate(c => c.Height(250).BarChart(chart => chart.Categories("A", "B").Series("S", first, second))))
            .Split('\n')
            .Select(line => double.TryParse(line, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : (double?)null)
            .OfType<double>()
            .Order()
            .ToList();

        Assert.True(ticks.Count >= 3);
        Assert.True(ticks[0] <= Math.Min(0, Math.Min(first, second)) && ticks[^1] >= Math.Max(first, second));

        var step = ticks[1] - ticks[0];
        var power = Math.Pow(10, Math.Floor(Math.Log10(step) + 1e-9));
        Assert.Contains(Math.Round(step / power, 6), RoundSteps);
        for (var k = 1; k < ticks.Count; k++)
            Assert.Equal(step, ticks[k] - ticks[k - 1], 9);
    }

    [Fact]
    public void A_fixed_range_sets_the_ends_of_the_value_axis()
    {
        var text = Text(Generate(c => c.Height(200).LineChart(chart => chart
            .Categories("A", "B").Series("S", 20, 30).ValueRange(0, 50)))).Split('\n');
        Assert.Contains("0", text);
        Assert.Contains("50", text);
        Assert.DoesNotContain("60", text);
    }

    [Fact]
    public void Long_category_names_are_broken_or_cut_short_and_never_overlap()
    {
        string[] names =
        [
            "Engineering and research", "Customer success and support", "Finance and administration",
            "Marketing communications", "Human resources", "Legal and compliance",
        ];

        var pdf = Generate(c => c.Height(200).BarChart(chart => chart.Categories(names).Series("S", 1, 2, 3, 4, 5, 6)));
        var labels = Runs(pdf).Where(run => run.Text.Any(char.IsLetter)).ToList();
        Assert.NotEmpty(labels);

        // Pieces of names on the same line must not reach into one another.
        foreach (var line in labels.GroupBy(run => MathF.Round(run.Y)))
        {
            var ordered = line.OrderBy(run => run.X).ToList();
            for (var k = 1; k < ordered.Count; k++)
                Assert.True(ordered[k - 1].X + TextWidth(ordered[k - 1].Text, 9.6f) <= ordered[k].X + 0.5f, $"'{ordered[k - 1].Text}' overlaps '{ordered[k].Text}'");
        }
    }

    [Fact]
    public void Crowded_category_names_are_turned_and_thinned_out()
    {
        var names = Enumerable.Range(1, 120).Select(i => $"Category {i}").ToArray();
        var values = Enumerable.Range(1, 120).Select(i => (double)i).ToArray();
        var pdf = Generate(c => c.Height(250).BarChart(chart => chart.Categories(names).Series("S", values)));

        var page = Page(pdf);
        var turned = TurnedTextRegex().Count(page);
        Assert.InRange(turned, 5, 119);
    }

    [Fact]
    public void Charts_use_the_default_text_style_around_them_and_their_own()
    {
        var around = Page(Generate(c => c.DefaultTextStyle(s => s.FontSize(20)).Height(200).BarChart(chart => chart.Categories("A").Series("S", 1))));
        Assert.Contains(" 16 Tf", around);

        var own = Page(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories("A").Series("S", 1).Title("T").DefaultTextStyle(s => s.FontSize(7)))));
        Assert.Contains(" 7 Tf", own);
        Assert.Contains(" 8.75 Tf", own);
    }

    // ---- Size and pages --------------------------------------------------------------------------

    [Fact]
    public void A_chart_takes_the_stated_height_of_its_box_or_its_aspect_ratio()
    {
        Assert.Equal(150, Measure(c => c.Height(150).BarChart(chart => chart.Series("S", 1))).Height, 2);
        Assert.Equal(150, Measure(c => c.Height(150).Padding(10).Background(Colors.White).BarChart(chart => chart.Series("S", 1))).Height, 2);
        Assert.Equal(240, Measure(c => c.BarChart(chart => chart.Series("S", 1))).Height, 2);
        Assert.Equal(200, Measure(c => c.BarChart(chart => chart.Series("S", 1).AspectRatio(0.5f))).Height, 2);
        Assert.Equal(400, Measure(c => c.BarChart(chart => chart.Series("S", 1))).Width, 2);
    }

    [Fact]
    public void A_chart_moves_to_the_next_page_as_a_whole()
    {
        var pdf = Inspect(Generate(c => c.Column(column =>
        {
            column.Item().Height(600);
            column.Item().BarChart(chart => chart.Title("Moved").Categories("Bottom").Series("S", 1));
        })));

        Assert.Equal(2, pdf.PageCount);
        var runs = pdf.TextRuns();
        Assert.All(runs.Where(run => run.Text is "Moved" or "Bottom"), run => Assert.Equal(1, run.Page));
    }

    [Fact]
    public void Empty_charts_draw_their_axes_without_failing()
    {
        Assert.Contains("0.0", Text(Generate(c => c.Height(200).BarChart(_ => { }))).Split('\n'));
        Assert.Contains("0.0", Text(Generate(c => c.Height(200).LineChart(chart => chart.Categories("A", "B")))).Split('\n'));
        Assert.Contains("0.0", Text(Generate(c => c.Height(200).AreaChart(chart => chart.Series("S", Array.Empty<double>())))).Split('\n'));
        Assert.Contains("1.0", Text(Generate(c => c.Height(200).ScatterChart(_ => { }))).Split('\n'));
        Inspect(Generate(c => c.Height(200).PieChart(_ => { })));
        Inspect(Generate(c => c.Height(5).Width(5).BarChart(chart => chart.Title("Tiny").Series("S", 1, 2))));
    }

    // ---- Tagged documents ------------------------------------------------------------------------

    [Fact]
    public void In_a_tagged_document_a_chart_is_a_figure_described_in_words()
    {
        var pdf = Inspect(Document.Create(document => document.Page(page => page.Content().Height(200).BarChart(chart => chart
                .Title("Revenue")
                .Categories("Q1", "Q2")
                .Series("S", 1, 2)
                .Alt("Revenue rose from 1 to 2 million"))))
            .WithMetadata(new DocumentMetadata { Title = "Charts", Language = "en", CreationDate = CreationDate })
            .WithSettings(new DocumentSettings { Tagged = true })
            .GeneratePdf());

        Assert.Contains("/S/Figure", pdf.Raw);
        Assert.Contains("Revenue rose from 1 to 2 million", pdf.ExtractStrings());

        // The labels belong to the figure: they are not paragraphs of their own, and are still text.
        var page = pdf.PageContents()[0];
        Assert.Contains("/Figure<</MCID 0>> BDC", page);
        Assert.DoesNotContain("/P<</MCID", page);
        Assert.Contains("Q1", pdf.ExtractText());
    }

    [Fact]
    public void A_figure_without_a_description_is_described_by_its_title()
    {
        var pdf = Inspect(Document.Create(document => document.Page(page => page.Content().Height(200).PieChart(chart => chart
                .Title("Market share")
                .Slice("A", 1))))
            .WithSettings(new DocumentSettings { Tagged = true })
            .GeneratePdf());

        Assert.Contains("Market share", pdf.ExtractStrings());
    }

    // ---- Bad input -------------------------------------------------------------------------------

    [Fact]
    public void Values_that_are_not_finite_numbers_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Generate(c => c.BarChart(chart => chart.Series("S", 1, double.NaN))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.LineChart(chart => chart.Series("S", [1, double.PositiveInfinity]))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.ScatterChart(chart => chart.Series("S", [(double.NegativeInfinity, 1)]))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.PieChart(chart => chart.Slice("S", double.NaN))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.PieChart(chart => chart.Slice("S", -1))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.BarChart(chart => chart.ValueRange(5, 5))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.BarChart(chart => chart.ValueRange(double.NaN))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.BarChart(chart => chart.AspectRatio(0))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.PieChart(chart => chart.Donut(1))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.BarChart(chart => chart.Palette())));
    }

    [Fact]
    public void Charts_refuse_more_series_and_values_than_a_page_could_show()
    {
        Assert.Throws<ArgumentException>(() => Generate(c => c.BarChart(chart =>
        {
            for (var i = 0; i < 65; i++)
                chart.Series("S" + i, 1);
        })));

        Assert.Throws<ArgumentException>(() => Generate(c => c.LineChart(chart => chart.Series("S", new double[10_001]))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.BarChart(chart => chart.Categories(Enumerable.Repeat("x", 10_001)))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.ScatterChart(chart => chart.Series("S", Enumerable.Repeat((1.0, 1.0), 100_001)))));
    }

    [Fact]
    public void Extreme_values_and_labels_are_drawn_without_failing()
    {
        Inspect(Generate(c => c.Height(200).BarChart(chart => chart
            .Categories(new string('W', 5000), "\n\n\n", "")
            .Series(new string('N', 5000), double.MaxValue, -double.MaxValue, 0)
            .DataLabels())));

        Inspect(Generate(c => c.Height(200).LineChart(chart => chart
            .Series("Tiny", 1e-300, 2e-300, 3e-300)
            .Smooth()
            .Markers()
            .DataLabels())));

        Inspect(Generate(c => c.Height(200).ScatterChart(chart => chart
            .Series("Same", [(5, 5), (5, 5)])
            .XRange(min: 10))));

        var many = Enumerable.Range(0, 10_000).Select(i => Math.Sin(i / 50.0)).ToArray();
        Inspect(Generate(c => c.Height(200).AreaChart(chart => chart
            .Categories(Enumerable.Range(0, 10_000).Select(i => i.ToString(CultureInfo.InvariantCulture)))
            .Series("Wave", many)
            .Smooth())));
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    private static SpacePlan Measure(Action<IContainer> content)
    {
        var slot = new Papira.Elements.Slot();
        content(slot);
        return slot.Measure(new Size(400, 600), new LayoutContext(new Canvas(new DocumentResources())) { PageNumber = 1, BodyHeight = 600 });
    }

    private static float TextWidth(string text, float size)
    {
        var slot = new Papira.Elements.Slot();
        slot.Text(text).FontSize(size);
        return slot.Measure(new Size(10_000, 1000), new LayoutContext(new Canvas(new DocumentResources())) { PageNumber = 1 }).Width;
    }

    private static string Page(byte[] pdf) => Inspect(pdf).PageContents()[0];

    private static string Text(byte[] pdf) => Inspect(pdf).ExtractText();

    private static List<(int Page, float X, float Y, string Text)> Runs(byte[] pdf) => Inspect(pdf).TextRuns();

    private static (int Page, float X, float Y, string Text) Run(byte[] pdf, string text) =>
        Runs(pdf).First(run => run.Text == text);

    /// <summary>A shape painted on the page: its colours, the points of its path, and how many curves it has.</summary>
    private sealed record Shape(Color? Fill, Color? Stroke, List<(float X, float Y)> Points, int Curves)
    {
        public float Left => Points.Min(point => point.X);
        public float Right => Points.Max(point => point.X);
        public float Bottom => Points.Min(point => point.Y);
        public float Top => Points.Max(point => point.Y);
        public float Width => Right - Left;
        public float Height => Top - Bottom;
    }

    /// <summary>The filled and stroked paths of the first page, in the order they are painted.</summary>
    private static List<Shape> Shapes(byte[] pdf)
    {
        var shapes = new List<Shape>();
        var numbers = new List<float>();
        var points = new List<(float, float)>();
        var curves = 0;
        Color? fill = null, stroke = null;

        foreach (Match token in TokenRegex().Matches(Page(pdf)))
        {
            var value = token.Value;
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                numbers.Add(number);
                continue;
            }

            switch (value)
            {
                case "rg" when numbers.Count >= 3:
                    fill = ColorOf(numbers);
                    break;
                case "RG" when numbers.Count >= 3:
                    stroke = ColorOf(numbers);
                    break;
                case "m" or "l" when numbers.Count >= 2:
                    points.Add((numbers[^2], numbers[^1]));
                    break;
                case "c" when numbers.Count >= 6:
                    points.Add((numbers[^6], numbers[^5]));
                    points.Add((numbers[^4], numbers[^3]));
                    points.Add((numbers[^2], numbers[^1]));
                    curves++;
                    break;
                case "re" when numbers.Count >= 4:
                    points.Add((numbers[^4], numbers[^3]));
                    points.Add((numbers[^4] + numbers[^2], numbers[^3] + numbers[^1]));
                    break;
                case "f" or "f*" or "B" or "B*" or "S":
                    if (points.Count > 0)
                        shapes.Add(new Shape(value == "S" ? null : fill, value is "S" or "B" or "B*" ? stroke : null, [.. points], curves));
                    points.Clear();
                    curves = 0;
                    break;
                case "n":
                    points.Clear();
                    curves = 0;
                    break;
            }

            numbers.Clear();
        }

        return shapes;

        static Color ColorOf(List<float> n) =>
            new((byte)Math.Round(n[^3] * 255), (byte)Math.Round(n[^2] * 255), (byte)Math.Round(n[^1] * 255));
    }

    [GeneratedRegex(@"<[0-9A-Fa-f]*>|\[[^\]]*\]|/[^\s/<>\[\]()]+|-?\d*\.?\d+|[A-Za-z]+\*?")]
    private static partial Regex TokenRegex();

    /// <summary>A text matrix turned by 45°: its first two numbers are equal and not 1.</summary>
    [GeneratedRegex(@"(0\.70\d*) (-?0\.70\d*) (-?0\.70\d*) (-?0\.70\d*) [-\d.]+ [-\d.]+ Tm")]
    private static partial Regex TurnedTextRegex();
}
