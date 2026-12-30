using System.Diagnostics;
using Glancy.Tests;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void SizeReading()
        {
            var plan = Path.Combine(root, "方案.md");
            var report = Path.Combine(root, "转角.pdf");
            var pdf = PdfSamples.Booklet(false);
            using (var writer = new FileStream(plan, FileMode.CreateNew)) writer.Write(input);
            using (var writer = new FileStream(report, FileMode.CreateNew)) writer.Write(pdf);
            var normal = new Size(920, 710);
            var first = new Size(848, 664);
            var last = new Size(828, 648);
            var origin = Read(plan, input, report, pdf, normal, first, null);
            Read(report, pdf, plan, input, last, normal, origin);
            Verify(report, pdf);
            File.Delete(report);
            RemoveCopy(plan);
            log("nextWindow=True reopened=True restoredDefaults=True samplesUnchanged=True");

            Point Read(string file, byte[] bytes, string other, byte[] otherBytes, Size initial, Size next, Point? home)
            {
                using var reader = Start(file, out _);
                var anchor = WaitForWindow(reader, file, 0, out _);
                var pid = reader.Id;
                string title = Path.GetFileName(file), neighbor = Path.GetFileName(other);
                string run = home == null ? "md" : "pdf";
                log($"start={run} pid={pid}");
                nint second = 0;
                try
                {
                    Thread.Sleep(850);
                    var box = Observe(anchor, title, initial, run + "-start");
                    if (home is { } point)
                    {
                        var moved = new Rectangle(point, initial);
                        Desktop.DragFrame(anchor, pid, title, box, moved);
                        box = Observe(anchor, title, initial, run + "-moved");
                    }
                    var resized = new Rectangle(box.Location, next);
                    Desktop.DragFrame(anchor, pid, title, box, resized);
                    Thread.Sleep(350);
                    Observe(anchor, title, next, run + "-sized");

                    using var sender = Start(other, out _, reader, anchor);
                    second = WaitForWindow(reader, other, anchor, out _);
                    if (!sender.WaitForExit(5000) || sender.ExitCode != 0)
                        throw new InvalidDataException("A second process did not deliver cleanly.");
                    Thread.Sleep(650);
                    Observe(second, neighbor, next, run + "-neighbor");
                    Verify(other, otherBytes);
                    Desktop.Check(second, pid, neighbor, next);
                    Desktop.Close(second, reader, anchor);
                    second = 0;
                    Desktop.Check(anchor, pid, title, next);
                    Verify(file, bytes);
                    if (home == null)
                    {
                        // No screenshot or stabilization delay between final
                        // mouse release and the real keyboard close command.
                        var release = Desktop.DragFrame(anchor, pid, title, resized, new Rectangle(box.Location, last));
                        Desktop.Check(anchor, pid, title, last);
                        var delay = Stopwatch.GetElapsedTime(release).TotalMilliseconds;
                        Desktop.Close(anchor, reader);
                        log($"closeAfterReleaseMs={delay:F2} expectedOnReopen={last}");
                    }
                    else Desktop.Close(anchor, reader);
                    log($"exit={reader.ExitCode} delivered={sender.ExitCode}");
                    Verify(file, bytes);
                    return box.Location;
                }
                catch
                {
                    if (second != 0)
                        FailedMeasurement(second, reader, other, anchor, otherBytes, (file, bytes));
                    else FailedMeasurement(anchor, reader, file, expected: bytes);
                    throw;
                }

                Rectangle Observe(nint handle, string name, Size expected, string label)
                {
                    Desktop.Check(handle, pid, name, expected);
                    var bounds = Desktop.Frame(handle, pid, name, false);
                    log($"phase={label} size={bounds.Size}");
                    ReaderPixels.Save(handle, pid, Path.Combine(root, label + ".png"));
                    return bounds;
                }
            }
        }
    }
}
