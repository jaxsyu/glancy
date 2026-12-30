using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // Only after comparing both upgraded documents on an otherwise
        // disposable desktop. Never edit history files or shell destinations.
        internal void ShellHistory(string plan)
        {
            const string remember = "记住阅读位置";
            var sample = $"GLANCY-HARBOR-{Directory.GetParent(root)!.Name}.md";
            var report = Path.Combine(Path.GetDirectoryName(plan)!, "资料", "报告.pdf");
            var pdf = Verified(report, 152641, "C38B297B678FE70D45D09AEAAC5D846904EE41D0813109B8EAB04ACC29CE6D65");
            var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Glancy", "Glancy.exe");
            if (!string.Equals(exe, installed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Expected upgraded installation.");
            var file = Path.Combine(root, sample);
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            var taskList = Desktop.TaskListBeforeOpen();
            using var reader = Start(file, out _);
            int pid = reader.Id;
            log($"reader={pid} sample={sample}");
            var window = WaitForWindow(reader, file, 0, out _);
            var main = new WatchedWindow(window, pid, sample, new(920, 710));
            WatchedWindow? panel = null;
            bool closing = false;
            try
            {
                Thread.Sleep(1450);
                Guard();
                OpenList();
                var initial = History();
                if (!initial.Contains(plan) || !initial.Contains(report) || !initial.Contains(file) ||
                    initial.Count(p => Path.GetFileName(p) == sample) != 1)
                    throw new InvalidOperationException("Expected the upgrade pair and one new document.");
                main.Save(root, "01-local");
                main.Key(Keys.Escape);
                CheckPrivacy(initial.Count, "02-private");
                Back();
                Guard();
                Desktop.JumpList(main, pid, root, "03-taskbar", sample, taskList, true, log);
                OpenList();
                if (!History().SetEquals(initial)) throw new InvalidOperationException("History changed.");
                main.Click("从最近文档移除 " + sample);
                initial.Remove(file);
                if (!History().SetEquals(initial)) throw new InvalidOperationException("Single remove failed.");
                main.Save(root, "04-single");
                main.Key(Keys.Escape);
                Guard();
                Desktop.JumpList(main, pid, root, "05-taskbar", sample, taskList, false, log);
                OpenList();
                if (!History().SetEquals(initial)) throw new InvalidOperationException("History changed after removal.");
                main.Click("清空");
                main.RequireFocus("取消");
                main.Save(root, "06-confirm");
                main.Key(Keys.Tab);
                main.RequireFocus("清除记录");
                NoOtherReaders(reader);
                main.Key(Keys.Enter);
                Thread.Sleep(920);
                main.Save(root, "07-cleared");
                if (main.Children(ControlType.Button).Any(item => Path.IsPathFullyQualified(item.Current.Name)))
                    throw new InvalidOperationException("Local menu still contains destinations.");
                main.Key(Keys.Escape);
                Guard();
                Desktop.JumpList(main, pid, root, "08-taskbar", sample, taskList, false, log, empty: true);
                CheckPrivacy(0, "09-private");
                panel!.Click(remember, ControlType.CheckBox);
                panel.RequireFocus("取消");
                panel.Key(Keys.Tab);
                panel.RequireFocus("关闭并清除");
                NoOtherReaders(reader);
                panel.Key(Keys.Enter);
                panel.RequireToggle(remember, false);
                panel.RequireText("暂无保存的阅读位置");
                panel.RequireText("暂无最近文档");
                panel.RequireToggle("记录最近打开的文档", true);
                panel.Save(root, "10-ready");
                Back();
                Guard();
                closing = true;
                Desktop.Close(window, reader);
                Verify(file, input);
                Verify(plan, input);
                Verify(report, pdf);
                log("removedOne=True cleared=True resumeOff=True remoteOff=True readerExit=0 unchanged=True");
            }
            catch
            {
                if (!closing && !reader.HasExited && string.Equals(reader.MainModule?.FileName, exe,
                    StringComparison.OrdinalIgnoreCase))
                {
                    if (panel != null && Desktop.GetForegroundWindow() == panel.Handle)
                    {
                        panel.Save(root, "failure-settings");
                        Back();
                    }
                    // Never capture an unverified menu or the shell desktop.
                    if (Desktop.Candidate(pid, 0, sample) == window)
                    {
                        Guard();
                        Desktop.Close(window, reader);
                    }
                }
                throw;
            }

            void Guard()
            {
                NoOtherReaders(reader);
                Verify(file, input);
                main.Check();
            }

            void OpenList()
            {
                Guard();
                main.Click("更多");
                main.Click("打开文件…");
            }

            HashSet<string> History()
            {
                var buttons = main.Children(ControlType.Button).Select(b => b.Current.Name).ToArray();
                var paths = buttons.Where(Path.IsPathFullyQualified).ToArray();
                var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (paths.Length is < 2 or > 10 || paths.Length != set.Count ||
                    paths.Length != buttons.Count(s => s.StartsWith("从最近文档移除 ", StringComparison.Ordinal)) ||
                    paths.Any(p => p != plan && p != report && (!Timings.BenchCopy(p, root, installed: true) ||
                        !File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "trial.txt")))))
                    throw new InvalidOperationException("Expected synthetic history only.");
                log($"localCount={paths.Length}");
                return set;
            }

            void CheckPrivacy(int count, string shot)
            {
                main.Key(Keys.ControlKey, Keys.Oemcomma);
                panel = new(WaitForWindow(reader, "设置", window, out _), pid, "设置", new(612, 532));
                panel.Key(Keys.Right);
                panel.Key(Keys.Right);
                panel.RequireFocus("设置 隐私");
                panel.RequireToggle("记录最近打开的文档", true);
                panel.RequireToggle("自动加载远程图片", false);
                panel.RequireToggle(remember, true);
                panel.RequireText("已保存 2 份文档的阅读位置");
                panel.RequireText(count == 0 ? "暂无最近文档" : $"已记录 {count} 份文档");
                panel.Save(root, shot);
                log($"positions=2 recent={count}");
            }

            void Back()
            {
                main.ReturnFrom(panel!, log);
                panel = null;
            }
        }
    }
}
