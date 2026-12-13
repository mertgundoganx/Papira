using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

public partial class ChromeParityTests
{
    // ---- the background of the root ----

    [Fact]
    public void The_background_of_the_body_fills_the_page_area()
    {
        var pdf = Print(Html("body{background:rgb(0,0,255)}", Filled(Red)));

        // Chrome paints it over the whole area inside the page margins, not only over the body's box.
        var canvas = Filled(pdf, 0, Blue);
        Assert.Equal(27.75f, canvas.X, 2);
        Assert.Equal(27.75f, canvas.Top, 2);
        // Chrome rounds the right edge to 539.25 wide; Papira's page area is 540, a pixel apart.
        Assert.InRange(canvas.Width, 539.25f, 540f);
        Assert.Equal(786f, canvas.Height, 2);
        Assert.Equal(33.75f, Filled(pdf, 0, Red).Top, 2);
    }

    [Fact]
    public void The_background_of_the_body_fills_every_page()
    {
        var pdf = Print(Html("body{background:rgb(0,0,255)}", Filled(Red, height: 1200)));

        Assert.Equal(2, pdf.PageCount);
        Assert.Equal(786f, Filled(pdf, 1, Blue).Height, 2);
    }

    [Fact]
    public void Where_the_root_has_a_background_the_body_paints_only_its_own_box()
    {
        var pdf = Print(Html("html{background:rgb(0,0,255)}body{background:rgb(0,255,0)}", Filled(Red)));

        Assert.Equal(786f, Filled(pdf, 0, Blue).Height, 2);
        var body = Filled(pdf, 0, Green);
        Assert.Equal(33.75f, body.Top, 2);
        Assert.Equal(7.5f, body.Height, 2);
    }

    // ---- what is placed against a box with a border ----

    [Fact]
    public void Offsets_are_measured_from_inside_the_border_of_the_box_placed_against()
    {
        var pdf = Print(Html(
            "body{margin:0}",
            "<div style=\"position:relative;width:200px;height:100px;border:10px solid rgb(0,0,255);border-left-width:20px;padding:5px\">" +
            "<div style=\"position:absolute;top:0;left:0;width:20px;height:20px;background:rgb(255,0,0)\"></div>" +
            "<div style=\"position:absolute;bottom:0;right:0;width:20px;height:20px;background:rgb(0,255,0)\"></div>" +
            "<div style=\"position:absolute;top:50%;left:50%;width:10px;height:10px;background:rgb(255,255,0)\"></div></div>"));

        var red = Filled(pdf, 0, Red);
        Assert.Equal(42.75f, red.X, 2);
        Assert.Equal(35.25f, red.Top, 2);
        var green = Filled(pdf, 0, Green);
        Assert.Equal(185.25f, green.X, 2);
        Assert.Equal(102.75f, green.Top, 2);
        var yellow = Filled(pdf, 0, Yellow);
        Assert.Equal(121.5f, yellow.X, 2);
        Assert.Equal(76.5f, yellow.Top, 2);
    }
}
