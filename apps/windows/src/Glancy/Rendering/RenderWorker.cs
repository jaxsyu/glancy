using System.Text;

namespace Glancy.Rendering;

internal sealed class RenderWorker : IDisposable
{
    private readonly RenderQueue _queue = new();
    private readonly CancellationTokenSource _stop = new();
    private int _closed;

    internal Task Completion { get; }
    internal RenderWorker() => Completion = Task.Run(Drain);

    internal Task<byte[]> Submit(string? language, string text, CancellationToken token) =>
        Valid(language, text) ? _queue.Enqueue(language, text, token) : Task.FromResult<byte[]>([]);

    internal static bool Valid(string? language, string text) =>
        (language == null || language.Length is > 0 and <= 24 && Encoding.UTF8.GetByteCount(language) <= 24) &&
        text.Length is > 0 and <= 16384 && Encoding.UTF8.GetByteCount(text) <= 16384;

    private async Task Drain()
    {
        RenderChannel? worker = null;
        long lastUse = 0;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                if (_queue.Take() is not { } request)
                {
                    if (!await _queue.Wait(worker != null, _stop.Token).ConfigureAwait(false))
                    {
                        worker?.Dispose();
                        worker = null;
                    }
                    continue;
                }
                if (_stop.IsCancellationRequested || request.Token.IsCancellationRequested)
                {
                    request.Reply.TrySetCanceled(request.Token);
                    continue;
                }
                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, request.Token);
                try
                {
                    // Also handle a suspended parent returning near the
                    // helper's own eight-second idle guard.
                    if (worker != null && (Environment.TickCount64 - lastUse >= 2000 || worker.Exited))
                    {
                        worker.Dispose();
                        worker = null;
                    }
                    worker ??= new RenderChannel();
                    var result = worker.Send(request.Language, request.Text, cancel.Token);
                    lastUse = Environment.TickCount64;
                    request.Reply.TrySetResult(result);
                }
                catch (Exception error)
                {
                    // A cancelled or timed-out transaction must never leave
                    // its late signal in the next request's channel.
                    worker?.Dispose();
                    worker = null;
                    if (cancel.IsCancellationRequested) request.Reply.TrySetCanceled(request.Token);
                    else request.Reply.TrySetException(error);
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally
        {
            worker?.Dispose();
            _queue.Dispose();
            lock (_stop) _stop.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _queue.Stop();
        lock (_stop) _stop.Cancel();
    }
}
