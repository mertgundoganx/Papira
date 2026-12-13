using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// The <c>@page</c> rules of a whole document: the size of its pages, their margins, the first, left,
/// right, blank and named pages, and what is painted on them. The pages were printed by Chrome from the
/// same markup; where the two differ, the test says why.
/// </summary>
public class PageRuleTests
{
    /// <summary>A paragraph on each of three pages, with nothing around it.</summary>
    private const string ThreePages =
        "<body style='margin:0'><p style='margin:0'>one</p><p style='margin:0;break-before:page'>two</p>" +
        "<p style='margin:0;break-before:page'>three</p></body>";

    private static PdfInspector Pages(string css, string body = ThreePages, Action<HtmlOptions>? options = null) =>
        Print($"<html><head><style>{css}</style></head>{body}</html>", options);

    [Theory]
    [InlineData("A5", 419.53f, 595.28f)]
    [InlineData("A4", 595.28f, 841.89f)]
    [InlineData("A3", 841.89f, 1190.55f)]
    [InlineData("B5", 498.9f, 708.66f)]
    [InlineData("B4", 708.66f, 1000.63f)]
    [InlineData("JIS-B5", 515.91f, 728.5f)]
    [InlineData("JIS-B4", 728.5f, 1031.81f)]
    [InlineData("letter", 612, 792)]
    [InlineData("legal", 612, 1008)]
    [InlineData("ledger", 792, 1224)]
    public void A_named_size_gives_the_paper_of_that_name(string name, float width, float height)
    {
        var (w, h) = Sizes(Pages($"@page {{ size: {name} }}"))[0];

        Assert.Equal(width, w, 1);
        Assert.Equal(height, h, 1);
    }

    [Theory]
    [InlineData("A5 landscape", 595.28f, 419.53f)]
    [InlineData("landscape A5", 595.28f, 419.53f)]
    [InlineData("letter portrait", 612, 792)]
    [InlineData("landscape", 841.89f, 595.28f)]
    [InlineData("portrait", 595.28f, 841.89f)]
    [InlineData("100mm 150mm", 283.46f, 425.2f)]
    [InlineData("5in", 360, 360)]
    [InlineData("400px 300pt", 300, 300)]
    [InlineData("auto", 595.28f, 841.89f)]
    public void The_size_of_a_page_is_a_name_an_orientation_or_lengths(string size, float width, float height)
    {
        var (w, h) = Sizes(Pages($"@page {{ size: {size} }}"))[0];

        Assert.Equal(width, w, 1);
        Assert.Equal(height, h, 1);
    }

    [Theory]
    [InlineData("A6")]
    [InlineData("-5in")]
    [InlineData("0 0")]
    [InlineData("1in 2in 3in")]
    [InlineData("landscape portrait")]
    [InlineData("A5 letter")]
    [InlineData("10%")]
    public void A_size_that_means_nothing_leaves_the_default(string size)
    {
        var (w, h) = Sizes(Pages($"@page {{ size: {size} }}"))[0];

        Assert.Equal(595.28f, w, 1);
        Assert.Equal(841.89f, h, 1);
    }

    [Fact]
    public void The_last_size_that_means_something_is_the_one_used()
    {
        var (w, h) = Sizes(Pages("@page { size: A5; size: nonsense } @page { size: letter landscape }"))[0];

        Assert.Equal(792, w, 1);
        Assert.Equal(612, h, 1);
    }

    [Fact]
    public void The_size_of_a_page_is_the_same_on_every_page()
    {
        var sizes = Sizes(Pages("@page { size: A5 }"));

        Assert.Equal(3, sizes.Count);
        Assert.All(sizes, size => Assert.Equal(419.53f, size.Width, 1));
    }

    [Fact]
    public void Without_page_rules_the_options_say_what_the_pages_are()
    {
        var pdf = Pages("", options: o => o.PageSize(PageSizes.Letter).PageMargin(36));

        var (w, h) = Sizes(pdf)[0];
        Assert.Equal(612, w, 1);
        Assert.Equal(792, h, 1);
        Assert.Equal(36, Place(pdf, 0, "one").X, 1);
    }

    [Fact]
    public void Page_rules_win_over_the_options()
    {
        var pdf = Pages("@page { size: A5; margin: 10mm }", options: o => o.PageSize(PageSizes.Letter).PageMargin(36));

        Assert.Equal(419.53f, Sizes(pdf)[0].Width, 1);
        // Chrome starts the page area at the margin rounded to whole CSS pixels: 1 cm is 38 of them.
        Assert.Equal(28.5f, Place(pdf, 0, "one").X, 0.01);
    }

    [Fact]
    public void A_page_rule_that_leaves_a_margin_out_keeps_the_one_the_options_give()
    {
        var pdf = Pages("@page { margin-top: 1in }", options: o => o.PageMargin(36));

        Assert.Equal(36, Place(pdf, 0, "one").X, 1);
    }

    [Theory]
    [InlineData("margin: 1in", 72)]
    [InlineData("margin: 0", 0)]
    [InlineData("margin: 2cm 3cm", 84.75f)] // 3 cm is 113.4 CSS pixels, which Chrome rounds to 113
    [InlineData("margin-left: 50px", 37.5f)]
    [InlineData("margin: 10%", 59.25f)] // a tenth of 793.7 pixels, rounded to 79
    [InlineData("margin: -1in", -72)] // Chrome prints the text off the page too
    public void The_margins_of_a_page_put_its_text_in(string margin, float left)
    {
        var pdf = Pages($"@page {{ {margin} }}");

        Assert.Equal(left, Place(pdf, 0, "one").X, 1);
    }

    [Fact]
    public void Margins_that_leave_no_room_are_not_used()
    {
        var pdf = Pages("@page { size: 2in; margin: 1.5in }");

        Assert.Equal(27.75f, Place(pdf, 0, "one").X, 1);
    }

    [Fact]
    public void The_first_page_has_margins_of_its_own()
    {
        var pdf = Pages("@page { margin: 1in } @page :first { margin-top: 3in }");

        var (_, first) = Place(pdf, 0, "one");
        var (_, second) = Place(pdf, 1, "two");

        Assert.Equal(144, second - first, 1);
    }

    [Fact]
    public void The_first_page_is_a_right_hand_page_and_the_second_a_left_hand_one()
    {
        var pdf = Pages("@page :left { margin-left: 1in } @page :right { margin-left: 2in }");

        Assert.Equal(144, Place(pdf, 0, "one").X, 1);
        Assert.Equal(72, Place(pdf, 1, "two").X, 1);
        Assert.Equal(144, Place(pdf, 2, "three").X, 1);
    }

    [Fact]
    public void A_document_written_right_to_left_starts_on_a_left_hand_page()
    {
        var pdf = Print(
            "<html dir='rtl'><head><style>@page :left { margin-left: 1in } @page :right { margin-left: 2in }</style></head>" +
            "<body style='margin:0'><p style='margin:0;text-align:left'>one</p></body></html>");

        // The page area of such a document is laid out from the right, in whole pixels, which leaves it a
        // fraction of a point left of the margin on A4: Chrome prints the text at 71.78.
        Assert.Equal(71.78, Place(pdf, 0, "one").X, 1);
    }

    [Fact]
    public void A_rule_with_more_to_say_wins_over_an_earlier_one_with_less()
    {
        // A rule for the first page is more specific than one for every page, so it wins though written first.
        var pdf = Pages("@page :first { margin-left: 1in } @page { margin-left: 2in }");

        Assert.Equal(72, Place(pdf, 0, "one").X, 1);
        Assert.Equal(144, Place(pdf, 1, "two").X, 1);
    }

    [Fact]
    public void A_break_to_a_right_hand_page_leaves_a_blank_page_where_it_falls_on_a_left_one()
    {
        // Chrome prints no blank page here; the CSS fragmentation module asks for one, and so do the
        // printers of books, so Papira puts it in.
        var pdf = Pages(
            "@page :blank { @top-center { content: 'intentionally blank' } }",
            "<body style='margin:0'><p style='margin:0'>one</p><p style='margin:0;break-before:right'>two</p></body>");

        Assert.Equal(3, pdf.PageCount);
        Assert.Equal(["one", "intentionally blank", "two"], PageTexts(pdf));
    }

    [Theory]
    [InlineData("left", 2)]
    [InlineData("verso", 2)]
    [InlineData("right", 3)]
    [InlineData("recto", 3)]
    [InlineData("page", 2)]
    public void A_break_to_a_side_turns_one_page_or_two(string side, int pages)
    {
        var pdf = Pages("", $"<body><p>one</p><p style='break-before:{side}'>two</p></body>");

        Assert.Equal(pages, pdf.PageCount);
        Assert.Equal(pages - 1, PageOf(pdf, "two"));
    }

    [Fact]
    public void A_blank_page_has_no_text_of_the_document()
    {
        var pdf = Pages(
            "@page { @bottom-center { content: counter(page) } } @page :blank { @bottom-center { content: none } }",
            "<body><p>one</p><h1 style='break-before:right'>two</h1></body>");

        Assert.Equal(["one|1", "", "two|3"], PageTexts(pdf));
    }

    [Fact]
    public void A_block_that_names_its_pages_starts_on_a_page_of_that_name()
    {
        var pdf = Pages(
            "@page wide { size: A4 landscape } .wide { page: wide }",
            "<body><p>one</p><div class='wide'><p>two</p><p>three</p></div><p>four</p></body>");

        var sizes = Sizes(pdf);
        Assert.Equal(3, sizes.Count);
        Assert.Equal(595.28f, sizes[0].Width, 1);
        Assert.Equal(841.89f, sizes[1].Width, 1);
        Assert.Equal(595.28f, sizes[2].Width, 1);
        Assert.Equal(["one", "two|three", "four"], PageTexts(pdf));
    }

    [Fact]
    public void Blocks_that_name_the_same_pages_one_after_another_share_them()
    {
        var pdf = Pages(
            "@page wide { size: A4 landscape } .wide { page: wide }",
            "<body><p class='wide'>one</p><p class='wide'>two</p><p>three</p></body>");

        Assert.Equal(["one|two", "three"], PageTexts(pdf));
        Assert.Equal(841.89f, Sizes(pdf)[0].Width, 1);
    }

    [Fact]
    public void The_body_names_the_pages_of_the_whole_document()
    {
        // Measured in Chrome: the body's name gives the first page and the ones after a block of its own.
        var pdf = Pages(
            "@page wide { size: A4 landscape } @page tall { size: A5 } body { page: wide } .tall { page: tall }",
            "<body><p>one</p><p class='tall'>two</p><p>three</p></body>");

        var sizes = Sizes(pdf);
        Assert.Equal([841.89f, 419.53f, 841.89f], sizes.Select(size => MathF.Round(size.Width, 2)));
    }

    [Fact]
    public void The_first_page_of_a_name_is_matched_by_first_only_on_the_first_page_of_the_document()
    {
        var pdf = Pages(
            "@page chapter { margin-left: 1in } @page chapter:first { margin-left: 2in } .c { page: chapter }",
            "<body style='margin:0'><p style='margin:0'>one</p><p class='c' style='margin:0'>two</p></body>");

        Assert.Equal(72, Place(pdf, 1, "two").X, 1);
    }

    [Fact]
    public void The_background_of_a_page_covers_all_of_it()
    {
        var pdf = Pages("@page { background: rgb(255, 255, 0) }");

        for (var page = 0; page < 3; page++)
        {
            var (x, y, width, height) = Box(pdf, page, "1 1 0");
            Assert.Equal((0, 0, 595.28f, 841.89f), (x, y, MathF.Round(width, 2), MathF.Round(height, 2)));
        }
    }

    [Fact]
    public void The_border_and_padding_of_a_page_sit_inside_its_margins()
    {
        // Measured in Chrome: a 50px margin, a 4px border and 10px of padding put the text 48 pt in.
        var pdf = Pages(
            "@page { margin: 50px; border: 4px solid rgb(0, 0, 255); padding: 10px; background: rgb(255, 255, 0) }",
            "<body style='margin:0'><p style='margin:0'>one</p></body>");

        Assert.Equal(48, Place(pdf, 0, "one").X, 1);
        var (x, _, width, _) = Box(pdf, 0, "1 1 0");
        Assert.Equal(0, x, 1);
        Assert.Equal(595.28f, width, 1);
        Assert.Contains(Boxes(pdf, 0), box => box.Colour == "0 0 1");
    }

    [Fact]
    public void The_page_counter_may_be_set_on_the_first_page()
    {
        // Chrome counts 5, 1, 2 here; CSS Paged Media carries the counter on, and so does Papira.
        var pdf = Pages("@page { @bottom-center { content: counter(page) } } @page :first { counter-reset: page 5 }");

        Assert.Equal(["one|5", "two|6", "three|7"], PageTexts(pdf));
    }

    [Fact]
    public void The_page_counter_may_count_in_steps()
    {
        var pdf = Pages("@page { counter-increment: page 2; @bottom-center { content: counter(page) } }");

        Assert.Equal(["one|2", "two|4", "three|6"], PageTexts(pdf));
    }

    [Fact]
    public void A_page_rule_inside_a_print_query_applies()
    {
        var pdf = Pages("@media print { @page { size: A5 } } @media screen { @page { size: A3 } }");

        Assert.Equal(419.53f, Sizes(pdf)[0].Width, 1);
    }

    [Fact]
    public void Markup_in_a_container_ignores_page_rules()
    {
        var pdf = TestDocuments.Inspect(TestDocuments.Generate(c => c.Html(
            "<style>@page { size: A5; margin: 0; @top-center { content: 'margin' } }</style><p>one</p>")));

        Assert.Equal(595.28f, Sizes(pdf)[0].Width, 1);
        Assert.DoesNotContain("margin", pdf.ExtractText(), StringComparison.Ordinal);
    }
}
