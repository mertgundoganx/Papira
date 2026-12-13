using System.Globalization;
using System.Text.RegularExpressions;
using static Papira.Tests.MarkupLayout;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Counters and the markers of list items: what <c>counter-reset</c>, <c>counter-increment</c> and
/// <c>counter-set</c> count, what <c>counter()</c> and <c>counters()</c> write, the numbering of ordered
/// lists, the many kinds of marker, and where a marker stands. The markers were compared with what Chrome
/// prints with the same font; the bullets are drawn as Chrome draws them, the size of the font's ascent.
/// </summary>
public class CssCounterTests
{
    /// <summary>The text of the document, with its lines joined by spaces.</summary>
    private static string Text(PdfInspector pdf) => Regex.Replace(pdf.ExtractText(), @"\s+", " ").Trim();

    /// <summary>
    /// The bullets drawn on the first page, by what they stand for, with the first point of each: the
    /// right of a disc or a circle at its middle, or the corner of a square, in points from the top left.
    /// </summary>
    private static List<(char Bullet, float X, float Y)> Bullets(PdfInspector pdf)
    {
        var bullets = new List<(char, float, float)>();
        foreach (Match match in Regex.Matches(
            pdf.PageContents()[0],
            @"/ActualText<FEFF(?<code>[0-9A-F]{4})>>>BDC\s+(?:[^\n]*\n){0,3}?\s*(?<x>-?[\d.]+) (?<y>-?[\d.]+) (?<op>m|re|[\d. -]+ re)"))
        {
            var x = float.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture);
            var y = float.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture);
            bullets.Add(((char)int.Parse(match.Groups["code"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture), x, 841.89f - y));
        }

        return bullets;
    }

    [Fact]
    public void Headings_can_number_themselves()
    {
        var pdf = Layout(
            "<style>body{counter-reset:chapter}h2{counter-reset:section}" +
            "h2::before{counter-increment:chapter;content:'Chapter ' counter(chapter, upper-roman) ': '}" +
            "h3::before{counter-increment:section;content:counter(chapter) '.' counter(section) ' '}</style>" +
            "<h2>Intro</h2><h3>One</h3><h3>Two</h3><h2>Body</h2><h3>Three</h3>");

        Assert.Equal("Chapter I: Intro 1.1 One 1.2 Two Chapter II: Body 2.1 Three", Text(pdf));
    }

    [Fact]
    public void Nested_counters_are_written_out_from_the_outermost()
    {
        var pdf = Layout(
            "<style>ol{counter-reset:item;list-style:none}li::before{counter-increment:item;content:counters(item, '.') ') '}</style>" +
            "<ol><li>a<ol><li>b</li><li>c<ol><li>d</li></ol></li></ol></li><li>e</li></ol>");

        Assert.Equal("1) a 1.1) b 1.2) c 1.2.1) d 2) e", Text(pdf));
    }

    [Fact]
    public void A_list_starts_counts_down_and_jumps_where_it_says()
    {
        var pdf = Layout(
            "<ol start='5'><li>five</li><li value='10'>ten</li><li>eleven</li></ol>" +
            "<ol reversed><li>three</li><li>two</li><li>one</li></ol>" +
            "<ol reversed start='10'><li>ten</li><li>nine</li></ol>");

        Assert.Equal("5. five 10. ten 11. eleven 3. three 2. two 1. one 10. ten 9. nine", Text(pdf));
    }

    [Theory]
    [InlineData("lower-alpha", "a. x b. x c. x")]
    [InlineData("upper-alpha", "A. x B. x C. x")]
    [InlineData("lower-roman", "i. x ii. x iii. x")]
    [InlineData("upper-roman", "I. x II. x III. x")]
    [InlineData("lower-greek", "α. x β. x γ. x")]
    [InlineData("decimal-leading-zero", "01. x 02. x 03. x")]
    [InlineData("\"- \"", "- x - x - x")]
    [InlineData("none", "x x x")]
    public void A_list_writes_its_numbers_in_the_style_it_names(string type, string expected)
    {
        var pdf = Layout($"<ol style='list-style-type:{type}'><li>x</li><li>x</li><li>x</li></ol>");

        Assert.Equal(expected, Text(pdf));
    }

    [Fact]
    public void The_type_attribute_and_nesting_choose_the_marker()
    {
        var pdf = Layout("<ol type='a' start='3'><li>c</li></ol><ol type='I'><li>one</li></ol><ul><li>a<ul><li>b<ul><li>c</li></ul></li></ul></li></ul>");

        // The bullets of lists inside lists are hollow, and then square, as a browser's own sheet has them.
        Assert.StartsWith("c. c I. one", Text(pdf), StringComparison.Ordinal);
        Assert.Equal(['•', '◦', '▪'], Bullets(pdf).Select(bullet => bullet.Bullet));
    }

    [Fact]
    public void Counters_are_set_reset_and_counted_by_any_amount()
    {
        var pdf = Layout(
            "<style>.r{counter-reset:n 10}.i{counter-increment:n -3}.s{counter-set:n 100}" +
            "p::after{content:' [' counter(n) ']'}</style>" +
            "<div class='r'><p class='i'>a</p><p class='i'>b</p><p class='s'>c</p><p class='i'>d</p></div>");

        Assert.Equal("a [7] b [4] c [100] d [97]", Text(pdf));
    }

    [Fact]
    public void A_counter_reaches_the_elements_after_the_one_that_created_it_but_not_out_of_its_parent()
    {
        var pdf = Layout(
            "<style>section{counter-reset:k}p{counter-increment:k}p::before{content:counter(k) ' '}</style>" +
            "<div><section><p>a</p><p>b</p></section><section><p>c</p></section><p>d</p></div><p>e</p>");

        // The second section starts the count again, and the paragraph after it counts on from there; the
        // one outside the division is outside the counter, and starts one of its own.
        Assert.Equal("1 a 2 b 1 c 2 d 1 e", Text(pdf));
    }

    [Fact]
    public void Generated_text_may_quote_attributes_and_escape_characters()
    {
        var pdf = Layout(
            "<style>a::after{content:' (' attr(href) ')'}b::before{content:open-quote '\\2192  '}b::after{content:close-quote}</style>" +
            "<p><a href='x.html'>link</a> <b>arrow</b></p>");

        Assert.StartsWith("link (x.html) “→ arrow", Text(pdf), StringComparison.Ordinal);
        Assert.EndsWith("”", Text(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void The_marker_can_be_given_text_and_a_colour_of_its_own()
    {
        var pdf = Layout("<style>li::marker{content:'* ';color:#ff0000}</style><ul><li>item</li></ul>");

        Assert.Equal("* item", Text(pdf));
        Assert.Contains("1 0 0 rg", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_list_style_of_none_hides_the_marker_but_still_counts()
    {
        var pdf = Layout("<style>li::after{content:' #' counter(list-item)}</style><ol style='list-style:none'><li>a</li><li>b</li></ol>");

        Assert.Equal("a #1 b #2", Text(pdf));
    }

    [Fact]
    public void A_number_hangs_before_the_text_of_its_item()
    {
        var pdf = Layout("<ol><li>first</li><li>second</li></ol>");

        // The list is indented 40 px; the number ends where the text begins, on the line of its text.
        Assert.Equal(70, At(pdf, "first").X, 0.3);
        Assert.True(At(pdf, "1.").X < 70 - 6, $"the number stands before the text, at {At(pdf, "1.").X}");
        Assert.Equal(At(pdf, "first").Y, At(pdf, "1.").Y, 0.1);
        Assert.Equal(11.25, Below(pdf, "first", "second"), 0.3);
    }

    [Fact]
    public void Bullets_are_drawn_where_and_as_large_as_a_browser_draws_them()
    {
        var pdf = Layout("<ul><li>disc</li></ul><ul style='list-style-type:circle'><li>circle</li></ul><ul style='list-style-type:square'><li>square</li></ul>");
        var bullets = Bullets(pdf);

        // Sixteen-pixel Lato rises 16 px above its baseline: the bullet is 5 px across and stands 17 px
        // before the text, 9 px down from the top of the line's text.
        Assert.Equal(['•', '◦', '▪'], bullets.Select(bullet => bullet.Bullet));
        Assert.Equal(70 - 12.75 + 3.75, bullets[0].X, 0.1);
        Assert.Equal(70 - 12.75 + 3.75, bullets[1].X, 0.1);
        Assert.Equal(70 - 12.75, bullets[2].X, 0.1);
        Assert.Equal(At(pdf, "disc").Y - 12 + 6.75 + 1.875, bullets[0].Y, 0.1);
        Assert.Contains("•", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_marker_inside_its_item_starts_the_line()
    {
        var pdf = Layout("<ul style='list-style-position:inside'><li>inside</li></ul><ol style='list-style-position:inside'><li>numbered</li></ol>");

        // The bullet takes its own width, a pixel either side and a space as wide as the font is large.
        Assert.Equal(70 + 16.5, At(pdf, "inside").X, 0.3);
        Assert.Equal(70 + 3.75, Bullets(pdf)[0].X, 0.1);
        Assert.Equal(70, At(pdf, "1.").X, 0.3);
    }

    [Fact]
    public void An_item_that_runs_over_a_page_is_numbered_once()
    {
        var items = string.Concat(Enumerable.Range(1, 30).Select(i => $"<li>Item{i} " + string.Concat(Enumerable.Repeat("lorem ipsum dolor sit amet ", 30)) + "</li>"));
        var pdf = Layout($"<ol>{items}</ol>");

        var markers = pdf.TextRuns().Where(run => Regex.IsMatch(run.Text, @"^\d+\. ?$")).ToList();
        Assert.Equal(30, markers.Count);
        Assert.True(pdf.PageCount > 1);
    }

    [Fact]
    public void A_list_is_tagged_as_a_list_of_labelled_items()
    {
        var pdf = Inspect(Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.A4).Margin(40);
            p.Content().Html("<ol><li>bir</li><li>iki</li></ol><ul><li>uc</li></ul>");
        })).WithSettings(new DocumentSettings { Tagged = true }).GeneratePdf());

        foreach (var role in (string[])["/S/L", "/S/LI", "/S/Lbl", "/S/LBody"])
            Assert.Contains(role, pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Any_element_displayed_as_a_list_item_has_a_marker()
    {
        var pdf = Layout("<div style='display:list-item;margin-left:40px;list-style-type:upper-alpha'>first</div><div style='display:list-item;margin-left:40px;list-style-type:upper-alpha'>second</div>");

        Assert.Equal("A. first B. second", Text(pdf));
    }
}
