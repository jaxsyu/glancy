using System.Diagnostics;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void Views(bool full)
        {
            NoOtherReaders();
            using (var empty = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })
                ?? throw new InvalidOperationException("Cannot open the reader."))
            {
                log($"emptyPid={empty.Id}");
                var start = WaitForWindow(empty, "Glancy", 0, out _);
                Thread.Sleep(750);
                Desktop.Check(start, empty.Id, "Glancy", new Size(510, 368));
                ReaderPixels.Save(start, empty.Id, Path.Combine(root, "01-empty.png"));
                Desktop.Close(start, empty);
                log("emptyExit=0");
            }

            var file = Path.Combine(root, "方案.md");
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            using var reader = Start(file, out _);
            int pid = reader.Id;
            log($"reader={Path.GetFileName(exe)} pid={pid}");
            var window = WaitForWindow(reader, file, 0, out _);
            var size = new Size(920, 710);
            var settings = new Size(612, 532);
            Thread.Sleep(1100);
            Guard();
            using var pixels = new ReaderPixels(window);
            pixels.PointAtDocument(window, pid);
            _ = pixels.StableFrame(window, pid);
            log($"paper={size} dpi={pixels.Dpi}");
            Shot("02-light-920");
            Click(671, 26);
            Shot("04-aa");
            Click(623, 124);
            Key(Keys.Escape);
            Resize(580);
            Shot("03-dark-580");
            Resize(920);
            Click(671, 26);
            Click(483, 125);
            Key(Keys.Escape);
            Click(745, 26);
            Shot("05-more");
            Key(Keys.Escape);
            Key(Keys.ControlKey, Keys.Oemcomma);
            var panel = WaitForWindow(reader, "Glancy", window, out _);
            Panel("06-general");
            Tab("07-reading");
            Tab("08-privacy");
            Tab("09-about");
            if (full)
            {
                PanelGuard();
                Desktop.Press(panel, pid, settings, new Point(267, 33));
                Thread.Sleep(400);
                PanelGuard();
                Desktop.Press(panel, pid, settings, new Point(306, 340), () =>
                {
                    PanelGuard();
                    if (!Desktop.Titled(window, Path.GetFileName(file)) ||
                        Desktop.Area(window).Size != size || !Screen.FromHandle(window).WorkingArea.Contains(Desktop.Area(window)))
                        throw new InvalidOperationException("Missing preview target.");
                    ReaderPixels.Save(panel, pid, Path.Combine(root, "10-preview.png"), window);
                });
                Panel("11-released");
            }
            PanelGuard();
            Desktop.Keys(panel, pid, Keys.Escape);
            Thread.Sleep(550);
            Guard();
            bool copied = true;
            if (full)
            {
                Click(86, 26);
                Shot("12-path");
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.B);
                Shot("13-outline");
                Key(Keys.ControlKey, Keys.B);
                Key(Keys.ControlKey, Keys.Home);
                Shot("14-before");
                Desktop.Select(window, pid, new Point(279, 154), new Point(336, 154), 0,
                    new Point(431, 154), Guard, _ => { });
                Shot("15-selected");
                Click(671, 26);
                Click(552, 125);
                Shot("16-adjusted");
                Guard();
                var sequence = GetClipboardSequenceNumber();
                Key(Keys.ControlKey, Keys.C);
                var fresh = GetClipboardSequenceNumber() != sequence;
                Guard();
                copied = fresh && Clipboard.GetText() == "借阅台前排着七个人";
                log($"copy=first changed={fresh} exact={copied}");
                Guard();
                bool warm = Paper(0xFCF7EC), original = false;
                Desktop.Press(window, pid, size, new Point(685, 416), () =>
                {
                    original = Paper(0xFFFFFF);
                    Shot("17-original");
                });
                var release = Stopwatch.StartNew();
                while (!Paper(0xFCF7EC) && release.ElapsedMilliseconds < 1350) Thread.Sleep(20);
                Thread.Sleep(180);
                var restored = Paper(0xFCF7EC);
                Shot("18-restored");
                log($"warm={warm} heldLight={original} restored={restored} afterMs={release.ElapsedMilliseconds}");
                copied &= warm && original && restored;
                Key(Keys.Escape);
                Shot("19-warm");
                Key(Keys.PageDown);
                Shot("20-page-down");
                Key(Keys.ControlKey, Keys.Home);
                Click(671, 26);
                Click(481, 125);
                Key(Keys.Escape);
                Shot("21-finish");
                Key(Keys.Escape);
                Click(671, 26);
                Click(691, 125);
                Shot("22-system");
                Click(552, 125);
                Key(Keys.Escape);
                pixels.PointAtDocument(window, pid);
                Shot("23-warm");
                Click(671, 26);
                Click(481, 125);
                Key(Keys.Escape);
                pixels.PointAtDocument(window, pid);
                Resize(360);
                Shot("24-minimum");
                Resize(920);
                Search("维护成本");
                Shot("25-cost");
                Key(Keys.End);
                Key(Keys.Left);
                Key(Keys.ShiftKey, Keys.Left);
                Copy("query", "成");

                Click(86, 26);
                Shot("26-path");
                Copy("keyPath", file);
                Click(112, 79);
                Key(Keys.ControlKey, Keys.A);
                Copy("selectedName", Path.GetFileName(file));
                Key(Keys.Right);
                Copy("unselectedName", file);
                Click(116, 125);
                Key(Keys.ControlKey, Keys.A);
                Copy("selectedFolder", Path.GetDirectoryName(file)!);
                Key(Keys.Right);
                Copy("name", Path.GetFileName(file), 79);
                Copy("path", file, 125);
                Shot("27-checks");
                Key(Keys.Escape);
                Copy("afterPath", "成");
                Shot("28-after-path");
                Click(671, 26);
                Shot("29-preferences");
                Key(Keys.Escape);
                Copy("afterAppearance", "成");
                Shot("30-after-preferences");
                Key(Keys.ControlKey, Keys.Oemcomma);
                panel = WaitForWindow(reader, "Glancy", window, out _);
                Panel("31-settings");
                PanelGuard();
                Desktop.Keys(panel, pid, Keys.Escape);
                Thread.Sleep(600);
                Copy("afterSettings", "成");
                Shot("32-after-settings");

                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.Home);
                Search("断开桌面电源");
                Copy("lastColumn", "断开桌面电源");
                Shot("33-wide-hit");
                Resize(460);
                Shot("34-table");
                Resize(360);
                Shot("35-last-column");
                Resize(920);
                Shot("36-return");
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.Home);
                Shot("37-home");
            }
            Guard();
            Desktop.Close(window, reader);
            Verify(file, input);
            File.Delete(file);
            log("readerExit=0 sampleUnchanged=True");
            if (!copied) throw new InvalidDataException("Check the clipboard and theme preview results.");
            FailedOpen();

            void FailedOpen()
            {
                // The open surface starts collapsed on a direct launch.
                // Its first visible frame must still contain the brand mark.
                var broken = Path.Combine(root, "invalid-utf8.md");
                byte[] bytes = [0xc3, 0x28];
                using (var writer = new FileStream(broken, FileMode.CreateNew)) writer.Write(bytes);
                using var rejected = Start(broken, out _);
                int id = rejected.Id;
                log($"invalidPid={id}");
                var handle = WaitForWindow(rejected, "Glancy", 0, out _);
                var page = new WatchedWindow(handle, id, "Glancy", new(920, 710));
                Thread.Sleep(1100);
                page.Save(root, "38-bad-encoding");
                try
                {
                    page.RequireText("无法按 UTF-8 读取这份文件。");
                    page.Named("打开文件", System.Windows.Automation.ControlType.Button);
                }
                finally
                {
                    Verify(broken, bytes);
                    page.Check();
                    Desktop.Close(handle, rejected);
                }
                Verify(broken, bytes);
                File.Delete(broken);
                log("invalidEncodingRejected=True rejectedExit=0 sampleUnchanged=True");
            }

            void Search(string query)
            {
                Key(Keys.ControlKey, Keys.F);
                Key(Keys.ControlKey, Keys.A);
                Guard();
                Desktop.Type(window, pid, query);
                Thread.Sleep(850);
                Guard();
            }

            void Copy(string step, string expected, int? buttonY = null)
            {
                Guard();
                var before = GetClipboardSequenceNumber();
                if (buttonY is { } y) Click(366, y);
                else Key(Keys.ControlKey, Keys.C);
                Guard();
                bool changed = GetClipboardSequenceNumber() != before;
                bool exact = changed && Clipboard.GetText() == expected;
                log($"copy={step} changed={changed} exact={exact}");
                copied &= exact;
            }

            bool Paper(int rgb)
            {
                Guard();
                var same = ReaderPixels.Paper(window, pid, rgb);
                Guard();
                return same;
            }

            void Guard() => Desktop.Check(window, pid, Path.GetFileName(file), size);

            void PanelGuard() => Desktop.Check(panel, pid, "Glancy", settings);

            void Panel(string name)
            {
                Thread.Sleep(450);
                PanelGuard();
                ReaderPixels.Save(panel, pid, Path.Combine(root, name + ".png"));
            }

            void Tab(string name)
            {
                PanelGuard();
                Desktop.Keys(panel, pid, Keys.Right);
                Panel(name);
            }

            void Shot(string name)
            {
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, name + ".png"));
            }

            void Click(int x, int y)
            {
                Guard();
                Desktop.Press(window, pid, size, new Point(x, y));
                Thread.Sleep(360);
                Guard();
            }

            void Key(params Keys[] keys)
            {
                Guard();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(430);
            }

            void Resize(int width)
            {
                Guard();
                Desktop.Resize(window, pid, width);
                size = new Size(width, 710);
                Thread.Sleep(700);
            }
        }
    }
}
