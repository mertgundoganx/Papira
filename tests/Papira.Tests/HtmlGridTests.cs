using static Papira.Tests.MarkupLayout;

namespace Papira.Tests;

/// <summary>
/// CSS grid as a template uses it: tracks of every kind, repeated tracks, named areas and lines, items
/// placed by number, by span and from the end, the order items flow in, alignment, and grids that run
/// over pages. Each layout was printed by Chrome from the same markup; the places checked are the ones
/// Chrome prints, within a quarter of a point. The grids are 400 px (300 pt) wide.
/// </summary>
public class HtmlGridTests
{
    private const string Grid = "display:grid;width:400px;";

    [Fact]
    public void Fixed_and_flexible_tracks_share_the_width()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:100px 1fr 2fr;gap:10px 20px'>" +
            "<div>A1</div><div>B1</div><div>C1</div><div>A2<br>two</div><div>B2</div><div>C2</div></div><p>after</p>");

        // 75 pt for the first column and two gaps of 15 pt leave 195 pt, shared one part to two.
        Assert.Equal(40, At(pdf, "A1").X, 0.3);
        Assert.Equal(130, At(pdf, "B1").X, 0.3);
        Assert.Equal(210, At(pdf, "C1").X, 0.3);

        // The second row starts a line and a gap of 7.5 pt below the first, and is two lines tall.
        Assert.Equal(18.75, Below(pdf, "A1", "A2"), 0.3);
        Assert.Equal(At(pdf, "A2").Y, At(pdf, "C2").Y, 0.1);
    }

    [Fact]
    public void Repeated_tracks_fill_the_width_or_fit_the_items()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:repeat(auto-fill,minmax(100px,1fr))'>" +
            "<div>f1</div><div>f2</div><div>f3</div><div>f4</div><div>f5</div></div>" +
            $"<div style='{Grid}grid-template-columns:repeat(auto-fit,minmax(100px,1fr))'><div>t1</div><div>t2</div></div>");

        // Four columns of 100 px fit, and the fifth item starts a second row.
        Assert.Equal(115, At(pdf, "f2").X, 0.3);
        Assert.Equal(265, At(pdf, "f4").X, 0.3);
        Assert.Equal(40, At(pdf, "f5").X, 0.3);
        Assert.Equal(11.25, Below(pdf, "f1", "f5"), 0.3);

        // The empty repetitions of auto-fit collapse, and the two items share the width.
        Assert.Equal(190, At(pdf, "t2").X, 0.3);
    }

    [Fact]
    public void Items_are_placed_in_named_areas()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:100px 1fr;grid-template-areas:\"head head\" \"side main\" \"foot foot\"'>" +
            "<div style='grid-area:main'>main</div><div style='grid-area:head'>head</div>" +
            "<div style='grid-area:foot'>foot</div><div style='grid-area:side'>side<br>more</div></div>");

        Assert.Equal(40, At(pdf, "head").X, 0.3);
        Assert.Equal(40, At(pdf, "side").X, 0.3);
        Assert.Equal(115, At(pdf, "main").X, 0.3);
        Assert.Equal(11.25, Below(pdf, "head", "main"), 0.3);
        Assert.Equal(33.75, Below(pdf, "head", "foot"), 0.3);
    }

    [Fact]
    public void Items_are_placed_between_numbered_named_and_negative_lines()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:[a] 50px [b] 100px [c] 1fr [d]'>" +
            "<div style='grid-column:1/-1'>wide</div><div style='grid-column:span 2'>span</div><div>third</div>" +
            "<div style='grid-column:b/d'>named</div><div style='grid-column:-2;grid-row:1'>neg</div></div>");

        // The item placed in the first row comes first; the one that spans every column then needs a row
        // of its own, and the others follow.
        Assert.Equal(152.5, At(pdf, "neg").X, 0.3);
        Assert.Equal(11.25, Below(pdf, "neg", "wide"), 0.3);
        Assert.Equal(40, At(pdf, "span").X, 0.3);
        Assert.Equal(152.5, At(pdf, "third").X, 0.3);
        Assert.Equal(77.5, At(pdf, "named").X, 0.3);
        Assert.Equal(33.75, Below(pdf, "neg", "named"), 0.3);
    }

    [Fact]
    public void Items_may_flow_down_the_columns_and_fill_the_holes_they_leave()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-rows:20px 20px;grid-auto-flow:column;grid-auto-columns:60px'>" +
            "<div>c1</div><div>c2</div><div>c3</div></div>" +
            $"<div style='{Grid}grid-template-columns:repeat(3,60px);grid-auto-flow:dense'>" +
            "<div style='grid-column:span 2'>d1</div><div style='grid-column:span 2'>d2</div><div>d3</div></div>");

        Assert.Equal(15, Below(pdf, "c1", "c2"), 0.3);
        Assert.Equal(85, At(pdf, "c3").X, 0.3);
        Assert.Equal(0, Below(pdf, "c1", "c3"), 0.3);

        // The last item goes back to the hole the second left in the first row.
        Assert.Equal(130, At(pdf, "d3").X, 0.3);
        Assert.Equal(0, Below(pdf, "d1", "d3"), 0.3);
        Assert.Equal(11.25, Below(pdf, "d1", "d2"), 0.3);
    }

    [Fact]
    public void Tracks_and_items_are_aligned_as_they_say()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:100px 100px;justify-content:center;grid-auto-rows:40px;align-items:center'>" +
            "<div>m1</div><div style='align-self:end'>m2</div><div>m3</div></div>");

        // Two columns of 75 pt stand in the middle of 300; a line of 11.25 pt stands in the middle of 30.
        Assert.Equal(115, At(pdf, "m1").X, 0.3);
        Assert.Equal(190, At(pdf, "m2").X, 0.3);
        Assert.Equal(9.375, Below(pdf, "m1", "m2"), 0.3);
        Assert.Equal(30, Below(pdf, "m1", "m3"), 0.3);
    }

    [Fact]
    public void An_item_that_spans_tracks_widens_the_tracks_it_spans()
    {
        var box = "display:block;height:10px";
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:auto auto auto'>" +
            $"<div><i style='{box};width:30px'></i>x</div><div><i style='{box};width:30px'></i>y</div><div><i style='{box};width:30px'></i>z</div>" +
            $"<div style='grid-column:1/3'><i style='{box};width:200px'></i>long</div><div>q</div></div>");

        // The spanning item asks for 140 px more than the two tracks hold, which they share; what is left
        // of the width is then shared by all three.
        Assert.Equal(40 + ((100 + 56.67f + 100 + 56.67f) * 0.75f), At(pdf, "z").X, 0.3);
        Assert.Equal(40 + ((100 + 56.67f) * 0.75f), At(pdf, "y").X, 0.3);
    }

    [Fact]
    public void A_track_as_narrow_as_its_content_breaks_its_text_at_every_word()
    {
        var pdf = Layout(
            $"<div style='{Grid}grid-template-columns:min-content 1fr'><div>alpha beta gamma</div><div>rest</div></div>" +
            $"<div style='{Grid}grid-template-columns:max-content 1fr'><div>delta epsilon</div><div>more</div></div>");

        Assert.Equal(At(pdf, "alpha").X, At(pdf, "gamma").X, 0.1);
        Assert.Equal(22.5, Below(pdf, "alpha", "gamma"), 0.3);
        Assert.Equal(0, Below(pdf, "delta epsilon", "more"), 0.1);
    }

    [Fact]
    public void Rows_share_the_height_of_the_grid()
    {
        var pdf = Layout(
            $"<div style='{Grid}height:100px;grid-template-columns:100px;grid-template-rows:20px 20px;align-content:space-between'>" +
            "<div>top</div><div>bottom</div></div>" +
            $"<div style='{Grid}height:90px;grid-template-rows:1fr 2fr'><div>fr1</div><div>fr2</div></div>");

        Assert.Equal(60, Below(pdf, "top", "bottom"), 0.3);
        Assert.Equal(22.5, Below(pdf, "fr1", "fr2"), 0.3);
        Assert.Equal(75, Below(pdf, "top", "fr1"), 0.3);
    }

    [Fact]
    public void A_grid_runs_over_the_page_a_row_at_a_time()
    {
        var rows = string.Concat(Enumerable.Range(0, 12).Select(i => $"<div>r{i}a</div><div>r{i}b<br>two</div>"));
        var pdf = Layout($"<div style='height:700px'>tall</div><div style='{Grid}grid-template-columns:1fr 1fr;row-gap:10px'>{rows}</div>");

        // Rows of 22.5 pt and gaps of 7.5 pt start 525 pt down: eight fit on the first page.
        Assert.Equal(0, At(pdf, "r7a").Page);
        Assert.Equal(30 * 7, Below(pdf, "r0a", "r7a"), 0.3);
        Assert.Equal(1, At(pdf, "r8a").Page);
        Assert.Equal(At(pdf, "tall").Y, At(pdf, "r8a").Y, 0.3);
        Assert.Equal(30, At(pdf, "r9a").Y - At(pdf, "r8a").Y, 0.3);
    }

    [Fact]
    public void An_item_taller_than_the_page_carries_on_beside_its_row()
    {
        var lines = string.Join("<br>", Enumerable.Range(0, 80).Select(i => $"line{i}"));
        var pdf = Layout($"<div style='{Grid}grid-template-columns:1fr 1fr'><div>{lines}</div><div>beside</div></div><p>after</p>");

        // 761.89 pt hold 67 lines of 11.25 pt; the rest of the item is on the next page, where the
        // paragraph after the grid follows it.
        Assert.Equal(0, At(pdf, "line66").Page);
        Assert.Equal(1, At(pdf, "line67").Page);
        Assert.Equal(0, At(pdf, "beside").Page);
        Assert.Equal(1, At(pdf, "after").Page);
    }

    [Fact]
    public void An_inline_grid_is_as_wide_as_its_tracks()
    {
        var pdf = Layout("<div>before <div style='display:inline-grid;grid-template-columns:50px 50px'><div>g1</div><div>g2</div></div> after</div>");

        Assert.Equal(37.5, At(pdf, "g2").X - At(pdf, "g1").X, 0.3);
        Assert.True(At(pdf, "after").X < At(pdf, "g2").X + 50, "the text goes on right after the grid");
    }
}
