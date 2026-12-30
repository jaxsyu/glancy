namespace Glancy.Pdf;

internal enum PdfPriority { Release, Visible, Nearby, Index }

// The C API is process-global. Only this queue can enter it, including on
// cancellation and teardown. Yield between pages, with an upper bound on
// consecutive foreground jobs while another reader has work pending.
internal static class PdfWorker
{
    private static readonly Lock Gate = new();
    private static readonly Queue<Action>[] Queues = [new(), new(), new(), new()];
    private static bool _running;
    private static int _foreground;

    internal static Task<T> Run<T>(PdfPriority priority, CancellationToken token, Func<T> work)
    {
        if (token.IsCancellationRequested)
            return Task.FromCanceled<T>(token);
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Execute()
        {
            try
            {
                token.ThrowIfCancellationRequested();
                result.SetResult(work());
            }
            catch (OperationCanceledException e) { result.SetCanceled(e.CancellationToken); }
            catch (Exception e) { result.SetException(e); }
        }
        lock (Gate)
        {
            Queues[(int)priority].Enqueue(Execute);
            if (!_running)
            {
                _running = true;
                _ = Task.Run(Drain);
            }
        }
        return result.Task;
    }

    private static void Drain()
    {
        while (true)
        {
            Action? next;
            lock (Gate)
            {
                if (!Queues[0].TryDequeue(out next))
                {
                    if (_foreground >= 8 && Queues[3].TryDequeue(out next))
                        _foreground = 0;
                    else if (Queues[1].TryDequeue(out next) || Queues[2].TryDequeue(out next))
                        _foreground++;
                    else if (Queues[3].TryDequeue(out next))
                        _foreground = 0;
                    else
                    {
                        _running = false;
                        _foreground = 0;
                        return;
                    }
                }
            }
            next();
        }
    }
}
