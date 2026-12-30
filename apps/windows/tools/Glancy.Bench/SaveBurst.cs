using System.Diagnostics;
using System.Security.Cryptography;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void Saves(bool full)
        {
            var passed = MeasureBurst(1, false);
            if (full) passed &= MeasureBurst(2, true);
            NoOtherReaders();
            if (!passed) throw new TimeoutException("Save to stable body exceeded one second.");
        }

        private bool MeasureBurst(int index, bool replace)
        {
            string operation = replace ? "replace" : "write";
            var revisions = Enumerable.Range(1, 6).Select(i => Timings.Markdown(i)).ToArray();
            var file = Write(index);
            using var owner = Start(file, out _);
            int pid = owner.Id;
            log($"{operation} started pid={pid}");
            nint window = 0;
            try
            {
                window = WaitForWindow(owner, file, 0, out _);
                using var pixels = new ReaderPixels(window, finder: true);
                pixels.PointAtDocument(window, pid);
                Thread.Sleep(900);
                Desktop.Keys(window, pid, Keys.ControlKey, Keys.F);
                Thread.Sleep(100);
                Desktop.Type(window, pid, "field note 0300");
                CopyMatch(window, pid, "Field note 0300");
                Thread.Sleep(660);
                var before = pixels.StableFrame(window, pid);
                Capture("before");

                using var observer = new Observer(pid);
                observer.Follow(window);
                observer.Start();
                long saved = 0;
                var previous = input;
                for (int i = 0; i < revisions.Length; i++)
                {
                    if (i > 0) Thread.Sleep(55);
                    Desktop.Check(window, pid);
                    var next = revisions[i];
                    Verify(previous);
                    var writing = replace ? file + ".next" : file;
                    using (var stream = new FileStream(writing, replace ? FileMode.CreateNew : FileMode.Open,
                        FileAccess.Write, FileShare.Read | FileShare.Delete))
                    {
                        if (!replace && stream.Length != next.Length) throw new InvalidDataException("Wrong size.");
                        if (!replace) saved = Stopwatch.GetTimestamp();
                        stream.Write(next);
                        stream.Flush(true);
                    }
                    if (replace)
                    {
                        saved = Stopwatch.GetTimestamp();
                        File.Move(writing, file, overwrite: true);
                    }
                    previous = next;
                }

                var (stable, frames, finalBody) = pixels.WatchSaves(window, pid, before, saved);
                observer.Stop();
                Capture("after");
                pixels.RequireUnchanged(window, pid, finalBody);
                double duration = Ms(saved, stable);
                log($"{operation} window={pixels.Window.Width}x{pixels.Window.Height} dpi={pixels.Dpi} " +
                    $"stableMs={duration:F2} changes={frames} maxGapMs={pixels.Gap:F2} " +
                    $"maxMessageMs={observer.MaxResponse:F2} messageN={observer.Heartbeats} " +
                    $"withinSecond={duration <= 1000} finalSha256={Convert.ToHexString(SHA256.HashData(previous))}");

                CopyMatch(window, pid, "Field note 0300");
                // An intact caret appends to the original, lower-case query.
                // Only copying the original hit can return the expected casing.
                Desktop.Type(window, pid, " ·");
                CopyMatch(window, pid, "Field note 0300 ·");
                Desktop.Keys(window, pid, Keys.ControlKey, Keys.A);
                Desktop.Type(window, pid, "revision-06");
                CopyMatch(window, pid, "Revision-06");
                log($"{operation} original=Field note 0300 extended=Field note 0300 · current=Revision-06");
                Desktop.Close(window, owner);
                Verify(previous);
                if (duration > 1000) return false;
                File.Delete(file);
                return true;
            }
            catch
            {
                log($"{operation} stopped pid={pid} stillRunning={!owner.HasExited} foreground={window != 0 && Desktop.GetForegroundWindow() == window}");
                if (window != 0 && Desktop.GetForegroundWindow() == window && Desktop.Owned(window, pid))
                    Capture("failure");
                throw;
            }

            void Capture(string name) =>
                ReaderPixels.Save(window, pid, Path.Combine(root, $"{operation}-{name}.png"));

            void Verify(byte[] expected)
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 ||
                    !File.ReadAllBytes(file).AsSpan().SequenceEqual(expected))
                    throw new InvalidDataException("The generated copy changed unexpectedly.");
            }
        }
    }
}
