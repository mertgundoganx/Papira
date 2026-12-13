using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace Papira.Html;

/// <summary>What one kind of resource may be fetched under: how long it may take and how large it may be.</summary>
internal sealed record RemotePolicy(TimeSpan Timeout, int MaximumBytes, bool AllowPrivateNetworks);

/// <summary>
/// Fetches the pictures and style sheets a document points at over the network. Everything a document needs
/// is fetched at once, before it is laid out, so that a page of pictures costs one round of waiting rather
/// than one per picture; a resource that cannot be fetched is left out and the document is still written.
/// </summary>
internal sealed class RemoteImages
{
    /// <summary>How pictures may be fetched, or null where they may not be.</summary>
    public RemotePolicy? Images { get; set; }

    /// <summary>How style sheets may be fetched, or null where they may not be.</summary>
    public RemotePolicy? Styles { get; set; }

    /// <summary>How the fonts of <c>@font-face</c> rules may be fetched, or null where they may not be.</summary>
    public RemotePolicy? Fonts { get; set; }

    /// <summary>How many redirections are followed before an address is given up on, as a browser gives up.</summary>
    private const int MaxRedirects = 5;

    /// <summary>How many requests of one document are under way at once.</summary>
    private const int MaxConcurrentRequests = 8;

    /// <summary>
    /// How much one document may fetch in all. Each resource is held to its own limit; this holds the
    /// document as a whole, which could otherwise point at a hundred thousand of them.
    /// </summary>
    private const long MaxTotalBytes = 256L * 1024 * 1024;

    /// <summary>
    /// Connections to addresses of the machine and its own network are refused as they are made, so that a
    /// name that resolved to a public address when it was checked cannot resolve to a private one when it is
    /// connected to.
    /// </summary>
    private static readonly HttpClient PublicOnly = Create(publicOnly: true);

    private static readonly HttpClient Anywhere = Create(publicOnly: false);

    private readonly Dictionary<string, byte[]?> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]?> _styles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]?> _fonts = new(StringComparer.Ordinal);
    private long _totalBytes;

    private static HttpClient Create(bool publicOnly)
    {
        // Redirections are followed here rather than by the handler, so that every address on the way is
        // checked, and the timeout is set per request, so that one resource waiting does not hold up the rest.
        // The clients serve every document of the process, whoever wrote it, so they keep nothing between
        // requests and send nothing of the process's own: a cookie one document's server sets would otherwise
        // go with the requests of the next, and credentials would go to whichever server asks for them.
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = null,
            DefaultProxyCredentials = null,
            PreAuthenticate = false,
        };
        if (publicOnly)
            handler.ConnectCallback = ConnectToPublicAddress;

        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Papira", null));
        return client;
    }

    /// <summary>True for the addresses this is about at all; everything else is a file or a data URI.</summary>
    public static bool IsRemote(string source) =>
        source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture fetched for an address, or null where none could be.</summary>
    public byte[]? GetImage(string source) => _images.GetValueOrDefault(source);

    /// <summary>The style sheet fetched for an address, or null where none could be.</summary>
    public byte[]? GetStyle(string source) => _styles.GetValueOrDefault(source);

    /// <summary>The font fetched for an address, or null where none could be.</summary>
    public byte[]? GetFont(string source) => _fonts.GetValueOrDefault(source);

    /// <summary>
    /// Fetches the pictures and style sheets that may be fetched and have not been yet, all at the same
    /// time. A kind that may not be fetched is not asked for at all.
    /// </summary>
    public void Fetch(IEnumerable<string> images, IEnumerable<string> styles) => Fetch(images, styles, []);

    /// <summary>Fetches pictures, style sheets and fonts, all at the same time; see <see cref="Fetch(IEnumerable{string}, IEnumerable{string})"/>.</summary>
    public void Fetch(IEnumerable<string> images, IEnumerable<string> styles, IEnumerable<string> fonts)
    {
        var work = new List<(string Source, RemotePolicy Policy, Dictionary<string, byte[]?> Into)>();
        if (Images is { } imagePolicy)
            work.AddRange(Wanted(images, _images).Select(source => (source, imagePolicy, _images)));
        if (Styles is { } stylePolicy)
            work.AddRange(Wanted(styles, _styles).Select(source => (source, stylePolicy, _styles)));
        if (Fonts is { } fontPolicy)
            work.AddRange(Wanted(fonts, _fonts).Select(source => (source, fontPolicy, _fonts)));
        if (work.Count == 0)
            return;

        // The document is laid out on the thread that asked for it, so the fetch is waited for here. The
        // requests themselves do not need that thread, and run on the thread pool with no context to return to.
        using var gate = new SemaphoreSlim(MaxConcurrentRequests);
        var results = Task.Run(() => Task.WhenAll(work.Select(item => FetchLimited(item.Source, item.Policy, gate)))).GetAwaiter().GetResult();
        for (var i = 0; i < work.Count; i++)
            work[i].Into[work[i].Source] = results[i];
    }

    private static IEnumerable<string> Wanted(IEnumerable<string> sources, Dictionary<string, byte[]?> fetched) =>
        sources.Where(source => IsRemote(source) && !fetched.ContainsKey(source)).Distinct(StringComparer.Ordinal);

    private async Task<byte[]?> FetchLimited(string source, RemotePolicy policy, SemaphoreSlim gate)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await FetchOne(source, policy).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<byte[]?> FetchOne(string source, RemotePolicy policy)
    {
        try
        {
            if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
                return null;

            using var cancellation = new CancellationTokenSource(policy.Timeout);
            var client = policy.AllowPrivateNetworks ? Anywhere : PublicOnly;

            for (var redirects = 0; ; redirects++)
            {
                if (!await Allowed(uri, policy, cancellation.Token).ConfigureAwait(false))
                    return null;

                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation.Token).ConfigureAwait(false);
                if (IsRedirect(response.StatusCode))
                {
                    if (redirects >= MaxRedirects || response.Headers.Location is not { } location)
                        return null;

                    uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                    continue;
                }

                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > policy.MaximumBytes)
                    return null;

                return await ReadBody(response, policy.MaximumBytes, cancellation.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or SocketException or UriFormatException)
        {
            // A resource that cannot be fetched is left out; the document is written without it.
            return null;
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private async Task<byte[]?> ReadBody(HttpResponseMessage response, int maximumBytes, CancellationToken cancellation)
    {
        using var stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellation).ConfigureAwait(false);
            if (read == 0)
                break;

            // A server that keeps sending is cut off rather than allowed to fill the machine's memory, and so
            // is a document that points at more than it may fetch in all.
            if (buffer.Length + read > maximumBytes || Interlocked.Add(ref _totalBytes, read) > MaxTotalBytes)
                return null;

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length > 0 ? buffer.ToArray() : null;
    }

    /// <summary>
    /// Whether the address may be fetched. Only http and https are, and by default only addresses outside
    /// the machine and its own network: a document from elsewhere must not be able to read what only this
    /// machine can reach, such as the address a cloud gives its own settings on.
    /// </summary>
    private static async Task<bool> Allowed(Uri uri, RemotePolicy policy, CancellationToken cancellation)
    {
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        if (policy.AllowPrivateNetworks)
            return true;

        try
        {
            var addresses = await Resolve(uri.IdnHost, cancellation).ConfigureAwait(false);
            return addresses.Length > 0 && !Array.Exists(addresses, IsPrivate);
        }
        catch (Exception exception) when (exception is SocketException or ArgumentException)
        {
            return false;
        }
    }

    private static async Task<IPAddress[]> Resolve(string host, CancellationToken cancellation) =>
        IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellation).ConfigureAwait(false);

    /// <summary>
    /// Opens a connection to the host the handler asks for, unless the name now leads to the machine or its
    /// own network. A proxy the application set up is connected to as it is: the address asked of it was
    /// checked before the request was sent.
    /// </summary>
    private static async ValueTask<Stream> ConnectToPublicAddress(SocketsHttpConnectionContext context, CancellationToken cancellation)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Resolve(endpoint.Host, cancellation).ConfigureAwait(false);
        if (!ThroughProxy(context) && (addresses.Length == 0 || Array.Exists(addresses, IsPrivate)))
            throw new HttpRequestException($"Papira does not fetch from {endpoint.Host}, which is on this machine or its own network.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, cancellation).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool ThroughProxy(SocketsHttpConnectionContext context)
    {
        if (context.InitialRequestMessage.RequestUri is not { } uri || HttpClient.DefaultProxy.IsBypassed(uri))
            return false;

        return HttpClient.DefaultProxy.GetProxy(uri) is { } proxy &&
               string.Equals(proxy.IdnHost, context.DnsEndPoint.Host, StringComparison.OrdinalIgnoreCase) &&
               proxy.Port == context.DnsEndPoint.Port;
    }

    internal static bool IsPrivate(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            return true;

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6)
                return IsPrivate(address.MapToIPv4());

            var bytes = address.GetAddressBytes();

            // An IPv4 address carried inside an IPv6 one reaches the IPv4 address: the deprecated compatible
            // form (::a.b.c.d), the translated form (::ffff:0:a.b.c.d), NAT64 (64:ff9b::/96, and the
            // 64:ff9b:1::/48 of a network's own translator, whose address skips the ninth byte) and 6to4 (2002::/16).
            if (bytes.AsSpan(0, 12).IndexOfAnyExcept((byte)0) < 0)
                return IsPrivate(new IPAddress(bytes.AsSpan(12, 4)));
            if (bytes.AsSpan(0, 12).SequenceEqual((ReadOnlySpan<byte>)[0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0, 0]))
                return IsPrivate(new IPAddress(bytes.AsSpan(12, 4)));
            if (bytes.AsSpan(0, 12).SequenceEqual((ReadOnlySpan<byte>)[0x00, 0x64, 0xFF, 0x9B, 0, 0, 0, 0, 0, 0, 0, 0]))
                return IsPrivate(new IPAddress(bytes.AsSpan(12, 4)));
            if (bytes.AsSpan(0, 6).SequenceEqual((ReadOnlySpan<byte>)[0x00, 0x64, 0xFF, 0x9B, 0x00, 0x01]))
                return IsPrivate(new IPAddress((ReadOnlySpan<byte>)[bytes[6], bytes[7], bytes[9], bytes[10]]));
            if (bytes[0] == 0x20 && bytes[1] == 0x02)
                return IsPrivate(new IPAddress(bytes.AsSpan(2, 4)));

            // Teredo (2001::/32) tunnels to an IPv4 client through an IPv4 server, both written into the
            // address, and either may be anywhere. No site is served from it any more, so it is refused whole.
            if (bytes.AsSpan(0, 4).SequenceEqual((ReadOnlySpan<byte>)[0x20, 0x01, 0x00, 0x00]))
                return true;

            return (bytes[0] & 0xFE) == 0xFC; // unique local
        }

        var v4 = address.GetAddressBytes();
        return v4[0] switch
        {
            0 or 10 or 127 => true,
            100 => v4[1] >= 64 && v4[1] <= 127,         // shared address space of carrier-grade NAT
            169 => v4[1] == 254,                         // link-local, where clouds keep their settings
            172 => v4[1] >= 16 && v4[1] <= 31,
            192 => v4[1] == 168 || (v4[1] == 0 && v4[2] == 0),
            198 => v4[1] is 18 or 19,                    // benchmarking networks
            >= 224 => true,                              // multicast and reserved
            _ => false,
        };
    }
}
