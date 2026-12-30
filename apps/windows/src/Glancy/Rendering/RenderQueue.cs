namespace Glancy.Rendering;

// Only one request enters the native worker. Remove waiting requests on
// cancellation so a closed window cannot hold up new readers.
internal sealed class RenderQueue : IDisposable
{
    internal sealed record Request(string? Language, string Text, CancellationToken Token)
    {
        internal readonly TaskCompletionSource<byte[]> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationTokenRegistration Registration;
    }

    private readonly Lock _gate = new();
    private readonly LinkedList<Request> _pending = new();
    private readonly SemaphoreSlim _ready = new(0, 1);
    private bool _closed;

    internal Task<byte[]> Enqueue(string? language, string text, CancellationToken token)
    {
        if (token.IsCancellationRequested) return Task.FromCanceled<byte[]>(token);
        lock (_gate)
        {
            if (_closed || _pending.Count >= 24) return Task.FromResult<byte[]>([]);
            var request = new Request(language, text, token);
            var node = _pending.AddLast(request);
            if (token.CanBeCanceled)
                request.Registration = token.UnsafeRegister(_ =>
                {
                    lock (_gate)
                    {
                        if (node.List == null) return;
                        _pending.Remove(node);
                    }
                    request.Reply.TrySetCanceled(token);
                }, null);
            if (_ready.CurrentCount == 0) _ready.Release();
            return request.Reply.Task;
        }
    }

    internal Request? Take()
    {
        Request request;
        lock (_gate)
        {
            if (_pending.First is not { } first) return null;
            request = first.Value;
            _pending.RemoveFirst();
        }
        request.Registration.Dispose();
        return request;
    }

    internal Task<bool> Wait(bool idle, CancellationToken stop) =>
        _ready.WaitAsync(idle ? 2000 : Timeout.Infinite, stop);

    internal void Stop()
    {
        lock (_gate) _closed = true;
        while (Take() is { } request) request.Reply.TrySetCanceled(request.Token);
    }

    public void Dispose()
    {
        Stop();
        _ready.Dispose();
    }
}
