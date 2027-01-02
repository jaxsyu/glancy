using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Glancy.Files;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class RemoteImagesTests
{
    private const string First = "https://img.example.com/a.png?k=a%2fb#local";
    private static readonly IPAddress Public = IPAddress.Parse("8.8.8.8");

    private sealed class Reply(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> run)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => run(request, token);
    }

    private sealed class Network : IImageNetwork
    {
        public ConcurrentQueue<string> Lookups { get; } = new();
        public ConcurrentQueue<ImageRoute> Attempts { get; } = new();
        public Uri? Proxy { get; init; }
        public Func<ImageRoute, ImageAccess, HttpMessageHandler>? Handler { get; init; }
        public IPAddress[] Self { get; init; } = [IPAddress.Loopback];
        public Func<string, CancellationToken, Task<IPAddress[]>> Dns { get; init; } =
            (_, _) => Task.FromResult(new[] { Public });
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Send { get; set; } =
            (_, _) => Task.FromResult(Success());
        public Action? OnInterfaces { get; set; }
        public Action? OnProxy { get; set; }
        public IEnumerable<IPAddress> Interfaces() { OnInterfaces?.Invoke(); return Self; }
        public Uri? SystemProxy(Uri origin) { OnProxy?.Invoke(); return Proxy; }
        public Task<IPAddress[]> Resolve(string host, CancellationToken ct)
        {
            Lookups.Enqueue(host);
            return Dns(host, ct);
        }
        public HttpMessageHandler Transport(ImageRoute route, ImageAccess access)
        {
            Attempts.Enqueue(route);
            if (Handler != null) return Handler(route, access);
            return Proxy?.IsLoopback == true ? new ImageNetwork().Transport(route, access) : new Reply(Send);
        }
    }

    private static HttpResponseMessage Success() => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(LocalImageTests.Pixel())
    };

    private static HttpResponseMessage Next(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
        response.Headers.TryAddWithoutValidation("Location", location);
        return response;
    }

    [Fact]
    public async Task PreviewVetoStopsDiscoveryAndLateRouteSelection()
    {
        bool paused = true;
        var network = new Network { OnProxy = () => paused = true };
        var client = new RemoteImages(network) { Paused = () => paused };
        client.Enable(true);
        Assert.NotEqual(DocumentReadStatus.Read, (await client.Fetch(First, default)).Status);
        Assert.Empty(network.Lookups);
        paused = false;
        Assert.NotEqual(DocumentReadStatus.Read, (await client.Fetch(First, default)).Status);
        Assert.Single(network.Lookups);
        Assert.Empty(network.Attempts);
        client.Enable(false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoredOptOutSurvivesACleanClientAndSuppressesRouteDiscovery(bool proxy)
    {
        int discovery = 0;
        var wire = new Network
        {
            Proxy = proxy ? new Uri("http://proxy.example.org:8080") : null,
            OnProxy = () => Interlocked.Increment(ref discovery)
        };
        var saved = JsonSerializer.SerializeToUtf8Bytes(new Options { RemoteImages = false });
        var reader = new RemoteImages(wire);
        reader.Enable(Options.FromStorage(saved).RemoteImages);
        Assert.Equal(DocumentReadStatus.NotLocal, (await reader.Fetch(First, default)).Status);
        Assert.Empty(wire.Lookups);
        Assert.Empty(wire.Attempts);
        Assert.Equal(0, discovery);

        reader.Enable(true);
        Assert.Equal(LocalImageTests.Pixel(), (await reader.Fetch(First, default)).Bytes);
        Assert.Equal(1, discovery);
        Assert.Single(wire.Attempts);
        Assert.Equal(proxy ? 2 : 1, wire.Lookups.Count);
        reader.Enable(false);
        Assert.Equal(DocumentReadStatus.NotLocal, (await reader.Fetch(First, default)).Status);
        Assert.Equal(1, discovery);
        Assert.Single(wire.Attempts);
        Assert.Equal(proxy ? 2 : 1, wire.Lookups.Count);
    }

    [Fact]
    public async Task SwitchStopsThreeInFlightDownloadsAndQueuedWorkAcrossWindows()
    {
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int count = 0;
        var wire = new Network
        {
            Send = async (_, token) =>
            {
                if (Interlocked.Increment(ref count) == 3) all.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return Success();
            }
        };
        var client = new RemoteImages(wire);
        Assert.Equal(DocumentReadStatus.NotLocal, (await client.Fetch(First, default)).Status);
        Assert.Empty(wire.Lookups);
        Assert.Empty(wire.Attempts);
        client.Enable(true);
        var jobs = Enumerable.Range(0, 6).Select(i => client.Fetch(First + i, default)).ToArray();
        await all.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False(client.HasRoom);
        Assert.Empty((await client.Fetch(First, default, spareOnly: true)).Bytes);
        Assert.Equal(3, count);
        client.Enable(false);
        Assert.All(await Task.WhenAll(jobs).WaitAsync(TimeSpan.FromSeconds(4)), item => Assert.Empty(item.Bytes));
        Assert.Empty((await client.Fetch(First, default)).Bytes);
        Assert.Equal(3, wire.Attempts.Count);
        Assert.Equal(3, wire.Lookups.Count);
        wire.Send = (_, _) => Task.FromResult(Success());
        client.Enable(true);
        Assert.Equal(LocalImageTests.Pixel(), (await client.Fetch(First, default)).Bytes);
        Assert.Equal(4, wire.Lookups.Count);
    }

    [Fact]
    public async Task SwitchOffDuringLocalAddressCheckDoesNotInvokeProxyDiscovery()
    {
        int calls = 0;
        var wire = new Network { OnProxy = () => Interlocked.Increment(ref calls) };
        var client = new RemoteImages(wire);
        wire.OnInterfaces = () => client.Enable(false);
        client.Enable(true);
        Assert.Empty((await client.Fetch(First, default)).Bytes);
        Assert.Equal(0, calls);
        Assert.Empty(wire.Attempts);
    }

    [Fact]
    public async Task BlockedProxySelectionDoesNotHoldTheDownloadSlotAfterSwitchOff()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stalled = new ManualResetEventSlim();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var wire = new Network
        {
            OnProxy = () =>
            {
                if (Interlocked.Increment(ref calls) != 1) return;
                ready.SetResult();
                stalled.Wait(TimeSpan.FromSeconds(12));
                done.SetResult();
            }
        };
        var client = new RemoteImages(wire);
        client.Enable(true);
        var old = client.Fetch(First, default);
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            client.Enable(false);
            Assert.Empty((await old.WaitAsync(TimeSpan.FromSeconds(2))).Bytes);
            client.Enable(true);
            var next = await client.Fetch(First, default).WaitAsync(TimeSpan.FromSeconds(4));
            Assert.Equal(DocumentReadStatus.Read, next.Status);
        }
        finally { stalled.Set(); }
        await done.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Single(wire.Attempts);
    }

    [Fact]
    public async Task LateDnsFromAnOlderGenerationCannotStartANewConnection()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<IPAddress[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wire = new Network { Dns = (_, _) => { ready.SetResult(); return answer.Task; } };
        var client = new RemoteImages(wire);
        client.Enable(true);
        var job = client.Fetch(First, default);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4));
        client.Enable(false);
        client.Enable(true);
        answer.SetResult([Public]);
        Assert.Empty((await job).Bytes);
        Assert.Empty(wire.Attempts);
    }

    [Fact]
    public async Task RevalidatesEvenASameHostRedirectAndDropsChangedPrivateAnswer()
    {
        int calls = 0;
        var wire = new Network
        {
            Dns = (_, _) => Task.FromResult(++calls == 1 ? new[] { Public } : [Public, IPAddress.Loopback]),
            Send = (_, _) => Task.FromResult(Next("/new.png"))
        };
        var client = new RemoteImages(wire);
        client.Enable(true);
        Assert.Equal(DocumentReadStatus.NotLocal, (await client.Fetch(First, default)).Status);
        Assert.Equal(2, wire.Lookups.Count);
        Assert.Single(wire.Attempts);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public async Task UsesFreshRequestsWithoutLeakingAnyPreviousHeaders(int redirects, bool allowed)
    {
        int sent = 0;
        var wire = new Network
        {
            Send = (request, _) =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal(HttpVersion.Version11, request.Version);
                Assert.Null(request.Headers.Authorization);
                Assert.Null(request.Headers.ProxyAuthorization);
                Assert.Null(request.Headers.Referrer);
                Assert.False(request.Headers.Contains("Cookie"));
                Assert.Empty(request.RequestUri!.Fragment);
                Assert.Equal(0 == sent ? "img.example.com" : $"img{sent}.example.org", request.Headers.Host);
                var response = sent++ < redirects ? Next($"//img{sent}.example.org/a#never") : Success();
                response.Headers.TryAddWithoutValidation("Set-Cookie", "ignored=1");
                return Task.FromResult(response);
            }
        };
        var client = new RemoteImages(wire);
        client.Enable(true);
        var picture = await client.Fetch(First, default);
        Assert.Equal(allowed, picture.Bytes.Length > 0);
        Assert.Equal(5, sent);
        Assert.Equal(5, wire.Lookups.Count);
        Assert.All(wire.Lookups, host => Assert.EndsWith(".", host));
    }

    [Fact]
    public async Task DirectAndSystemProxyRoutesPinPeersAndPreserveOriginName()
    {
        foreach (var proxy in new Uri?[] { null, new("http://proxy.local:3128/") })
        {
            var wire = new Network
            {
                Proxy = proxy,
                Dns = (host, _) => Task.FromResult(new[] { host == "proxy.local" ? IPAddress.Loopback : Public }),
                Send = (request, _) =>
                {
                    Assert.Equal("img.example.com", request.Headers.Host);
                    Assert.Equal(proxy == null ? "img.example.com" : "8.8.8.8", request.RequestUri!.Host);
                    Assert.Equal("/a.png?k=a%2fb", request.RequestUri.PathAndQuery);
                    return Task.FromResult(Success());
                }
            };
            var client = new RemoteImages(wire);
            client.Enable(true);
            Assert.Equal(DocumentReadStatus.Read, (await client.Fetch(First, default)).Status);
            var route = Assert.Single(wire.Attempts);
            Assert.True(route.Matches(new IPEndPoint(proxy == null ? Public : IPAddress.Loopback, proxy?.Port ?? 443)));
            Assert.False(route.Matches(new IPEndPoint(IPAddress.Parse("10.0.0.1"), 443)));
            Assert.False(route.Matches(new DnsEndPoint("attacker.local", 443)));
            Assert.False(route.Matches(new IPEndPoint(Public, 80)));
        }
    }

    private static async Task<List<string>> Headers(Stream stream, CancellationToken token)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
        var headers = new List<string>();
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line) headers.Add(line);
        string[] sensitive = ["Authorization", "Proxy-Authorization", "Cookie", "Referer", "traceparent", "tracestate", "baggage"];
        Assert.DoesNotContain(headers, line => line.Contains("#local") ||
            sensitive.Contains(line.Split(':', 2)[0].Trim(), StringComparer.OrdinalIgnoreCase));
        return headers;
    }

    // Schannel requires a named key container. Without PersistKeySet the
    // Windows loader deletes it when the temporary certificate is disposed.
    private static X509Certificate2 WindowsServerCertificate(X509Certificate2 issued)
    {
        var pfx = issued.Export(X509ContentType.Pkcs12);
        try { return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealTlsReturnsImageOnlyWhileEnabledAndKeepsOriginIdentity(bool tunnel)
    {
        // Trust is scoped to this handler. No changes to the machine proxy,
        // DNS or certificate stores. No external service is used.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token = limit.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var source = $"https://img.example.com:{port}/coast.png?k=q#local";
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=img.example.com", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("img.example.com");
        request.CertificateExtensions.Add(names.Build());
        using var issued = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2),
            DateTimeOffset.UtcNow.AddMinutes(5));
        using var windows = OperatingSystem.IsWindows() ? WindowsServerCertificate(issued) : null;
        var cert = windows ?? issued;
        var wire = new Network
        {
            Proxy = tunnel ? new Uri($"http://127.0.0.1:{port}/") : null,
            Handler = (route, access) =>
            {
                Assert.Equal("img.example.com", route.Origin.Host);
                Assert.Equal(port, route.Origin.Port);
                Assert.Equal(Public, Assert.Single(route.Destinations));
                Assert.Equal(tunnel ? IPAddress.Loopback : Public, Assert.Single(route.Peers));
                var local = route with { Peers = [IPAddress.Loopback] };
                var handler = Assert.IsType<SocketsHttpHandler>(new ImageNetwork().Transport(local, access));
                Assert.Null(handler.SslOptions.RemoteCertificateValidationCallback);
                var policy = handler.SslOptions.CertificateChainPolicy!;
                Assert.True(policy.DisableCertificateDownloads);
                policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                policy.CustomTrustStore.Add(cert);
                return handler;
            }
        };
        var client = new RemoteImages(wire);
        var image = LocalImageTests.Pixel();
        Assert.Equal(DocumentReadStatus.NotLocal, (await client.Fetch(source, token)).Status);
        Assert.Empty(wire.Lookups);
        Assert.Empty(wire.Attempts);
        for (int cycle = 1; cycle <= 2; cycle++)
        {
            client.Enable(true);
            var job = client.Fetch(source, token);
            using var peer = await listener.AcceptTcpClientAsync(token);
            using var raw = peer.GetStream();
            if (tunnel)
            {
                var connect = await Headers(raw, token);
                Assert.Equal($"CONNECT 8.8.8.8:{port} HTTP/1.1", connect[0]);
                Assert.Contains($"Host: 8.8.8.8:{port}", connect);
                Assert.DoesNotContain(connect, h => h.Contains("img.example") || h.Contains("coast.png"));
                await raw.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), token);
            }
            using var ssl = new SslStream(raw);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = cert }, token);
            Assert.Equal("img.example.com", ssl.TargetHostName);
            var get = await Headers(ssl, token);
            Assert.Equal("GET /coast.png?k=q HTTP/1.1", get[0]);
            Assert.Contains($"Host: img.example.com:{port}", get);
            Assert.Contains("Cache-Control: no-store", get);
            var ok = $"HTTP/1.1 200 OK\r\nContent-Length: {image.Length}\r\nContent-Type: image/png\r\n" +
                "Set-Cookie: token=test\r\nConnection: close\r\n\r\n";
            await ssl.WriteAsync(Encoding.ASCII.GetBytes(ok), token);
            await ssl.WriteAsync(image, token);
            var result = await job;
            Assert.Equal(DocumentReadStatus.Read, result.Status);
            Assert.Equal(image, result.Bytes);
            client.Enable(false);
            Assert.Equal(DocumentReadStatus.NotLocal, (await client.Fetch(source, token)).Status);
            Assert.Equal(Enumerable.Repeat("img.example.com.", cycle), wire.Lookups);
            Assert.Equal(cycle, wire.Attempts.Count);
            Assert.False(listener.Pending());
        }
    }

    [Fact]
    public async Task RealHttpStackSendsOnlyNumericConnectAndRefusesProxyAuthentication()
    {
        // A disposable loopback listener never forwards the request. The
        // checked origin and resolver are synthetic. No external traffic.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var wire = new Network { Proxy = new Uri($"http://127.0.0.1:{port}/") };
        var client = new RemoteImages(wire);
        client.Enable(true);
        var job = client.Fetch(First, limit.Token);
        using var peer = await listener.AcceptTcpClientAsync(limit.Token);
        using var stream = peer.GetStream();
        var headers = await Headers(stream, limit.Token);
        Assert.Equal("CONNECT 8.8.8.8:443 HTTP/1.1", headers[0]);
        Assert.Contains("Host: 8.8.8.8:443", headers);
        Assert.DoesNotContain(headers, h => h.Contains("img.example") || h.Contains("a.png") ||
            h.Contains("uthorization") || h.Contains("Cookie") || h.Contains("Referer"));
        var denial = "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(denial), limit.Token);
        Assert.Empty((await job).Bytes);
        Assert.False(listener.Pending());
    }

    [Theory]
    [InlineData("http://private.local/a")]
    [InlineData("https://127.0.0.1/p")]
    [InlineData("https://user@img.example.com/p")]
    public async Task UntrustedRedirectGetsNoSecondLookupOrRequest(string location)
    {
        var wire = new Network { Send = (_, _) => Task.FromResult(Next(location)) };
        var client = new RemoteImages(wire);
        client.Enable(true);
        Assert.Empty((await client.Fetch(First, default)).Bytes);
        Assert.Single(wire.Attempts);
        Assert.Single(wire.Lookups);
    }

    [Fact]
    public async Task RejectsSelfEvenWhenPublicAndRejectsCredentialedProxy()
    {
        foreach (var wire in new[] { new Network { Self = [Public] }, new Network { Proxy = new("http://u:p@proxy.local") } })
        {
            var client = new RemoteImages(wire);
            client.Enable(true);
            Assert.Empty((await client.Fetch(First, default)).Bytes);
            Assert.Empty(wire.Attempts);
        }
    }

    private sealed class Chunked(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(32768, true)]
    [InlineData(32769, true)]
    [InlineData(RasterInfo.MaxBytes, true)]
    [InlineData(RasterInfo.MaxBytes + 1, false)]
    public async Task LimitsUnknownLengthBodiesWithoutLosingBoundaryPixels(int size, bool allowed)
    {
        var bytes = new byte[size];
        if (size > 0) bytes[^1] = 73;
        using var body = new StreamContent(new Chunked(bytes));
        Assert.Null(body.Headers.ContentLength);
        var result = await RemoteImages.ReadBody(body, default);
        if (!allowed) Assert.Null(result);
        else
        {
            Assert.NotNull(result);
            Assert.Equal(size, result.Length);
            Assert.Equal(73, result[^1]);
        }
    }

    [Theory]
    [InlineData("image/jpeg", "identity", 0, false)]
    [InlineData("image/png", "identity", 12, true)]
    [InlineData("image/svg+xml", "identity", 12, false)]
    [InlineData("text/html", "identity", 12, false)]
    [InlineData("image/png", "gzip", 12, false)]
    [InlineData("image/png", "identity", RasterInfo.MaxBytes + 1, false)]
    public async Task BoundsBeforeOpeningTheCodec(string type, string encoding, int size, bool allowed)
    {
        using var response = new ByteArrayContent(new byte[12]);
        response.Headers.ContentType = new(type);
        response.Headers.ContentLength = size;
        response.Headers.ContentEncoding.Add(encoding);
        Assert.Equal(allowed, await RemoteImages.ReadBody(response, default) != null);
    }
}
