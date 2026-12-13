using System.Text.RegularExpressions;
using static Papira.Tests.PrintedPages;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// A whole page of HTML made into a whole document, as Chrome prints it: the pages it flows over, where
/// they break, what is fixed to every one of them, and what the markup says about the file. The places
/// and breaks were compared with what Chrome prints from the same markup.
/// </summary>
public sealed class HtmlDocumentTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-document-");

    public void Dispose() => _folder.Delete(recursive: true);

    /// <summary>Ten lines of 15 pt each, written so that no font breaks them differently.</summary>
    private static string TenLines(string style = "") =>
        $"<p style='margin:0;line-height:20px;{style}'>" + string.Join("<br>", Enumerable.Range(0, 10).Select(i => $"line{i}")) + "</p>";

    /// <summary>
    /// A spacer that leaves room for so many of the ten lines on the first page: the A4 page area is
    /// 1048.5 px high, and a line is 20 px.
    /// </summary>
    private static string Spacer(int lines) => $"<div style='height:{1048.5 - (lines * 20) - 5}px'></div>";

    private static PdfInspector Body(string body, string css = "") =>
        Print($"<!DOCTYPE html><html><head><style>body {{ margin: 0 }} {css}</style></head><body>{body}</body></html>");

    // ---- the pages ----

    [Fact]
    public void Without_page_rules_the_pages_are_A4_with_the_margins_of_Chrome()
    {
        var pdf = Body("<p style='margin:0'>Hello</p>");

        var (width, height) = Assert.Single(Sizes(pdf));
        Assert.Equal(595.28f, width, 1);
        Assert.Equal(841.89f, height, 1);
        Assert.Equal(27.75f, Place(pdf, 0, "Hello").X, 1);
    }

    [Fact]
    public void The_body_keeps_its_own_margin_inside_the_page_margin()
    {
        var pdf = Print("<p style='margin:0'>Hello</p>");

        Assert.Equal(27.75f + 6, Place(pdf, 0, "Hello").X, 1);
    }

    [Theory]
    [InlineData("<style>body { margin: 1in }</style><p style='margin:0'>Hello</p>")]
    [InlineData("<!DOCTYPE html><style>body { margin: 1in }</style><p style='margin:0'>Hello</p>")]
    [InlineData("<html><head><style>body { margin: 1in }</style></head><p style='margin:0'>Hello</p></html>")]
    public void Markup_written_without_a_body_is_given_one_as_a_browser_gives_it(string html)
    {
        var pdf = Print(html);

        Assert.Equal(27.75f + 72, Place(pdf, 0, "Hello").X, 1);
    }

    [Fact]
    public void The_markup_flows_over_as_many_pages_as_it_needs()
    {
        var pdf = Body(string.Concat(Enumerable.Range(0, 120).Select(i => $"<p>paragraph {i}</p>")));

        Assert.True(pdf.PageCount > 2, $"120 paragraphs fill more than two pages, not {pdf.PageCount}");
        Assert.Equal(0, PageOf(pdf, "paragraph 0"));
        Assert.Equal(pdf.PageCount - 1, PageOf(pdf, "paragraph 119"));
    }

    [Fact]
    public void Writing_the_same_document_twice_gives_the_same_file()
    {
        var document = Document(
            "<style>@page { @bottom-center { content: counter(page) ' / ' counter(pages) } } h1 { string-set: t content() } " +
            "@page { @top-center { content: string(t) } } .fixed { position: fixed; top: 0 }</style>" +
            "<div class='fixed'>fixed</div><h1>Title</h1>" + string.Concat(Enumerable.Range(0, 80).Select(i => $"<p>paragraph {i}</p>")),
            o => o.Bookmarks());

        Assert.Equal(document.GeneratePdf(), document.GeneratePdf());
    }

    [Fact]
    public void A_file_finds_what_it_names_in_the_folder_it_is_in()
    {
        File.Copy(Asset("circle-rgba.png"), Path.Combine(_folder.FullName, "logo.png"));
        File.WriteAllText(Path.Combine(_folder.FullName, "print.css"), "@page { size: A5 }");
        var path = Path.Combine(_folder.FullName, "report.html");
        File.WriteAllText(path, "<link rel='stylesheet' href='print.css'><img src='logo.png' width='50'><p>report</p>");

        var pdf = Inspect(Papira.Document.FromHtmlFile(path).WithMetadata(new DocumentMetadata { CreationDate = CreationDate }).GeneratePdf());

        Assert.Equal(419.53f, Sizes(pdf)[0].Width, 1);
        Assert.Contains("/Subtype/Image", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_cannot_be_read_throws_at_once()
    {
        Assert.ThrowsAny<IOException>(() => Papira.Document.FromHtmlFile(Path.Combine(_folder.FullName, "missing.html")));
    }

    // ---- what the markup says about itself ----

    [Fact]
    public void The_head_of_the_markup_becomes_the_metadata_of_the_file()
    {
        var pdf = Print(
            "<html lang='tr-TR'><head><title>  Quarterly\n report </title><meta name='author' content='Ayşe Örnek'>" +
            "<meta name='description' content='Sales of the quarter'><meta name='keywords' content='sales, q3'>" +
            "<meta name='generator' content='Template engine'></head><body><p>text</p></body></html>");

        var strings = pdf.ExtractStrings();
        Assert.Contains("Quarterly report", strings);
        Assert.Contains("Ayşe Örnek", strings);
        Assert.Contains("Sales of the quarter", strings);
        Assert.Contains("sales, q3", strings);
        Assert.Contains("Template engine", strings);
        Assert.Contains("/Lang(tr-TR)", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Metadata_given_in_code_wins_over_the_markup_field_by_field()
    {
        var pdf = Inspect(Papira.Document
            .FromHtml("<title>From markup</title><meta name='author' content='Markup author'><p>text</p>")
            .WithMetadata(new DocumentMetadata { Title = "From code", CreationDate = CreationDate })
            .GeneratePdf());

        var strings = pdf.ExtractStrings();
        Assert.Contains("From code", strings);
        Assert.DoesNotContain("From markup", strings);
        Assert.Contains("Markup author", strings);
    }

    [Fact]
    public void A_title_inside_a_drawing_is_not_the_title_of_the_document()
    {
        var pdf = Print("<svg width='10' height='10'><title>circle</title></svg><p>text</p>");

        Assert.DoesNotContain("circle", pdf.ExtractStrings());
    }

    [Fact]
    public void The_headings_are_no_outline_unless_asked()
    {
        var pdf = Print("<h1>One</h1><h2>Two</h2>");

        Assert.DoesNotContain("/Outlines", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Bookmarks_make_the_headings_the_outline_nested_as_they_are()
    {
        var pdf = Print("<h1>One</h1><h2>One a</h2><h2>One b</h2><h1 style='break-before:page'>Two</h1><h3>Two a</h3>", o => o.Bookmarks());

        Assert.Contains("/Type/Outlines", pdf.Raw, StringComparison.Ordinal);
        Assert.Equal(5, Regex.Count(pdf.Raw, "/Title<FEFF"));

        // Two headings at the top, the first with two below it.
        Assert.Matches(@"<</Type/Outlines/First \d+ 0 R/Last \d+ 0 R/Count 5>>", pdf.Raw);
        Assert.Matches(@"/Title<FEFF004F006E0065>/Parent \d+ 0 R/Next \d+ 0 R/Dest\[[^\]]+\]/First \d+ 0 R/Last \d+ 0 R/Count 2>>", pdf.Raw);
    }

    [Fact]
    public void A_link_to_an_element_on_a_later_page_jumps_to_that_page()
    {
        var pdf = Print("<a href='#end'>to the end</a><p style='break-before:page'>middle</p><h2 id='end' style='break-before:page'>End</h2>");

        var pages = Regex.Matches(pdf.Raw, @"(\d+) 0 obj\s*<</Type/Page/").Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(3, pages.Count);
        Assert.Matches($@"/Subtype/Link/F 4/Border\[0 0 0\]/Rect\[[^\]]+\]/Dest\[{pages[2]} 0 R/XYZ ", pdf.Raw);
    }

    // ---- fixed to the page ----

    [Fact]
    public void An_element_fixed_to_the_page_is_drawn_on_every_page_against_the_page_area()
    {
        // Measured in Chrome: a fixed header at the top left of a page with 50px margins, a 4px border and
        // 10px of padding starts 48 pt in.
        var pdf = Print(
            "<style>@page { margin: 50px; border: 4px solid blue; padding: 10px } body { margin: 0 } " +
            ".h { position: fixed; top: 0; left: 0 }</style>" +
            "<div class='h'>Header fixed</div><div style='height:2500px'></div><p>End</p>");

        Assert.Equal(3, pdf.PageCount);
        for (var page = 0; page < 3; page++)
            Assert.Equal(48, Place(pdf, page, "Header fixed").X, 1);
    }

    [Fact]
    public void An_element_fixed_to_the_bottom_stands_at_the_bottom_of_every_page()
    {
        var pdf = Print(
            "<style>@page { margin: 1in } body { margin: 0 } .f { position: fixed; bottom: 0; right: 0; line-height: 20px }</style>" +
            "<div class='f'>footer</div><div style='height:1500px'></div>");

        Assert.Equal(2, pdf.PageCount);
        for (var page = 0; page < 2; page++)
        {
            var (x, y) = Place(pdf, page, "footer");
            Assert.InRange(y, 72, 72 + 15);
            Assert.InRange(x, 595.28f - 72 - 60, 595.28f - 72);
        }
    }

    // ---- breaks ----

    [Theory]
    [InlineData("break-before:page")]
    [InlineData("page-break-before:always")]
    public void A_break_before_a_block_starts_it_on_a_new_page(string style)
    {
        var pdf = Body($"<p>one</p><p style='{style}'>two</p>");

        Assert.Equal(["one", "two"], PageTexts(pdf));
    }

    [Theory]
    [InlineData("break-after:page")]
    [InlineData("page-break-after:always")]
    public void A_break_after_a_block_starts_the_next_on_a_new_page(string style)
    {
        var pdf = Body($"<p style='{style}'>one</p><p>two</p>");

        Assert.Equal(["one", "two"], PageTexts(pdf));
    }

    [Fact]
    public void Breaks_with_nothing_between_them_are_one_break()
    {
        // Measured in Chrome: the break after the paragraph and the one before the heading inside the next
        // block make one new page, not two.
        var pdf = Body("<p style='break-after:page'>one</p><div><h1 style='break-before:page'>two</h1></div>");

        Assert.Equal(["one", "two"], PageTexts(pdf));
    }

    [Fact]
    public void An_empty_block_between_two_breaks_is_an_empty_page()
    {
        var pdf = Body("<p style='break-after:page'>one</p><div></div><p style='break-before:page'>two</p>");

        Assert.Equal(["one", "", "two"], PageTexts(pdf));
    }

    [Fact]
    public void A_break_before_the_first_block_makes_no_empty_page()
    {
        var pdf = Body("<h1 style='break-before:page'>one</h1>");

        Assert.Equal(1, pdf.PageCount);
    }

    [Fact]
    public void A_block_after_a_break_keeps_its_top_margin()
    {
        // Measured in Chrome: a paragraph that starts a page after a forced break is 12 pt lower than one
        // without its margin.
        var pdf = Body("<p style='margin:0'>one</p><p style='margin:12pt 0 0;break-before:page'>two</p><p style='margin:0;break-before:page'>three</p>");

        Assert.Equal(12, Place(pdf, 2, "three").Y - Place(pdf, 1, "two").Y, 1);
    }

    [Fact]
    public void A_block_that_may_not_break_inside_goes_on_to_the_next_page_whole()
    {
        var pdf = Body(Spacer(4) + TenLines("break-inside:avoid"));

        Assert.Equal(1, PageOf(pdf, "line0"));
        Assert.Equal(1, PageOf(pdf, "line9"));
    }

    [Fact]
    public void A_heading_that_may_not_be_parted_from_what_follows_goes_with_it()
    {
        var pdf = Body($"{Spacer(1)}<h2 style='margin:0;line-height:20px;break-after:avoid'>Heading</h2>{TenLines("break-inside:avoid")}");

        Assert.Equal(1, PageOf(pdf, "Heading"));
        Assert.Equal(1, PageOf(pdf, "line0"));
    }

    [Fact]
    public void Breaks_inside_markup_in_a_container_still_break_its_page()
    {
        var pdf = Inspect(Generate(c => c.Html("<p>one</p><p style='break-before:page'>two</p>")));

        Assert.Equal(["one", "two"], PageTexts(pdf));
    }

    // ---- orphans and widows ----

    [Fact]
    public void A_paragraph_leaves_no_single_line_at_the_bottom_of_a_page()
    {
        // Measured in Chrome: room for one line moves the whole paragraph on, since two must stay together.
        var pdf = Body(Spacer(1) + TenLines());

        Assert.Equal(1, PageOf(pdf, "line0"));
    }

    [Fact]
    public void A_paragraph_leaves_no_single_line_at_the_top_of_a_page()
    {
        // Measured in Chrome: room for nine lines puts eight on the first page, so two go to the next.
        var pdf = Body(Spacer(9) + TenLines());

        Assert.Equal(0, PageOf(pdf, "line7"));
        Assert.Equal(1, PageOf(pdf, "line8"));
    }

    [Fact]
    public void Orphans_and_widows_say_how_many_lines_stay_together()
    {
        var orphans = Body(Spacer(3) + TenLines("orphans:4"));
        var widows = Body(Spacer(6) + TenLines("widows:5"));

        Assert.Equal(1, PageOf(orphans, "line0"));
        Assert.Equal(0, PageOf(widows, "line4"));
        Assert.Equal(1, PageOf(widows, "line5"));
    }

    [Fact]
    public void Orphans_of_one_let_a_single_line_stand_at_the_bottom()
    {
        var pdf = Body(Spacer(1) + TenLines("orphans:1"));

        Assert.Equal(0, PageOf(pdf, "line0"));
        Assert.Equal(1, PageOf(pdf, "line1"));
    }

    [Fact]
    public void A_paragraph_that_cannot_keep_both_its_orphans_and_widows_moves_on_whole()
    {
        var pdf = Body(Spacer(3) + TenLines("orphans:6;widows:6"));

        Assert.Equal(1, PageOf(pdf, "line0"));
        Assert.Equal(1, PageOf(pdf, "line9"));
    }
}
