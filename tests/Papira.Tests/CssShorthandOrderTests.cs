using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// A shorthand written after a property it stands for takes its place, and one written before it gives way
/// to it, whichever rules the two come from.
/// </summary>
public class CssShorthandOrderTests
{
    private const string Red = "1 0 0";
    private const string Blue = "0 0 1";

    private static PdfInspector Box(string css, string html = "<div class=\"a b\"><p class=\"fill\"></p></div><p class=\"next\"></p>") =>
        Print($"<!DOCTYPE html><style>@page {{ size: A4; margin: 0 }} body, p {{ margin: 0 }} .fill, .next {{ height: 10px }} " +
            $".fill {{ background: rgb(0,0,255) }} .next {{ background: rgb(0,255,0) }} {css}</style>{html}");

    private static (float X, float Y, float Width, float Height) Fill(PdfInspector pdf, string colour = Blue) =>
        PrintedPages.Box(pdf, 0, colour);

    [Theory]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0) } .b { border: none }")]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0) } .b { border: 0 }")]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0); border: none }")]
    [InlineData(".a { border-bottom-width: 10px; border-bottom-style: solid } .b { border: none }")]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0) } .b { border-width: 0 }")]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0) } .b { border: none !important }")]
    public void A_later_border_undoes_the_border_of_one_side(string css)
    {
        var pdf = Box(css);

        Assert.DoesNotContain($"{Red} rg", pdf.PageContents()[0], StringComparison.Ordinal);
        Assert.Equal(Fill(pdf).Y - 7.5f, Fill(pdf, "0 1 0").Y, 2);
    }

    [Theory]
    [InlineData(".a { border: none } .b { border-bottom: 10px solid rgb(255,0,0) }")]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0) !important } .b { border: none }")]
    [InlineData(".a { border-bottom: 10px solid rgb(255,0,0) } .b { border-radius: 0; border-spacing: 0 }")]
    public void The_border_of_one_side_stands_where_it_weighs_more(string css)
    {
        var pdf = Box(css);

        Assert.Equal(Fill(pdf).Y - 15f, Fill(pdf, "0 1 0").Y, 2);
    }

    [Theory]
    [InlineData(".a { margin-left: 40px } .b { margin: 0 }", 0)]
    [InlineData(".a { padding-left: 40px } .b { padding: 0 }", 0)]
    [InlineData(".a { margin: 0 } .b { margin-left: 40px }", 30)]
    [InlineData(".a { margin-inline-start: 40px } .b { margin: 0 }", 0)]
    [InlineData(".a { margin-left: 8px } .b { margin: 0; margin-inline-start: 40px }", 30)]
    [InlineData(".a { margin-left: 8px; padding-left: 8px } .b { padding: 0; margin: 0; margin-inline-start: 40px }", 30)]
    public void The_margin_and_the_padding_of_a_side_follow_the_same_order(string css, float left) =>
        Assert.Equal(left, Fill(Box(css)).X, 2);

    [Fact]
    public void A_cell_told_to_have_no_border_has_none()
    {
        var pdf = Box("td { border-bottom: 10px solid rgb(255,0,0) } .plain td { border: none }",
            "<table class=\"plain\"><tr><td>Total</td></tr></table>");

        Assert.DoesNotContain($"{Red} rg", pdf.PageContents()[0], StringComparison.Ordinal);
        Assert.DoesNotContain($"{Red} RG", pdf.PageContents()[0], StringComparison.Ordinal);
    }
}
