using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void Arrivals(bool full)
        {
            string file = SlowImage.Prepare(root, input), name = Path.GetFileName(file);
            string digest = Convert.ToHexString(SHA256.HashData(input));
            Verify(file, input);
            Process? reader = null;
            nint window = 0;
            int pid = 0, width = 920;
            bool closing = false;
            long? blocked = null;
            try
            {
                if (mode == "arrivals-md")
                {
                    SlowImage.Hold(root, digest, log, Launch, DuringRead);
                    blocked = null;
                    Thread.Sleep(1200);
                    Shot("05-loaded");
                    Thread.Sleep(1500);
                    Shot("06-stable");
                    Resize(920);
                    Main().Key(Keys.ControlKey, Keys.Home);
                    Shot("07-map");
                }
                else
                {
                    Launch();
                    Ready();
                    TogglePanel("BERTH-40", "查看源码", "查看图表", "chart");
                    if (full) TogglePanel("BERTH-100", "潮汐表", "潮汐表", "fold");
                }
                SlowImage.Check(file, digest);
                Main().Check();
                closing = true;
                Desktop.Close(window, reader!);
                SlowImage.Check(file, digest);
                File.Delete(file);
                File.Delete(Path.Combine(root, "map.png"));
                log("exit=0 inspect complete frames for map and anchor drift");
            }
            catch
            {
                if (window != 0 && reader != null)
                    FailedMeasurement(window, reader, file, alreadyClosing: closing);
                throw;
            }
            finally { reader?.Dispose(); }

            WatchedWindow Main() => new(window, pid, name, new Size(width, 710));

            void Deadline()
            {
                if (blocked is { } start && Stopwatch.GetElapsedTime(start).TotalSeconds >= 5)
                    throw new TimeoutException("Actions did not finish within the five-second read.");
            }

            void Launch()
            {
                reader = Start(file, out _);
                pid = reader.Id;
                log($"arrival pid={pid} sample={name}");
            }

            void Ready()
            {
                window = WaitForWindow(reader!, file, 0, out _);
                Thread.Sleep(660);
                Main().Check();
            }

            void Shot(string phase)
            {
                Main().Save(root, phase);
                Verify(file, input);
                log($"phase={phase} width={width} utc={DateTime.UtcNow:O}");
            }

            void Resize(int size)
            {
                Main().Check();
                Deadline();
                Desktop.Resize(window, pid, width = size);
                Thread.Sleep(480);
                Main().Check();
            }

            void Find(string term)
            {
                var main = Main();
                Deadline();
                main.Key(Keys.ControlKey, Keys.F);
                main.RequireFocus("在文档中查找");
                string lower = term.ToLowerInvariant();
                Deadline();
                Desktop.Type(window, pid, lower);
                main.WaitForQuery(lower, 3000);
                main.WaitForText("1 / 1", 4000);
                CopyMatch(window, pid, term, beforeCopy: Deadline);
                log($"exactCopy={term}");
                main.Save(root, "hit-" + term);
                Deadline();
                main.Key(Keys.Escape);
            }

            void DuringRead(long start)
            {
                blocked = start;
                Ready();
                Shot("01-waiting");
                Find("COAST-511");
                Shot("02-found");
                Resize(580);
                Shot("03-narrow");
                if (full)
                {
                    var size = new Size(width, 710);
                    Deadline();
                    var point = Desktop.Hover(window, pid, size, new Point(18, 380)).Pointer;
                    Deadline();
                    Desktop.Wheel(window, pid, -40, point);
                    Thread.Sleep(320);
                }
                Shot("04-before");
                var elapsed = Stopwatch.GetElapsedTime(start);
                log($"beforeReleaseMs={elapsed.TotalMilliseconds:F2} scroll={full}");
                Deadline();
            }

            void TogglePanel(string term, string before, string after, string kind)
            {
                Find(term);
                int lines = SystemInformation.MouseWheelScrollLines;
                if (lines is < 1 or > 10) throw new InvalidOperationException("Check wheel settings.");
                var pointer = Desktop.Hover(window, pid, new Size(width, 710), new Point(18, 370)).Pointer;
                Desktop.Wheel(window, pid, 1200 / lines, pointer);
                Thread.Sleep(1400);
                var main = Main();
                var top = Control(before, "01");
                main.Click(before);
                var next = Control(after, "02");
                main.Click(after);
                var restored = Control(before, "03");
                if (Math.Max(Math.Abs(next - top), Math.Abs(restored - top)) > 1)
                    throw new InvalidDataException("Panel control moved by more than one DIP.");
                if (full && kind == "chart") ZoomLimits();

                void ZoomLimits()
                {
                    const string smaller = "缩小图表", larger = "放大图表", center = "回到 100% 并居中";
                    main.Click(center);
                    Inspect("100", true, true);
                    for (int i = 0; i < 3; ++i) main.Click(smaller);
                    Inspect("025", false, true);
                    main.Click(center);
                    Inspect("reset-small", true, true);
                    for (int i = 0; i < 7; ++i) main.Click(larger);
                    Inspect("400", true, false);
                    main.Click(center);
                    Inspect("reset-large", true, true);

                    void Inspect(string phase, bool canReduce, bool canEnlarge)
                    {
                        var y = Control(before, "zoom-" + phase);
                        if (Math.Abs(y - top) > 1 ||
                            main.Named(smaller, ControlType.Button).Current.IsEnabled != canReduce ||
                            main.Named(larger, ControlType.Button).Current.IsEnabled != canEnlarge)
                            throw new InvalidDataException("Unexpected diagram controls at " + phase);
                        log($"chartStep={phase} reduce={canReduce} enlarge={canEnlarge} inspect scale and center");
                    }
                }

                double Control(string label, string phase)
                {
                    Thread.Sleep(280);
                    var item = main.Named(label, ControlType.Button);
                    var box = item.Current.BoundingRectangle;
                    int y = Desktop.Area(window).Top;
                    if (box.IsEmpty || item.Current.IsOffscreen || box.Top - y < 52 || box.Bottom - y >= 710)
                        throw new InvalidOperationException("Panel control not fully in view.");
                    if (kind == "fold" && (item.GetCurrentPattern(ExpandCollapsePattern.Pattern) is not
                        ExpandCollapsePattern state || state.Current.ExpandCollapseState !=
                            (phase == "02" ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded)))
                        throw new InvalidDataException("Incorrect disclosure state.");
                    Shot(kind + "-" + phase);
                    log($"control={label} top={box.Top - y:F2} height={box.Height:F2}");
                    return box.Top - y;
                }
            }
        }
    }
}
