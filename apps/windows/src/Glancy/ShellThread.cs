using System.Runtime.InteropServices;

namespace Glancy;

// Shell extensions must not block layout, and no COM pointer crosses into
// the UI apartment. One operation at a time, no resident idle worker.
internal static class ShellThread
{
    private static readonly SemaphoreSlim Gate = new(1);

    internal static async Task<T> Run<T>(Func<T> action, CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        var operation = Execute(action, token);
        try { return await operation.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Detach the UI even if an extension is still inside COM.
            _ = operation.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    private static async Task<T> Execute<T>(Func<T> action, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker = new Thread(() =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    Marshal.ThrowExceptionForHR(OleInitialize(0));
                    T result;
                    try { result = action(); }
                    finally { OleUninitialize(); }
                    completion.TrySetResult(result);
                }
                catch (OperationCanceledException) { completion.TrySetCanceled(token); }
                catch (Exception error) { completion.TrySetException(error); }
            }) { IsBackground = true, Name = "Glancy Shell" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            return await completion.Task.ConfigureAwait(false);
        }
        finally { Gate.Release(); }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void OleUninitialize();
}
