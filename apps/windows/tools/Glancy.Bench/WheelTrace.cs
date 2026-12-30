using System.IO.Pipes;
using System.Text;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // Two different hit points. Never replace a missed first input with
        // the second result. Do not use diagnostic timing for a release row.
        internal void WheelTrace(bool full)
        {
            var file = Write(1);
            var pointer = Cursor.Position;
            using var reader = Start(file, out _);
            int pid = reader.Id;
            var window = WaitForWindow(reader, file, 0, out _);
            log($"diagnostic pid={pid}");
            bool moved;
            try
            {
                var box = Desktop.Area(window);
                Guard();
                using var pixels = new ReaderPixels(window);
                var center = new Point(box.Left + 460, box.Top + 355);
                // A preceding timing run leaves the pointer at the same
                // center. Setting even an unchanged position can post a move.
                bool stationary = pointer == center && Cursor.Position == center;
                if (!stationary) pixels.PointAtDocument(window, pid);
                log($"centerUnchangedAtOpen={stationary} positionedByTrace={!stationary}");
                Thread.Sleep(1400);
                using var pipe = new NamedPipeClientStream(".", "glancy-w31-" + pid,
                    PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.Connect(2500);
                using var replies = new StreamReader(pipe, Encoding.UTF8, false, 1024, true);
                var before = Frame("01-initial", center);
                var after = Roll("02-center", center, -120, before);
                moved = !before.AsSpan().SequenceEqual(after);
                if (full)
                {
                    var margin = new Point(box.Left + 54, center.Y);
                    Guard();
                    Cursor.Position = margin;
                    Thread.Sleep(250);
                    var next = Roll("03-margin", margin, -120, after);
                    var last = Roll("04-reverse", margin, 120, next);
                    moved &= !after.AsSpan().SequenceEqual(next) && last.AsSpan().SequenceEqual(after);
                }

                void Guard()
                {
                    Desktop.Check(window, pid);
                    if (!Desktop.Titled(window, Path.GetFileName(file)) || Desktop.Area(window) != box ||
                        box.Size != new Size(920, 710) || Desktop.GetDpiForWindow(window) != 96 ||
                        !Screen.FromHandle(window).WorkingArea.Contains(box) || SystemInformation.MouseWheelScrollLines != 3)
                        throw new InvalidOperationException("Unexpected diagnostic window, scale or scroll setting.");
                }

                int[] Roll(string label, Point point, int delta, int[] previous)
                {
                    Guard();
                    Desktop.Wheel(window, pid, delta, point);
                    Thread.Sleep(660);
                    var result = Frame(label, point);
                    log($"step={label} screenChanged={!previous.AsSpan().SequenceEqual(result)}");
                    return result;
                }

                int[] Frame(string label, Point point)
                {
                    Guard();
                    if (Cursor.Position != point) throw new InvalidOperationException("Pointer moved.");
                    var body = pixels.StableFrame(window, pid);
                    ReaderPixels.Save(window, pid, Path.Combine(root, label + ".png"));
                    using var limit = new CancellationTokenSource(1800);
                    pipe.WriteAsync("wheel\n"u8.ToArray(), limit.Token).AsTask().GetAwaiter().GetResult();
                    var reply = replies.ReadLineAsync(limit.Token).AsTask().GetAwaiter().GetResult();
                    Guard();
                    if (reply == null || !reply.StartsWith("ok native=", StringComparison.Ordinal) || reply.Length > 512)
                        throw new InvalidDataException("Invalid wheel observation.");
                    log($"step={label} x={point.X-box.X} y={point.Y-box.Y} {reply}");
                    return body;
                }
            }
            catch
            {
                FailedMeasurement(window, reader, file);
                throw;
            }
            Desktop.Close(window, reader);
            Verify(file, input);
            if (!moved) throw new InvalidOperationException("Wheel displacement or return mismatch.");
            RemoveCopy(file);
        }
    }
}
