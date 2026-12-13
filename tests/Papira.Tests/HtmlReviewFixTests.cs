using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// What a review of the HTML layer of 1.6 found: markup that threw or ran away where 1.5 printed it, text
/// that went missing at a break, values that were read wrong. Every document here was printed by Chrome from
/// the same markup; where a place is asserted it is one both engines agree on, and where Chrome reads a
/// value differently from what a reader might expect — <c>size: A6</c>, a break at the start of a cell — the
/// test follows Chrome.
/// </summary>
public class HtmlReviewFixTests
{
    private static PdfInspector Box(string html) => Inspect(Generate(c => c.Html(html)));

    private static PdfInspector Print(string html, Action<HtmlOptions>? options = null) => PrintedPages.Print(html, options);

    private static List<string> Pages(PdfInspector pdf) => PrintedPages.PageTexts(pdf);

    private static (float X, float Y) Place(PdfInspector pdf, int page, string text) => PrintedPages.Place(pdf, page, text);

    /// <summary>The text drawn, without the spaces, which the runs of a line are not always cut at.</summary>
    private static string Letters(PdfInspector pdf) => string.Concat(pdf.ExtractText().Where(c => !char.IsWhiteSpace(c)));

    // ---- an element not displayed beside a float ----

    [Theory]
    [InlineData("""<p><span style="display:none">x</span><span style="float:left">F</span></p>""", "F")]
    [InlineData("""<div><span style="display:none">Note:</span><div style="float:right">icon</div></div>""", "icon")]
    [InlineData("""<p><b><i style="display:none">x</i></b><span style="float:left">F</span></p>""", "F")]
    public void An_element_not_displayed_beside_a_float_leaves_the_float_alone(string html, string text)
    {
        // A paragraph of nothing but a float and an element that is not displayed threw from the line
        // breaker, which had no text to size an empty line with.
        Assert.Contains(text, Box(html).ExtractText(), StringComparison.Ordinal);
        Assert.Contains(text, Print(html).ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_float_after_an_element_not_displayed_stands_where_it_stands_without_it()
    {
        var with = Print("""<p><span style="display:none">x</span><span style="float:left">F</span></p><p>after</p>""");
        var without = Print("""<p><span style="float:left">F</span></p><p>after</p>""");

        Assert.Equal(Place(without, 0, "F"), Place(with, 0, "F"));
        Assert.Equal(Place(without, 0, "after"), Place(with, 0, "after"));
    }

    // ---- what a rule puts before and after an element ----

    [Fact]
    public void An_element_holding_only_what_a_rule_puts_before_it_is_empty()
    {
        // Chrome matches :empty: what ::before writes is not part of the document.
        var red = CssPages.Red("""
            <style>.e::before { content: "*" } .e:empty { color: #ff0000 } .f::before { content: "+" } .f:empty { color: #ff0000 }</style>
            <p><span class="e"></span> <span class="f">full</span></p>
            """);

        Assert.Contains("*", red);
        Assert.DoesNotContain("+full", red);
        Assert.DoesNotContain("full", red);
    }

    [Fact]
    public void A_string_set_from_the_text_leaves_out_what_rules_put_around_it_and_counts_what_they_put_before()
    {
        var pdf = Print("""
            <style>
              @page { size: A6; margin: 15mm; @top-center { content: "[" string(t) "]" } }
              body { counter-reset: h }
              h1 { counter-increment: h; string-set: t content(before) "|" content(text); break-before: page; font-size: 12pt }
              h1::before { content: "Ch " counter(h) ": " }
              h1::after { content: " (end)" }
            </style>
            <h1>Alpha</h1><h1>Beta</h1>
            """);

        Assert.Contains("[Ch 1: |Alpha]", Pages(pdf)[0], StringComparison.Ordinal);
        Assert.Contains("[Ch 2: |Beta]", Pages(pdf)[1], StringComparison.Ordinal);
    }

    // ---- custom properties in page rules ----

    [Fact]
    public void A_page_rule_reads_the_custom_properties_of_the_root()
    {
        var pdf = Print("""
            <style>
              :root { --m: 60mm; --t: "Report"; --s: A5 }
              @page { size: var(--s); margin: var(--m); @top-left { content: var(--t) " x" } }
            </style>
            <p>first page</p>
            """);

        // Chrome: an A5 page, the text 60 mm in plus the 8 px of the body, the header at the margin's edge.
        var (width, height) = Assert.Single(PrintedPages.Sizes(pdf));
        Assert.Equal(419.53f, width, 0.1f);
        Assert.Equal(595.28f, height, 0.1f);
        Assert.Equal(176.08f, Place(pdf, 0, "first page").X, 0.3f);
        Assert.Equal(170.08f, Place(pdf, 0, "Report x").X, 0.3f);
    }

    [Fact]
    public void A_page_rule_that_names_a_custom_property_nobody_set_is_passed_over()
    {
        var pdf = Print("<style>@page { size: A5; margin: var(--missing) }</style><p>text</p>");

        // The margin is the default one, as though the declaration were not there.
        Assert.Equal(PrintedPages.Print("<style>@page { size: A5 }</style><p>text</p>").ExtractText(), pdf.ExtractText());
        Assert.Equal(Place(PrintedPages.Print("<style>@page { size: A5 }</style><p>text</p>"), 0, "text"), Place(pdf, 0, "text"));
    }

    // ---- the root of a fragment ----

    [Fact]
    public void A_fragment_gives_its_margin_boxes_what_the_root_says_as_a_whole_document_does()
    {
        const string Sheet = "<style>:root { color: #ff0000; font-size: 24px } @page { @top-center { content: \"HEAD\" } }</style>";
        var fragment = Print(Sheet + "<p>x</p>");
        var document = Print($"<html><head>{Sheet}</head><body><p>x</p></body></html>");

        Assert.Equal(Place(document, 0, "HEAD"), Place(fragment, 0, "HEAD"));
        Assert.Equal(18, CssPages.Sizes(fragment)["HEAD"], 0.01f);
        Assert.Equal("1 0 0", CssPages.Colours(fragment)["HEAD"]);
    }

    // ---- breaks ----

    [Fact]
    public void A_break_asked_for_inside_a_box_that_avoids_breaks_wins()
    {
        var pdf = Print("""<p>before</p><div style="break-inside:avoid"><h2 style="break-before:page">Title</h2><p>body</p></div>""");

        // Chrome: two pages, the title at the top of the second; no page left empty between them.
        Assert.Equal(2, pdf.PageCount);
        Assert.Equal(0, PrintedPages.PageOf(pdf, "before"));
        Assert.Equal(1, PrintedPages.PageOf(pdf, "Title"));
        Assert.Equal(1, PrintedPages.PageOf(pdf, "body"));
    }

    [Fact]
    public void A_box_that_avoids_breaks_but_is_taller_than_a_page_is_broken()
    {
        var words = string.Join(' ', Enumerable.Range(0, 700).Select(i => $"w{i}"));
        var pdf = Print($"<style>@page {{ size: A5 }}</style><div style='break-inside:avoid'><p>{words}</p></div><p>END</p>");

        Assert.True(pdf.PageCount >= 2);
        Assert.Equal(0, PrintedPages.PageOf(pdf, "w0"));
        Assert.Contains("END", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("w699", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_box_that_avoids_breaks_goes_to_the_next_page_where_it_fits_there()
    {
        var filler = string.Concat(Enumerable.Range(0, 40).Select(i => $"<p>filler {i}</p>"));
        var pdf = Print($"{filler}<div style='break-inside:avoid'><p>kept one</p><p>kept two</p><p>kept three</p></div>");

        Assert.Equal(PrintedPages.PageOf(pdf, "kept one"), PrintedPages.PageOf(pdf, "kept three"));
    }

    [Fact]
    public void Text_in_a_box_shorter_than_its_line_overflows_the_box()
    {
        // Chrome draws the line over the foot of the box, and what follows starts below the box itself.
        var pdf = Print("<div style='height:10px'>one two</div><p>after</p>");

        var line = Place(pdf, 0, "one two");
        var after = Place(pdf, 0, "after");
        Assert.Equal(19.5f, line.Y - after.Y, 0.3f);
    }

    [Fact]
    public void Text_in_a_box_that_hides_its_overflow_is_drawn_inside_it_and_cut_there()
    {
        var pdf = Print("<div style='height:10px;overflow:hidden;background:#eeeeee'>one two</div><p>after</p>");

        Assert.Contains("one two", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains(" W n", pdf.PageContents()[0], StringComparison.Ordinal);
        Assert.Equal(7.5f, PrintedPages.Box(pdf, 0, "0.933 0.933 0.933").Height, 0.1f);
    }

    [Fact]
    public void Lines_that_do_not_fit_in_a_box_given_a_height_are_drawn_below_it()
    {
        // Chrome draws all three lines; the paragraph after starts where the box ends, over them.
        var pdf = Print("<div style='height:20px;width:60px'>alpha beta gamma</div><p>after</p>");

        Assert.Contains("alpha", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("gamma", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_box_given_a_height_that_ends_at_the_top_of_a_page_shows_its_text()
    {
        var pdf = Print("<style>@page{size:A5;margin:15mm}</style><div style='height:660px'></div><div style='height:30px'>F</div>");

        Assert.Equal(["", "F"], Pages(pdf));
    }

    [Fact]
    public void A_float_given_a_height_at_the_foot_of_a_page_shows_its_text()
    {
        var pdf = Print("<style>@page{size:A5;margin:15mm}</style><div style='height:660px'></div><div style='float:left;width:40px;height:30px'>F</div>");

        Assert.Equal(["", "F"], Pages(pdf));
    }

    [Theory]
    [InlineData("<table><tr><td>A</td><td><p>X</p><div style='break-before:page'>B</div></td></tr></table><p>END</p>", "A|X", "B|END")]
    [InlineData("<div style='display:grid;grid-template-columns:1fr 1fr'><div>A</div><div><p>X</p><div style='break-before:page'>B</div></div></div><p>END</p>", "A|X", "B|END")]
    [InlineData("<div style='display:grid'><div><p>X</p><div style='break-before:page'>B</div></div></div><p>END</p>", "X", "B|END")]
    [InlineData("<div style='display:flex'><div>A</div><div><p>X</p><div style='break-before:page'>B</div></div></div><p>END</p>", "A|X", "B|END")]
    public void A_break_inside_a_cell_or_an_item_breaks_the_page_there_and_loses_nothing(string html, string first, string second)
    {
        // Chrome: what comes before the break on the first page, the rest on the second.
        Assert.Equal([first, second], Pages(Print(html)));
    }

    [Theory]
    [InlineData("<table><tr><td>A</td><td><div style='break-before:page'>B</div></td></tr></table><p>END</p>")]
    [InlineData("<div style='display:grid;grid-template-columns:1fr 1fr'><div>A</div><div><div style='break-before:page'>B</div></div></div><p>END</p>")]
    [InlineData("<div style='display:flex'><div>A</div><div><div style='break-before:page'>B</div></div></div><p>END</p>")]
    public void A_break_at_the_start_of_a_cell_or_an_item_is_not_made(string html)
    {
        // Chrome breaks nowhere: there is nothing in the item yet for the break to come after.
        var pdf = Print(html);

        Assert.Equal(1, pdf.PageCount);
        Assert.Contains("B", Pages(pdf)[0], StringComparison.Ordinal);
        Assert.Contains("END", Pages(pdf)[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_break_inside_a_table_cell_of_the_fluent_api_splits_the_row_there()
    {
        var pdf = Inspect(Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.A5);
            p.Content().Column(c =>
            {
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn();
                        columns.RelativeColumn();
                    });
                    t.Cell().Text("A");
                    t.Cell().Column(x =>
                    {
                        x.Item().Text("X");
                        x.Item().PageBreak();
                        x.Item().Text("B");
                    });
                });
                c.Item().Text("END");
            });
        })).WithMetadata(new DocumentMetadata { CreationDate = CreationDate }).GeneratePdf());

        // As 1.5 laid it out: the row breaks where the cell asks, and nothing after the break is lost.
        Assert.Equal(["A|X", "B|END"], Pages(pdf));
    }

    [Fact]
    public void A_float_inside_a_box_fixed_to_the_page_is_drawn()
    {
        var pdf = Print("""
            <style>@page { size: A5; margin: 20mm } .f { float: left; width: 30px; height: 20px; background: #cccccc }</style>
            <div style="position:fixed;top:0;right:0;width:150px"><span class="f">FX</span>fixed text</div><p>body</p>
            """);

        // Chrome: the float at the left of the fixed box, its text beside it.
        var float_ = Place(pdf, 0, "FX");
        var text = Place(pdf, 0, "fixed text");
        Assert.Equal(22.5f, text.X - float_.X, 0.3f);
        Assert.Equal(float_.Y, text.Y, 0.1f);
    }

    // ---- style sheets and keywords ----

    [Fact]
    public void An_alternate_style_sheet_is_not_applied()
    {
        var red = CssPages.Red("""
            <link rel="alternate stylesheet" title="Red" href="data:text/css,.a{color:%23ff0000}">
            <link rel="stylesheet" href="data:text/css,.b{color:%23ff0000}">
            <span class="a">alternate</span> <span class="b">applied</span>
            """);

        Assert.Equal(["applied"], red.Order());
    }

    [Fact]
    public void Keywords_are_read_whatever_their_case()
    {
        var pdf = CssPages.Render("""
            <p style="DISPLAY:None">hidden</p>
            <div style="display:Flex"><span>left</span><span>right</span></div>
            <span style="display:BLOCK">own line</span><span>next</span>
            """);

        Assert.DoesNotContain("hidden", pdf.ExtractText(), StringComparison.Ordinal);
        var left = CssPages.Place(pdf, "left");
        var right = CssPages.Place(pdf, "right");
        Assert.Equal(left.Y, right.Y, 0.1f);
        Assert.True(CssPages.Place(pdf, "own line").Y > CssPages.Place(pdf, "next").Y);
    }

    [Fact]
    public void The_case_of_a_family_and_of_generated_text_is_kept()
    {
        var pdf = CssPages.Render("<style>.q::before { content: \"MiXeD \" }</style><p class=\"q\" style=\"text-align:CENTER\">text</p>");

        Assert.Contains("MiXeDtext", Letters(pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_caption_written_after_the_rows_is_the_caption_and_stands_above_them()
    {
        var pdf = Print("<table><tr><td>r1</td></tr><tr><td>r2</td></tr><caption>Cap</caption></table>");

        Assert.Equal("Cap|r1|r2", Pages(pdf)[0]);
        Assert.True(Place(pdf, 0, "Cap").Y > Place(pdf, 0, "r1").Y);
    }

    [Fact]
    public void Text_written_in_a_table_outside_its_cells_is_put_before_the_table()
    {
        var pdf = Print("<p>t</p><table><tr><td>r1</td></tr>loose text<tr><td>r2</td></tr></table>");

        Assert.Equal("t|loose text|r1|r2", Pages(pdf)[0]);
    }

    [Fact]
    public void A_quotation_inside_another_takes_the_second_pair_of_marks()
    {
        var text = Letters(Print("""
            <style>.q::before { content: open-quote } .q::after { content: close-quote } .n { quotes: "<" ">" "[" "]" }</style>
            <p><span class="q">a <span class="q">b</span> c</span></p>
            <p class="n"><span class="q">a <span class="q">b</span> c</span></p>
            <p lang="de"><span class="q">a <span class="q">b</span> c</span></p>
            <p><span class="q">after</span></p>
            """));

        Assert.Contains("“a‘b’c”", text, StringComparison.Ordinal);
        Assert.Contains("<a[b]c>", text, StringComparison.Ordinal);
        Assert.Contains("„a‚b‘c“", text, StringComparison.Ordinal);
        Assert.Contains("“after”", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_size_css_does_not_name_is_ignored_as_chrome_ignores_it()
    {
        // Chrome knows A5, A4, A3, B5, B4, JIS-B5, JIS-B4, letter, legal and ledger, and prints A6 on its default paper.
        var pdf = Print("<style>@page { size: A6 }</style><p>x</p>");

        var (width, height) = Assert.Single(PrintedPages.Sizes(pdf));
        Assert.Equal(595.28f, width, 0.1f);
        Assert.Equal(841.89f, height, 0.1f);
    }

    // ---- colours ----

    [Theory]
    [InlineData("rgb(0 128 0 / 50%)", 0, 128, 0)]
    [InlineData("rgba(0,128,0,100%)", 0, 128, 0)]
    [InlineData("rgb(10% 50% 90%)", 26, 128, 230)]
    [InlineData("rgb(255 none 0)", 255, 0, 0)]
    [InlineData("RGB(255, 0, 0)", 255, 0, 0)]
    [InlineData("hsl(120deg 100% 50%)", 0, 255, 0)]
    [InlineData("hsl(0.5turn 100% 50%)", 0, 255, 255)]
    [InlineData("hsl(200grad 50% 50%)", 64, 191, 191)]
    [InlineData("hsl(120 100 50)", 0, 255, 0)]
    [InlineData("hsla(240, 100%, 50%, 0.5)", 0, 0, 255)]
    [InlineData("hwb(120 20% 30%)", 51, 178, 51)]
    [InlineData("hwb(0 60% 60%)", 128, 128, 128)]
    [InlineData("lab(54.29 80.82 69.88)", 255, 0, 0)]
    [InlineData("lab(50% 20 -30)", 133, 108, 170)]
    [InlineData("lch(70 50 200)", 0, 194, 201)]
    [InlineData("oklab(70% -0.1 0.1)", 119, 178, 83)]
    [InlineData("oklch(0.628 0.2577 29.23)", 255, 0, 0)]
    [InlineData("oklch(0.7 0.1 250)", 109, 163, 218)]
    [InlineData("oklch(70% 50% 150)", 0, 191, 84)]
    [InlineData("oklch(0.9 0.3 140)", 75, 255, 0)]
    [InlineData("lab(90 -60 80)", 130, 254, 36)]
    [InlineData("color(srgb 0.2 0.4 0.6)", 51, 102, 153)]
    [InlineData("color(srgb-linear 0.2 0.4 0.6)", 124, 170, 203)]
    [InlineData("color(display-p3 0.2 0.6 0.3)", 0, 156, 66)]
    [InlineData("color(display-p3 1 0 0)", 255, 0, 0)]
    [InlineData("color(a98-rgb 0.3 0.5 0.7)", 29, 128, 182)]
    [InlineData("color(prophoto-rgb 0.4 0.5 0.6)", 69, 151, 173)]
    [InlineData("color(rec2020 0.3 0.6 0.4)", 0, 170, 110)]
    [InlineData("color(xyz 0.2 0.3 0.4)", 0, 167, 164)]
    [InlineData("color(xyz-d50 0.2 0.3 0.4)", 0, 168, 189)]
    public void A_css_colour_is_the_colour_chrome_prints(string css, int r, int g, int b)
    {
        var fill = Fill(css);

        Assert.NotNull(fill);
        Assert.InRange(fill.Value.R, r - 1, r + 1);
        Assert.InRange(fill.Value.G, g - 1, g + 1);
        Assert.InRange(fill.Value.B, b - 1, b + 1);
    }

    [Theory]
    [InlineData("rgb(255, 50%, 0)")]
    [InlineData("rgb(255, none, 0)")]
    [InlineData("rgb(1 2)")]
    [InlineData("rgb(1 2 3 / 4 / 5)")]
    [InlineData("hsl(120parsecs 100% 50%)")]
    [InlineData("hwb(1, 2%, 3%)")]
    [InlineData("color(nowhere 1 0 0)")]
    [InlineData("oklch(0.5 0.1)")]
    [InlineData("lab(1e999 0 0)")]
    public void A_colour_css_would_not_accept_is_ignored(string css) => Assert.Null(Fill(css));

    [Fact]
    public void A_colour_with_alpha_as_a_percentage_is_drawn_that_transparent()
    {
        var pdf = CssPages.Render("<div style='height:10px;background:rgb(0 128 0 / 50%)'></div>");

        Assert.Contains("/ca 0.5", pdf.Raw, StringComparison.Ordinal);
    }

    /// <summary>The colour a box with the background is filled in, as bytes; null where nothing was filled.</summary>
    private static (int R, int G, int B)? Fill(string css)
    {
        var pdf = CssPages.Render($"<div style='height:10px;background:{css}'></div>");
        var boxes = PrintedPages.Boxes(pdf, 0);
        if (boxes.Count == 0)
            return null;

        var parts = boxes[0].Colour.Split(' ').Select(part => (int)Math.Round(float.Parse(part, CultureInfo.InvariantCulture) * 255)).ToArray();
        return (parts[0], parts[1], parts[2]);
    }

    // ---- fonts ----

    [Fact]
    public void A_local_font_after_five_sources_that_do_not_arrive_is_used()
    {
        using var server = new MissingFonts();
        if (!server.Started)
            return; // the machine does not allow listening on a port

        var sources = string.Join(", ", Enumerable.Range(0, 5).Select(i => $"url({server.Address}missing{i}.woff2)"));
        var pdf = Print(
            $"<style>@font-face {{ font-family: Brand; src: {sources}, local('Corporate Sans') }} body {{ font-family: Brand, serif }}</style><p>Brand text</p>",
            o => o.AllowRemoteFonts(TimeSpan.FromSeconds(5), allowPrivateNetworks: true)
                .Font("Corporate Sans", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "SourceSans3-subset.woff2"))));

        Assert.Contains("+SourceSans3-Regular", pdf.Raw, StringComparison.Ordinal);
        Assert.Equal(5, server.Requests.Count);
    }

    /// <summary>A web server on the machine itself that has no font it is asked for.</summary>
    private sealed class MissingFonts : IDisposable
    {
        private readonly HttpListener? _listener;

        public ConcurrentBag<string> Requests { get; } = [];

        public MissingFonts()
        {
            for (var port = 8771; port < 8781 && _listener == null; port++)
            {
                try
                {
                    var listener = new HttpListener();
                    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                    listener.Start();
                    _listener = listener;
                    Address = $"http://127.0.0.1:{port}/";
                }
                catch (Exception exception) when (exception is HttpListenerException or PlatformNotSupportedException)
                {
                    // That port is taken or listening is not allowed; try the next one.
                }
            }

            if (_listener == null)
                return;

            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await _listener.GetContextAsync();
                    }
                    catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                    {
                        return;
                    }

                    Requests.Add(context.Request.Url!.AbsolutePath);
                    context.Response.StatusCode = 404;
                    context.Response.Close();
                }
            });
        }

        public bool Started => _listener != null;

        public string Address { get; } = string.Empty;

        public void Dispose() => _listener?.Close();
    }

    // ---- the fluent API ----

    [Fact]
    public void A_translation_by_a_number_that_is_not_finite_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.Translate(float.NaN, 0).Text("x")));
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.Translate(0, float.PositiveInfinity).Text("x")));
    }

    [Theory]
    [InlineData(90, 0)]
    [InlineData(0, -90)]
    [InlineData(float.NaN, 0)]
    [InlineData(0, 400)]
    public void A_skew_of_a_right_angle_or_more_is_refused(float x, float y) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.Skew(x, y).Text("x")));

    [Fact]
    public void A_skew_just_short_of_a_right_angle_is_drawn() =>
        Assert.Equal(1, Inspect(Generate(c => c.Skew(89, -89).Text("x"))).PageCount);

    [Theory]
    [InlineData(float.PositiveInfinity, 1)]
    [InlineData(1, float.NaN)]
    [InlineData(0, 1)]
    public void A_background_picture_of_a_size_that_is_not_a_positive_finite_number_is_refused(float width, float height)
    {
        var image = Image.FromFile(Asset("checker-palette.png"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Generate(c => c.BackgroundImage(image, b => b.Size(width, height)).Text("x")));
    }
}

/// <summary>
/// Markup from the review that made the layout run away: content pushed from page to page until the document
/// gave up at a hundred thousand pages. It runs with the other hardening tests, since it times what it guards against.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public class HtmlReviewHardeningTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private static PdfInspector Quickly(Func<byte[]> generate)
    {
        var watch = Stopwatch.StartNew();
        var pdf = Inspect(generate());
        Assert.True(watch.Elapsed < Limit, $"took {watch.Elapsed.TotalSeconds:0.0} s");
        return pdf;
    }

    [Fact]
    public void A_float_in_a_box_that_avoids_breaks_goes_with_the_box_to_the_next_page()
    {
        // The float, measured with the box and left behind when the box moved on, was all the page showed of
        // it, on every page until the document gave up.
        var paragraphs = string.Concat(Enumerable.Range(1, 60).Select(i => $"<p>para {i}</p>"));
        var html = $"<p>before</p><h2 style=\"break-inside:avoid\"><span style=\"float:left\"></span>{paragraphs}</h2><p>END</p>";

        var box = Quickly(() => Generate(c => c.Html(html)));
        var printed = Quickly(() => PrintedPages.Document(html).GeneratePdf());

        foreach (var pdf in new[] { box, printed })
        {
            Assert.InRange(pdf.PageCount, 2, 8);
            Assert.Contains("para 60", pdf.ExtractText(), StringComparison.Ordinal);
            Assert.Contains("END", pdf.ExtractText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_markup_the_review_reduced_the_runaway_to_is_laid_out()
    {
        const string Html = """
            <style>.k::before{content:counter(c) ". " attr(class)} .k::after{content:"|"; clear:both; display:block}</style><h2 style="break-inside:avoid"><span style="float:left"></span><ol class="k q"><dl class="k"><div class="k q" style="display:table"><dd class="k q" style="aspect-ratio:2"></dd></div></dl><li class="k" style="margin:10px -5px"></li></ol> w55  w56 <ol style="width:50px"><span class="k q"> w57  w58  w59 <p class="k q"> w60 </p></span> w61 </ol></h2>
            """;

        var pdf = Quickly(() => Generate(c => c.Html(Html)));

        Assert.InRange(pdf.PageCount, 1, 3);
        Assert.Contains("w61", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_box_that_avoids_breaks_and_holds_a_table_with_a_float_is_laid_out()
    {
        var words = string.Join(' ', Enumerable.Range(0, 400).Select(i => $"w{i}"));
        var html = $"<div style='break-inside:avoid;border:1px solid'><div style='float:left;width:73px;background:#dddddd'></div><table border='1'><tr><td>a</td></tr><tr><td></td><td><p>{words}</p><div style='float:left;width:52px'>F</div></td></tr></table></div><p>END</p>";

        var pdf = Quickly(() => PrintedPages.Document($"<style>@page {{ size: A6 }}</style>{html}").GeneratePdf());

        Assert.Contains("END", pdf.ExtractText(), StringComparison.Ordinal);
        Assert.Contains("w399", pdf.ExtractText(), StringComparison.Ordinal);
    }
}
