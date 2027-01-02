using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;

namespace Glancy.Files;

// A switch-off invalidates the whole generation, including requests queued
// behind other readers. Launch each DNS lookup and socket connect under the
// same short lock as the switch, without holding it while awaiting I/O.
internal readonly struct ImageAccess(object gate, CancellationToken generation, CancellationToken request,
    Func<bool>? paused = null)
{
    internal void Check()
    {
        generation.ThrowIfCancellationRequested();
        request.ThrowIfCancellationRequested();
        if (paused?.Invoke() == true) throw new UnauthorizedAccessException();
    }

    internal T Start<T>(Func<T> start)
    {
        lock (gate)
        {
            Check();
            return start();
        }
    }
}

internal sealed class RemoteImages(IImageNetwork network)
{
    private static readonly DocumentBytes Blocked = new(DocumentReadStatus.NotLocal, [], false);
    private static readonly DocumentBytes Unavailable = new(DocumentReadStatus.Failed, [], false);
    private readonly object _gate = new();
    private readonly SemaphoreSlim _slots = new(3);
    private readonly SemaphoreSlim _routeChecks = new(4);
    private CancellationTokenSource? _enabled;
    internal Func<bool>? Paused { get; init; }
    internal bool HasRoom => _slots.CurrentCount > 0;

    internal void Enable(bool enabled)
    {
        lock (_gate)
        {
            if (enabled) _enabled ??= new CancellationTokenSource();
            else if (_enabled is { } previous)
            {
                _enabled = null;
                _ = Retire(previous);
            }
        }
    }

    private static async Task Retire(CancellationTokenSource previous)
    {
        // CancelAsync changes IsCancellationRequested synchronously. The
        // callbacks close sockets and release queued readers off the UI thread.
        try { await previous.CancelAsync().ConfigureAwait(false); }
        finally { previous.Dispose(); }
    }

    internal async Task<DocumentBytes> Fetch(string source, CancellationToken token, bool spareOnly = false)
    {
        token.ThrowIfCancellationRequested();
        CancellationToken generation;
        CancellationTokenSource job;
        lock (_gate)
        {
            if (_enabled == null) return Blocked;
            generation = _enabled.Token;
            job = CancellationTokenSource.CreateLinkedTokenSource(generation, token);
        }
        using (job)
        {
            var ct = job.Token;
            var access = new ImageAccess(_gate, generation, ct, Paused);
            try
            {
                if (!await _slots.WaitAsync(spareOnly ? 0 : Timeout.Infinite, ct).ConfigureAwait(false))
                    return Unavailable;
                try
                {
                    job.CancelAfter(TimeSpan.FromSeconds(20));
                    var bytes = await Task.Run(() => Transfer(source, access, ct), ct).ConfigureAwait(false);
                    access.Check();
                    return bytes;
                }
                finally { _slots.Release(); }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return generation.IsCancellationRequested ? Blocked : Unavailable;
            }
            catch (Exception e) when (e is IOException or SocketException or HttpRequestException or
                NetworkInformationException or AuthenticationException or CryptographicException or
                FormatException or InvalidOperationException or ArgumentException or NotSupportedException or
                System.Security.SecurityException or UnauthorizedAccessException)
            {
                token.ThrowIfCancellationRequested();
                return generation.IsCancellationRequested ? Blocked : Unavailable;
            }
        }
    }

    private async Task<IPAddress[]> Addresses(Uri target, bool proxy, ImageAccess access, CancellationToken ct)
    {
        var host = target.IdnHost;
        if (IPAddress.TryParse(host, out var literal)) return [literal];
        // Fully qualified DNS for document hosts avoids local suffix search.
        return await access.Start(() => network.Resolve(proxy ? host : host + ".", ct)).ConfigureAwait(false);
    }

    // The platform proxy selector can synchronously wait for auto-discovery.
    // Bound that work independently. A cancellation releases the image slot
    // immediately and an old result can never start a new hop.
    private async Task<(bool Allowed, Uri? Proxy)> SelectRoute(Uri target, IPAddress[] addresses,
        ImageAccess access, CancellationToken token)
    {
        await _routeChecks.WaitAsync(token).ConfigureAwait(false);
        var task = Task.Run<(bool, Uri?)>(() =>
        {
            try
            {
                access.Check();
                if (!ImageOriginPolicy.Allowed(target, addresses, network.Interfaces())) return (false, null);
                access.Check();
                return (true, network.SystemProxy(target));
            }
            finally { _routeChecks.Release(); }
        });
        return await task.WaitAsync(token).ConfigureAwait(false);
    }

    private async Task<DocumentBytes> Transfer(string source, ImageAccess access, CancellationToken token)
    {
        var url = ImageOriginPolicy.Parse(source);
        HashSet<string> visited = new(StringComparer.Ordinal);
        for (int hop = 0; hop <= 4 && url != null; hop++)
        {
            access.Check();
            if (!visited.Add(url.AbsoluteUri)) return Blocked;
            var targets = await Addresses(url, false, access, token).ConfigureAwait(false);
            access.Check();
            var (allowed, proxy) = await SelectRoute(url, targets, access, token).ConfigureAwait(false);
            if (!allowed) return Blocked;
            access.Check();
            var peers = targets;
            if (proxy != null)
            {
                // Only an administrator/user configured forward proxy can
                // be a non-public first hop. Never accept a document proxy,
                // a proxy-authorization challenge or a fallback to direct.
                if (!proxy.IsAbsoluteUri || proxy.Scheme is not ("http" or "https") ||
                    proxy.UserInfo.Length != 0 || proxy.Host.Length == 0 || proxy.Port < 1 ||
                    proxy.PathAndQuery != "/" || proxy.Fragment.Length > 0) return Blocked;
                peers = await Addresses(proxy, true, access, token).ConfigureAwait(false);
                if (peers.Length is 0 or > 64) return Unavailable;
            }
            var route = new ImageRoute(url, targets, proxy, peers);
            using var request = route.Request();
            using var client = new HttpMessageInvoker(network.Transport(route, access));
            access.Check();
            using var response = await client.SendAsync(request, token).ConfigureAwait(false);
            access.Check();
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                if (!response.Headers.NonValidated.TryGetValues("Location", out var values) ||
                    values.Count != 1) return Blocked;
                url = ImageOriginPolicy.Redirect(url, values.First());
                continue;
            }
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                return new(DocumentReadStatus.Missing, [], false);
            if (response.StatusCode != HttpStatusCode.OK) return Unavailable;
            var data = await ReadBody(response.Content, token).ConfigureAwait(false);
            return data == null ? new(DocumentReadStatus.DecodeFailed, [], false)
                : new(DocumentReadStatus.Read, data, false);
        }
        return Blocked;
    }

    internal static async Task<byte[]?> ReadBody(HttpContent content, CancellationToken token)
    {
        var headers = content.Headers;
        if (headers.ContentLength is <= 0 or > RasterInfo.MaxBytes ||
            headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
            return null;
        if (headers.Contains("Content-Type") && headers.ContentType?.MediaType?.ToLowerInvariant() is not
            ("image/png" or "image/jpeg" or "image/webp" or "image/gif" or "application/octet-stream"))
            return null;
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        if (headers.ContentLength is { } length)
        {
            var known = GC.AllocateUninitializedArray<byte>((int)length);
            await stream.ReadExactlyAsync(known, token).ConfigureAwait(false);
            return known;
        }
        // For a chunked body the buffer itself never exceeds the budget.
        // Probe one byte before growing, returning full buffers as-is.
        var buffer = GC.AllocateUninitializedArray<byte>(32768);
        var probe = new byte[1];
        var lengthRead = 0;
        while (true)
        {
            if (lengthRead == buffer.Length)
            {
                if (await stream.ReadAsync(probe, token).ConfigureAwait(false) == 0) return buffer;
                if (lengthRead == RasterInfo.MaxBytes) return null;
                Array.Resize(ref buffer, Math.Min(lengthRead * 2, RasterInfo.MaxBytes));
                buffer[lengthRead++] = probe[0];
            }
            int read = await stream.ReadAsync(buffer.AsMemory(lengthRead), token).ConfigureAwait(false);
            if (read == 0) return lengthRead == 0 ? null : buffer[..lengthRead];
            lengthRead += read;
        }
    }
}
