using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void CompactHeader()
        {
            bool pdf = mode == "compact-pdf";
            const string page = "页码，共 44 页";
            string title = pdf ? "报告.pdf" : "北岸图书馆夜读计划 (Cafe\u0301) · 空间调整及费用预算复核意见 · 07 版.md";
            var file = Path.Combine(root, title);
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            using var reader = Start(file, out _);
            int pid = reader.Id;
            var window = WaitForWindow(reader, file, 0, out _);
            int width = 920;
            bool closing = false;
            try
            {
                Thread.Sleep(1150);
                log($"compact pid={pid} title={title} dpi=96");
                if (pdf)
                {
                    Go("42");
                    Main().Key(Keys.ControlKey, Keys.B);
                    Main().Save(root, "01-bookmarks");
                    Main().Key(Keys.ControlKey, Keys.B);
                }
                Capture("02-wide");
                int[] sizes = pdf ? [850, 685, 575, 430, 360] : [740, 555, 415, 360];
                foreach (var size in sizes)
                {
                    Resize(size);
                    Capture("width-" + size);
                }

                var compact = Main();
                compact.Click("更多");
                compact.Save(root, "03-more");
                string[] actions = pdf
                    ? ["文件位置", "用其他应用打开", "书签", "查找", "缩放", "跳转到页…"]
                    : ["用其他应用打开", "查找", "阅读偏好", "还原字号"];
                var top = Desktop.Area(window).Top;
                var items = compact.Children(ControlType.Button).Select(b => b.Current)
                    .Where(b => !b.IsOffscreen && b.BoundingRectangle.Top >= top + 47 &&
                        b.BoundingRectangle.Bottom <= top + 710 && !b.BoundingRectangle.IsEmpty && b.IsEnabled)
                    .Select(b => b.Name).ToHashSet();
                foreach (var label in actions)
                    if (!items.Contains(label)) throw new InvalidDataException("Missing menu command " + label);
                log("overflow=" + string.Join(",", actions));
                compact.Key(Keys.Escape);
                if (pdf)
                {
                    Go("41");
                    compact.Save(root, "04-jump");
                    Go("42");
                }
                else
                {
                    compact.Click(title + "，查看文件路径");
                    compact.Save(root, "04-path");
                    compact.Key(Keys.Escape);
                }
                Resize(920);
                Capture("05-restored");
                Verify(file, input);
                closing = true;
                Desktop.Close(window, reader);
            }
            catch
            {
                FailedMeasurement(window, reader, file, alreadyClosing: closing);
                throw;
            }
            Verify(file, input);
            File.Delete(file);
            log("exit=0 inspect title ellipsis, overflow commands and page field");

            WatchedWindow Main() => new(window, pid, title, new Size(width, 710));

            void Resize(int next)
            {
                Main().Check();
                Desktop.Resize(window, pid, width = next);
                Thread.Sleep(550);
                Main().Check();
            }

            void Capture(string phase)
            {
                var header = Main();
                header.Save(root, phase);
                var box = Desktop.Area(window);
                var names = header.Children(ControlType.Button).Select(b => b.Current)
                    .Where(b => !b.IsOffscreen && !b.BoundingRectangle.IsEmpty &&
                        b.BoundingRectangle.Top >= box.Top && b.BoundingRectangle.Bottom <= box.Top + 52 &&
                        b.BoundingRectangle.Width >= 4 && b.BoundingRectangle.Left >= box.Left &&
                        b.BoundingRectangle.Right <= box.Right)
                    .Select(b => b.Name.StartsWith("缩放 ", StringComparison.Ordinal) ? "缩放" : b.Name).ToHashSet();
                void Expect(string name, bool visible)
                {
                    if (names.Contains(name) != visible)
                        throw new InvalidDataException($"Header {width} {name} expected visible={visible}.");
                }
                Expect("更多", true);
                Expect("查找", width > (pdf ? 575 : 415));
                Expect("选择其他应用", width > (pdf ? 850 : 740));
                Expect(title + "，查看文件路径", !pdf || width > 575);
                Expect(pdf ? "书签" : "目录", !pdf || width > 430);
                Expect(pdf ? "缩放" : "阅读偏好", !pdf || width > 685);
                if (pdf) CheckPage("42");
                log($"phase={phase} width={width} controls=verified");
            }

            void Go(string number)
            {
                var header = Main();
                header.Key(Keys.ControlKey, Keys.G);
                header.RequireFocus(page);
                Desktop.Type(window, pid, number);
                Thread.Sleep(260);
                header.Key(Keys.Enter);
                Thread.Sleep(400);
                header.RequireFocusElsewhere(page);
                CheckPage(number);
            }

            void CheckPage(string expected)
            {
                var body = Main().Named($"PDF 正文，第 {expected} 页，共 44 页", ControlType.Document);
                if (body.Current.IsOffscreen || body.Current.BoundingRectangle.IsEmpty)
                    throw new InvalidDataException("The requested page is not in view.");
                var field = Main().Named(page, ControlType.Edit);
                var r = field.Current.BoundingRectangle;
                if (r.IsEmpty || field.Current.IsOffscreen || r.Width < 26 ||
                    field.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value ||
                    value.Current.Value != expected)
                    throw new InvalidDataException($"Expected visible page number {expected} at {width}.");
                log($"page={expected} width={width} inputWidth={r.Width}");
            }
        }
    }
}
