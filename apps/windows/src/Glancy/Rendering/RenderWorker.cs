using System.Text;
using System.Threading.Channels;

namespace Glancy.Rendering;

// One active call across all windows. Waiting tasks store only bounded
// strings, never the ReaderWindow, WPF text, or a document snapshot.
internal sealed class RenderWorker : IDisposable
{
    private sealed record Request(string? Language, string Text, CancellationToken Token,
        TaskCompletionSource<byte[]> Reply);

    private readonly Channel<Request> _queue = Channel.CreateBounded<Request>(new BoundedChannelOptions(24)
    {
        SingleReader = true,
        AllowSynchronousContinuations = false
    });
    private readonly CancellationTokenSource _stop = new();
    private int _closed;

    internal Task Completion { get; }

    internal RenderWorker() => Completion = Task.Run(Drain);

    internal Task<byte[]> Submit(string? language, string text, CancellationToken token)
    {
        if (token.IsCancellationRequested) return Task.FromCanceled<byte[]>(token);
        if (Volatile.Read(ref _closed) != 0 || !Valid(language, text))
            return Task.FromResult<byte[]>([]);
        var reply = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_queue.Writer.TryWrite(new(language, text, token, reply)))
            return Task.FromResult<byte[]>([]);
        return reply.Task;
    }

    internal static bool Valid(string? language, string text) =>
        (language == null || language.Length is > 0 and <= 24 && Encoding.UTF8.GetByteCount(language) <= 24) &&
        text.Length is > 0 and <= 16384 && Encoding.UTF8.GetByteCount(text) <= 16384;

    private async Task Drain()
    {
        RenderChannel? worker = null;
        try
        {
            while (true)
            {
                if (!_queue.Reader.TryRead(out var request))
                {
                    if (worker == null)
                    {
                        if (!await _queue.Reader.WaitToReadAsync().ConfigureAwait(false)) break;
                    }
                    else
                    {
                        using var idle = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        try
                        {
                            if (!await _queue.Reader.WaitToReadAsync(idle.Token).ConfigureAwait(false)) break;
                        }
                        catch (OperationCanceledException) when (idle.IsCancellationRequested)
                        {
                            worker.Dispose();
                            worker = null;
                        }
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
                    if (worker?.Exited == true)
                    {
                        worker.Dispose();
                        worker = null;
                    }
                    worker ??= new RenderChannel();
                    var result = worker.Send(request.Language, request.Text, cancel.Token);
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
        finally
        {
            worker?.Dispose();
            _stop.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _stop.Cancel();
        _queue.Writer.TryComplete();
    }
}
