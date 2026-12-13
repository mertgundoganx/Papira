using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// CSS transforms and their fluent counterparts. A transform moves what a box draws and not the room the
/// box takes, so the boxes around it stay where they were. The boxes are 100 by 20 pixels, 75 by 15
/// points, set at the 40 point margin of the test page; every corner asserted here is where Chrome
/// prints it.
/// </summary>
public class TransformTests
{
    private const string Box = "width:100px;height:20px;background:#00f";

    private static PdfInspector Html(string html) =>
        Inspect(Generate(c => c.Html(html, settings => settings.BaseDirectory(Path.Combine(AppContext.BaseDirectory, "Assets")))));

    private static string Page(PdfInspector pdf) => pdf.PageContents()[0];

    /// <summary>The page rectangle of the first link, as Left, Bottom, Right, Top.</summary>
    private static float[] LinkRectangle(PdfInspector pdf)
    {
        var match = Regex.Match(pdf.Raw, @"/Subtype/Link[^>]*?/Rect\[(?<r>[^\]]+)\]");
        Assert.True(match.Success, "No link was written.");
        return [.. match.Groups["r"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => float.Parse(value, CultureInfo.InvariantCulture))];
    }

    [Fact]
    public void A_box_turned_a_quarter_turn_stands_upright_about_its_centre()
    {
        // The centre (77.5, 794.39) stays put; the 75 by 15 box now stands 15 wide and 75 tall.
        var pdf = Html($"<div style='{Box};transform:rotate(90deg)'></div>");

        Assert.Contains("85 831.89 m 85 756.89 l 70 756.89 l 70 831.89 l h f", Page(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_in_a_turned_box_is_turned_with_it()
    {
        var pdf = Html("<div style='width:100px;height:20px;transform:rotate(90deg)'>yazi</div>");

        // Clockwise on the page: the text runs downwards.
        Assert.Matches(@"0 -1 1 0 [\d.]+ [\d.]+ Tm", Page(pdf));
    }

    [Fact]
    public void A_transform_does_not_move_what_comes_after_the_box()
    {
        var plain = Html("<div style='height:40px'>kutu</div><p>sonra</p>");
        var scaled = Html("<div style='height:40px;transform:scale(2) rotate(30deg)'>kutu</div><p>sonra</p>");

        var after = (PdfInspector pdf) => pdf.TextRuns().Single(run => run.Text.Contains("sonra", StringComparison.Ordinal));
        Assert.Equal(after(plain).X, after(scaled).X, 0.01f);
        Assert.Equal(after(plain).Y, after(scaled).Y, 0.01f);
    }

    [Fact]
    public void Functions_apply_from_the_last_to_the_first()
    {
        // Turned first and then moved: the move of 10 pixels runs along the turned axis, downwards.
        var turned = Html($"<div style='{Box};transform:rotate(0.25turn) translate(10px)'></div>");
        var moved = Html($"<div style='{Box};transform:translate(10px) rotate(90deg)'></div>");

        Assert.Contains("85 824.39 m 85 749.39 l 70 749.39 l 70 824.39 l h f", Page(turned), StringComparison.Ordinal);
        Assert.Contains("92.5 831.89 m 92.5 756.89 l 77.5 756.89 l 77.5 831.89 l h f", Page(moved), StringComparison.Ordinal);
    }

    [Fact]
    public void The_origin_of_a_transform_can_be_moved_to_a_corner()
    {
        // Turned about its top left corner, the box swings down and to the left of the margin.
        var pdf = Html($"<div style='{Box};transform:rotate(90deg);transform-origin:0 0'></div>");

        Assert.Contains("40 801.89 m 40 726.89 l 25 726.89 l 25 801.89 l h f", Page(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_percentage_moves_the_box_by_a_share_of_its_own_size()
    {
        var pdf = Html($"<div style='{Box};transform:translate(50%, 100%)'></div>");

        // Half its width across and its whole height down.
        Assert.Contains("77.5 771.89 75 15 re f", Page(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_matrix_is_applied_as_it_is_written()
    {
        var pdf = Html($"<div style='{Box};transform:matrix(1, 0, 0, 1, 20, 0)'></div>");

        Assert.Contains("55 786.89 75 15 re f", Page(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_slanted_box_leans_about_its_centre()
    {
        // skewX(45deg) moves the top edge 7.5 points left and the bottom edge 7.5 points right.
        var pdf = Html($"<div style='{Box};transform:skewX(45deg)'></div>");

        Assert.Contains("32.5 801.89 m 107.5 801.89 l 122.5 786.89 l 47.5 786.89 l h f", Page(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_turn_out_of_the_page_is_flattened_onto_it()
    {
        // Turned 60 degrees about the horizontal axis, the box looks half as tall from the front.
        var pdf = Html($"<div style='{Box};transform:rotateX(60deg)'></div>");

        Assert.Contains("40 790.64 75 7.5 re f", Page(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void Functions_of_depth_alone_change_nothing()
    {
        var plain = Html($"<div style='{Box}'></div>");
        var deep = Html($"<div style='{Box};transform:translateZ(40px) perspective(100px)'></div>");

        Assert.Equal(Page(plain), Page(deep));
    }

    [Fact]
    public void A_transform_that_cannot_be_read_is_left_out()
    {
        var plain = Html($"<div style='{Box}'></div>");
        var broken = Html($"<div style='{Box};transform:rotate(banana) scale('></div>");

        Assert.Equal(Page(plain), Page(broken));
    }

    [Fact]
    public void A_transform_of_thousands_of_functions_still_finishes()
    {
        var functions = string.Concat(Enumerable.Repeat("rotate(1deg) ", 5000));
        var pdf = Html($"<div style='{Box};transform:{functions}'></div>");

        Assert.Equal(1, pdf.PageCount);
    }

    [Fact]
    public void A_picture_in_a_turned_box_is_drawn_through_the_turn()
    {
        var pdf = Html("<div style='width:64px;transform:rotate(90deg)'><img src='checker-palette.png' style='display:block'></div>");

        Assert.Matches(@"q 0 -48 48 0 [\d.]+ [\d.]+ cm /I\d+ Do Q", Page(pdf));
    }

    [Fact]
    public void A_link_in_a_slanted_box_covers_all_of_it()
    {
        // 100 by 50 points slanted 45 degrees: the top edge moves 25 points left, the bottom 25 right.
        var pdf = Inspect(Generate(c => c
            .Width(100).Height(50)
            .Skew(45, 0)
            .Hyperlink("https://example.com/")
            .Height(50)
            .Background(Colors.Blue)));

        var rectangle = LinkRectangle(pdf);
        Assert.Equal([15f, 751.89f, 165f, 801.89f], rectangle);
    }

    [Fact]
    public void A_link_in_a_turned_box_covers_every_corner_of_it()
    {
        // 100 by 50 points turned 45 degrees about (90, 776.89) reaches 75 × cos 45° = 53.03 points out
        // on every side; two opposite corners alone would give a box too narrow and too short.
        var pdf = Inspect(Generate(c => c
            .Width(100).Height(50)
            .Rotate(45)
            .Hyperlink("https://example.com/")
            .Height(50)
            .Background(Colors.Blue)));

        var rectangle = LinkRectangle(pdf);
        Assert.Equal(36.967f, rectangle[0], 0.01f);
        Assert.Equal(723.857f, rectangle[1], 0.01f);
        Assert.Equal(143.033f, rectangle[2], 0.01f);
        Assert.Equal(829.923f, rectangle[3], 0.01f);
    }

    [Fact]
    public void A_link_in_a_turned_box_of_markup_covers_where_the_text_went()
    {
        var pdf = Html("<div style='width:100px;height:100px;transform:rotate(45deg)'><a href='https://example.com/'>baglanti</a></div>");

        // The words start near the top left corner of the box, which the turn carries up and to the right
        // of the centre (77.5, 764.39); the link holds the whole slanted run and so is wider than the run
        // is tall.
        var rectangle = LinkRectangle(pdf);
        Assert.True(rectangle[0] < 77.5f && rectangle[2] > 77.5f, string.Join(' ', rectangle));
        Assert.True(rectangle[3] > 801.89f, string.Join(' ', rectangle));
        Assert.True(rectangle[3] - rectangle[1] > 20, string.Join(' ', rectangle));
    }

    [Fact]
    public void A_fluent_translation_moves_the_content_and_not_the_room_it_takes()
    {
        var plain = Inspect(Generate(c => c.Column(column =>
        {
            column.Item().Text("bir");
            column.Item().Text("iki");
        })));
        var moved = Inspect(Generate(c => c.Column(column =>
        {
            column.Item().Translate(20, 10).Text("bir");
            column.Item().Text("iki");
        })));

        var place = (PdfInspector pdf, string text) => pdf.TextRuns().Single(run => run.Text == text);
        Assert.Equal(place(plain, "bir").X + 20, place(moved, "bir").X, 0.01f);
        Assert.Equal(place(plain, "bir").Y - 10, place(moved, "bir").Y, 0.01f);
        Assert.Equal(place(plain, "iki").Y, place(moved, "iki").Y, 0.01f);
    }

    [Fact]
    public void A_fluent_slant_leans_the_box_about_its_centre()
    {
        var pdf = Inspect(Generate(c => c.Width(100).Height(50).Skew(45, 0).Background(Colors.Blue)));

        Assert.Contains("15 801.89 m 115 801.89 l 165 751.89 l 65 751.89 l h f", Page(pdf), StringComparison.Ordinal);
    }
}
