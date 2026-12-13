using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using static Papira.Tests.PrintedPages;

namespace Papira.Tests;

/// <summary>
/// Whole documents written to do harm: page rules, margin boxes, running elements, counters and fonts in
/// numbers and sizes no page needs. Each is to be printed quickly, or refused quietly, and never to end
/// the process.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public sealed class PageHardeningTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-pages-");

    public void Dispose() => _folder.Delete(recursive: true);

    private static PdfInspector Timed(string html, Action<HtmlOptions>? options = null, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        var pdf = Print(html, options);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), $"printing took {watch.Elapsed}");
        return pdf;
    }

    private static string Paragraphs(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"<p style='break-before:page'>p{i}</p>"));

    [Fact]
    public void Thousands_of_page_rules_are_read_and_the_ones_past_the_limit_left_out()
    {
        var css = new StringBuilder();
        for (var i = 0; i < 5000; i++)
        {
            css.Append((i % 4) switch
            {
                0 => $"@page {{ margin: {i % 50}px; @top-left {{ content: 'r{i}' }} @bottom-right {{ content: counter(page) }} }}",
                1 => $"@page :first {{ size: A{i % 6}; @top-center {{ content: string(s{i}) }} }}",
                2 => $"@page :left {{ margin-left: {i}px; @left-middle {{ content: element(e{i}) }} }}",
                _ => $"@page n{i} :blank {{ background: red; border: {i}px solid }}",
            });
        }

        var pdf = Timed($"<style>{css}</style>{Paragraphs(20)}");

        Assert.Equal(20, pdf.PageCount);
    }

    [Fact]
    public void A_new_page_name_for_every_block_makes_a_page_each_without_running_away()
    {
        var css = string.Concat(Enumerable.Range(0, 1000).Select(i => $"@page n{i} {{ size: {300 + i}px; @top-center {{ content: 'n{i}' }} }} .n{i} {{ page: n{i} }}"));
        var body = string.Concat(Enumerable.Range(0, 2000).Select(i => $"<p class='n{i % 1000}'>p{i}</p>"));

        var pdf = Timed($"<style>{css}</style>{body}");

        Assert.Equal(2000, pdf.PageCount);
    }

    [Fact]
    public void Running_elements_inside_running_elements_are_taken_out_once()
    {
        // As deep as markup may be nested, every level a running element of its own.
        var nested = string.Concat(Enumerable.Range(0, 60).Select(i => $"<div class='r' style='position:running(r{i % 5})'>level {i}")) +
            string.Concat(Enumerable.Repeat("</div>", 60));
        var css = "@page { @top-left { content: element(r0) } @top-center { content: element(r1, last) } " +
            "@top-right { content: element(r2, start) } @bottom-center { content: element(r3, first-except) } }";

        var pdf = Timed($"<style>{css}</style>{nested}{Paragraphs(5)}");

        Assert.Equal(5, pdf.PageCount);
    }

    [Fact]
    public void A_running_element_that_breaks_pages_or_is_fixed_breaks_nothing()
    {
        var pdf = Timed(
            "<style>@page { @top-center { content: element(h) } } .h { position: running(h) }</style>" +
            "<div class='h'><p style='break-before:page'>a</p><div style='position:fixed'>f</div>" +
            "<div style='position:running(h)'>inner</div><h1 style='string-set: s content()'>t</h1></div><p>body</p>");

        Assert.Equal(1, pdf.PageCount);
    }

    [Fact]
    public void A_running_element_taller_than_its_box_does_not_stop_the_document()
    {
        var pdf = Timed(
            "<style>@page { @top-center { content: element(h) } } .h { position: running(h) }</style>" +
            $"<div class='h'>{string.Concat(Enumerable.Repeat("<p>tall</p>", 500))}</div>{Paragraphs(3)}");

        Assert.Equal(3, pdf.PageCount);
    }

    [Theory]
    [InlineData("decimal")]
    [InlineData("upper-roman")]
    [InlineData("lower-alpha")]
    [InlineData("lower-greek")]
    [InlineData("decimal-leading-zero")]
    public void Huge_page_counters_are_written_without_overflowing(string style)
    {
        var pdf = Timed(
            "<style>@page { counter-increment: page 2147483647; @bottom-center { content: counter(page, " + style + ") ' of ' counter(pages, " + style + ") } } " +
            "@page :first { counter-reset: page 999999999999999999999999 }</style>" + Paragraphs(4));

        Assert.Equal(4, pdf.PageCount);
        Assert.Contains(" of ", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_negative_page_counter_is_written_as_a_number()
    {
        var pdf = Timed(
            "<style>@page :first { counter-reset: page -3 } @page { @bottom-center { content: '[' counter(page, upper-roman) ']' } }</style>" + Paragraphs(1));

        Assert.Contains("[-3]", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("size: 1e30in; margin: 1e30px")]
    [InlineData("size: 1e30in 1e30in; margin: 0")]
    [InlineData("margin: 1e30%")]
    [InlineData("size: A4 landscape portrait landscape A3 letter 1in 2in 3in")]
    public void Absurd_sizes_and_margins_give_pages_no_larger_than_a_PDF_page_may_be(string declarations)
    {
        var pdf = Timed($"<style>@page {{ {declarations} }}</style>{Paragraphs(2)}");

        Assert.All(Sizes(pdf), size =>
        {
            Assert.InRange(size.Width, 1, 14400);
            Assert.InRange(size.Height, 1, 14400);
        });
    }

    [Theory]
    [InlineData("size: 1px; margin: 1e9px")]
    [InlineData("size: 100000in 1px; margin: 0")]
    public void A_page_too_small_for_a_line_of_text_is_an_error_the_caller_can_catch(string declarations)
    {
        // Chrome cuts the line across pages a pixel high; Papira does not cut a line, and says so.
        var watch = Stopwatch.StartNew();
        Assert.Throws<DocumentLayoutException>(() => Print($"<style>@page {{ {declarations} }}</style>{Paragraphs(2)}"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"giving up took {watch.Elapsed}");
    }

    [Fact]
    public void Markup_nested_too_deep_is_refused_as_in_a_container()
    {
        var deep = string.Concat(Enumerable.Repeat("<div style='position:running(r)'>", 100));

        Assert.Throws<InvalidDataException>(() => Print(deep));
    }

    [Fact]
    public void A_margin_box_with_endless_content_is_cut_short()
    {
        var content = string.Join(" ", Enumerable.Repeat("'x' counter(page) string(s) element(e)", 20000));
        var text = new string('y', 100_000);

        var pdf = Timed(
            $"<style>@page {{ @top-center {{ content: {content} }} @bottom-center {{ content: '{text}' }} }} " +
            $"h1 {{ string-set: {string.Join(", ", Enumerable.Range(0, 5000).Select(i => $"s{i} content()"))} }}</style><h1>{text}</h1>");

        Assert.True(pdf.PageCount >= 1);
    }

    [Fact]
    public void Absurd_orphans_and_widows_still_lay_the_paragraph_out()
    {
        var pdf = Timed(
            "<p style='orphans:99999999999;widows:2147483647'>" + string.Join("<br>", Enumerable.Range(0, 200).Select(i => $"line{i}")) + "</p>");

        var text = pdf.ExtractText();
        Assert.Contains("line0", text, StringComparison.Ordinal);
        Assert.Contains("line199", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_source_list_of_ten_thousand_fonts_is_read_only_as_far_as_the_limit()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fonts", "SourceSans3-subset.woff2"), Path.Combine(_folder.FullName, "font.woff2"));
        var sources = string.Join(", ", Enumerable.Range(0, 10_000).Select(i => i % 2 == 0 ? $"url(missing{i}.woff2)" : $"local('Missing {i}')"));

        var pdf = Timed(
            $"<style>@font-face {{ font-family: Brand; src: {sources}, url(font.woff2) }}</style><p style='font-family:Brand'>Hamburgefonstiv</p>",
            o => o.BaseDirectory(_folder.FullName));

        Assert.DoesNotContain("+SourceSans3", pdf.Raw, StringComparison.Ordinal);
        Assert.Contains("Hamburgefonstiv", pdf.ExtractText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Thousands_of_font_rules_load_each_file_once_and_stop_at_the_limit()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fonts", "SourceSans3-subset.woff2"), Path.Combine(_folder.FullName, "font.woff2"));
        var css = string.Concat(Enumerable.Range(0, 3000).Select(i =>
            $"@font-face {{ font-family: F{i}; src: {string.Join(", ", Enumerable.Range(0, 31).Select(j => $"local('L{i}-{j}')"))}, url(font.woff2); font-weight: {i % 9 * 100 + 100} }}"));

        var pdf = Timed($"<style>{css}</style><p style='font-family:F1'>Hamburgefonstiv</p>", o => o.BaseDirectory(_folder.FullName));

        Assert.Contains("+SourceSans3", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_font_that_redirects_to_itself_is_given_up()
    {
        using var server = new Server(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "SourceSans3-subset.woff2")));
        Assert.SkipUnless(server.Started, "No port on the machine could be listened on.");

        var pdf = Timed(
            $"<style>@font-face {{ font-family: Brand; src: url({server.Address}loop/font.woff2) }}</style><p style='font-family:Brand'>Hamburgefonstiv</p>",
            o => o.AllowRemoteFonts(TimeSpan.FromSeconds(5), allowPrivateNetworks: true));

        Assert.DoesNotContain("+SourceSans3", pdf.Raw, StringComparison.Ordinal);
        Assert.InRange(server.Requests.Count, 1, 6);
    }

    [Fact]
    public void A_font_on_the_network_is_fetched_where_allowed()
    {
        using var server = new Server(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", "SourceSans3-subset.woff2")));
        Assert.SkipUnless(server.Started, "No port on the machine could be listened on.");

        var html =
            $"<style>@font-face {{ font-family: Brand; src: url({server.Address}missing.woff2), url({server.Address}font.woff2) }}</style>" +
            "<p style='font-family:Brand'>Hamburgefonstiv</p>";

        var allowed = Timed(html, o => o.AllowRemoteFonts(TimeSpan.FromSeconds(5), allowPrivateNetworks: true));
        var tooLarge = Timed(html, o => o.AllowRemoteFonts(TimeSpan.FromSeconds(5), maximumBytes: 100, allowPrivateNetworks: true));
        var privateNetwork = Timed(html, o => o.AllowRemoteFonts(TimeSpan.FromSeconds(5)));

        Assert.Contains("+SourceSans3", allowed.Raw, StringComparison.Ordinal);
        Assert.DoesNotContain("+SourceSans3", tooLarge.Raw, StringComparison.Ordinal);
        Assert.DoesNotContain("+SourceSans3", privateNetwork.Raw, StringComparison.Ordinal);
        Assert.Contains("/missing.woff2", server.Requests);
    }

    /// <summary>
    /// A web server on the machine itself that sends one font for every address, except that
    /// <c>/missing.woff2</c> is not found and every address under <c>/loop/</c> is sent on to itself.
    /// </summary>
    private sealed class Server : IDisposable
    {
        private readonly HttpListener? _listener;

        public ConcurrentBag<string> Requests { get; } = [];

        public Server(byte[] font)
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
                try
                {
                    while (_listener.IsListening)
                    {
                        var context = await _listener.GetContextAsync().ConfigureAwait(false);
                        var path = context.Request.Url!.AbsolutePath;
                        Requests.Add(path);

                        if (path.StartsWith("/loop/", StringComparison.Ordinal))
                        {
                            context.Response.StatusCode = 302;
                            context.Response.RedirectLocation = path;
                        }
                        else if (path == "/missing.woff2")
                        {
                            context.Response.StatusCode = 404;
                        }
                        else
                        {
                            context.Response.ContentType = "font/woff2";
                            context.Response.ContentLength64 = font.Length;
                            await context.Response.OutputStream.WriteAsync(font).ConfigureAwait(false);
                        }

                        context.Response.Close();
                    }
                }
                catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    // The server was shut down while waiting for a request.
                }
            });
        }

        public bool Started => _listener != null;

        public string Address { get; } = "";

        public void Dispose() => _listener?.Close();
    }
}
