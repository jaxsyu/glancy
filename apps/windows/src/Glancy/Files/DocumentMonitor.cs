using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Glancy.Files;

// Keep an asynchronous handle to the verified directory, never a lease on
// the document itself. Opening a watcher by path after validation could follow
// a directory replaced by a junction between the two operations.
internal static class DocumentMonitor
{
    private const int BufferSize = 8192;
#if GLANCY_DIAG
    private static int _attached;
    internal static int DiagWatches => Volatile.Read(ref _attached);
#endif

    internal static async Task Run(string path, FileRevision? revision, Action changed,
        CancellationToken token)
    {
        if (token.IsCancellationRequested || Path.GetDirectoryName(path) is not { } parent)
            return;
        using var folder = LocalFile.Open(parent, out var status, directory: true);
        if (folder == null)
            throw new IOException($"Unable to monitor local directory ({status}).");
        var file = Path.GetFileName(path);
        using var signal = new ManualResetEvent(false);
        var memory = Marshal.AllocHGlobal(BufferSize + Marshal.SizeOf<Operation>());
        var op = memory + BufferSize;
        var pending = false;
#if GLANCY_DIAG
        Interlocked.Increment(ref _attached);
#endif
        try
        {
            var initial = true;
            while (!token.IsCancellationRequested)
            {
                signal.Reset();
                Marshal.StructureToPtr(new Operation { Event = signal.SafeWaitHandle.DangerousGetHandle() }, op, false);
                const uint name = 1, attributes = 4, size = 8, written = 16, created = 64, access = 256;
                if (!ReadDirectoryChangesW(folder, memory, BufferSize, false,
                    name | attributes | size | written | created | access, 0, op, 0))
                    throw new IOException($"ReadDirectoryChanges failed ({Marshal.GetLastPInvokeError()}).");
                pending = true;
                // Cover the race between the initial snapshot and arming the watch.
                if (initial && !Matches(path, revision) && !token.IsCancellationRequested)
                    changed();
                initial = false;
                using (token.Register(() => CancelIoEx(folder, op)))
                    await WaitAsync(signal).ConfigureAwait(false);
                var succeeded = GetOverlappedResult(folder, op, out var used, true);
                pending = false;
                if (token.IsCancellationRequested)
                    return;
                if (!succeeded)
                    throw new IOException($"Directory monitoring failed ({Marshal.GetLastPInvokeError()}).");
                if (used == 0 || RefersTo(memory, used, file))
                    changed();
            }
        }
        finally
        {
            // Cancellation is a request. The OVERLAPPED and output buffer
            // remain owned by the kernel until completion is observed.
            if (pending)
            {
                CancelIoEx(folder, op);
                GetOverlappedResult(folder, op, out _, true);
            }
            Marshal.FreeHGlobal(memory);
#if GLANCY_DIAG
            Interlocked.Decrement(ref _attached);
#endif
        }
    }

    internal static bool Matches(string path, FileRevision? revision)
    {
        if (revision == null)
            return false;
        try
        {
            using var current = LocalFile.Open(path, out _);
            return current != null && LocalFile.Revision(current) == revision;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task WaitAsync(WaitHandle signal)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => completion.TrySetResult(),
            null, Timeout.Infinite, executeOnlyOnce: true);
        try { await completion.Task.ConfigureAwait(false); }
        finally { registration.Unregister(null); }
    }

    private static bool RefersTo(nint buffer, int count, string name)
    {
        for (var offset = 0; offset <= count - 12;)
        {
            var next = Marshal.ReadInt32(buffer, offset);
            var length = Marshal.ReadInt32(buffer, offset + 8);
            if (length < 0 || length > count - offset - 12 || (length & 1) != 0)
                return true;
            if (length == 2 * name.Length && string.Equals(name,
                Marshal.PtrToStringUni(buffer + offset + 12, length / 2), StringComparison.OrdinalIgnoreCase))
                return true;
            if (next == 0)
                break;
            if (next < 12 || next > count - offset)
                return true;
            offset += next;
        }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Operation
    {
        public nint Internal, InternalHigh;
        public long Offset;
        public nint Event;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadDirectoryChangesW(SafeFileHandle directory, nint buffer, int length,
        [MarshalAs(UnmanagedType.Bool)] bool subtree, uint filter, nint count, nint operation, nint callback);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(SafeFileHandle handle, nint operation, out int count,
        [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle handle, nint operation);
}
