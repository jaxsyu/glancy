using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void RevisionSequence(bool full)
        {
            bool matches = mode == "matches-md";
            var file = Path.Combine(root, matches ? "方案.md" : "海岸记录.md");
            byte[] current = input;
            using (var stream = new FileStream(file, FileMode.CreateNew)) stream.Write(input);
            using var reader = Start(file, out _);
            int pid = reader.Id, width = 920;
            log($"revision pid={pid} sample={Path.GetFileName(file)}");
            var window = WaitForWindow(reader, file, 0, out _);
            try
            {
                Thread.Sleep(900);
                Guard();
                if (mode == "marks-md") InspectMarks();
                else if (matches) EditPlan();
                else EditChapters();
                Guard();
            }
            catch
            {
                FailedMeasurement(window, reader, file, expected: current);
                throw;
            }
            Desktop.Close(window, reader);
            Verify(file, current);
            File.Delete(file);
            log("exit=0 inspect match count, preserved lines, fallback messages and focus");

            void Guard() => Desktop.Check(window, pid, Path.GetFileName(file), new Size(width, 710));

            void Key(params Keys[] keys)
            {
                Guard();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(260);
                Guard();
            }

            void Find(string term)
            {
                Key(Keys.ControlKey, Keys.F);
                Key(Keys.ControlKey, Keys.A);
                Desktop.Type(window, pid, term.ToLowerInvariant());
                Thread.Sleep(720);
                Guard();
            }

            void Shot(string label)
            {
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, label + ".png"));
                Verify(file, current);
                log($"phase={label} bytes={current.Length} sha256={Convert.ToHexString(SHA256.HashData(current))}");
            }

            void Replace(byte[] next, bool sameStamp = false)
            {
                Guard();
                Verify(file, current);
                var originalTime = File.GetLastWriteTimeUtc(file);
                var staging = file + ".next";
                using (var writer = new FileStream(staging, FileMode.CreateNew)) writer.Write(next);
                if (sameStamp) File.SetLastWriteTimeUtc(staging, originalTime);
                File.Replace(staging, file, null);
                current = next;
                if (sameStamp && File.GetLastWriteTimeUtc(file) != originalTime)
                    throw new InvalidDataException("Expected identical write timestamps.");
                log($"modified={File.GetLastWriteTimeUtc(file).Ticks} preserveTime={sameStamp}");
                Thread.Sleep(1200);
            }

            void InspectMarks()
            {
                using var pixels = new ReaderPixels(window, finder: true);
                pixels.PointAtDocument(window, pid);
                var baseline = pixels.StableFrame(window, pid);
                Shot("01-before");
                const string term = "作废报价";
                Find(term);
                Shot("02-revoked");
                CopyMatch(window, pid, term);
                Key(Keys.F3);
                Shot("03-active");
                if (full)
                {
                    Desktop.Select(window, pid, new Point(109, 154), new Point(194, 154), 0,
                        new Point(259, 154), Guard, _ => { });
                    Thread.Sleep(280);
                    Shot("04-covered");
                    uint clipboard = GetClipboardSequenceNumber();
                    Key(Keys.ControlKey, Keys.C);
                    bool copied = clipboard != GetClipboardSequenceNumber() && Clipboard.GetText() == term + " " + term;
                    log($"selectedBoth={copied}");
                    if (!copied) throw new InvalidDataException("Selection did not override the current match.");
                    Desktop.Press(window, pid, pixels.Window, new Point(108, 202));
                    Thread.Sleep(280);
                    Shot("05-cleared");
                }
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.Home);
                Find("甲");
                Shot("06-dense");
                pixels.PointAtDocument(window, pid);
                using var observer = new Observer(pid);
                observer.Follow(window);
                observer.Start();
                foreach (int wheel in new[] { -120, 120 })
                {
                    Guard();
                    var before = pixels.StableFrame(window, pid);
                    long start = Stopwatch.GetTimestamp();
                    Desktop.Wheel(window, pid, wheel, pixels.Center);
                    pixels.ObserveMovement(window, pid, before, start, log);
                    Shot(wheel < 0 ? "07-down" : "08-up");
                }
                observer.Stop();
                log($"maxMessageMs={observer.MaxResponse:F2} messages={observer.Heartbeats}");
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.Home);
                Shot("09-restored");
                pixels.RequireUnchanged(window, pid, baseline);
                log("bodyRestored=True");
            }

            void EditChapters()
            {
                const string term = "Tide-03-17";
                Find(term);
                CopyMatch(window, pid, term);
                Key(Keys.Escape);
                Thread.Sleep(450);
                Shot("01-third");
                Replace(Timings.Chapters(2));
                Shot("02-inserted");
                Replace(Timings.Chapters(3), sameStamp: true);
                Shot("03-same-time");
                if (!full) return;

                Guard();
                Verify(file, current);
                using (var empty = new FileStream(file, FileMode.Truncate, FileAccess.Write, FileShare.Read)) { }
                current = [];
                Thread.Sleep(215);
                Shot("04-transient-empty");
                Replace(Timings.Chapters(2));
                Shot("05-recovered");
                Guard();
                Verify(file, current);
                File.Delete(file);
                Thread.Sleep(1350);
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, "06-missing.png"));
                current = Timings.Chapters(3);
                using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(current);
                Thread.Sleep(1350);
                Shot("07-recreated");

                // Keep the finder closed to observe the actual reading anchor.
                Replace(Timings.Chapters(4));
                Shot("08-section");
                Replace(Timings.Chapters(5));
                Shot("09-progress");
            }

            void EditPlan()
            {
                const string term = "维护成本", last = "断开桌面电源";
                Find(term);
                Key(Keys.F3);
                Shot("01-second");
                CopyMatch(window, pid, term);
                var original = Encoding.UTF8.GetString(input);
                var added = original.Replace("## 开放时间", "新记录也提到了维护成本。\n\n## 开放时间");
                Replace(Encoding.UTF8.GetBytes(added));
                Shot("02-third");
                CopyMatch(window, pid, term);
                var changed = added.Replace("核对维护成本并填写", "核对服务费用并填写");
                Replace(Encoding.UTF8.GetBytes(changed));
                Shot("03-count-only");
                ExpectNoHitCopy(window, pid);
                Replace(Encoding.UTF8.GetBytes(changed.Replace(term, "服务费用")));
                Shot("04-none");
                ExpectNoHitCopy(window, pid);
                if (!full) return;
                Find(last);
                CopyMatch(window, pid, last);
                Shot("05-hit");
                Replace(input);
                Shot("06-unrelated");
                CopyMatch(window, pid, last);
                Desktop.Resize(window, pid, width = 360);
                Thread.Sleep(650);
                Shot("07-column");
                using var pixels = new ReaderPixels(window, finder: true);
                pixels.PointAtDocument(window, pid);
                Thread.Sleep(275);
                for (int i = 0; i < 12; ++i)
                {
                    Guard();
                    Desktop.Wheel(window, pid, -120, pixels.Center);
                    Thread.Sleep(52);
                }
                Thread.Sleep(300);
                Shot("08-away");
                var away = pixels.StableFrame(window, pid);
                var watch = Stopwatch.StartNew();
                double previous = 0, gap = 0;
                int frames = 0;
                do
                {
                    Thread.Sleep(10);
                    pixels.RequireUnchanged(window, pid, away);
                    var now = watch.Elapsed.TotalMilliseconds;
                    gap = Math.Max(gap, now - previous);
                    previous = now;
                    ++frames;
                } while (previous < 1600);
                log($"awayFrames={frames} observedMs={previous:F2} maxGapMs={gap:F2}");
                Shot("09-still-away");
                Key(Keys.Escape);
                Desktop.Resize(window, pid, width = 920);
                Thread.Sleep(450);
                Shot("10-wide");
            }
        }
    }
}
