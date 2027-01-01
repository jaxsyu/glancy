using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        private const string LayoutReset = "恢复默认排版";
        private const string LayoutWidth = "正文最大宽度";

        // One isolated account with default typography. Exercise focus changes
        // via actual keyboard events. UI Automation observes, never sets values.
        private void CheckLayoutSettings(WatchedWindow panel, int pid)
        {
            const string size = "默认字号";
            panel.Key(Keys.Right);
            panel.RequireFocus("设置 阅读");
            ReadNumber(panel, size, "17");
            ReadNumber(panel, LayoutWidth, "704");
            ResetAvailable(panel, true); // Only this reader's temporary zoom.
            panel.Save(root, "01-zoom");
            TypeNumber(panel, pid, size, "１８");
            panel.Key(Keys.Tab);
            panel.Save(root, "02-tab");
            ReadNumber(panel, size, "18");
            panel.RequireFocusElsewhere(size);
            TypeNumber(panel, pid, LayoutWidth, "６３０");
            panel.Key(Keys.Enter);
            ReadNumber(panel, LayoutWidth, "630");
            panel.RequireFocus(LayoutWidth);
            panel.Key(Keys.Up);
            ReadNumber(panel, LayoutWidth, "631");
            panel.Key(Keys.Down);
            ReadNumber(panel, LayoutWidth, "630");
            TypeNumber(panel, pid, LayoutWidth, "901");
            panel.Key(Keys.Enter);
            panel.RequireText("正文最大宽度请输入 420–900 的整数。");
            panel.Save(root, "03-invalid");
            panel.Key(Keys.Escape);
            ReadNumber(panel, LayoutWidth, "630");
            TypeNumber(panel, pid, LayoutWidth, "700");
            panel.Key(Keys.Escape);
            ReadNumber(panel, LayoutWidth, "630");
            TypeNumber(panel, pid, size, "11");
            panel.Click(LayoutWidth, ControlType.Edit);
            ReadNumber(panel, size, "18");
            panel.Save(root, "04-retained");
            log("layout tab=18 enter=630 up=631 down=630 invalidEnter=901 cancelled=700 invalidBlur=11");
            panel.Click(LayoutReset);
            ReadNumber(panel, size, "17");
            ReadNumber(panel, LayoutWidth, "704");
            ResetAvailable(panel, false);
            panel.Save(root, "05-defaults");
        }

        private void CheckReadingSize(WatchedWindow main, int pid)
        {
            main.Key(Keys.ControlKey, Keys.Oemplus);
            main.Click("阅读偏好");
            main.RequireText("当前行宽 704 · 约 37 字");
            TypeNumber(main, pid, "字号", "１８");
            main.Key(Keys.Tab);
            ReadNumber(main, "字号", "18");
            main.RequireText("当前行宽 704 · 约 39 字");
            main.Save(root, "06-size");
            TypeNumber(main, pid, LayoutWidth, "６３０");
            main.Click("字号", ControlType.Edit);
            ReadNumber(main, LayoutWidth, "630");
            main.RequireText("当前行宽 630 · 约 35 字");
            main.Save(root, "07-width");
            main.Click(LayoutReset);
            ReadNumber(main, "字号", "17");
            ReadNumber(main, LayoutWidth, "704");
            main.RequireText("当前行宽 704 · 约 41 字");
            main.Save(root, "08-reset");
            main.Key(Keys.Escape);
            log("layout aaChars=37,39,35,41 temporaryZoomReset=True restored=17,704");
        }

        // Open the second copy through normal interprocess delivery. Changing
        // the shared font size must not discard the first reader's local scale.
        internal void LayoutPair()
        {
            var first = Path.Combine(root, "原窗.md");
            var other = Path.Combine(root, "副窗.md");
            using (var writer = new FileStream(first, FileMode.CreateNew)) writer.Write(input);
            using (var writer = new FileStream(other, FileMode.CreateNew)) writer.Write(input);
            using var reader = Start(first, out _);
            int pid = reader.Id;
            var anchor = WaitForWindow(reader, first, 0, out _);
            var size = new Size(920, 710);
            var main = new WatchedWindow(anchor, pid, Path.GetFileName(first), size);
            nint second = 0;
            bool closing = false;
            log($"layoutPair pid={pid}");
            try
            {
                Thread.Sleep(920);
                main.Key(Keys.ControlKey, Keys.Oemplus);
                Observe(main, "17", 37, "01-first-zoom");
                main.Key(Keys.Escape);
                Verify(other, input);
                main.Check();
                using var sender = Start(other, out _, reader, anchor);
                second = WaitForWindow(reader, other, anchor, out _);
                var target = new WatchedWindow(second, pid, Path.GetFileName(other), size);
                if (!sender.WaitForExit(5000) || sender.ExitCode != 0)
                    throw new InvalidDataException("Second delivery did not finish normally.");
                Thread.Sleep(800);
                Observe(target, "17", 41, "02-second-default");
                target.Key(Keys.Escape);
                target.Key(Keys.ControlKey, Keys.OemMinus);
                Observe(target, "17", 46, "03-second-zoom");
                target.Click("增大字号");
                CheckSize(target, "18", 39, "04-second-changed");
                target.Key(Keys.Escape);
                Verify(first, input);
                Verify(other, input);
                target.Check();
                closing = true;
                Desktop.Close(second, reader, anchor);
                second = 0;
                closing = false;
                Thread.Sleep(450);
                Observe(main, "18", 35, "05-first-still-zoomed");
                main.Click(LayoutReset);
                CheckSize(main, "17", 41, "06-first-default");
                main.Key(Keys.Escape);
                Verify(first, input);
                Verify(other, input);
                main.Check();
                closing = true;
                Desktop.Close(anchor, reader);
                log("firstChars=37,35,41 secondChars=41,46,39 sharedSize=17,18,17 exit=0");
            }
            catch
            {
                if (second != 0) FailedMeasurement(second, reader, other, anchor, input, (first, input), alreadyClosing: closing);
                else FailedMeasurement(anchor, reader, first, alreadyClosing: closing);
                throw;
            }
            RemoveCopy(other);
            RemoveCopy(first);

            void Observe(WatchedWindow view, string font, int count, string name)
            {
                view.Click("阅读偏好");
                CheckSize(view, font, count, name);
            }

            void CheckSize(WatchedWindow view, string font, int count, string name)
            {
                view.Save(root, name);
                ReadNumber(view, "字号", font);
                ReadNumber(view, LayoutWidth, "704");
                view.RequireText($"当前行宽 704 · 约 {count} 字");
            }
        }

        private static void ResetAvailable(WatchedWindow view, bool enabled)
        {
            if (view.Named(LayoutReset, ControlType.Button).Current.IsEnabled != enabled)
                throw new InvalidDataException($"Expected reset enabled={enabled}.");
        }

        private static void TypeNumber(WatchedWindow view, int pid, string label, string text)
        {
            view.Click(label, ControlType.Edit);
            view.RequireFocus(label);
            view.Key(Keys.ControlKey, Keys.A);
            view.RequireFocus(label);
            Desktop.Type(view.Handle, pid, text);
            Thread.Sleep(180);
            ReadNumber(view, label, text);
            view.RequireFocus(label);
        }

        private static void ReadNumber(WatchedWindow view, string label, string expected)
        {
            var edit = view.Named(label, ControlType.Edit);
            if (edit.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value ||
                value.Current.Value != expected)
                throw new InvalidDataException($"Expected {label} = {expected}.");
        }
    }
}
