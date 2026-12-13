using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// The sixteen boxes in the margins of a page: where they stand, how large they are, and what they show —
/// text, the number of the page and of all the pages, strings the document sets as it goes, and elements
/// running into them out of the flow. Their places were compared with what Chrome prints from the same
/// rules, to within a point.
/// </summary>
public class MarginBoxTests
{
    /// <summary>Three pages, the paragraphs held apart by forced breaks.</summary>
    private const string ThreePages =
        "<body><p>one</p><p style='break-before:page'>two</p><p style='break-before:page'>three</p></body>";

    private static PdfInspector Pages(string css, string body = ThreePages, Action<HtmlOptions>? options = null) =>
        Print($"<html><head><style>{css}</style></head>{body}</html>", options);

    [Fact]
    public void The_boxes_stand_in_the_margins_of_every_page()
    {
        // The numbers of a 2 cm margin, as Chrome prints it: the corner is the margin square, the side box
        // the height between the corners, the top-left box starts where the page area does.
        var pdf = Pages(
            "@page { margin: 2cm; " +
            "@top-left { content: 'Left'; background: rgb(255, 255, 0) } " +
            "@top-right-corner { content: 'C'; background: rgb(255, 0, 0) } " +
            "@left-middle { content: 'LM'; background: rgb(204, 204, 204) } }");

        for (var page = 0; page < 3; page++)
        {
            var corner = Box(pdf, page, "1 0 0");
            Assert.Equal(538.58f, corner.X, 1);
            Assert.Equal(785.2f, corner.Y, 1);
            Assert.Equal(56.69f, corner.Width, 1);
            Assert.Equal(56.69f, corner.Height, 1);

            var side = Box(pdf, page, "0.8 0.8 0.8");
            Assert.Equal(0, side.X, 1);
            Assert.Equal(56.69f, side.Y, 1);
            Assert.Equal(56.69f, side.Width, 1);
            Assert.Equal(728.5f, side.Height, 1);

            var left = Box(pdf, page, "1 1 0");
            Assert.Equal(56.69f, left.X, 1);
            Assert.Equal(785.2f, left.Y, 1);
            Assert.Equal(56.69f, left.Height, 1);

            Assert.Equal(56.69f, Place(pdf, page, "Left").X, 1);
        }
    }

    [Fact]
    public void A_box_on_its_own_at_the_top_takes_the_width_of_the_page_area()
    {
        var pdf = Pages("@page { margin: 1in; @top-center { content: 'Title'; background: rgb(255, 0, 0) } }");

        var box = Box(pdf, 0, "1 0 0");
        Assert.Equal(72, box.X, 1);
        Assert.Equal(595.28f - 144, box.Width, 1);
        Assert.Equal(841.89f - 72, box.Y, 1);
        Assert.Equal(72, box.Height, 1);
    }

    [Fact]
    public void The_centre_box_stays_in_the_middle_however_long_its_neighbour_is()
    {
        var pdf = Pages(
            "@page { margin: 1in; " +
            "@top-left { content: 'A rather long piece of text on the left of the page' } " +
            "@top-center { content: 'Title'; background: rgb(255, 0, 0) } }");

        var box = Box(pdf, 0, "1 0 0");
        Assert.Equal(595.28f / 2, box.X + (box.Width / 2), 1);
        Assert.True(box.Width < 300, $"the centre box takes what its text needs, not the whole width, but is {box.Width} wide");
    }

    [Fact]
    public void A_left_and_a_right_box_share_the_width_by_what_they_hold()
    {
        var pdf = Pages(
            "@page { margin: 1in; " +
            "@top-left { content: 'Short'; background: rgb(255, 0, 0) } " +
            "@top-right { content: 'A much much longer piece of text'; background: rgb(0, 0, 255) } }");

        var left = Box(pdf, 0, "1 0 0");
        var right = Box(pdf, 0, "0 0 1");
        Assert.Equal(72, left.X, 1);
        Assert.Equal(595.28f - 144, left.Width + right.Width, 1);
        Assert.True(right.Width > left.Width * 2, $"the longer text gets the wider box, but has {right.Width} to {left.Width}");
    }

    [Fact]
    public void A_box_with_more_text_than_its_side_holds_leaves_its_neighbour_room_for_its_words()
    {
        // Measured in Chrome with Arial: the long box gets 353 pt and the short one 129 pt, each given way
        // from its unbroken width towards its narrowest in proportion to how far it can. Papira, in Lato,
        // gives them 350 and 132.
        var pdf = Pages(
            "@page { margin: 2cm; " +
            "@top-left { content: 'A long header text that will certainly not fit on one line next to its neighbour box on the right'; background: rgb(255, 255, 0) } " +
            "@top-right { content: 'Chapter seven: the longest title'; background: rgb(255, 0, 0) } }",
            "<body><p>one</p></body>");

        var left = Box(pdf, 0, "1 1 0");
        var right = Box(pdf, 0, "1 0 0");
        Assert.Equal(595.28f - (2 * 56.69f), left.Width + right.Width, 1);
        Assert.InRange(right.Width, 120, 140);
    }

    [Fact]
    public void A_running_element_with_a_picture_in_its_line_takes_only_the_width_it_needs()
    {
        var pdf = Pages(
            ".m { position: running(m) } " +
            "@page { margin: 1in; @top-left { content: element(m) } @top-right { content: 'Results by region'; background: rgb(255, 0, 0) } }",
            "<body><div class='m'><span style='display:inline-block;width:14pt'>i</span>Papira Analytics</div><p>one</p></body>");

        Assert.Contains(Runs(pdf, 0), run => run.Text.Contains("Results by region", StringComparison.Ordinal));
        Assert.True(Box(pdf, 0, "1 0 0").Width > 150, "the box beside the running element gets a fair share of the side");
    }

    [Fact]
    public void The_text_of_a_box_is_aligned_as_the_box_is_placed()
    {
        var pdf = Pages(
            "@page { margin: 1in; @bottom-left { content: 'L' } @bottom-right { content: 'R' } }",
            "<body><p>one</p></body>");

        Assert.Equal(72, Place(pdf, 0, "L").X, 1);
        Assert.True(Place(pdf, 0, "R").X > 595.28f - 72 - 12, "the text of a right box is set against its right edge");
    }

    [Fact]
    public void The_page_number_and_the_number_of_pages_are_counted()
    {
        var pdf = Pages("@page { @bottom-right { content: 'Page ' counter(page) ' of ' counter(pages) } }");

        var text = pdf.ExtractText();
        Assert.Contains("Page 1 of 3", text, StringComparison.Ordinal);
        Assert.Contains("Page 2 of 3", text, StringComparison.Ordinal);
        Assert.Contains("Page 3 of 3", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("upper-roman", "I", "II", "III")]
    [InlineData("lower-roman", "i", "ii", "iii")]
    [InlineData("lower-alpha", "a", "b", "c")]
    [InlineData("upper-latin", "A", "B", "C")]
    [InlineData("decimal-leading-zero", "01", "02", "03")]
    [InlineData("lower-greek", "α", "β", "γ")]
    public void A_counter_is_written_in_the_style_it_names(string style, string first, string second, string third)
    {
        var pdf = Pages($"@page {{ @bottom-center {{ content: '[' counter(page, {style}) ']' }} }}");

        Assert.Equal([$"one|[{first}]", $"two|[{second}]", $"three|[{third}]"], PageTexts(pdf));
    }

    [Fact]
    public void A_counter_the_page_does_not_keep_is_zero()
    {
        var pdf = Pages("@page { @bottom-center { content: counter(chapter) } }", "<body><p>one</p></body>");

        Assert.Equal(["one|0"], PageTexts(pdf));
    }

    [Fact]
    public void Escapes_in_the_text_of_a_box_are_read()
    {
        var pdf = Pages(@"@page { @bottom-center { content: '\2014  ' counter(page) ' \2014' } }", "<body><p>one</p></body>");

        Assert.Contains("— 1 —", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Boxes_of_the_first_page_rule_are_only_on_the_first_page()
    {
        var pdf = Pages("@page { @top-center { content: 'every' } } @page :first { @top-center { content: 'cover' } }");

        Assert.Equal(["one|cover", "two|every", "three|every"], PageTexts(pdf));
    }

    [Fact]
    public void Content_none_takes_a_box_away()
    {
        var pdf = Pages("@page { @top-center { content: 'every' } } @page :left { @top-center { content: none } }");

        Assert.Equal(["one|every", "two", "three|every"], PageTexts(pdf));
    }

    [Fact]
    public void A_box_is_styled_by_its_own_declarations_and_inherits_from_the_page()
    {
        var pdf = Pages(
            "html { color: rgb(0, 0, 255) } @page { @top-left { content: 'blue' } @top-right { content: 'red'; color: rgb(255, 0, 0) } }",
            "<body><p>one</p></body>");

        var content = pdf.PageContents()[0];
        Assert.Matches(new Regex(@"0 0 1 rg\s+(?:\S+ Tr\s+)?1 0 0 1 [\d.]+ [\d.]+ Tm"), content);
        Assert.Contains("1 0 0 rg", content, StringComparison.Ordinal);
    }

    [Fact]
    public void A_string_set_by_the_document_is_shown_on_its_pages()
    {
        var pdf = Pages(
            "h1 { string-set: chapter content() } @page { @top-center { content: string(chapter) } }",
            "<body><h1>Alpha</h1><p>a</p><p style='break-before:page'>b</p><h1 style='break-before:page'>Beta</h1></body>");

        Assert.Equal(["Alpha|a|Alpha", "b|Alpha", "Beta|Beta"], PageTexts(pdf));
    }

    [Fact]
    public void The_keywords_of_string_pick_the_first_the_last_or_the_one_the_page_starts_with()
    {
        const string body =
            "<body><p>intro</p><h2>A</h2><p>x</p><h2>B</h2><p style='break-before:page'>y</p><h2>C</h2></body>";

        string Shown(string keyword) =>
            string.Join(",", PageTexts(Pages($"h2 {{ string-set: s content() }} @page {{ @top-center {{ content: '<' string(s, {keyword}) '>' }} }}", body))
                .Select(text => Regex.Match(text, "<(.*?)>").Groups[1].Value));

        // The second page starts with a paragraph and sets C further down: "first" is C, "start" the B it
        // came in with, and "first-except" nothing, as on every page that sets the string.
        Assert.Equal("A,C", Shown("first"));
        Assert.Equal(",B", Shown("start"));
        Assert.Equal("B,C", Shown("last"));
        Assert.Equal(",", Shown("first-except"));
    }

    [Fact]
    public void A_string_may_join_text_and_attributes()
    {
        var pdf = Pages(
            "h1 { string-set: title 'Chapter ' attr(data-n) ': ' content() } @page { @top-center { content: string(title) } }",
            "<body><h1 data-n='4'>Rivers</h1></body>");

        Assert.Contains("Chapter 4: Rivers", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_running_element_is_taken_out_of_the_flow_and_shown_in_the_margin_of_every_page()
    {
        var pdf = Pages(
            ".header { position: running(header) } @page { @top-center { content: element(header) } }",
            "<body><div class='header'>Report <b>2026</b></div><p>one</p><p style='break-before:page'>two</p></body>");

        Assert.Equal(2, pdf.PageCount);
        Assert.All(Enumerable.Range(0, 2), page => Assert.True(Place(pdf, page, "Report").Y > 841.89f - 27.75f));
        Assert.True(Place(pdf, 0, "one").Y > 841.89f - 60, "the running element leaves no space where it was written");
    }

    [Fact]
    public void A_running_element_written_later_shows_from_the_page_it_is_written_on()
    {
        var pdf = Pages(
            ".h { position: running(h) } @page { @top-center { content: element(h) } }",
            "<body><div class='h'>First</div><p>one</p><p style='break-before:page'>two</p><div class='h'>Second</div>" +
            "<p style='break-before:page'>three</p></body>");

        // element() without a keyword shows the first one written on the page, else the one the page came in with.
        Assert.Equal(["First|one", "Second|two", "Second|three"], PageTexts(pdf).Select(Sorted));

        static string Sorted(string text) => string.Join("|", text.Split('|').OrderBy(part => part, StringComparer.Ordinal));
    }

    [Fact]
    public void A_box_showing_a_running_element_never_written_is_empty()
    {
        var pdf = Pages("@page { @top-center { content: element(missing) } }", "<body><p>one</p></body>");

        Assert.Equal(["one"], PageTexts(pdf));
    }

    [Fact]
    public void Margin_boxes_take_the_font_size_of_the_root()
    {
        var pdf = Pages("html { font-size: 20px } @page { @top-center { content: 'big' } }", "<body><p>one</p></body>");

        Assert.Matches(new Regex(@"/F\d+ 15 Tf"), pdf.PageContents()[0]);
    }
}
