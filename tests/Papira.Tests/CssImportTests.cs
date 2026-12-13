using System.Collections.Concurrent;
using System.Net;
using System.Text;
using static Papira.Tests.CssPages;

namespace Papira.Tests;

/// <summary>
/// <c>@import</c>: a sheet brings in another, found where the importing sheet was read from, under the
/// same rules as a linked sheet — inside the folder of the markup, or over the network where that is
/// allowed. The folders these tests build were printed by Chrome from the same files, and the words it
/// printed red are the ones asserted here.
/// </summary>
public sealed class CssImportTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "papira-import-" + Guid.NewGuid().ToString("N"));

    public CssImportTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A folder left behind in the temporary directory does no harm.
        }
    }

    private void Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private HashSet<string> RedIn(string html, Action<HtmlOptions>? options = null) =>
        Red(html, settings =>
        {
            settings.BaseDirectory(_folder);
            options?.Invoke(settings);
        });

    [Fact]
    public void An_import_is_found_beside_the_sheet_that_makes_it()
    {
        Write("css/site.css", "@import url(\"parts/table.css\"); .own { color: #ff0000 }");
        Write("css/parts/table.css", "@import '../shared.css'; .table { color: #ff0000 }");
        Write("css/shared.css", ".shared { color: #ff0000 }");
        Write("shared.css", ".wrong { color: #ff0000 }");

        var red = RedIn("""<link rel="stylesheet" href="css/site.css"><span class="own">own</span> <span class="table">table</span> <span class="shared">shared</span> <span class="wrong">wrong</span>""");

        Assert.Equal(["own", "shared", "table"], red.Order());
    }

    [Fact]
    public void An_import_in_the_markup_or_in_the_options_is_found_beside_the_markup()
    {
        Write("a.css", ".a { color: #ff0000 }");
        Write("b.css", ".b { color: #ff0000 }");

        var red = RedIn(
            """<style>@import "a.css";</style><span class="a">alpha</span> <span class="b">beta</span>""",
            options => options.StyleSheet("@import url(b.css);"));

        Assert.Equal(["alpha", "beta"], red.Order());
    }

    [Fact]
    public void The_conditions_of_an_import_are_answered_and_a_late_import_is_ignored()
    {
        Write("css/a.css", """
            @charset "utf-8";
            @layer early;
            @import url("b.css");
            @import 'c.css' print;
            @import "d.css" screen;
            @import url(e.css) layer(low);
            @import url(f.css) supports(display: flex);
            @import url(g.css) supports(foo: bar);
            .e1 { color: #000000 }
            @import url(late.css);
            """);
        Write("css/b.css", ".b1 { color: #ff0000 }");
        Write("css/c.css", ".c1 { color: #ff0000 }");
        Write("css/d.css", ".d1 { color: #ff0000 }");
        Write("css/e.css", ".e1 { color: #ff0000 } .e2 { color: #ff0000 }");
        Write("css/f.css", ".f1 { color: #ff0000 }");
        Write("css/g.css", ".g1 { color: #ff0000 }");
        Write("css/late.css", ".late1 { color: #ff0000 }");

        var red = RedIn("""
            <link rel="stylesheet" href="css/a.css">
            <span class="b1">b1</span> <span class="c1">c1</span> <span class="d1">d1</span> <span class="e1">e1</span> <span class="e2">e2</span>
            <span class="f1">f1</span> <span class="g1">g1</span> <span class="late1">late1</span>
            """);

        // e.css went into a layer, which the rules of a.css outside every layer outweigh.
        Assert.Equal(["b1", "c1", "e2", "f1"], red.Order());
    }

    [Fact]
    public void What_a_sheet_imports_comes_before_what_it_says_itself()
    {
        Write("base.css", ".x { color: #000000 } .y { color: #ff0000 }");

        var red = RedIn("""<style>@import "base.css"; .x { color: #ff0000 }</style><span class="x">x1</span> <span class="y">y1</span>""");

        Assert.Equal(["x1", "y1"], red.Order());
    }

    [Fact]
    public void Sheets_that_import_each_other_are_each_read_once_on_the_way()
    {
        Write("self.css", "@import 'self.css'; .s { color: #ff0000 }");
        Write("one.css", "@import 'two.css'; .one { color: #ff0000 }");
        Write("two.css", "@import 'one.css'; .two { color: #ff0000 }");

        var red = RedIn("""<link rel="stylesheet" href="self.css"><link rel="stylesheet" href="one.css"><span class="s">s1</span> <span class="one">one</span> <span class="two">two</span>""");

        Assert.Equal(["one", "s1", "two"], red.Order());
    }

    [Fact]
    public void An_import_cannot_leave_the_folder_of_the_markup()
    {
        var outside = Path.Combine(Path.GetTempPath(), "papira-outside-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(outside, ".o { color: #ff0000 }");
        try
        {
            Write("inner/site.css", $"@import '../../{Path.GetFileName(outside)}'; @import '{outside}'; @import 'file://{outside}'; .i {{ color: #ff0000 }}");

            var red = RedIn("""<link rel="stylesheet" href="inner/site.css"><span class="o">outside</span> <span class="i">inside</span>""");

            Assert.Equal(["inside"], red.Order());
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void Without_a_folder_no_file_is_imported_but_a_data_uri_is()
    {
        var red = Red("""
            <style>@import "a.css"; @import url("data:text/css,.d%20%7B%20color%3A%20%23ff0000%20%7D");</style>
            <span class="a">alpha</span> <span class="d">data</span>
            """);

        Assert.Equal(["data"], red.Order());
    }

    [Fact]
    public void An_import_with_a_query_names_the_file_without_it()
    {
        Write("theme.css", ".t { color: #ff0000 }");

        var red = RedIn("""<style>@import "theme.css?v=3#top";</style><span class="t">themed</span>""");

        Assert.Equal(["themed"], red.Order());
    }

    [Fact]
    public void An_import_over_the_network_is_fetched_from_where_its_sheet_was()
    {
        using var server = new Server(new Dictionary<string, string>
        {
            ["/css/site.css"] = "@import 'parts/b.css'; .a { color: #ff0000 }",
            ["/css/parts/b.css"] = "@import '/root.css'; .b { color: #ff0000 }",
            ["/root.css"] = ".r { color: #ff0000 }",
        });
        if (!server.Started)
            return; // the machine does not allow listening on a port

        var html = $"""<link rel="stylesheet" href="{server.Address}css/site.css"><span class="a">alpha</span> <span class="b">beta</span> <span class="r">root</span>""";
        var allowed = Red(html, options => options.AllowRemoteStyleSheets(TimeSpan.FromSeconds(5), allowPrivateNetworks: true));

        Assert.Equal(["alpha", "beta", "root"], allowed.Order());
        Assert.Contains("/css/parts/b.css", server.Requests);
    }

    [Fact]
    public void An_import_over_the_network_is_refused_where_the_document_may_not_fetch_it()
    {
        using var server = new Server(new Dictionary<string, string> { ["/b.css"] = ".b { color: #ff0000 }" });
        if (!server.Started)
            return;

        var html = $"""<style>@import "{server.Address}b.css";</style><span class="b">beta</span>""";
        var notAllowed = Red(html);
        var privateNetwork = Red(html, options => options.AllowRemoteStyleSheets(TimeSpan.FromSeconds(5)));

        Assert.Empty(notAllowed);
        Assert.Empty(privateNetwork);
        Assert.Empty(server.Requests);
    }

    /// <summary>A web server on the machine itself that serves a few style sheets by path and remembers what it was asked for.</summary>
    private sealed class Server : IDisposable
    {
        private readonly HttpListener? _listener;

        public ConcurrentBag<string> Requests { get; } = [];

        public Server(Dictionary<string, string> sheets)
        {
            for (var port = 8751; port < 8761 && _listener == null; port++)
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

                    var path = context.Request.Url!.AbsolutePath;
                    Requests.Add(path);
                    if (sheets.TryGetValue(path, out var sheet))
                    {
                        var body = Encoding.UTF8.GetBytes(sheet);
                        context.Response.ContentType = "text/css";
                        context.Response.ContentLength64 = body.Length;
                        await context.Response.OutputStream.WriteAsync(body);
                    }
                    else
                    {
                        context.Response.StatusCode = 404;
                    }

                    context.Response.Close();
                }
            });
        }

        public bool Started => _listener != null;

        public string Address { get; } = string.Empty;

        public void Dispose() => _listener?.Close();
    }
}
