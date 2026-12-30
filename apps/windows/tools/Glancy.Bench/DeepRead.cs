using System.Diagnostics;
using System.Security.Cryptography;

namespace Glancy.Bench;

internal static partial class Program
{
    // One real scrollbar gesture. Do not search for a convenient anchor or
    // move to another document between the depth, reflow and revision checks.
    private sealed partial class Series
    {
        internal void DeepRead(byte[] trail, bool full)
        {
            NoOtherReaders(name: "Glancy.LongRead");
            var picture = Path.Combine(root, "trail.png");
            using (var writer = new FileStream(picture, FileMode.CreateNew)) writer.Write(trail);
            var file = Write(1);
            byte[] expected = input;
            using var reader = Start(file, out _);
            int pid = reader.Id;
            log($"reader={Path.GetFileName(exe)} pid={pid}");
            var window = WaitForWindow(reader, file, 0, out _);
            using var pixels = new ReaderPixels(window);
            log($"window={pixels.Window} dpi={pixels.Dpi}");
            try
            {
                Thread.Sleep(1000);
                pixels.PointAtDocument(window, pid);
                _ = pixels.StableFrame(window, pid);
                if (pixels.Window != new Size(920, 710) || pixels.Dpi != 96)
                    throw new InvalidOperationException("Expected a 920 x 710 reader at 96 DPI.");
                bool aligned = true;
                bool pinned = OutlineVisible();
                log($"initialOutline={pinned}");
                if (pinned)
                {
                    Shot("00-pinned");
                    Outline(false);
                }
                Shot("00-top");
                int top = ReaderPixels.ThumbTop(window, pid);
                if (Math.Abs(top - 54) > 1) throw new InvalidOperationException("Start at the real top.");
                if (mode is "select-md" or "trace-md")
                {
                    var match = SelectAndReadEnd(window, pid, Path.GetFileName(file), pixels, full);
                    if (pinned) log("outline left closed for single-column calibration");
                    Complete();
                    if (!match) throw new InvalidDataException("Check clipboard and selection results.");
                    return;
                }
                Desktop.DragToSeventyPercent(window, pid);
                Thread.Sleep(1600);
                pixels.PointAtDocument(window, pid);
                var original = pixels.StableFrame(window, pid);
                Shot("01-deep");
                int actual = ReaderPixels.ThumbTop(window, pid);
                double ratio = (actual - top) / 643d;
                log($"thumbTop={top} thumbDeep={actual} visibleTrackRatio={ratio:F5}");
                if (ratio is < .65 or > .75)
                    throw new InvalidOperationException("Not at the required depth. Keep the failed frames.");

                Resize(580, "02-narrow");
                Resize(920, "03-back");
                log($"sameInteriorAfterReflow={original.AsSpan().SequenceEqual(pixels.StableFrame(window, pid))}");
                log($"thumbAfterReflow={ReaderPixels.ThumbTop(window, pid)}");
                if (full)
                {
                    pixels.PointAtDocument(window, pid);
                    for (int i = 1; i <= 200; ++i)
                    {
                        Desktop.Wheel(window, pid, -120);
                        Thread.Sleep(60);
                        if (i % 50 == 0) Shot($"04-forward-{i:D3}");
                    }
                    Thread.Sleep(700);
                    var before = pixels.StableFrame(window, pid);
                    Shot("05-before");
                    Resize(580, "06-narrow");
                    Desktop.Resize(window, pid, 920);
                    pixels.PointAtDocument(window, pid);
                    long sent = Stopwatch.GetTimestamp();
                    Desktop.Wheel(window, pid, 120);
                    pixels.ObserveMovement(window, pid, before, sent, log);
                    var after = pixels.StableFrame(window, pid);
                    Shot("07-reverse");
                    if (after.AsSpan().SequenceEqual(before))
                        throw new InvalidOperationException("No retained displacement after reversing.");

                    Insert(1, "08-refresh", after);
                    Insert(2, "09-auto", after);
                    // Only now navigate away. This confirms the final revision.
                    // Use a separate Diag run for the two commit boundaries.
                    Desktop.Keys(window, pid, Keys.ControlKey, Keys.F);
                    Thread.Sleep(150);
                    foreach (int revision in new[] { 2, 1 })
                    {
                        var marker = $"R31-INSERT-{revision}-16";
                        Desktop.Keys(window, pid, Keys.ControlKey, Keys.A);
                        Desktop.Type(window, pid, marker.ToLowerInvariant());
                        CopyMatch(window, pid, marker);
                        log($"copied={marker}");
                    }
                    Desktop.Keys(window, pid, Keys.Escape);
                    Thread.Sleep(300);

                    // Typing a heading number into a non-searchable outline
                    // does not select it. Navigate to the last item explicitly.
                    Outline(true);
                    Desktop.Keys(window, pid, Keys.End);
                    Thread.Sleep(450);
                    Shot("10-browse");
                    Desktop.Keys(window, pid, Keys.Enter);
                    Thread.Sleep(850);
                    _ = pixels.StableFrame(window, pid);
                    Shot("11-last");
                    Outline(false);
                    Shot("12-unpinned");
                    Resize(580, "12a-narrow");
                    Resize(920, "12b-restored");
                    int entered = HeadingTop("11-last", 248);
                    int unpinned = HeadingTop("12-unpinned", 108);
                    int restored = HeadingTop("12b-restored", 108);
                    log($"lastHeadingY={entered} unpinnedY={unpinned} restoredY={restored}");
                    Desktop.Keys(window, pid, Keys.ControlKey, Keys.Home);
                    Thread.Sleep(800);
                    Shot("13-home");
                    Desktop.Wheel(window, pid, -120);
                    Thread.Sleep(750);
                    Shot("14-down");
                    aligned = entered is >= 76 and <= 91 && Math.Abs(entered - unpinned) <= 1 && Math.Abs(entered - restored) <= 1;
                }
                if (pinned) Outline(true);
                Complete();
                if (!aligned) throw new InvalidDataException("The last chapter moved after closing the outline or reflow.");
            }
            catch
            {
                log($"stopped pid={pid} stillRunning={!reader.HasExited}");
                if (mode == "depth-md")
                    FailedMeasurement(window, reader, file, expected: expected);
                else if (Desktop.GetForegroundWindow() == window && Desktop.Owned(window, pid)) Shot("failure");
                throw;
            }

            void Complete()
            {
                Desktop.Check(window, pid);
                if (!Desktop.Titled(window, Path.GetFileName(file)) || Desktop.Area(window).Size != pixels.Window ||
                    Desktop.GetDpiForWindow(window) != pixels.Dpi ||
                    !Screen.FromHandle(window).WorkingArea.Contains(Desktop.Area(window)))
                    throw new InvalidOperationException("Reader changed before closing.");
                Desktop.Close(window, reader);
                Verify(file, expected);
                Verify(picture, trail);
                File.Delete(file);
                File.Delete(picture);
                log("readerExit=0 inspect the same visible character and neighbours in every frame");
            }

            bool OutlineVisible()
            {
                Desktop.Check(window, pid);
                var box = Desktop.Area(window);
                if (box.Size != pixels.Window || !Screen.FromHandle(window).WorkingArea.Contains(box))
                    throw new InvalidOperationException("Reader must be fully visible at its original size.");
                using var strip = new Bitmap(24, 1);
                using (var g = Graphics.FromImage(strip))
                    g.CopyFromScreen(box.Left + 17, box.Top + 14, 0, 0, strip.Size);
                Desktop.Check(window, pid);
                var color = strip.GetPixel(0, 0);
                if (Enumerable.Range(1, 23).Any(x => strip.GetPixel(x, 0) != color))
                    throw new InvalidOperationException("Ambiguous outline state.");
                return (color.ToArgb() & 0xffffff) switch
                {
                    0xDFEDFA => true,
                    0xFFFFFF => false,
                    _ => throw new InvalidOperationException("Expected the standard light theme.")
                };
            }

            void Outline(bool open)
            {
                Desktop.Keys(window, pid, Keys.ControlKey, Keys.B);
                Thread.Sleep(750);
                if (OutlineVisible() != open)
                    throw new InvalidOperationException("The outline did not reach its expected state.");
                _ = pixels.StableFrame(window, pid);
            }

            void Resize(int width, string name)
            {
                Desktop.Resize(window, pid, width);
                Thread.Sleep(800);
                using var changed = new ReaderPixels(window);
                if (changed.Window.Width != width)
                    throw new InvalidOperationException("The requested width did not take effect.");
                _ = changed.StableFrame(window, pid);
                Shot(name);
            }

            void Insert(int revision, string name, int[] before)
            {
                Desktop.Check(window, pid);
                Verify(file, expected);
                expected = Timings.Prepend(expected, revision);
                var temp = Path.Combine(root, $"replace-{revision}.tmp");
                using (var stream = new FileStream(temp, FileMode.CreateNew)) stream.Write(expected);
                File.Replace(temp, file, null);
                var time = Stopwatch.StartNew();
                if (revision == 1) Desktop.Keys(window, pid, Keys.F5);
                Thread.Sleep(450);
                Shot(name + "-early");
                Thread.Sleep(1950);
                var body = pixels.StableFrame(window, pid);
                Shot(name);
                log($"revision={revision} ms={time.Elapsed.TotalMilliseconds:F1} sha256={Convert.ToHexString(SHA256.HashData(expected))} " +
                    $"sameInterior={before.AsSpan().SequenceEqual(body)}");
            }

            // At 17/704 and 96 DPI the heading occupies about 22 rows
            // with 700 dark pixels. Body lines have fewer than 19 rows.
            int HeadingTop(string name, int x)
            {
                using var frame = new Bitmap(Path.Combine(root, name + ".png"));
                int start = 0, ink = 0;
                for (int y = 60; y < 160; ++y)
                {
                    int row = 0;
                    for (int dx = 0; dx < 100; ++dx)
                        if (frame.GetPixel(x + dx, y).R < 156) row++;
                    if (row != 0)
                    {
                        if (ink == 0) start = y;
                        ink += row;
                    }
                    else if (ink >= 550 && y - start >= 19) return start;
                    else ink = 0;
                }
                return -1;
            }

            void Shot(string name)
            {
                ReaderPixels.Save(window, pid, Path.Combine(root, name + ".png"));
                if (mode == "depth-md" && name is "01-deep" or "02-narrow" or "03-back" or "05-before"
                    or "07-reverse" or "08-refresh" or "09-auto" or "11-last" or "13-home")
                    ObserveReader(pid, name, true);
            }
        }

        private static void Verify(string file, byte[] expected)
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 ||
                !File.ReadAllBytes(file).AsSpan().SequenceEqual(expected))
                throw new InvalidDataException("The generated copy changed unexpectedly.");
        }
    }
}
