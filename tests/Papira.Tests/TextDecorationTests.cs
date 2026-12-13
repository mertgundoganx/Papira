using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// The lines drawn with text: underlines, overlines and lines through it, in the colours, thicknesses,
/// offsets and styles a template asks for. The markup was printed with Chrome as well, in the default
/// font at 16 px; the places and sizes asserted here are the ones Chrome draws its lines at.
/// </summary>
public class TextDecorationTests
{
    private static PdfInspector Html(string html) => Inspect(Generate(c => c.Html(html)));

    private static PdfInspector Fluent(Action<TextDescriptor> text) => Inspect(Generate(c => c.Text(text)));

    private static float Baseline(PdfInspector pdf, string text)
    {
        var run = pdf.TextRuns().Find(r => r.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(run.Text != null, $"'{text}' was not drawn.");
        return run.Y;
    }

    /// <summary>Every filled rectangle of the first page, with the colour it was filled in; the top is in PDF coordinates.</summary>
    private static List<(float X, float Top, float Width, float Height, string Color)> Lines(PdfInspector pdf)
    {
        var lines = new List<(float, float, float, float, string)>();
        var color = "0 0 0";
        foreach (Match match in Regex.Matches(
            pdf.PageContents()[0],
            @"(?<color>[\d.]+ [\d.]+ [\d.]+) rg|(?<x>-?[\d.]+) (?<y>-?[\d.]+) (?<w>[\d.]+) (?<h>[\d.]+) re f"))
        {
            if (match.Groups["color"].Success)
            {
                color = match.Groups["color"].Value;
                continue;
            }

            float Value(string name) => float.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture);
            lines.Add((Value("x"), Value("y") + Value("h"), Value("w"), Value("h"), color));
        }

        return lines;
    }

    // ---- where the lines go ----

    [Fact]
    public void An_underline_runs_a_pixel_below_the_baseline()
    {
        var pdf = Html("<p><span style='text-decoration:underline'>Under</span></p>");

        var line = Assert.Single(Lines(pdf));
        Assert.Equal(Baseline(pdf, "Under") - 0.75f, line.Top, 2);
        Assert.Equal(0.75f, line.Height, 2);
        Assert.Equal(32.77f, line.Width, 1);
    }

    [Fact]
    public void An_overline_runs_along_the_top_of_the_ascent()
    {
        var pdf = Html("<p><span style='text-decoration:overline'>Over</span></p>");

        var line = Assert.Single(Lines(pdf));
        Assert.Equal(Baseline(pdf, "Over") + 12.75f, line.Top, 2);
        Assert.Equal(0.75f, line.Height, 2);
    }

    [Fact]
    public void A_line_through_crosses_the_text_a_third_of_the_way_up_its_ascent()
    {
        var pdf = Html("<p><span style='text-decoration:line-through'>Strike</span></p>");

        var line = Assert.Single(Lines(pdf));
        Assert.Equal(Baseline(pdf, "Strike") + 4.5f, line.Top, 2);
        Assert.Equal(29.88f, line.Width, 1);
    }

    [Fact]
    public void An_underline_and_an_overline_can_be_asked_for_together()
    {
        var pdf = Html("<p><span style='text-decoration:underline overline'>Both</span></p>");

        var baseline = Baseline(pdf, "Both");
        var tops = Lines(pdf).Select(l => l.Top).Order().ToList();
        Assert.Equal(2, tops.Count);
        Assert.Equal(baseline - 0.75f, tops[0], 2);
        Assert.Equal(baseline + 12.75f, tops[1], 2);
    }

    [Fact]
    public void A_thicker_underline_moves_down_by_half_its_thickness()
    {
        var pdf = Html("<p><span style='text-decoration:underline;text-decoration-thickness:3px'>Thick</span></p>");

        var line = Assert.Single(Lines(pdf));
        Assert.Equal(2.25f, line.Height, 2);
        Assert.Equal(Baseline(pdf, "Thick") - 1.5f, line.Top, 2);
    }

    [Fact]
    public void An_underline_offset_says_how_far_below_the_baseline_the_line_starts()
    {
        var pdf = Html("<p><span style='text-decoration:underline;text-underline-offset:6px'>Offset</span></p>");

        var line = Assert.Single(Lines(pdf));
        Assert.Equal(Baseline(pdf, "Offset") - 4.5f, line.Top, 2);
    }

    [Fact]
    public void A_thickness_that_cannot_be_read_leaves_the_line_as_thick_as_the_font_wants()
    {
        var pdf = Html("<p><span style='text-decoration:underline;text-decoration-thickness:banana'>Under</span></p>");

        Assert.Equal(0.75f, Assert.Single(Lines(pdf)).Height, 2);
    }

    // ---- colours and styles ----

    [Fact]
    public void The_decoration_colour_is_given_with_the_line()
    {
        var pdf = Html("<p><span style='text-decoration:underline red'>Red</span></p>");

        Assert.Equal("1 0 0", Assert.Single(Lines(pdf)).Color);
    }

    [Fact]
    public void A_line_drawn_for_a_parent_keeps_the_parents_colour_under_a_child_of_another()
    {
        var pdf = Html("<p style='text-decoration:underline;color:blue'>Parent <span style='color:red'>child</span></p>");

        var lines = Lines(pdf);
        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.Equal("0 0 1", line.Color));
        Assert.Equal(62.28f, lines.Sum(l => l.Width), 1);
    }

    [Fact]
    public void A_child_cannot_take_away_the_line_of_its_parent()
    {
        var pdf = Html("<p style='text-decoration:underline'>Parent <span style='text-decoration:none'>child</span></p>");

        Assert.Equal(62.28f, Lines(pdf).Sum(l => l.Width), 1);
    }

    [Fact]
    public void A_double_line_draws_its_second_line_three_pixels_below_the_first()
    {
        var pdf = Html("<p><span style='text-decoration:underline double'>Double</span></p>");

        var lines = Lines(pdf);
        Assert.Equal(2, lines.Count);
        var baseline = Baseline(pdf, "Double");
        Assert.Equal(baseline - 0.75f, lines.Max(l => l.Top), 2);
        Assert.Equal(baseline - 3f, lines.Min(l => l.Top), 2);
    }

    [Fact]
    public void A_dotted_line_is_square_dots_a_dot_apart()
    {
        var pdf = Html("<p><span style='text-decoration:underline dotted'>Dotted</span></p>");

        var dots = Lines(pdf);
        Assert.True(dots.Count > 10, $"a dotted line is drawn as dots, but {dots.Count} were drawn");
        Assert.All(dots.SkipLast(1), dot => Assert.Equal(1.5f, dot.Width, 2));
        for (var i = 1; i < dots.Count; i++)
            Assert.Equal(3f, dots[i].X - dots[i - 1].X, 2);

        // Centred on where the solid line would start, as thick as the line is meant to be (1.6 px).
        Assert.All(dots, dot => Assert.Equal(1.2f, dot.Height, 2));
        Assert.Equal(Baseline(pdf, "Dotted") - 0.15f, dots[0].Top, 2);
    }

    [Fact]
    public void A_dashed_line_starts_and_ends_with_a_whole_dash()
    {
        var pdf = Html("<p><span style='text-decoration:underline dashed'>Dashed</span></p>");

        var dashes = Lines(pdf);
        Assert.True(dashes.Count > 2, $"a dashed line is drawn as dashes, but {dashes.Count} were drawn");
        Assert.All(dashes, dash => Assert.Equal(4.5f, dash.Width, 2));
        Assert.Equal(40, dashes[0].X, 2);
        Assert.Equal(40 + 39.88f, dashes[^1].X + dashes[^1].Width, 1);
    }

    [Fact]
    public void A_wavy_line_is_drawn_as_a_curve()
    {
        var pdf = Html("<p><span style='text-decoration:underline wavy'>Wavy</span></p>");

        Assert.Empty(Lines(pdf));
        var content = pdf.PageContents()[0];
        Assert.Matches(@"[\d.]+ c\b", content);
        Assert.Matches(@"\bS\b", content);
    }

    // ---- the fluent API ----

    [Fact]
    public void An_overline_of_the_fluent_API_runs_above_the_text()
    {
        var pdf = Fluent(t => t.Span("Over").Overline());

        var line = Assert.Single(Lines(pdf));
        var baseline = Baseline(pdf, "Over");
        Assert.True(line.Top > baseline + 8, $"the overline is drawn over the letters, but its top is {line.Top - baseline} pt above the baseline");
    }

    [Fact]
    public void The_fluent_API_sets_the_colour_thickness_and_offset_of_an_underline()
    {
        var pdf = Fluent(t => t.Span("Under").Underline().DecorationColor(new Color(255, 0, 0)).DecorationThickness(2).UnderlineOffset(3));

        var line = Assert.Single(Lines(pdf));
        Assert.Equal("1 0 0", line.Color);
        Assert.Equal(2, line.Height, 2);
        Assert.Equal(Baseline(pdf, "Under") - 3, line.Top, 2);
    }

    [Fact]
    public void A_doubled_line_of_the_fluent_API_is_two_lines()
    {
        var pdf = Fluent(t => t.Span("Two").Strikethrough().DecorationStyle(TextDecorationStyle.Doubled));

        Assert.Equal(2, Lines(pdf).Count);
    }

    [Fact]
    public void A_decoration_style_applies_to_the_spans_it_is_set_on()
    {
        var pdf = Fluent(t =>
        {
            t.Span("Plain ").Underline();
            t.Span("dotted").Underline().DecorationStyle(TextDecorationStyle.Dotted);
        });

        var lines = Lines(pdf);
        Assert.Single(lines, l => l.Width > 10);
        Assert.True(lines.Count > 5, "the second span is dotted");
    }

    [Fact]
    public void A_thickness_must_be_greater_than_zero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.DecorationThickness(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.DecorationThickness(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.UnderlineOffset(float.PositiveInfinity));
    }
}
