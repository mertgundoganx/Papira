using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// CSS gradients as PDF shadings. The boxes are 200 by 100 pixels, 150 by 75 points, and every number
/// asserted here is the one the CSS Images specification gives and Chrome prints: where the gradient line
/// starts and ends, how far a circle reaches, where the stops fall on the line.
/// </summary>
public class GradientTests
{
    private static PdfInspector Html(string html) =>
        Inspect(Generate(c => c.Html(html, settings => settings.BaseDirectory(Path.Combine(AppContext.BaseDirectory, "Assets")))));

    private static PdfInspector Box(string background) =>
        Html($"<div style='width:200px;height:100px;background:{background}'></div>");

    [Fact]
    public void A_linear_gradient_at_ninety_degrees_runs_from_the_left_edge_to_the_right()
    {
        var pdf = Box("linear-gradient(90deg, red, blue 50%, green)");

        Assert.Contains("/ShadingType 2", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/Coords[0 37.5 150 37.5]", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/C0[1 0 0]/C1[0 0 1]", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/C0[0 0 1]/C1[0 0.502 0]", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/Bounds[0.5 ]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_gradient_without_a_direction_runs_from_the_top_down()
    {
        var pdf = Box("linear-gradient(red, blue)");

        Assert.Contains("/Coords[75 0 75 75]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_gradient_toward_a_corner_runs_square_to_the_diagonal_through_the_other_two()
    {
        // Toward the top right of a box twice as wide as tall, the line leans 26.57 degrees from the
        // vertical and is |w sin a| + |h cos a| = 134.16 points long, centred on the box.
        var pdf = Box("linear-gradient(to top right, red, blue)");

        Assert.Contains("/Coords[45 97.5 105 -22.5]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Stops_given_as_lengths_fall_where_the_length_says_on_the_line()
    {
        // 50 pixels of a 200 pixel line is a quarter of it: the shading starts there, and the red before
        // it is the start colour carried on.
        var pdf = Box("linear-gradient(to right, red 50px, blue)");

        Assert.Contains("/Coords[37.5 37.5 150 37.5]/Extend[true true]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hint_bends_the_blend_between_two_stops()
    {
        // The middle colour sits at 30 % of the way, which a power of ln 0.5 / ln 0.3 puts there.
        var pdf = Box("linear-gradient(red, 30%, blue)");

        Assert.Contains("/N 0.576/C0[1 0 0]/C1[0 0 1]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_transparent_stop_fades_the_colour_through_a_soft_mask_rather_than_through_grey()
    {
        var pdf = Box("linear-gradient(red, transparent)");

        // The colour stays red all the way, as a browser blends the colour premultiplied by its alpha.
        Assert.Contains("/C0[1 0 0]/C1[1 0 0]", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/SMask<</Type/Mask/S/Luminosity", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/ColorSpace/DeviceGray/Coords[75 0 75 75]", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/C0[1]/C1[0]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void The_soft_mask_of_a_transparent_gradient_is_compressed_as_it_says()
    {
        var pdf = Box("linear-gradient(red, transparent)");

        // Every stream marked as compressed inflates; the mask's form once said so without being so.
        Assert.All(pdf.Streams(), stream => Assert.NotNull(stream));
        Assert.Contains("/CS/DeviceGray/I false/K false", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_radial_circle_reaches_the_farthest_corner_from_where_it_is_placed()
    {
        // From (37.5, 37.5) the farthest corner is (150, 75): sqrt(112.5² + 37.5²) = 118.585.
        var pdf = Box("radial-gradient(circle at 25% 50%, red, blue)");

        Assert.Contains("/ShadingType 3", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/Coords[37.5 37.5 0 37.5 37.5 118.585]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_radial_circle_of_a_stated_size_has_that_radius()
    {
        var pdf = Box("radial-gradient(circle 40px at center, red, blue)");

        Assert.Contains("/Coords[75 37.5 0 75 37.5 30]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void An_ellipse_is_a_circle_stretched_to_the_proportions_of_its_two_radii()
    {
        // closest-side from the centre: 75 points across and 37.5 down, drawn as a circle of the
        // horizontal radius squeezed to half its height.
        var pdf = Box("radial-gradient(closest-side, red, blue)");

        Assert.Matches(@"/Matrix\[1 0 0 -0.5 [\d.]+ [\d.]+\]/Shading<</ShadingType 3/ColorSpace/DeviceRGB/Coords\[75 37.5 0 75 37.5 75\]", pdf.Raw);
    }

    [Fact]
    public void A_repeating_gradient_repeats_its_stops_along_the_whole_line()
    {
        // Twenty pixels of red and blue, ten times over the hundred pixels of the box.
        var pdf = Box("repeating-linear-gradient(red 0 10px, blue 10px 20px)");

        Assert.Contains("/Bounds[0.1 0.2 0.3 0.4 0.5 0.6 0.7 0.8 0.9 ]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_repeating_radial_gradient_repeats_out_to_the_corner()
    {
        var pdf = Box("repeating-radial-gradient(circle, red 0 10px, blue 10px 20px)");

        Assert.Contains("/ShadingType 3", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/C0[0 0 1]/C1[0 0 1]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_conic_gradient_is_drawn_as_a_mesh_of_triangles()
    {
        var pdf = Box("conic-gradient(red, yellow, blue, red)");

        Assert.Contains("/ShadingType 4", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/BitsPerCoordinate 16", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Several_gradients_are_laid_over_each_other_and_over_the_colour()
    {
        var pdf = Box("linear-gradient(rgba(255,0,0,.5), transparent), radial-gradient(blue, green), #ff0");
        var page = pdf.PageContents()[0];

        // The colour first, then the last layer, then the first on top of it.
        var colour = page.IndexOf("1 1 0 rg", StringComparison.Ordinal);
        var radial = page.IndexOf("/Sh1 scn", StringComparison.Ordinal);
        var linear = page.IndexOf("/Sh2 scn", StringComparison.Ordinal);
        Assert.True(colour >= 0 && colour < radial && radial < linear, page);
        Assert.Contains("/ShadingType 3", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void The_old_prefixed_gradient_still_reads_its_side_as_where_it_starts()
    {
        var pdf = Box("-webkit-linear-gradient(left, red, blue)");

        Assert.Contains("/Coords[0 37.5 150 37.5]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_gradient_that_cannot_be_read_is_left_out()
    {
        var pdf = Box("linear-gradient(nonsense, )");

        Assert.DoesNotContain("/Shading", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_repeating_gradient_with_a_hair_thin_period_still_finishes()
    {
        var pdf = Html("<div style='width:200px;height:2000px;background:repeating-linear-gradient(red 0 0.01px, blue 0.01px 0.02px)'></div>");

        Assert.True(pdf.PageCount >= 1);
    }

    [Fact]
    public void A_fluent_gradient_places_its_stops_where_they_are_given()
    {
        var pdf = Inspect(Generate(c => c
            .Width(150).Height(75)
            .BackgroundLinearGradient(0, new GradientStop(0, Colors.Red), new GradientStop(0.25f, Colors.Blue), new GradientStop(1, Colors.Green))));

        // Zero degrees runs from left to right, as the fluent gradient always has.
        Assert.Contains("/Coords[0 37.5 150 37.5]", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("/Bounds[0.25 ]", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fluent_stop_with_an_opacity_fades_through_a_soft_mask()
    {
        var pdf = Inspect(Generate(c => c
            .Width(150).Height(75)
            .BackgroundLinearGradient(90, new GradientStop(0, Colors.Red), new GradientStop(1, Colors.Red, 0))));

        Assert.Contains("/SMask<</Type/Mask/S/Luminosity", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fluent_radial_gradient_takes_stops_too()
    {
        var pdf = Inspect(Generate(c => c
            .Width(150).Height(75)
            .BackgroundRadialGradient(new GradientStop(0, Colors.Red), new GradientStop(0.5f, Colors.Blue))));

        Assert.Contains("/ShadingType 3", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fluent_gradient_of_a_single_stop_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Generate(c => c.BackgroundLinearGradient(0, new GradientStop(0, Colors.Red))));
        Assert.Throws<ArgumentException>(() => Generate(c => c.BackgroundLinearGradient(
            0, new GradientStop(float.NaN, Colors.Red), new GradientStop(1, Colors.Blue))));
    }
}
