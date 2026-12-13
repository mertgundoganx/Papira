using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// What a style sheet puts before and after an element, and the boxes of markup that hold nothing. Every
/// distance asserted here is the one Chrome prints the same markup at, in Lato.
/// </summary>
public class GeneratedContentTests
{
    private const string Page = "<!DOCTYPE html><html><head><style>body{font-family:Lato;font-size:16px}";

    [Fact]
    public void Text_put_before_an_element_is_drawn_in_the_style_of_its_rule()
    {
        var pdf = Print(Page + ".note::before{content:'Note: ';font-weight:bold;color:#c00000;font-size:22px}</style></head><body><p class='note'>Read the terms.</p></body></html>");

        var content = pdf.PageContents()[0];
        Assert.Contains("16.5 Tf", content, StringComparison.Ordinal);
        Assert.Contains("0.753 0 0 rg", content, StringComparison.Ordinal);

        // The bold, larger label pushes the element's own text along the line as far as it does in Chrome.
        var note = Place(pdf, 0, "Note:");
        var text = Place(pdf, 0, "Read");
        Assert.Equal(78.67f - 33.75f, text.X - note.X, 0.3f);
        Assert.Equal(note.Y, text.Y, 0.1f);
    }

    [Fact]
    public void Text_put_after_an_element_keeps_the_size_and_slant_of_its_rule()
    {
        var pdf = Print(Page + ".q::after{content:' [end]';font-style:italic;font-size:10px}</style></head><body><p class='q'>A quoted line</p></body></html>");

        Assert.Contains("7.5 Tf", pdf.PageContents()[0], StringComparison.Ordinal);
        Assert.Contains("[end]", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_box_put_after_a_heading_is_drawn_and_takes_its_room()
    {
        // The rule under a heading that templates draw with an empty ::after.
        var pdf = Print(Page + "h2::after{content:'';display:block;width:60px;border-bottom:4px solid #0055aa;margin-top:6px}</style></head><body><h2>Section</h2><p>After</p></body></html>");

        var heading = Place(pdf, 0, "Section");
        var after = Place(pdf, 0, "After");
        Assert.Equal(157.5f - 119.25f, heading.Y - after.Y, 0.3f);
        Assert.Contains("0 0.333 0.667 rg", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_marker_inside_its_item_is_drawn_in_the_style_of_its_rule()
    {
        var pdf = Print(Page + "ol{list-style-position:inside} li::marker{color:#00aa00;font-size:24px;font-weight:bold}</style></head><body><ol><li>First item</li></ol></body></html>");

        Assert.Contains("18 Tf", pdf.PageContents()[0], StringComparison.Ordinal);
        var marker = Place(pdf, 0, "1.");
        var text = Place(pdf, 0, "First");
        Assert.Equal(82.84f - 63.75f, text.X - marker.X, 0.3f);
    }

    [Fact]
    public void Counters_in_generated_text_count_with_its_style_applied()
    {
        var pdf = Print(Page + "body{counter-reset:x} .c::before{content:counter(x) '. ';counter-increment:x;font-size:20px}</style></head><body><p class='c'>One</p><p class='c'>Two</p></body></html>");

        var text = pdf.ExtractText();
        Assert.Contains("1.", text, StringComparison.Ordinal);
        Assert.Contains("2.", text, StringComparison.Ordinal);
        Assert.Contains("15 Tf", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Selectors_do_not_reach_the_boxes_a_rule_generates()
    {
        // The generated box is not an element of the document: "*" and ":first-child" never match it, so
        // the paragraph is still its parent's first child and the rule for every element does not restyle it.
        var pdf = Print(Page + "div > :first-child{color:#010203} *{font-size:16px} p::before{content:'Hi ';font-size:24px}</style></head><body><div><p>Body</p></div></body></html>");

        var content = pdf.PageContents()[0];
        Assert.Contains("0.004 0.008 0.012 rg", content, StringComparison.Ordinal);
        Assert.Contains("18 Tf", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<div style='border-bottom:4px solid #0055aa;margin-top:6px;width:60px'></div>", 119.25f - 78f)]
    [InlineData("<div style='border-top:10px solid #cccccc'></div>", 263.25f - 217.5f)]
    public void An_empty_block_with_a_border_takes_the_room_of_its_border(string block, float distance)
    {
        var pdf = Print(Page + "</style></head><body><p>One</p>" + block + "<p>Two</p></body></html>");

        var one = Place(pdf, 0, "One");
        var two = Place(pdf, 0, "Two");
        Assert.Equal(distance, one.Y - two.Y, 0.3f);
    }
}
