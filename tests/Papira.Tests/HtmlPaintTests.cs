using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// How a box of markup is painted: its borders in every style, its corners, its outline, its background
/// colour and images, its shadows, its opacity and blend mode, and how it is cut where it carries on over
/// a page. Each box was printed by Chrome beside Papira; the numbers asserted are where both put the
/// paint. The boxes are 200 by 100 pixels, 150 by 75 points, at the 40 point margin of the test page,
/// whose top edge is at 801.89.
/// </summary>
public class HtmlPaintTests
{
    private const string Size = "width:200px;height:100px";

    private static PdfInspector Html(string html) =>
        Inspect(Generate(c => c.Html(html, settings => settings.BaseDirectory(Path.Combine(AppContext.BaseDirectory, "Assets")))));

    private static PdfInspector Box(string style) => Html($"<div style='{Size};{style}'></div>");

    private static string Page(PdfInspector pdf) => pdf.PageContents()[0];

    private static int Count(string text, string pattern) => Regex.Count(text, Regex.Escape(pattern));

    // ---- borders ----

    [Fact]
    public void Dashes_are_twice_as_long_as_the_border_is_wide_and_spread_to_fill_each_side()
    {
        // A 3 point border: dashes of 6, and the gaps of nominally 3 stretched so that a whole number of
        // dashes runs from corner to corner of the 156 and 81 point sides.
        var page = Page(Box("border:4px dashed #f00"));

        Assert.Contains("[6 2.824] 0 d", page, StringComparison.Ordinal);
        Assert.Contains("[6 3.375] 0 d", page, StringComparison.Ordinal);
        Assert.Contains("0 J", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_thin_border_has_longer_dashes_as_it_does_in_chrome()
    {
        // Under 3 pixels Chrome draws dashes of three widths and gaps of two.
        var page = Page(Box("border:2px dashed #000"));

        Assert.Contains("[4.5 2.925] 0 d", page, StringComparison.Ordinal);
        Assert.Contains("[4.5 2.85] 0 d", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Dots_are_round_and_sit_one_in_each_corner()
    {
        var page = Page(Box("border:4px dotted #00f"));

        Assert.Contains("1 J", page, StringComparison.Ordinal);
        Assert.Contains("[0 5.885] 0 d", page, StringComparison.Ordinal);
        Assert.Contains("[0 6] 0 d", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_double_border_is_two_lines_of_a_third_of_its_width()
    {
        var page = Page(Box("border:6px double #000"));

        Assert.Contains(" 40 717.89 159 84 re 41.5 719.39 156 81 re f*", page, StringComparison.Ordinal);
        Assert.Contains(" 43 720.89 153 78 re 44.5 722.39 150 75 re f*", page, StringComparison.Ordinal);
    }

    [Fact]
    public void An_inset_border_is_dark_above_and_light_below_in_the_shades_chrome_picks()
    {
        // Chrome darkens a grey of 128 to 44 and lightens it to 212.
        var grey = Page(Box("border:4px inset #808080"));
        Assert.Contains("0.173 0.173 0.173 rg", grey, StringComparison.Ordinal);
        Assert.Contains("0.831 0.831 0.831 rg", grey, StringComparison.Ordinal);
        Assert.True(
            grey.IndexOf("0.173 0.173 0.173 rg", StringComparison.Ordinal) < grey.IndexOf("0.831 0.831 0.831 rg", StringComparison.Ordinal),
            "The top side comes first and is the dark one.");

        // Black has no shade to darken, so Chrome uses greys of 84 and 168 instead.
        var black = Page(Box("border:4px inset #000"));
        Assert.Contains("0.329 0.329 0.329 rg", black, StringComparison.Ordinal);
        Assert.Contains("0.659 0.659 0.659 rg", black, StringComparison.Ordinal);
    }

    [Fact]
    public void An_outset_border_is_light_above_and_dark_below()
    {
        var page = Page(Box("border:4px outset #808080"));

        Assert.True(
            page.IndexOf("0.831 0.831 0.831 rg", StringComparison.Ordinal) < page.IndexOf("0.173 0.173 0.173 rg", StringComparison.Ordinal),
            page);
    }

    [Fact]
    public void A_groove_is_drawn_in_both_shades_on_every_side()
    {
        var page = Page(Box("border:6px groove #808080"));

        // Two bands a side, each filled on its own; a band in the colour of the one before it does not set
        // the colour again.
        Assert.Equal(8, Count(page, " h f\n"));
        Assert.Contains("0.173 0.173 0.173 rg", page, StringComparison.Ordinal);
        Assert.Contains("0.831 0.831 0.831 rg", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_side_takes_its_own_colour()
    {
        var page = Page(Box("border:4px solid;border-color:#f00 #008000 #00f #ff0"));

        Assert.Contains("1 0 0 rg", page, StringComparison.Ordinal);
        Assert.Contains("0 0.502 0 rg", page, StringComparison.Ordinal);
        Assert.Contains("0 0 1 rg", page, StringComparison.Ordinal);
        Assert.Contains("1 1 0 rg", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_side_with_no_border_style_takes_no_room()
    {
        var plain = Html("<div style='height:20px'></div><p>sonra</p>");
        var none = Html("<div style='height:20px;border:10px none #f00'></div><p>sonra</p>");

        var after = (PdfInspector pdf) => pdf.TextRuns().Single(run => run.Text.Contains("sonra", StringComparison.Ordinal)).Y;
        Assert.Equal(after(plain), after(none), 0.01f);
        Assert.DoesNotContain("1 0 0 rg", Page(none), StringComparison.Ordinal);
    }

    [Fact]
    public void A_border_takes_the_colour_of_the_text_when_it_names_none()
    {
        var page = Page(Box("border:2px solid;color:#00f"));

        Assert.Contains("0 0 1 rg", page, StringComparison.Ordinal);
    }

    // ---- corners and the outline ----

    [Fact]
    public void Corners_can_be_elliptical_with_a_radius_for_each_direction()
    {
        // 10 and 20 pixels across, 5 down: the top edge runs from 7.5 points in to 15 points short.
        var page = Page(Box("border:2px solid #000;border-radius:10px 20px / 5px"));

        Assert.Contains("47.5 801.89 m 178 801.89 l 186.285 801.89 193 800.211 193 798.14 c", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_radius_of_half_the_box_makes_an_ellipse_of_it()
    {
        var page = Page(Box("border-radius:50%;background:#f00"));

        Assert.Contains("115 801.89 m 115 801.89 l 156.423 801.89 190 785.101 190 764.39 c", page, StringComparison.Ordinal);
    }

    [Fact]
    public void An_outline_is_drawn_outside_the_border_at_its_offset()
    {
        var page = Page(Box("outline:3px solid #0f0;outline-offset:4px"));

        Assert.Contains("0 1 0 rg", page, StringComparison.Ordinal);
        Assert.Contains("34.75 721.64 160.5 85.5 re 37 723.89 156 81 re f*", page, StringComparison.Ordinal);
    }

    // ---- shadows ----

    [Fact]
    public void A_sharp_shadow_inside_the_box_frames_its_padding()
    {
        // The hole is moved by the offset; everything around it within the box is shadow.
        var page = Page(Box("box-shadow:inset 5px 5px 0 #f00"));

        Assert.Contains("1 0 0 rg", page, StringComparison.Ordinal);
        Assert.Contains(" 31.5 718.39 167 92 re 43.75 723.14 150 75 re f*", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_drop_shadow_filter_on_an_opaque_box_is_cast_as_its_shadow()
    {
        var page = Page(Box("background:#fff;filter:drop-shadow(4px 4px 0 #f00)"));

        Assert.Contains("1 0 0 rg", page, StringComparison.Ordinal);
    }

    // ---- background images ----

    [Fact]
    public void A_repeated_picture_covers_the_box_and_is_embedded_once()
    {
        // A 64 pixel picture is 48 points: four across and two down, the last ones cut off at the edge.
        var pdf = Box("background:url(checker-palette.png) #ff0");
        var page = Page(pdf);

        Assert.Contains("1 1 0 rg", page, StringComparison.Ordinal);
        Assert.Contains("q 48 0 0 48 40 753.89 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Contains("q 48 0 0 48 184 705.89 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Equal(8, Count(page, "/I1 Do"));
        Assert.Equal(1, Count(pdf.Raw, "/ColorSpace[/Indexed"));
    }

    [Fact]
    public void Many_small_tiles_are_laid_as_a_tiling_pattern()
    {
        var pdf = Box("background:url(checker-palette.png) 0 0 / 8px");

        Assert.Contains("/PatternType 1/PaintType 1/TilingType 1/BBox[0 0 6 6]/XStep 6/YStep 6", pdf.Raw, StringComparison.Ordinal);
        Assert.Equal(1, Count(pdf.Raw, "/ColorSpace[/Indexed"));
    }

    [Fact]
    public void A_picture_is_placed_from_the_edges_the_position_names()
    {
        // 32 pixels wide, 10 from the right and 20 from the bottom.
        var page = Page(Box("background:url(checker-palette.png) no-repeat right 10px bottom 20px / 32px auto"));

        Assert.Contains("q 24 0 0 24 158.5 741.89 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Equal(1, Count(page, "/I1 Do"));
    }

    [Fact]
    public void The_shorthand_reads_position_size_and_colour_together()
    {
        // contain: as large as fits, 75 points square, in the middle of the 150 point width.
        var page = Page(Box("background:url(checker-palette.png) no-repeat center / contain #ff0"));

        Assert.Contains("1 1 0 rg", page, StringComparison.Ordinal);
        Assert.Contains("q 75 0 0 75 77.5 726.89 cm /I1 Do Q", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_picture_can_cover_the_box()
    {
        // 150 points square to cover 150 by 75, centred: half of the 75 left over sticks out above.
        var page = Page(Box("background:url(checker-palette.png) no-repeat center / cover"));

        Assert.Contains("q 150 0 0 150 40 689.39 cm /I1 Do Q", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Round_scales_the_tiles_until_a_whole_number_fits()
    {
        // 200 / 64 rounds to 3 tiles of 66.7 pixels, 100 / 64 to 2 of 50.
        var page = Page(Box("background:url(checker-palette.png) round"));

        Assert.Contains("q 50 0 0 37.5 40 764.39 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Equal(6, Count(page, "/I1 Do"));
    }

    [Fact]
    public void Space_spreads_whole_tiles_with_the_room_between_them()
    {
        // Three whole tiles across with 4 pixels between them; only one fits down, at the top.
        var page = Page(Box("background:url(checker-palette.png) space"));

        Assert.Contains("q 48 0 0 48 40 753.89 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Contains("q 48 0 0 48 91 753.89 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Contains("q 48 0 0 48 142 753.89 cm /I1 Do Q", page, StringComparison.Ordinal);
        Assert.Equal(3, Count(page, "/I1 Do"));
    }

    [Fact]
    public void Origin_and_clip_can_both_be_the_content_box()
    {
        var page = Page(Box("padding:10px;background:#ff0 url(checker-palette.png) no-repeat content-box;background-clip:content-box"));

        // The colour stops at the content, and the picture starts at its corner.
        Assert.Contains("1 1 0 rg\n 47.5 719.39 150 75 re f", page, StringComparison.Ordinal);
        Assert.Contains("q 48 0 0 48 47.5 746.39 cm /I1 Do Q", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Layers_are_painted_from_the_last_to_the_first_over_the_colour()
    {
        var page = Page(Box("background:url(checker-palette.png) repeat-x, linear-gradient(red, blue) #ff0"));

        var colour = page.IndexOf("1 1 0 rg", StringComparison.Ordinal);
        var gradient = page.IndexOf("/Sh1 scn", StringComparison.Ordinal);
        var picture = page.IndexOf("/I1 Do", StringComparison.Ordinal);
        Assert.True(colour >= 0 && colour < gradient && gradient < picture, page);
        Assert.Equal(4, Count(page, "/I1 Do"));
    }

    [Fact]
    public void A_drawing_can_be_a_background_too()
    {
        var plain = Page(Box("background:#fff"));
        var drawn = Page(Box("background:url(logo.svg) no-repeat #fff"));

        Assert.True(drawn.Length > plain.Length + 50, drawn);
    }

    [Fact]
    public void A_background_follows_the_rounded_corners()
    {
        var page = Page(Box("border-radius:20px;background:url(checker-palette.png)"));

        // The tiles are drawn inside a clip of the rounded box, which curves.
        Assert.Matches(@" c [^\n]* h W n", page);
    }

    [Fact]
    public void A_picture_that_cannot_be_found_is_left_out()
    {
        var page = Page(Box("background:url(missing.png) #ff0"));

        Assert.Contains("1 1 0 rg", page, StringComparison.Ordinal);
        Assert.DoesNotContain(" Do", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Thousands_of_layers_and_hair_thin_tiles_still_finish()
    {
        var layers = string.Join(", ", Enumerable.Repeat("url(checker-palette.png) 0 0 / 0.01px", 2000));
        var pdf = Box($"background:{layers}");

        Assert.Equal(1, pdf.PageCount);
    }

    // ---- background images with the fluent API ----

    private static string Fluent(Action<BackgroundImageDescriptor>? configure) =>
        Page(Inspect(Generate(c => c.Width(150).Height(75).BackgroundImage(Image.FromFile(Asset("checker-palette.png")), configure))));

    [Fact]
    public void A_fluent_background_picture_covers_the_box_by_default()
    {
        Assert.Contains("q 150 0 0 150 40 689.39 cm /I1 Do Q", Fluent(null), StringComparison.Ordinal);
    }

    [Fact]
    public void A_fluent_background_picture_can_keep_its_size_and_sit_in_a_corner()
    {
        // 64 pixels are 48 points; at the bottom left of the box.
        var page = Fluent(d => d.OriginalSize().Position(0, 1));

        Assert.Contains("q 48 0 0 48 40 726.89 cm /I1 Do Q", page, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fluent_background_picture_can_be_repeated_at_a_size_of_its_own()
    {
        var pdf = Inspect(Generate(c => c.Width(150).Height(75)
            .BackgroundImage(Image.FromFile(Asset("checker-palette.png")), d => d.Size(10, 10).Repeat())));

        Assert.Contains("/BBox[0 0 10 10]/XStep 10/YStep 10", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fluent_background_can_be_a_drawing()
    {
        var plain = Page(Inspect(Generate(c => c.Width(150).Height(75).Background(Colors.Blue))));
        var drawn = Page(Inspect(Generate(c => c.Width(150).Height(75)
            .BackgroundImage(SvgImage.FromFile(Asset("logo.svg")), d => d.FitArea()))));

        Assert.True(drawn.Length > plain.Length + 50, drawn);
    }

    // ---- opacity, blending, visibility ----

    [Fact]
    public void Opacity_lays_the_box_and_what_it_holds_down_as_one_group()
    {
        var pdf = Html("<div style='width:100px;height:20px;background:#f00;opacity:.5'><div style='background:#00f;height:10px'></div></div>");

        // Drawn into a form and laid down once at half strength, so the blue does not show the red through it.
        Assert.Contains("/GS1 gs /Fm1 Do", Page(pdf), StringComparison.Ordinal);
        Assert.Contains("/GS1<</ca 0.5/CA 0.5>>", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/Group<</Type/Group/S/Transparency/CS/DeviceRGB/I true/K false>>", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Opacity_and_the_opacity_filter_multiply()
    {
        var pdf = Html("<div style='width:100px;height:20px;background:#f00;opacity:.5;filter:opacity(50%)'></div>");

        Assert.Contains("/ca 0.25/CA 0.25", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_blend_mode_is_written_as_the_pdf_one_of_the_same_name()
    {
        var pdf = Html("<div style='background:#f80'><div style='width:100px;height:20px;background:#0ff;mix-blend-mode:multiply'></div></div>");

        Assert.Contains("/BM/Multiply", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hidden_box_keeps_its_place_and_shows_nothing()
    {
        var shown = Html("<div style='height:30px;background:#f00'>gizli</div><p>sonra</p>");
        var hidden = Html("<div style='height:30px;background:#f00;visibility:hidden'>gizli <a href='https://example.com/'>bag</a></div><p>sonra</p>");

        var after = (PdfInspector pdf) => pdf.TextRuns().Single(run => run.Text.Contains("sonra", StringComparison.Ordinal)).Y;
        Assert.Equal(after(shown), after(hidden), 0.01f);
        Assert.DoesNotContain("gizli", hidden.ExtractText(), StringComparison.Ordinal);
        Assert.DoesNotContain("1 0 0 rg", Page(hidden), StringComparison.Ordinal);
        Assert.DoesNotContain("/Subtype/Link", hidden.Raw, StringComparison.Ordinal);
    }

    // ---- boxes over pages ----

    [Fact]
    public void A_box_carried_over_a_page_is_cut_at_the_fold_as_chrome_cuts_it()
    {
        // Chrome paints one box sliced across the pages: no border at the fold, and a gradient that
        // carries on where it left off rather than starting again.
        var pdf = Html(
            "<div style='height:600px'></div>" +
            "<div style='width:200px;height:900px;border:6px solid #f00;border-radius:20px;background:linear-gradient(#f00, #00f)'></div>");
        var pages = pdf.PageContents();

        Assert.Equal(2, pdf.PageCount);

        // On both pages the gradient line is the height of the whole padding box, 900 pixels, and on the
        // second it starts above the page by as much as the first page showed. Under the plain border
        // one shading a page is enough.
        var lines = Regex.Matches(pdf.Raw, @"/ShadingType 2/ColorSpace/DeviceRGB/Coords\[[\d.]+ (?<from>-?[\d.]+) [\d.]+ (?<to>-?[\d.]+)\]")
            .Select(match => (From: float.Parse(match.Groups["from"].Value, CultureInfo.InvariantCulture), To: float.Parse(match.Groups["to"].Value, CultureInfo.InvariantCulture)))
            .ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, line => Assert.Equal(675, line.To - line.From, 0.01f));
        Assert.True(lines[1].From < -300, $"{lines[1].From}");

        // Each page is cut to the band of the page the box takes there.
        Assert.All(pages, page => Assert.Contains("re W n", page, StringComparison.Ordinal));
    }
}
