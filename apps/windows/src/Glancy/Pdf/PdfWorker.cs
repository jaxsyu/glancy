namespace Glancy.Pdf;

internal enum PdfPriority { Release, Visible, Nearby, Index }

// The C API is process-global. Only this queue can enter it, including on
// cancellation and teardown. Yield between pages, with an upper bound on
// consecutive foreground jobs while another reader has work pending.
internal static class PdfWorker
{
    private static readonly Lock Gate = new();
    private static readonly LinkedList<Action>[] Queues = [new(), new(), new(), new()];
    private static bool _running;
    private static int _foreground;
    private static int _visible;
#if GLANCY_DIAG
    internal static (int Waiting, bool Running) DiagQueue
    {
        get { lock (Gate) return (Queues.Sum(q => q.Count), _running); }
    }
#endif

    internal static Task<T> Run<T>(PdfPriority priority, CancellationToken token, Func<T> work)
    {
        if (token.IsCancellationRequested)
            return Task.FromCanceled<T>(token);
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;
        void Execute()
        {
            registration.Dispose();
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
            var node = Queues[(int)priority].AddLast(Execute);
            if (token.CanBeCanceled)
                registration = token.UnsafeRegister(_ =>
                {
                    lock (Gate)
                    {
                        // Once dequeued the worker alone completes the task. Never release
                        // a snapshot while the native API might still be using it.
                        if (node.List is not { } pending)
                            return;
                        pending.Remove(node);
                        result.TrySetCanceled(token);
                    }
                }, null);
            if (!_running)
            {
                _running = true;
                _ = Task.Run(Drain);
            }
        }
        return result.Task;
    }

    private static bool Take(PdfPriority priority, out Action? next)
    {
        var queue = Queues[(int)priority];
        next = queue.First?.Value;
        if (next == null) return false;
        queue.RemoveFirst();
        return true;
    }

    private static void Drain()
    {
        while (true)
        {
            Action? next;
            lock (Gate)
            {
                if (!Take(PdfPriority.Release, out next))
                {
                    if (_foreground >= 8 && Take(PdfPriority.Index, out next))
                        _foreground = 0;
                    else if ((_visible >= 4 || Queues[(int)PdfPriority.Visible].Count == 0) &&
                        Take(PdfPriority.Nearby, out next))
                    {
                        _visible = 0;
                        _foreground++;
                    }
                    else if (Take(PdfPriority.Visible, out next))
                    {
                        _visible++;
                        _foreground++;
                    }
                    else if (Take(PdfPriority.Index, out next))
                        _foreground = 0;
                    else
                    {
                        _running = false;
                        _visible = 0;
                        _foreground = 0;
                        return;
                    }
                }
            }
            next!();
        }
    }
}
