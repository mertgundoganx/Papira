using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Papira.Html;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// Markup is often a template filled with data from anyone: what it may read from the machine and the
/// network, and the input that used to end the process.
/// </summary>
[Collection(HardeningTestGroup.Name)]
public sealed class HtmlHardeningTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("papira-html-");

    public void Dispose() => _folder.Delete(recursive: true);

    private static int PictureCount(PdfInspector pdf) =>
        pdf.PageContents().Sum(content => Regex.Count(content, @" cm /\w+ Do Q"));

    private static PdfInspector Html(string html, Action<HtmlOptions>? options = null) =>
        Inspect(Generate(c => c.Html(html, options)));

    /// <summary>A folder the markup may read from, and a picture beside it that it may not.</summary>
    private (string Base, string Outside) Folders()
    {
        var inside = _folder.CreateSubdirectory("templates");
        var picture = File.ReadAllBytes(Asset("circle-rgba.png"));
        File.WriteAllBytes(Path.Combine(inside.FullName, "logo.png"), picture);
        File.WriteAllBytes(Path.Combine(_folder.FullName, "secret.png"), picture);
        return (inside.FullName, Path.Combine(_folder.FullName, "secret.png"));
    }

    // ---- Files -----------------------------------------------------------------------------------

    [Fact]
    public void A_picture_inside_the_base_directory_is_drawn()
    {
        var (folder, _) = Folders();

        Assert.Equal(1, PictureCount(Html("<img src='logo.png'>", o => o.BaseDirectory(folder))));
    }

    [Fact]
    public void Without_a_base_directory_no_file_is_read()
    {
        var (_, outside) = Folders();

        Assert.Equal(0, PictureCount(Html($"<img src='{outside}'>")));
        Assert.Equal(0, PictureCount(Html($"<img src='{new Uri(outside).AbsoluteUri}'>")));
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("./../secret.png")]
    [InlineData("sub/../../secret.png")]
    public void A_path_that_climbs_out_of_the_base_directory_names_nothing(string source)
    {
        var (folder, _) = Folders();

        Assert.Equal(0, PictureCount(Html($"<img src='{source}'>", o => o.BaseDirectory(folder))));
    }

    [Fact]
    public void An_absolute_path_or_a_file_address_names_nothing_even_with_a_base_directory()
    {
        var (folder, outside) = Folders();

        Assert.Equal(0, PictureCount(Html($"<img src='{outside}'>", o => o.BaseDirectory(folder))));
        Assert.Equal(0, PictureCount(Html($"<img src='{new Uri(outside).AbsoluteUri}'>", o => o.BaseDirectory(folder))));
        Assert.Equal(0, PictureCount(Html($"<img src='{new Uri(Path.Combine(folder, "logo.png")).AbsoluteUri}'>", o => o.BaseDirectory(folder))));
    }

    [Fact]
    public void A_style_sheet_outside_the_base_directory_is_not_read()
    {
        var inside = _folder.CreateSubdirectory("site");
        File.WriteAllText(Path.Combine(_folder.FullName, "secret.css"), "p { color: #ff0000 }");

        var pdf = Html("<link rel='stylesheet' href='../secret.css'><p>metin</p>", o => o.BaseDirectory(inside.FullName));

        Assert.DoesNotContain("1 0 0 rg", pdf.PageContents()[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_device_that_never_ends_is_not_read()
    {
        if (OperatingSystem.IsWindows())
            return;

        // /dev/zero states no length and never ends: reading it ran the process out of memory.
        var pdf = Html("<img src='zero'><link rel='stylesheet' href='zero'><p>sonra</p>", o => o.BaseDirectory("/dev"));

        Assert.Equal(0, PictureCount(pdf));
        Assert.Contains("sonra", pdf.ExtractText(), StringComparison.Ordinal);
    }

    // ---- Input that used to end the process ------------------------------------------------------

    [Fact]
    public void A_sum_nested_beyond_reason_is_ignored_rather_than_overflowing_the_stack()
    {
        // Run on a small stack, like a worker thread of a server: a stack overflow cannot be caught, and
        // ended the process at a thousand brackets.
        var calc = "calc(" + new string('(', 5000) + "10px" + new string(')', 5000) + ")";
        PdfInspector? pdf = null;
        var thread = new Thread(() => pdf = Html($"<div style='width:{calc}'>derin</div>"), maxStackSize: 512 * 1024);
        thread.Start();
        thread.Join();

        Assert.Contains("derin", pdf!.ExtractText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0px")]
    [InlineData("-4px")]
    public void A_font_size_of_nothing_or_less_does_not_stop_the_document(string size)
    {
        var pdf = Html($"<p>önce</p><p style='font-size:{size}'>gizli</p><p>sonra</p>");

        Assert.Contains("sonra", pdf.ExtractText(), StringComparison.Ordinal);
    }

    // ---- Network ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("100.64.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("192.0.0.170")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("::127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("64:ff9b::a9fe:a9fe")]
    [InlineData("2002:7f00:1::")]
    [InlineData("fd00::1")]
    [InlineData("fe80::1")]
    [InlineData("ff02::1")]
    public void Addresses_of_the_machine_and_its_network_are_private(string address)
    {
        Assert.True(RemoteImages.IsPrivate(IPAddress.Parse(address)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("100.128.0.1")]
    [InlineData("2001:4860:4860::8888")]
    [InlineData("64:ff9b::808:808")]
    public void Public_addresses_are_not(string address)
    {
        Assert.False(RemoteImages.IsPrivate(IPAddress.Parse(address)));
    }

    [Fact]
    public void A_redirection_is_followed_and_checked_like_the_address_it_came_from()
    {
        using var server = new Server(File.ReadAllBytes(Asset("circle-rgba.png")));
        if (!server.Started)
            return; // the machine does not allow listening on a port

        var allowed = Html($"<img src='{server.Address}redirect/logo.png'>",
            o => o.AllowRemoteImages(TimeSpan.FromSeconds(5), allowPrivateNetworks: true));
        Assert.Equal(1, PictureCount(allowed));
        Assert.Contains("/logo.png", server.Requests);
    }

    [Fact]
    public void Allowing_style_sheets_does_not_fetch_pictures()
    {
        using var server = new Server(File.ReadAllBytes(Asset("circle-rgba.png")));
        if (!server.Started)
            return;

        Html($"<img src='{server.Address}logo.png'><link rel='stylesheet' href='{server.Address}site.css'>",
            o => o.AllowRemoteStyleSheets(TimeSpan.FromSeconds(5), allowPrivateNetworks: true));

        Assert.Contains("/site.css", server.Requests);
        Assert.DoesNotContain("/logo.png", server.Requests);
    }

    [Fact]
    public void Each_kind_keeps_the_networks_it_was_allowed()
    {
        using var server = new Server(File.ReadAllBytes(Asset("circle-rgba.png")));
        if (!server.Started)
            return;

        // Allowing style sheets afterwards used to reset what the pictures were allowed.
        var pdf = Html($"<img src='{server.Address}logo.png'>", o => o
            .AllowRemoteImages(TimeSpan.FromSeconds(5), allowPrivateNetworks: true)
            .AllowRemoteStyleSheets(TimeSpan.FromSeconds(5)));

        Assert.Equal(1, PictureCount(pdf));
    }

    /// <summary>
    /// A web server on the machine itself that sends one payload for every address, sends
    /// <c>/redirect/x</c> on to <c>/x</c>, and remembers what it was asked for.
    /// </summary>
    private sealed class Server : IDisposable
    {
        private readonly HttpListener? _listener;

        public ConcurrentBag<string> Requests { get; } = [];

        public Server(byte[] payload)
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
                try
                {
                    while (_listener.IsListening)
                    {
                        var context = await _listener.GetContextAsync().ConfigureAwait(false);
                        var path = context.Request.Url!.AbsolutePath;
                        Requests.Add(path);

                        if (path.StartsWith("/redirect/", StringComparison.Ordinal))
                        {
                            context.Response.StatusCode = 302;
                            context.Response.RedirectLocation = path["/redirect".Length..];
                        }
                        else
                        {
                            context.Response.ContentType = path.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "image/png";
                            var body = path.EndsWith(".css", StringComparison.Ordinal) ? "p { color: red }"u8.ToArray() : payload;
                            context.Response.ContentLength64 = body.Length;
                            await context.Response.OutputStream.WriteAsync(body).ConfigureAwait(false);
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
