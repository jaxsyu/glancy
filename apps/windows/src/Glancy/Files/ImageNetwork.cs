using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Glancy.Files;

// A route is thrown away after a single response, including a redirect.
// In a CONNECT tunnel the system-selected proxy sees a checked numeric
// destination. SNI, HTTP Host and certificate validation use the real name.
internal sealed record ImageRoute(Uri Origin, IPAddress[] Destinations, Uri? Proxy, IPAddress[] Peers)
{
    private static string Literal(IPAddress ip) =>
        ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();

    internal HttpRequestMessage Request()
    {
        var url = Origin;
        if (Proxy != null)
        {
            var ip = Destinations.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork)
                ?? Destinations[0];
            url = new Uri($"https://{Literal(ip)}:{Origin.Port}{Origin.PathAndQuery}");
        }
        var request = new HttpRequestMessage(HttpMethod.Get, url)
        {
            Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact
        };
        var host = Origin.HostNameType == UriHostNameType.IPv6 ? $"[{Origin.IdnHost}]" : Origin.IdnHost;
        request.Headers.Host = Origin.IsDefaultPort ? host : $"{host}:{Origin.Port}";
        request.Headers.Add("Accept", "image/png,image/jpeg,image/webp,image/gif");
        request.Headers.Add("Accept-Encoding", "identity");
        request.Headers.Add("Cache-Control", "no-store");
        return request;
    }

    internal bool Matches(DnsEndPoint endpoint)
    {
        var server = Proxy ?? Origin;
        return endpoint.Port == server.Port &&
            string.Equals(endpoint.Host.Trim('[', ']'), server.IdnHost, StringComparison.OrdinalIgnoreCase);
    }

    internal bool Matches(IPEndPoint endpoint) =>
        endpoint.Port == (Proxy ?? Origin).Port && Peers.Contains(endpoint.Address);
}

internal interface IImageNetwork
{
    IEnumerable<IPAddress> Interfaces();
    Uri? SystemProxy(Uri origin);
    Task<IPAddress[]> Resolve(string host, CancellationToken token);
    HttpMessageHandler Transport(ImageRoute route, ImageAccess access);
}

internal sealed class ImageNetwork : IImageNetwork
{
    public IEnumerable<IPAddress> Interfaces() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(item => item.Address);

    public Uri? SystemProxy(Uri origin)
    {
        var system = HttpClient.DefaultProxy;
        // Do not expose the path or signed query to a proxy selection script.
        var authority = new Uri(origin.GetLeftPart(UriPartial.Authority));
        if (system.IsBypassed(authority)) return null;
        var selected = system.GetProxy(authority);
        return selected == authority ? null : selected;
    }

    public Task<IPAddress[]> Resolve(string host, CancellationToken token) =>
        Dns.GetHostAddressesAsync(host, token);

    public HttpMessageHandler Transport(ImageRoute route, ImageAccess access)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, Credentials = null, PreAuthenticate = false,
            DefaultProxyCredentials = null, UseProxy = route.Proxy != null,
            Proxy = route.Proxy == null ? null : new WebProxy(route.Proxy),
            AutomaticDecompression = DecompressionMethods.None,
            ActivityHeadersPropagator = null, MaxResponseHeadersLength = 32,
            ConnectTimeout = TimeSpan.FromSeconds(10), MaxResponseDrainSize = 0,
            ConnectCallback = (ctx, ct) => Connect(route, ctx.DnsEndPoint, access, ct)
        };
        // Use the system trust store, TLS version policy and normal server
        // identity checks. Never fetch additional certificates from document-
        // selected endpoints via an AIA URL embedded in an untrusted chain.
        handler.SslOptions.CertificateChainPolicy = new X509ChainPolicy
        {
            DisableCertificateDownloads = true,
            RevocationMode = handler.SslOptions.CertificateRevocationCheckMode,
            ApplicationPolicy = { new("1.3.6.1.5.5.7.3.1") }
        };
        return handler;
    }

    private static async ValueTask<Stream> Connect(ImageRoute route, DnsEndPoint endpoint,
        ImageAccess access, CancellationToken token)
    {
        if (!route.Matches(endpoint)) throw new IOException();
        foreach (var address in route.Peers)
        {
            token.ThrowIfCancellationRequested();
            Socket? socket = null;
            try
            {
                socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await access.Start(() => socket.ConnectAsync(address, endpoint.Port, token)).ConfigureAwait(false);
                if (socket.RemoteEndPoint is not IPEndPoint peer || !route.Matches(peer) ||
                    !address.Equals(peer.Address)) throw new IOException();
                access.Check();
                var connected = new NetworkStream(socket, ownsSocket: true);
                socket = null;
                return connected;
            }
            catch (SocketException) { }
            finally { socket?.Dispose(); }
        }
        throw new IOException();
    }
}
