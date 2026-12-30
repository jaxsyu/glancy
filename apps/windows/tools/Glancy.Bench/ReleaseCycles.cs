using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Glancy.Bench;

internal static partial class Program
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private static byte[] Verified(string path, long size, string hash)
    {
        using var source = File.OpenRead(path);
        if (source.Length != size) throw new InvalidDataException("Unexpected fixture length.");
        var bytes = new byte[size];
        source.ReadExactly(bytes);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != hash)
            throw new InvalidDataException("Unexpected fixture digest.");
        return bytes;
    }

    private static byte[] ReadLong(string file, out byte[] trail)
    {
        trail = Verified(Path.Combine(Path.GetDirectoryName(file)!, "trail.png"), 516,
            "9A75BE728BE228D8FAE6E4C89B3ED7385CFF6B5C73DE13B110AD2F83DFF679C4");
        return Verified(file, 5242948, "AE21E6734F399A1A77EA976F6867ECEBDBAC74DC85CF72BE937BF2F57420B393");
    }

    private static int Helpers()
    {
        int count = 0;
        using var current = Process.GetCurrentProcess();
        foreach (var helper in Process.GetProcessesByName("Glancy.Render"))
            using (helper)
                if (helper.SessionId == current.SessionId && !helper.HasExited) count++;
        return count;
    }

    private static void FindEnd(nint window, int pid, bool pdf)
    {
        var original = pdf ? "Site-500" : "W20-END-NEVER-REPEAT";
        Desktop.Keys(window, pid, Keys.ControlKey, Keys.F);
        Thread.Sleep(100);
        Desktop.Type(window, pid, original.ToLowerInvariant());
        CopyMatch(window, pid, original, pdf);
    }

    private static void ExpectNoHitCopy(nint window, int pid)
    {
        var sequence = GetClipboardSequenceNumber();
        if (sequence == 0) throw new InvalidOperationException("No clipboard access.");
        Desktop.Keys(window, pid, Keys.ControlKey, Keys.C);
        Thread.Sleep(780);
        Desktop.Check(window, pid);
        if (GetClipboardSequenceNumber() != sequence)
            throw new InvalidDataException("Unexpected clipboard change without a current match.");
    }

    private static void CopyMatch(nint window, int pid, string original, bool pdf = false)
    {
        // The expected casing differs from the input. Require a fresh
        // independent clipboard change before accepting the real match.
        var sequence = GetClipboardSequenceNumber();
        var time = Stopwatch.StartNew();
        while (time.Elapsed.TotalSeconds < 15)
        {
            Thread.Sleep(160);
            Desktop.Keys(window, pid, Keys.ControlKey, Keys.C);
            for (int i = 0; i < (pdf ? 75 : 10); ++i)
            {
                Thread.Sleep(20);
                Desktop.Check(window, pid);
                if (GetClipboardSequenceNumber() == sequence) continue;
                if (Clipboard.GetText() != original)
                    throw new InvalidDataException("Unexpected clipboard content after copying a hit.");
                return;
            }
        }
        throw new TimeoutException("The final hit could not be copied.");
    }

    private static void Jump(nint window, int pid, bool pdf)
    {
        if (!pdf)
        {
            Desktop.Keys(window, pid, Keys.ControlKey, Keys.Home);
            return;
        }
        Desktop.Keys(window, pid, Keys.ControlKey, Keys.G);
        Thread.Sleep(100);
        Desktop.Type(window, pid, "137");
        Thread.Sleep(100);
        Desktop.Keys(window, pid, Keys.Enter);
    }

    private sealed partial class Series
    {
        internal void Cycle(int count, byte[]? trail)
        {
            var pdf = mode == "cycle-pdf";
            var picture = Path.Combine(root, "trail.png");
            if (trail != null)
            {
                using var writer = new FileStream(picture, FileMode.CreateNew);
                writer.Write(trail);
            }
            if (Helpers() != 0) throw new InvalidOperationException("Unexpected render helper before launch.");
            var keeperBytes = "# 保留窗 · Harbour\r\n\r\nKeep the reader open."u8.ToArray();
            var keeper = new Series(exe, root, "warm-md", keeperBytes, log);
            var anchorFile = keeper.Write(0);
            using var reader = Start(anchorFile, out _);
            nint anchor = WaitForWindow(reader, anchorFile, 0, out _);
            Thread.Sleep(900);
            Desktop.Check(anchor, reader.Id);
            reader.Refresh();
            log($"pid={reader.Id} startPrivate={reader.PrivateMemorySize64} startWS={reader.WorkingSet64} " +
                $"startHandles={reader.HandleCount} cycles={count} hit={(pdf ? "Site-500" : "W20-END-NEVER-REPEAT")} " +
                $"jump={(pdf ? "137" : "Home")}");
            log("n,titleMs,copyMs,peakPrivate,peakWS,activePrivate,activeWS,activeHandles,helpers,maxMessageMs," +
                "messageN,cpuMs,closeMs,idlePrivate,idleWS,idleHandles,idleThreads,idleHelpers");
            int[]? hit = null, jump = null;
            Size? windowSize = null;
            for (int n = 1; n <= count; ++n)
            {
                var file = Write(n);
                var cpu = reader.TotalProcessorTime;
                using var sender = Start(file, out var start, reader, anchor);
                using var observer = new Observer(reader.Id);
                observer.Start();
                nint window = WaitForWindow(reader, file, anchor, out _, observer);
                long title = Stopwatch.GetTimestamp();
                bool closing = false;
                try
                {
                    using var pixels = new ReaderPixels(window);
                    windowSize ??= pixels.Window;
                    if (pixels.Window != windowSize) throw new InvalidOperationException("Window size changed.");
                    pixels.PointAtDocument(window, reader.Id);
                    Thread.Sleep(350);
                    FindEnd(window, reader.Id, pdf);
                    long copy = Stopwatch.GetTimestamp();
                    // Let match positioning settle before Escape cancels
                    // pending work. Compare two views with the finder closed.
                    Thread.Sleep(650);
                    Desktop.Keys(window, reader.Id, Keys.Escape);
                    Verify(ref hit, "hit");
                    Jump(window, reader.Id, pdf);
                    Verify(ref jump, "jump");
                    if (hit.AsSpan().SequenceEqual(jump))
                        throw new InvalidOperationException("Jump did not change the visible content.");
                    if (!sender.WaitForExit(5000) || sender.ExitCode != 0)
                        throw new InvalidOperationException("File delivery did not finish normally.");
                    observer.Stop();
                    reader.Refresh();
                    var row = $"{n},{Ms(start, title):F2},{Ms(title, copy):F2},{observer.PeakPrivate},{observer.PeakWorkingSet}," +
                        $"{reader.PrivateMemorySize64},{reader.WorkingSet64},{reader.HandleCount},{Helpers()}," +
                        $"{observer.MaxResponse:F2},{observer.Heartbeats},{(reader.TotalProcessorTime - cpu).TotalMilliseconds:F2}";
                    long close = Stopwatch.GetTimestamp();
                    closing = true;
                    Desktop.Close(window, reader, anchor);
                    var elapsed = Stopwatch.GetElapsedTime(close).TotalMilliseconds;
                    RemoveCopy(file);
                    Thread.Sleep(850);
                    Desktop.Check(anchor, reader.Id);
                    reader.Refresh();
                    log($"{row},{elapsed:F2},{reader.PrivateMemorySize64},{reader.WorkingSet64},{reader.HandleCount}," +
                        $"{reader.Threads.Count},{Helpers()}");

                    void Verify(ref int[]? frame, string phase)
                    {
                        Thread.Sleep(620);
                        if (frame == null) frame = pixels.StableFrame(window, reader.Id);
                        else pixels.Await(window, reader.Id, frame, phase);
                        if (n == 1 || n == count)
                            ReaderPixels.Save(window, reader.Id, Path.Combine(root, $"{n:D2}-{phase}.png"));
                    }
                }
                catch
                {
                    FailedMeasurement(window, reader, file, anchor, keeper: (anchorFile, keeperBytes),
                        screenshot: "cycle-failure.png", alreadyClosing: closing);
                    throw;
                }
            }
            Thread.Sleep(4000);
            reader.Refresh();
            log($"settledPrivate={reader.PrivateMemorySize64} settledWS={reader.WorkingSet64} " +
                $"settledHandles={reader.HandleCount} settledThreads={reader.Threads.Count} settledHelpers={Helpers()}");
            Desktop.Close(anchor, reader);
            keeper.RemoveCopy(anchorFile);
            if (trail != null)
            {
                if (!File.ReadAllBytes(picture).AsSpan().SequenceEqual(trail)) throw new InvalidDataException("Changed image.");
                File.Delete(picture);
            }
            NoOtherReaders();
            if (Helpers() != 0) throw new InvalidOperationException("Render helper still running.");
        }
    }
}
