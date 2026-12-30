using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // These are screen coordinates for the verified W3.1 seed in the
        // standard 17/704 light layout. No calls into the reader's model.
        private bool SelectAndReadEnd(nint window, int pid, string name, ReaderPixels pixels, bool full)
        {
            const string mixed = "中文开始 Alpha e\u0301 🌿\nif (ok) {\n\treturn 42;\n}\n" +
                "项目\t状态\nNB-2049\t已读\n山间小路\nBeta 中文结束";
            using var trace = mode == "trace-md" ? new NamedPipeClientStream(".", "glancy-w31-" + pid,
                PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly) : null;
            trace?.Connect(2500);
            using var replies = trace == null ? null : new StreamReader(trace, Encoding.UTF8, false, 1024, true);
            var frame = Desktop.Area(window);
            Guard();
            var from = new Point(110, 407);
            var to = new Point(218, 319);
            bool passed = true;

            Drag("01-forward", from, new Point(205, 487), -5, to);
            CheckCopy("forward", mixed);
            if (!full) return passed;
            Key(Keys.Escape);
            Drag("02-reverse", to, new Point(165, 189), 5, from);
            CheckCopy("reverse", mixed);
            Key(Keys.Escape);
            Observe("reverse-escape");
            Key(Keys.ControlKey, Keys.Home);
            Thread.Sleep(550);
            Shot("03-reset");
            Drag("04-code", new Point(185, 516), new Point(201, 516), 0, new Point(258, 516));
            CheckCopy("code", "return 42");

            Key(Keys.ControlKey, Keys.A);
            Shot("05-all");
            CheckCopy("all", null);
            Shot("05-after-copy");
            Key(Keys.Escape);
            Shot("06-cleared");
            CheckCopy("empty", "");
            Observe("after-empty");
            Key(Keys.ControlKey, Keys.Home);
            Thread.Sleep(550);
            pixels.PointAtDocument(window, pid);
            int thumb = ReaderPixels.ThumbTop(window, pid);
            if (Math.Abs(thumb - 54) > 1)
                throw new InvalidOperationException("Return to the top before dragging.");
            Bottom("07-bottom", thumb);
            Key(Keys.PageUp);
            Thread.Sleep(500);
            Shot("08-page-up");
            thumb = ReaderPixels.ThumbTop(window, pid);
            Bottom("09-bottom", thumb);

            // Check saved frames only after the timed gestures. Exact clipboard
            // bytes alone cannot reveal a runaway scroll or a stale highlight.
            using var reference = new Bitmap(Path.Combine(root, "00-top.png"));
            CheckTop("03-reset", false);
            CheckTop("05-all", true);
            CheckTop("05-after-copy", true);
            CheckTop("06-cleared", false);
            return passed;

            void CheckTop(string step, bool selected)
            {
                using var image = new Bitmap(Path.Combine(root, step + ".png"));
                int ink = 0, aligned = 0, blue = 0;
                for (int y = 88; y < 125; ++y)
                for (int x = 104; x < 420; ++x)
                {
                    if (reference.GetPixel(x, y).R >= 100) continue;
                    ++ink;
                    if (image.GetPixel(x, y).R < 144) ++aligned;
                }
                for (int y = 396; y < 417; ++y)
                for (int x = 108; x < 174; ++x)
                {
                    var color = image.GetPixel(x, y);
                    if (color.R < 224 && color.B > 234 && color.B - color.R > 24) ++blue;
                }
                bool match = ink > 1500 && aligned >= .93 * ink && (selected ? blue > 500 : blue < 25);
                log($"frame={step} heading={aligned}/{ink} blue={blue} selected={selected} match={match}");
                passed &= match;
            }

            void Drag(string step, Point origin, Point through, int notches, Point end)
            {
                log($"drag={step} start={origin} through={through} wheel={notches} end={end}");
                Guard();
                Desktop.Select(window, pid, origin, through, notches, end, Guard, where => Shot(step + "-" + where));
                Shot(step + "-released");
            }

            void Key(params Keys[] keys)
            {
                Guard();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(185);
                Guard();
            }

            void CheckCopy(string step, string? expected)
            {
                Guard();
                const string sentinel = "Glancy.W31.empty";
                if (expected == "") Clipboard.SetText(sentinel);
                var previous = GetClipboardSequenceNumber();
                Key(Keys.ControlKey, Keys.C);
                var watch = Stopwatch.StartNew();
                while (GetClipboardSequenceNumber() == previous && watch.ElapsedMilliseconds < 1500)
                    Thread.Sleep(15);
                Guard();
                bool changed = GetClipboardSequenceNumber() != previous;
                if (!changed && expected != "")
                {
                    log($"copy={step} changed=False exact=False");
                    passed = false;
                    return;
                }
                var result = Clipboard.GetText().Replace("\r\n", "\n").Replace('\r', '\n');
                var bytes = Encoding.UTF8.GetBytes(result);
                var hash = Convert.ToHexString(SHA256.HashData(bytes));
                bool exact = expected switch
                {
                    "" => !changed && result == sentinel,
                    // Independently strip only the fixture's ATX/quote markers, code
                    // fences and table delimiters; substitute alt and join with LF.
                    null => changed && result.Length == 2517191 && bytes.Length == 5198353 &&
                        hash == "9C6020647117DF0D981CCC4BBE2399A5AF752F871CE7160975C1D688F5C2C642",
                    _ => changed && result == expected
                };
                log($"copy={step} changed={changed} exact={exact} units={result.Length} bytes={bytes.Length} sha256={hash}");
                passed &= exact;
            }

            void Bottom(string name, int top)
            {
                Guard();
                Desktop.DragToEnd(window, pid, top);
                var started = Stopwatch.GetTimestamp();
                Thread.Sleep(120);
                double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Shot(name + "-release");
                pixels.PointAtDocument(window, pid);
                var left = TimeSpan.FromMilliseconds(1500) - Stopwatch.GetElapsedTime(started);
                if (left > TimeSpan.Zero) Thread.Sleep(left);
                double settled = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Shot(name + "-settled");
                int bottom = ReaderPixels.ThumbTop(window, pid);
                log($"check={name} from={top} to={bottom} releaseMs={elapsed:F2} settledMs={settled:F2}");
                passed &= Math.Abs(bottom - 697) <= 1;
            }

            void Guard()
            {
                Desktop.Check(window, pid);
                if (!Desktop.Titled(window, name) || frame.Size != pixels.Window || frame != Desktop.Area(window) ||
                    Desktop.GetDpiForWindow(window) != pixels.Dpi ||
                    !Screen.FromHandle(window).WorkingArea.Contains(frame))
                    throw new InvalidOperationException("The target document or desktop geometry changed.");
            }

            void Shot(string step)
            {
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, step + ".png"));
                Observe(step);
            }

            void Observe(string step)
            {
                if (trace == null || replies == null) return;
                Guard();
                using var limit = new CancellationTokenSource(1800);
                trace.WriteAsync("selection\n"u8.ToArray(), limit.Token).AsTask().GetAwaiter().GetResult();
                var state = replies.ReadLineAsync(limit.Token).AsTask().GetAwaiter().GetResult();
                Guard();
                if (state == null || !state.StartsWith("ok t=", StringComparison.Ordinal) || state.Length > 480)
                    throw new InvalidDataException("Invalid selection trace.");
                log($"diag={step} {state}");
            }
        }
    }
}
