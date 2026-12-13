using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Text;
using Papira.Html;
using static Papira.Tests.TestDocuments;

namespace Papira.Tests;

/// <summary>
/// What the markup fetches over the network, from a server on the machine itself: one document's requests
/// carry nothing another document's server sent; a relative address in a sheet on the network is fetched
/// from beside that sheet; only pictures are fetched as pictures, and only the fonts of families the
/// document names are fetched at all. And the addresses that reach the machine's own network through an
/// IPv6 form are refused where private networks are.
/// </summary>
public sealed class RemoteFetchIsolationTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public void A_cookie_one_document_is_given_is_not_sent_with_the_requests_of_another()
    {
        using var server = new Server(new Dictionary<string, byte[]>
        {
            ["/set.png"] = Png(),
            ["/a.png"] = Png(),
            ["/b.png"] = Png(),
        });
        if (!server.Started)
            return; // the machine does not allow listening on a port

        Generate(c => c.Html($"""<img src="{server.Address}set.png"><p>Tenant A</p>""", o => o.AllowRemoteImages(Wait, allowPrivateNetworks: true)));
        Generate(c => c.Html($"""<img src="{server.Address}a.png"><p>Tenant A</p>""", o => o.AllowRemoteImages(Wait, allowPrivateNetworks: true)));
        Generate(c => c.Html($"""<img src="{server.Address}b.png"><p>Tenant B</p>""", o => o.AllowRemoteImages(Wait, allowPrivateNetworks: true)));

        Assert.Contains(server.Requests, request => request.Path == "/b.png");
        Assert.All(server.Requests, request => Assert.Null(request.Cookie));
    }

    [Fact]
    public void Only_the_fonts_of_families_the_document_names_are_fetched()
    {
        using var server = new Server(new Dictionary<string, byte[]>
        {
            ["/named.woff2"] = FontFile("SourceSans3-subset.woff2"),
            ["/shorthand.woff2"] = FontFile("SourceSans3-subset.woff2"),
            ["/property.woff2"] = FontFile("SourceSans3-subset.woff2"),
            ["/unnamed.woff2"] = FontFile("LatoBold-hinted.woff2"),
        });
        if (!server.Started)
            return;

        var html = $$"""
            <style>
              @font-face { font-family: Named; src: url({{server.Address}}named.woff2) }
              @font-face { font-family: "Short Hand"; src: url({{server.Address}}shorthand.woff2) }
              @font-face { font-family: Property; src: url({{server.Address}}property.woff2) }
              @font-face { font-family: Unnamed; src: url({{server.Address}}unnamed.woff2) }
              :root { --brand: Property, serif }
              h1 { font: bold 20px/1.2 "Short Hand", sans-serif }
              p { font-family: Named, serif }
              div { font-family: var(--brand) }
            </style>
            <h1>Heading</h1><p>Words</p><div>More</div>
            """;
        var pdf = Inspect(Generate(c => c.Html(html, o => o.AllowRemoteFonts(Wait, allowPrivateNetworks: true))));

        var paths = server.Requests.Select(request => request.Path).ToHashSet();
        Assert.Contains("/named.woff2", paths);
        Assert.Contains("/shorthand.woff2", paths);
        Assert.Contains("/property.woff2", paths);
        Assert.DoesNotContain("/unnamed.woff2", paths);
        Assert.Contains("+SourceSans3-Regular", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_relative_address_in_a_sheet_on_the_network_is_fetched_from_beside_the_sheet()
    {
        using var server = new Server(new Dictionary<string, byte[]>
        {
            ["/css/site.css"] = Encoding.UTF8.GetBytes(".hero { background-image: url(../img/bg.png); height: 40px }"),
            ["/img/bg.png"] = Png(),
        });
        if (!server.Started)
            return;

        var pdf = Inspect(Generate(c => c.Html(
            $"""<link rel="stylesheet" href="{server.Address}css/site.css"><div class="hero">Hero</div>""",
            o => o.AllowRemoteStyleSheets(Wait, allowPrivateNetworks: true).AllowRemoteImages(Wait, allowPrivateNetworks: true))));

        Assert.Contains(server.Requests, request => request.Path == "/img/bg.png");
        Assert.Contains("/Subtype/Image", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_relative_address_in_a_sheet_on_the_network_is_not_fetched_where_pictures_may_not_be()
    {
        using var server = new Server(new Dictionary<string, byte[]>
        {
            ["/css/site.css"] = Encoding.UTF8.GetBytes(".hero { background-image: url(../img/bg.png); height: 40px }"),
            ["/img/bg.png"] = Png(),
        });
        if (!server.Started)
            return;

        var pdf = Inspect(Generate(c => c.Html(
            $"""<link rel="stylesheet" href="{server.Address}css/site.css"><div class="hero">Hero</div>""",
            o => o.AllowRemoteStyleSheets(Wait, allowPrivateNetworks: true))));

        Assert.DoesNotContain(server.Requests, request => request.Path == "/img/bg.png");
        Assert.DoesNotContain("/Subtype/Image", pdf.Raw, StringComparison.Ordinal);
    }

    [Fact]
    public void An_imported_sheet_is_not_fetched_as_a_picture()
    {
        using var server = new Server(new Dictionary<string, byte[]>
        {
            ["/import.css"] = Encoding.UTF8.GetBytes("p { color: red }"),
            ["/bg.png"] = Png(),
            ["/font.woff2"] = FontFile("SourceSans3-subset.woff2"),
        });
        if (!server.Started)
            return;

        // Pictures may be fetched, sheets and fonts may not: only the background is asked for.
        var html = $$"""
            <style>
              @import url({{server.Address}}import.css);
              @font-face { font-family: Brand; src: url({{server.Address}}font.woff2) }
              div { background: url({{server.Address}}bg.png); height: 40px; font-family: Brand }
            </style>
            <div>Box</div>
            """;
        Generate(c => c.Html(html, o => o.AllowRemoteImages(Wait, allowPrivateNetworks: true)));

        Assert.Equal(["/bg.png"], server.Requests.Select(request => request.Path).Distinct());
    }

    [Theory]
    [InlineData("::ffff:0:7f00:1")]             // translated IPv4 (::ffff:0:0:0/96): 127.0.0.1
    [InlineData("::ffff:0:a00:1")]              // translated IPv4: 10.0.0.1
    [InlineData("64:ff9b:1:7f00:0:100::")]    // local NAT64 (64:ff9b:1::/48): 127.0.0.1, ninth byte skipped
    [InlineData("64:ff9b:1:a9fe:a9:fe00::")]    // local NAT64: 169.254.169.254
    [InlineData("2001:0:4136:e378:8000:63bf:3fff:fdd2")] // Teredo
    [InlineData("2001::1")]                     // Teredo
    [InlineData("64:ff9b::7f00:1")]             // NAT64 well-known prefix: 127.0.0.1
    [InlineData("2002:a00:1::")]                // 6to4: 10.0.0.1
    [InlineData("::ffff:192.168.1.1")]          // IPv4-mapped
    [InlineData("fd00::1")]                     // unique local
    [InlineData("::1")]
    public void An_address_that_reaches_the_machines_own_network_is_private(string address) =>
        Assert.True(RemoteImages.IsPrivate(IPAddress.Parse(address)));

    [Theory]
    [InlineData("::ffff:0:808:808")]            // translated IPv4: 8.8.8.8
    [InlineData("64:ff9b:1:808:8:800::")]       // local NAT64: 8.8.8.8
    [InlineData("64:ff9b::808:808")]
    [InlineData("2001:db8::1")]                 // documentation, not Teredo
    [InlineData("2001:4860:4860::8888")]
    [InlineData("8.8.8.8")]
    public void A_public_address_is_not_private(string address) =>
        Assert.False(RemoteImages.IsPrivate(IPAddress.Parse(address)));

    private static byte[] FontFile(string file) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fonts", file));

    /// <summary>A PNG of two by two red pixels.</summary>
    internal static byte[] Png()
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write([0, 255, 0, 0, 255, 0, 0, 0, 255, 0, 0, 255, 0, 0]);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, 2);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 2);
        header[8] = 8;
        header[9] = 2;
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", packed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();

        static void Chunk(Stream stream, string type, byte[] data)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            stream.Write(length);
            stream.Write(Encoding.ASCII.GetBytes(type));
            stream.Write(data);
            stream.Write(new byte[4]); // the decoder does not check the CRC
        }
    }

    /// <summary>
    /// A web server on the machine itself that serves a few files by path, sets a cookie with the one whose
    /// name starts with "/set", and remembers each request with the cookie it carried.
    /// </summary>
    private sealed class Server : IDisposable
    {
        private readonly HttpListener? _listener;

        public ConcurrentBag<(string Path, string? Cookie)> Requests { get; } = [];

        public Server(Dictionary<string, byte[]> files)
        {
            for (var port = 8761; port < 8781 && _listener == null; port++)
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
                    Requests.Add((path, context.Request.Headers["Cookie"]));
                    if (path.StartsWith("/set", StringComparison.Ordinal))
                        context.Response.AppendHeader("Set-Cookie", "session=tenant-a-secret; Path=/");

                    if (files.TryGetValue(path, out var body))
                    {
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
