using static Papira.Tests.MarkupLayout;

namespace Papira.Tests;

/// <summary>
/// Heights given as a share of something, and the other sizes that are not plain lengths. A percentage of
/// a height is a share of the box the element stands in where that box has a height, and nothing where it
/// has none; the viewport units are shares of the page inside its margins; a ratio gives a box the height
/// its width calls for; and a width may be named by what the box holds. Each layout was printed by Chrome
/// from the same markup; the places checked are the ones Chrome prints, except that Chrome rounds the
/// height of a box to whole pixels, which is why some of them are only as close as half a point.
/// </summary>
public class PercentHeightTests
{
    /// <summary>The height of an A4 page inside margins of 40 pt.</summary>
    private const float PageArea = 841.89f - 80;

    [Fact]
    public void A_percentage_of_a_height_is_a_share_of_the_box_that_has_one()
    {
        var pdf = Layout(
            "<div style='height:200px;padding:10px;border:5px solid'><div style='height:50%'>half</div><div>after</div></div>" +
            "<div><div style='height:50%'>auto</div><div>next</div></div>");

        // Half of the 150 pt the first box holds; the second box has no height, so its child is as tall as its line.
        Assert.Equal(75, Below(pdf, "half", "after"), 0.3);
        Assert.Equal(51.25, At(pdf, "half").X, 0.3);
        Assert.Equal(11.25, Below(pdf, "auto", "next"), 0.3);
    }

    [Fact]
    public void The_smallest_and_largest_heights_follow_the_same_rule()
    {
        var pdf = Layout(
            "<div><div style='min-height:30%;max-height:20px'>mh</div><div>after</div></div>" +
            "<div style='height:100px'><div style='min-height:50%'>least</div><div>then</div></div>");

        Assert.Equal(11.25, Below(pdf, "mh", "after"), 0.3);
        Assert.Equal(37.5, Below(pdf, "least", "then"), 0.3);
    }

    [Fact]
    public void Viewport_units_are_shares_of_the_page_inside_its_margins()
    {
        var pdf = Layout(
            "<div style='height:10vh'>vh</div><div style='height:10vw'>vw</div><div style='height:10vmin'>vmin</div>" +
            "<div style='height:10vmax'>vmax</div><div>end</div>");

        var width = 595.28f - 80;
        Assert.Equal(PageArea / 10, Below(pdf, "vh", "vw"), 0.5);
        Assert.Equal(width / 10, Below(pdf, "vw", "vmin"), 0.5);
        Assert.Equal(width / 10, Below(pdf, "vmin", "vmax"), 0.5);
        Assert.Equal(PageArea / 10, Below(pdf, "vmax", "end"), 0.5);
    }

    [Fact]
    public void A_document_as_tall_as_the_page_can_fill_it_to_the_bottom()
    {
        var pdf = Layout(
            "<style>html,body{height:100%}</style>" +
            "<div style='height:100%;display:flex;flex-direction:column'><div style='height:20%'>top</div><div style='flex:1'>fill</div><div style='height:50px'>bottom</div></div>");

        // The footer of 37.5 pt stands at the bottom of the page; the header takes a fifth of it.
        Assert.Equal(PageArea - 37.5, Below(pdf, "top", "bottom"), 0.3);
        Assert.Equal(PageArea / 5, Below(pdf, "top", "fill"), 0.5);
    }

    [Fact]
    public void A_body_as_tall_as_the_page_still_shows_everything_it_holds()
    {
        var paragraphs = string.Concat(Enumerable.Range(0, 90).Select(i => $"<p>para{i}</p>"));
        var pdf = Layout("<style>html,body{height:100%}</style>" + paragraphs);

        // What does not fit in the body's height carries on over the pages, as a browser prints it.
        Assert.Equal(3, pdf.PageCount);
        Assert.Equal(2, At(pdf, "para89").Page);
    }

    [Fact]
    public void A_ratio_gives_a_box_the_height_its_width_calls_for()
    {
        var pdf = Layout(
            "<div style='width:200px;aspect-ratio:4/1'>ratio</div><div style='aspect-ratio:2;padding:10px;width:100px'>two</div>" +
            "<div style='aspect-ratio:8;width:80px'>a<br>b</div><div>end</div>");

        // 200 px wide is 50 px tall; the ratio of the second is of its content, inside its padding; the
        // third holds more than its ratio allows, and grows to hold it.
        Assert.Equal(37.5 + 7.5, Below(pdf, "ratio", "two"), 0.3);
        Assert.Equal(52.5 - 7.5, Below(pdf, "two", "a"), 0.3);
        Assert.Equal(22.5, Below(pdf, "a", "end"), 0.3);
    }

    [Fact]
    public void A_width_may_be_named_by_what_the_box_holds()
    {
        var pdf = Layout(
            "<div style='width:50px'><div style='width:max-content'>one two three</div></div>" +
            "<div style='width:min-content'>aa bb</div>" +
            "<div style='width:fit-content;margin:0 auto'><i style='display:inline-block;width:100px'>centered</i></div>");

        // Nothing wraps in a box as wide as its content, however narrow its parent; everything that can
        // wraps in one as narrow as its content; a box that fits its content stands in the middle.
        Assert.Contains(pdf.TextRuns(), run => run.Text.Contains("one two three", StringComparison.Ordinal));
        Assert.Equal(At(pdf, "aa").X, At(pdf, "bb").X, 0.1);
        Assert.Equal(11.25, Below(pdf, "aa", "bb"), 0.3);
        Assert.Equal(40 + ((595.28 - 80 - 75) / 2), At(pdf, "centered").X, 0.3);
    }

    [Fact]
    public void An_element_displayed_as_its_contents_leaves_only_what_it_holds()
    {
        var pdf = Layout(
            "<div style='display:contents;padding:30px;border:5px solid;color:#ff0000'><p>c1</p><p>c2</p></div>" +
            "<div style='display:flow-root'>flow</div>");

        // Its padding and border are not drawn, but its colour is passed down.
        Assert.Equal(40, At(pdf, "c1").X, 0.3);
        Assert.Equal(11.25 + 12, Below(pdf, "c1", "c2"), 0.3);
        Assert.Equal(11.25 + 12, Below(pdf, "c2", "flow"), 0.3);
        Assert.Contains("1 0 0 rg", pdf.PageContents()[0], StringComparison.Ordinal);
    }
}
