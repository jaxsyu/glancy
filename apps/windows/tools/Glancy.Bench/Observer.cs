using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Glancy.Bench;

// Observe a separate process. A WM_NULL round trip is a responsiveness
// sample, not a render callback or proof of a presented frame.
internal sealed class Observer(int pid) : IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nuint wparam,
        nint lparam, uint flags, uint timeout, out nuint result);

    private readonly ManualResetEvent _stop = new(false);
    private Task? _observer;
    private nint _window;
    internal long PeakPrivate { get; private set; }
    internal long PeakWorkingSet { get; private set; }
    internal double MaxResponse { get; private set; }
    internal int Heartbeats { get; private set; }
    internal void Follow(nint window) => Volatile.Write(ref _window, window);

    internal void Start() => _observer = Task.Run(() =>
    {
        using var process = Process.GetProcessById(pid);
        do
        {
            process.Refresh();
            PeakPrivate = Math.Max(PeakPrivate, process.PrivateMemorySize64);
            PeakWorkingSet = Math.Max(PeakWorkingSet, process.WorkingSet64);
            var window = Volatile.Read(ref _window);
            if (window == 0 || !Desktop.Owned(window, pid)) continue;
            long t = Stopwatch.GetTimestamp();
            if (SendMessageTimeoutW(window, 0, 0, 0, 3, 2000, out _) == 0)
                throw new TimeoutException("No WM_NULL reply.");
            MaxResponse = Math.Max(MaxResponse, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            Heartbeats++;
        } while (!_stop.WaitOne(45));
    });

    internal void Stop()
    {
        _stop.Set();
        var task = _observer;
        _observer = null;
        task?.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        try { Stop(); }
        finally { _stop.Dispose(); }
    }
}
