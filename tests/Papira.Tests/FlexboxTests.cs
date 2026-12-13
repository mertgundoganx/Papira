using static Papira.Tests.MarkupLayout;

namespace Papira.Tests;

/// <summary>
/// The parts of flexible boxes a template leans on beyond growing and shrinking: the order of the items,
/// reversed rows, columns and lines, how lines share the height, automatic margins, the smallest size an
/// item takes, and boxes that run over pages. Each layout was printed by Chrome from the same markup; the
/// places checked are the ones Chrome prints. The boxes are 400 px (300 pt) wide and the items 100 px.
/// </summary>
public class FlexboxTests
{
    private const string Flex = "display:flex;width:400px;";
    private const string Item = "width:100px";

    [Fact]
    public void Items_are_laid_out_in_the_order_they_ask_for()
    {
        var pdf = Layout($"<div style='{Flex}'><div style='order:2;{Item}'>o1</div><div style='{Item}'>o2</div><div style='order:-1;{Item}'>o3</div></div>");

        Assert.Equal(40, At(pdf, "o3").X, 0.3);
        Assert.Equal(115, At(pdf, "o2").X, 0.3);
        Assert.Equal(190, At(pdf, "o1").X, 0.3);
    }

    [Fact]
    public void A_reversed_row_starts_at_the_right_and_a_reversed_column_at_the_bottom()
    {
        var pdf = Layout(
            $"<div style='{Flex}flex-direction:row-reverse'><div style='{Item}'>r1</div><div style='{Item}'>r2</div></div>" +
            $"<div style='{Flex}flex-direction:column-reverse'><div>k1</div><div>k2</div></div>");

        Assert.Equal(265, At(pdf, "r1").X, 0.3);
        Assert.Equal(190, At(pdf, "r2").X, 0.3);
        Assert.Equal(11.25, Below(pdf, "k2", "k1"), 0.3);
        Assert.Equal(11.25, Below(pdf, "r1", "k2"), 0.3);
    }

    [Fact]
    public void Reversed_wrapping_stacks_the_lines_from_the_bottom()
    {
        var pdf = Layout($"<div style='{Flex}flex-wrap:wrap-reverse'><div style='width:200px'>i1</div><div style='width:200px'>i2</div><div style='width:200px'>i3</div></div>");

        Assert.Equal(11.25, Below(pdf, "i3", "i1"), 0.3);
        Assert.Equal(0, Below(pdf, "i1", "i2"), 0.1);
        Assert.Equal(190, At(pdf, "i2").X, 0.3);
    }

    [Fact]
    public void Lines_share_the_height_of_the_box_as_align_content_says()
    {
        var pdf = Layout(
            $"<div style='{Flex}flex-wrap:wrap;height:100px;align-content:space-between'><div style='width:300px'>a1</div><div style='width:300px'>a2</div></div>" +
            $"<div style='{Flex}flex-wrap:wrap;height:100px;align-content:center'><div style='width:300px'>b1</div><div style='width:300px'>b2</div></div>");

        // 75 pt hold two lines of 11.25: the first pair is pushed apart, the second stands in the middle.
        Assert.Equal(63.75, Below(pdf, "a1", "a2"), 0.3);
        Assert.Equal(75 + 26.25, Below(pdf, "a1", "b1"), 0.3);
        Assert.Equal(11.25, Below(pdf, "b1", "b2"), 0.3);
    }

    [Fact]
    public void Automatic_margins_and_even_spacing_place_the_items()
    {
        var pdf = Layout(
            $"<div style='{Flex}'><div style='{Item}'>p1</div><div style='{Item};margin-left:auto'>p2</div></div>" +
            $"<div style='{Flex}justify-content:space-evenly'><div style='{Item}'>e1</div><div style='{Item}'>e2</div></div>" +
            $"<div style='{Flex}justify-content:space-around'><div style='{Item}'>s1</div><div style='{Item}'>s2</div></div>");

        Assert.Equal(265, At(pdf, "p2").X, 0.3);
        Assert.Equal(90, At(pdf, "e1").X, 0.3);
        Assert.Equal(215, At(pdf, "e2").X, 0.3);
        Assert.Equal(77.5, At(pdf, "s1").X, 0.3);
        Assert.Equal(227.5, At(pdf, "s2").X, 0.3);
    }

    [Fact]
    public void A_column_lines_its_items_up_across_itself()
    {
        var pdf = Layout($"<div style='{Flex}flex-direction:column;align-items:center'><div style='{Item}'>mid</div><div style='{Item};align-self:flex-end'>end</div></div>");

        Assert.Equal(152.5, At(pdf, "mid").X, 0.3);
        Assert.Equal(265, At(pdf, "end").X, 0.3);
    }

    [Fact]
    public void Items_can_line_up_on_their_text_or_at_the_end()
    {
        var pdf = Layout(
            $"<div style='{Flex}align-items:baseline'><div style='padding-top:20px'>low</div><div>high</div></div>" +
            $"<div style='{Flex}height:60px;align-items:flex-end'><div>bottom</div></div>");

        // The item without padding comes down to the line of the one with 15 pt of it.
        Assert.Equal(At(pdf, "low").Y, At(pdf, "high").Y, 0.1);
        Assert.Equal(45, Below(pdf, "low", "bottom"), 0.3);
    }

    [Fact]
    public void An_item_is_no_narrower_than_its_longest_word_unless_it_says_so()
    {
        var pdf = Layout(
            "<div style='display:flex;width:60px'><div>supercalifragilistic</div><div style='width:60px'>bb</div></div>" +
            "<div style='display:flex;width:60px'><div style='min-width:0'>supercalifragilistic</div><div style='width:60px'>cc</div></div>");

        // The word keeps the first item wide enough, so the second starts after it; allowed to be narrower,
        // the first item shrinks with the second.
        Assert.True(At(pdf, "bb").X > At(pdf, "cc").X + 5, $"bb at {At(pdf, "bb").X}, cc at {At(pdf, "cc").X}");
        Assert.True(At(pdf, "bb").X > 40 + 45, "the word overflows the box rather than being broken");
    }

    [Fact]
    public void Wrapped_lines_run_over_the_page_a_line_at_a_time()
    {
        var items = string.Concat(Enumerable.Range(0, 160).Select(i => $"<div style='width:200px'>w{i}</div>"));
        var pdf = Layout($"<div style='{Flex}flex-wrap:wrap'>{items}</div>");

        // 761.89 pt hold 67 lines of 11.25 pt, two items to a line.
        Assert.Equal(0, At(pdf, "w133").Page);
        Assert.Equal(1, At(pdf, "w134").Page);
        Assert.Equal(At(pdf, "w0").Y, At(pdf, "w134").Y, 0.3);
        Assert.Equal(190, At(pdf, "w135").X, 0.3);
    }

    [Fact]
    public void An_item_taller_than_the_page_carries_on_beside_the_others()
    {
        var lines = string.Join("<br>", Enumerable.Range(0, 80).Select(i => $"line{i}"));
        var pdf = Layout($"<div style='{Flex}'><div style='flex:1'>{lines}</div><div style='flex:1'>beside</div></div><p>after</p>");

        Assert.Equal(0, At(pdf, "line66").Page);
        Assert.Equal(1, At(pdf, "line67").Page);
        Assert.Equal(190, At(pdf, "beside").X, 0.3);
        Assert.Equal(1, At(pdf, "after").Page);
    }

    [Fact]
    public void An_inline_flexible_box_is_as_wide_as_its_items()
    {
        var pdf = Layout("<div>before <div style='display:inline-flex'><div style='width:50px'>x1</div><div style='width:50px'>x2</div></div> after</div>");

        Assert.Equal(37.5, At(pdf, "x2").X - At(pdf, "x1").X, 0.3);
        Assert.True(At(pdf, "after").X > At(pdf, "x2").X + 37.5, "the text goes on after the box");
    }
}
