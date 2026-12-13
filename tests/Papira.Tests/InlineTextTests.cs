using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Text set off its baseline or spaced its own way within a line: subscripts and superscripts,
/// vertical-align for text and for the pictures and boxes in a line, word spacing, indents, justified
/// lines, shadows, small capitals, kerning and quotation marks. Every page was printed with Chrome as
/// well, in the default font at 16 px; the places asserted are the ones Chrome puts the text at.
/// </summary>
public class InlineTextTests
{
    /// <summary>The top left corner of the content of a test page, in PDF coordinates.</summary>
    private const float Left = 40, Top = 841.89f - 40;

    private static PdfInspector Html(string html) =>
        Inspect(Generate(c => c.Html(html, settings => settings.BaseDirectory(Path.Combine(AppContext.BaseDirectory, "Assets")))));

    private static PdfInspector Fluent(Action<TextDescriptor> text) => Inspect(Generate(c => c.Text(text)));

    /// <summary>The glyph runs of the first page, in drawing order, with the size of the font they are drawn in.</summary>
    private static List<(float X, float Y, float Size, string Text)> Runs(PdfInspector pdf)
    {
        var sizes = new List<float>();
        var size = 0f;
        foreach (Match match in Regex.Matches(
            pdf.PageContents()[0],
            @"/\w+ (?<size>[\d.]+) Tf|1 0 0(?:\.2)? 1 -?[\d.]+ -?[\d.]+ Tm (?:<[0-9A-F]*> Tj|\[[^\]]*\] TJ)"))
        {
            if (match.Groups["size"].Success)
                size = float.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture);
            else
                sizes.Add(size);
        }

        var runs = pdf.TextRuns().Where(run => run.Page == 0).ToList();
        Assert.Equal(runs.Count, sizes.Count);
        return [.. runs.Select((run, i) => (run.X, run.Y, sizes[i], run.Text))];
    }

    private static (float X, float Y, float Size, string Text) Run(PdfInspector pdf, string text, int index = 0)
    {
        var runs = Runs(pdf).Where(r => r.Text.Contains(text, StringComparison.Ordinal)).ToList();
        Assert.True(runs.Count > index, $"'{text}' was not drawn. Drawn: {string.Join(" | ", Runs(pdf).Select(r => r.Text))}");
        return runs[index];
    }

    /// <summary>The bottom of every picture drawn on the first page, in PDF coordinates.</summary>
    private static List<float> PictureBottoms(PdfInspector pdf) =>
        [.. Regex.Matches(pdf.PageContents()[0], @"q [-\d.]+ [-\d.]+ [-\d.]+ [-\d.]+ [-\d.]+ (?<y>-?[\d.]+) cm /\w+ Do Q")
            .Select(m => float.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture))];

    // ---- subscripts and superscripts ----

    [Fact]
    public void A_subscript_and_a_superscript_are_smaller_and_shifted_as_Chrome_shifts_them()
    {
        var pdf = Html("<div>A1 H<sub>2</sub>O x<sup>2</sup></div><div>A2 next</div>");

        var line = Run(pdf, "A1");
        var sub = Run(pdf, "2", 0);
        var sup = Run(pdf, "2", 1);

        Assert.Equal(10, sub.Size, 2);
        Assert.Equal(10, sup.Size, 2);

        // A fifth of the parent's 16 px and a pixel more down, a third and a pixel more up, in 64ths of a pixel.
        Assert.Equal(-3.14f, sub.Y - line.Y, 2);
        Assert.Equal(4.75f, sup.Y - line.Y, 2);

        // The superscript makes room for itself above the line.
        Assert.Equal(Top - 14.5f, line.Y, 2);

        // Chrome sets the following line 17.75 pt lower; it rounds the height of a line in a way of its own.
        Assert.Equal(17.75f, line.Y - Run(pdf, "A2").Y, 0.5f);
    }

    [Fact]
    public void Small_and_big_change_the_size_by_a_step()
    {
        var pdf = Html("<div><small>small</small> <big>big</big></div>");

        Assert.Equal(10, Run(pdf, "small").Size, 2);
        Assert.Equal(14.4f, Run(pdf, "big").Size, 2);
    }

    // ---- vertical-align of text ----

    [Fact]
    public void Text_is_aligned_to_the_middle_the_text_top_and_the_text_bottom_of_its_parent()
    {
        var pdf = Html(
            "<div>A3 <span style='font-size:10px;vertical-align:middle'>mid</span> " +
            "<span style='font-size:10px;vertical-align:text-top'>tt</span> " +
            "<span style='font-size:10px;vertical-align:text-bottom'>tb</span></div>");

        var line = Run(pdf, "A3").Y;
        Assert.Equal(7.5f, Run(pdf, "mid").Size, 2);
        Assert.Equal(0.04f, Run(pdf, "mid").Y - line, 0.02f);
        Assert.Equal(4.5f, Run(pdf, "tt").Y - line, 2);
        Assert.Equal(-0.75f, Run(pdf, "tb").Y - line, 2);
    }

    [Fact]
    public void A_length_raises_the_text_and_a_percentage_moves_it_by_a_share_of_the_line_height()
    {
        var pdf = Html("<div>A4 <span style='vertical-align:5px'>up</span> <span style='vertical-align:-50%'>down</span></div>");

        var line = Run(pdf, "A4").Y;
        Assert.Equal(3.75f, Run(pdf, "up").Y - line, 2);
        Assert.Equal(-7.12f, Run(pdf, "down").Y - line, 1);
    }

    [Fact]
    public void Text_is_aligned_to_the_top_and_the_bottom_of_the_line()
    {
        var pdf = Html(
            "<div>A5 <span style='font-size:10px;vertical-align:top'>top</span></div>" +
            "<div>A6 <span style='font-size:10px;vertical-align:bottom'>bot</span><span style='font-size:30px'>B</span></div>");

        Assert.Equal(4.5f, Run(pdf, "top").Y - Run(pdf, "A5").Y, 2);
        Assert.Equal(-3f, Run(pdf, "bot").Y - Run(pdf, "A6").Y, 2);
    }

    [Fact]
    public void A_malformed_vertical_align_leaves_the_text_on_the_baseline()
    {
        var pdf = Html("<div>A7 <span style='vertical-align:banana'>x</span></div>");

        Assert.Equal(Run(pdf, "A7").Y, Run(pdf, "x").Y, 2);
    }

    // ---- vertical-align of pictures and boxes ----

    [Theory]
    [InlineData("baseline", 0)]
    [InlineData("middle", -4.5f)]
    [InlineData("text-top", -3)]
    [InlineData("top", -3)]
    public void A_picture_in_a_line_is_aligned_as_Chrome_aligns_it(string align, float bottom)
    {
        var pdf = Html($"<div>B1 <img src='circle-rgba.png' style='width:20px;height:20px;vertical-align:{align}'> m</div>");

        Assert.Equal(bottom, Assert.Single(PictureBottoms(pdf)) - Run(pdf, "B1").Y, 1);
    }

    [Fact]
    public void A_box_aligned_to_the_middle_sits_on_the_middle_of_the_line()
    {
        var pdf = Html("<div>B5 <span style='display:inline-block;vertical-align:middle;font-size:10px'>ib</span> x</div>");

        Assert.Equal(Run(pdf, "B5").Y, Run(pdf, "ib").Y, 1);
    }

    // ---- spacing ----

    // A line set flush right starts where its width says, which shows how wide spacing made it.

    [Fact]
    public void Word_spacing_widens_every_space()
    {
        var pdf = Html("<div style='width:200px;text-align:right;word-spacing:10px'>S1 one two three</div>");

        Assert.Equal(150 - 113.26f, Run(pdf, "S1").X - Left, 1);
    }

    [Fact]
    public void Letter_spacing_in_ems_is_measured_in_the_size_of_the_text_it_spaces()
    {
        var pdf = Html("<div style='font-size:20px'><span style='letter-spacing:0.5em;font-size:10px'>T1 em</span></div>");

        // Half of 10 px between every two letters.
        Assert.Contains("3.75 Tc", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Text_indent_moves_the_first_line_only()
    {
        var pdf = Html("<div style='width:200px;text-indent:30px'>S2 alpha beta gamma delta epsilon zeta eta theta iota kappa</div>");

        Assert.Equal(22.5f, Run(pdf, "S2").X - Left, 2);
        Assert.Equal(0, Run(pdf, "delta").X - Left, 2);
    }

    [Fact]
    public void A_negative_indent_hangs_the_first_line_out_of_the_others()
    {
        var pdf = Html("<div style='width:200px;text-indent:-20px;padding-left:20px'>S3 alpha beta gamma delta epsilon zeta eta theta</div>");

        Assert.Equal(0, Run(pdf, "S3").X - Left, 2);
        Assert.Equal(15, Run(pdf, "epsilon").X - Left, 2);
    }

    [Fact]
    public void An_indent_in_percent_is_a_share_of_the_width_of_the_block()
    {
        var pdf = Html("<div style='width:200px;text-indent:10%'>S4 alpha beta</div>");

        Assert.Equal(15, Run(pdf, "S4").X - Left, 2);
    }

    // ---- justified lines ----

    private const string Justified = "S5 alpha beta gamma delta epsilon zeta eta theta iota kappa lambda";

    [Fact]
    public void A_justified_line_spreads_its_words_to_both_edges_but_the_last_line_does_not()
    {
        var pdf = Html($"<div style='width:200px;text-align:justify'>{Justified}</div>");

        Assert.Equal(18.72f, Run(pdf, "alpha").X - Left, 1);
        Assert.Equal(130.16f, Run(pdf, "iota").X - Left, 1);
        Assert.Equal(0, Run(pdf, "kappa").X - Left, 2);
        Assert.Equal(Run(pdf, "kappa").Y, Run(pdf, "lambda").Y, 2);
        Assert.Contains(Runs(pdf), r => r.Text.Contains("kappa lambda", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_align_last_justifies_the_last_line_too()
    {
        var pdf = Html($"<div style='width:200px;text-align:justify;text-align-last:justify'>{Justified}</div>");

        Assert.Equal(0, Run(pdf, "kappa").X - Left, 2);
        Assert.Equal(111.93f, Run(pdf, "lambda").X - Left, 1);
    }

    [Fact]
    public void Text_align_last_aligns_the_last_line_on_its_own()
    {
        var pdf = Html($"<div style='width:200px;text-align:justify;text-align-last:right'>{Justified}</div>");

        Assert.Equal(77.38f, Run(pdf, "kappa").X - Left, 1);
        Assert.Equal(18.72f, Run(pdf, "alpha").X - Left, 1);
    }

    // ---- shadows ----

    [Fact]
    public void A_text_shadow_draws_the_text_again_under_it_offset_and_in_its_colour()
    {
        var pdf = Html("<div style='text-shadow:2px 3px red'>T2 shadow</div>");

        var shadow = Run(pdf, "T2", 0);
        var text = Run(pdf, "T2", 1);
        Assert.Equal(1.5f, shadow.X - text.X, 2);
        Assert.Equal(-2.25f, shadow.Y - text.Y, 2);

        var content = pdf.PageContents()[0];
        Assert.True(
            content.IndexOf("1 0 0 rg", StringComparison.Ordinal) < content.IndexOf("0 0 0 rg", content.IndexOf("1 0 0 rg", StringComparison.Ordinal), StringComparison.Ordinal),
            "the shadow is drawn in red before the text is drawn in black");
    }

    [Fact]
    public void A_shadow_of_a_colour_that_is_not_opaque_is_drawn_see_through()
    {
        var pdf = Html("<div style='text-shadow:2px 3px 4px rgba(0,0,0,.5)'>T3 blur</div>");

        Assert.Equal(2, Runs(pdf).Count(r => r.Text.Contains("T3", StringComparison.Ordinal)));
        Assert.Contains("/ca 0.5", pdf.Raw, StringComparison.Ordinal);
    }

    // ---- font variants and kerning ----

    [Fact]
    public void Small_caps_draw_the_lowercase_letters_as_smaller_capitals()
    {
        var pdf = Html("<div style='font-variant:small-caps'>T4 Small Caps</div>");

        Assert.Equal(12, Run(pdf, "T4 S").Size, 2);
        Assert.Equal(8.25f, Run(pdf, "MALL").Size, 2);
        Assert.Equal(56.43f, Run(pdf, "APS").X - Left, 1);
    }

    [Fact]
    public void All_small_caps_draw_the_capitals_small_as_well()
    {
        var pdf = Html("<div style='font-variant-caps:all-small-caps'>T5 All Small</div>");

        Assert.All(Runs(pdf), run => Assert.Equal(8.25f, run.Size, 2));
        Assert.Equal("T5 ALL SMALL", string.Concat(Runs(pdf).Select(r => r.Text)));
    }

    [Fact]
    public void Font_kerning_none_sets_the_letters_without_their_kerning()
    {
        var kerned = Html("<div style='width:200px;text-align:right'>T7 AVATAR Ty</div>");
        var unkerned = Html("<div style='width:200px;text-align:right;font-kerning:none'>T7 AVATAR Ty</div>");

        Assert.Equal(150 - 75.78f, Run(kerned, "T7").X - Left, 1);
        Assert.Equal(150 - 80.56f, Run(unkerned, "T7").X - Left, 1);
        Assert.DoesNotMatch(@"\] TJ", unkerned.PageContents()[0]);
    }

    [Fact]
    public void Kerning_of_the_fluent_API_is_written_for_text_shaped_with_font_features()
    {
        var plain = Fluent(t => t.Span("AVATAR"));
        var featured = Fluent(t => t.Span("AVATAR").Style(TextStyle.Default.FontFeatures("tnum")));

        Assert.Matches(@"\] TJ", featured.PageContents()[0]);
        Assert.Equal(
            Regex.Match(plain.PageContents()[0], @"\[[^\]]*\] TJ").Value,
            Regex.Match(featured.PageContents()[0], @"\[[^\]]*\] TJ").Value);
    }

    // ---- quotation marks ----

    [Fact]
    public void A_quotation_is_set_in_quotation_marks_and_one_inside_it_in_the_inner_ones()
    {
        var pdf = Html("<div><q>U3 quoted <q>inner</q></q></div>");

        Assert.Equal("“U3 quoted ‘inner’”", string.Concat(Runs(pdf).Select(r => r.Text)));
    }

    [Fact]
    public void A_quotation_takes_the_marks_of_the_language_around_it()
    {
        var pdf = Html("<p lang='de'>de=<q>a<q>b</q>c</q>|</p><p lang='fr'>fr=<q>a</q></p><p>en=<q lang='de'>a</q></p>");

        var lines = Runs(pdf).GroupBy(r => r.Y).Select(g => string.Concat(g.Select(r => r.Text))).ToList();
        Assert.Equal(["de=„a‚b‘c“|", "fr=«a»", "en=“a”"], lines);
    }

    [Fact]
    public void The_quotes_property_sets_the_marks()
    {
        var pdf = Html("<div style='quotes:\"<\" \">\" \"(\" \")\"'><q>a<q>b</q></q></div>");

        Assert.Equal("<a(b)>", string.Concat(Runs(pdf).Select(r => r.Text)));
    }

    // ---- the fluent API ----

    [Fact]
    public void A_subscript_of_the_fluent_API_is_smaller_and_below_the_baseline()
    {
        var pdf = Fluent(t =>
        {
            t.Span("H");
            t.Span("2").Subscript();
            t.Span("O x");
            t.Span("3").Superscript();
        });

        var line = Run(pdf, "H");
        var sub = Run(pdf, "2");
        var sup = Run(pdf, "3");
        Assert.True(sub.Size < line.Size && sup.Size < line.Size, "subscripts and superscripts are smaller");
        Assert.True(sub.Y < line.Y, "a subscript is below the baseline");
        Assert.True(sup.Y > line.Y, "a superscript is above the baseline");
    }

    [Fact]
    public void A_baseline_shift_raises_the_text_by_as_many_points()
    {
        var pdf = Fluent(t =>
        {
            t.Span("base ");
            t.Span("up").BaselineShift(5);
            t.Span(" down").BaselineShift(-2);
        });

        var line = Run(pdf, "base");
        Assert.Equal(5, Run(pdf, "up").Y - line.Y, 2);
        Assert.Equal(-2, Run(pdf, "down").Y - line.Y, 2);
        Assert.Equal(line.Size, Run(pdf, "up").Size, 2);
    }

    [Fact]
    public void A_baseline_shift_makes_room_for_itself_in_the_line()
    {
        var plain = Fluent(t => t.Span("base"));
        var raised = Fluent(t =>
        {
            t.Span("base ");
            t.Span("up").BaselineShift(5);
        });

        Assert.Equal(5, Run(plain, "base").Y - Run(raised, "base").Y, 2);
    }

    [Fact]
    public void Word_spacing_of_the_fluent_API_widens_the_spaces_of_its_span()
    {
        var plain = Fluent(t => t.Span("one two three"));
        var spaced = Fluent(t => t.Span("one two three").WordSpacing(10));

        var width = Regex.Match(plain.PageContents()[0], @"\[[^\]]*\] TJ|<[0-9A-F]*> Tj").Value;
        Assert.NotEqual(width, Regex.Match(spaced.PageContents()[0], @"\[[^\]]*\] TJ|<[0-9A-F]*> Tj").Value);
        Assert.Contains("-833", spaced.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Shifts_and_spacings_must_be_finite()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.BaselineShift(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => TextStyle.Default.WordSpacing(float.PositiveInfinity));
    }
}
