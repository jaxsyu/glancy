using System.Diagnostics;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // This mode is only for a disposable profile containing synthetic
        // Bench records. Verify the visible history before any list action.
        internal void Privacy(bool full)
        {
            const string recent = "记录最近打开的文档", positions = "记住阅读位置", remote = "自动加载远程图片";
            const string clear = "清除最近文档", confirm = "清除记录";
            var file = Write(91);
            using var reader = Start(file, out _);
            int pid = reader.Id;
            log($"privacy pid={pid} sample={Path.GetFileName(file)}");
            var main = new WatchedWindow(WaitForWindow(reader, file, 0, out _), pid, Path.GetFileName(file), new(920, 710));
            WatchedWindow? panel = null, second = null;
            string? other = null;
            bool known = false;
            try
            {
                Thread.Sleep(1200);
                main.Click("更多");
                main.Click("打开文件…");
                var history = SyntheticHistory();
                int count = history.Count;
                known = true;
                main.Save(root, "01-local");
                if (mode == "positions-md")
                {
                    // Isolated continuation after positions have been cleared.
                    // Never touch a pre-existing saved position in this mode.
                    main.Key(Keys.Escape);
                    Settings();
                    var current = panel!;
                    current.RequireText($"已记录 {count} 份文档");
                    current.RequireText("暂无保存的阅读位置");
                    current.RequireToggle(recent, true);
                    current.RequireToggle(positions, true);
                    current.RequireToggle(remote, false);
                    current.Save(root, "02-empty");
                    Back();
                    SavePosition();
                    panel!.Save(root, "05-remembered");
                    ClearAndDisable($"已记录 {count} 份文档");
                }
                else
                {
                    main.Click("从最近文档移除 " + Path.GetFileName(file));
                    if (!history.Remove(file) || !history.SetEquals(SyntheticHistory()))
                        throw new InvalidOperationException("The menu did not remove only the selected sample.");
                    log("removedOne=True");
                    main.Save(root, "02-removed");
                    main.Key(Keys.Escape);
                    Settings();
                    panel!.RequireText($"已记录 {count - 1} 份文档");
                    panel.RequireText("暂无保存的阅读位置");
                    panel.RequireToggle(recent, true);
                    panel.RequireToggle(positions, false);
                    panel.RequireToggle(remote, false);
                    panel.Save(root, "03-privacy");
                    panel.Click(clear);
                    panel.RequireFocus("取消");
                    panel.Save(root, "04-cancel");
                    panel.Key(Keys.Escape);
                    panel.RequireFocus(clear);
                    panel.RequireText($"已记录 {count - 1} 份文档");
                    log("cancelReturned=True");
                    if (full) Exercise(count);
                }
                Back();
                main.Check();
            }
            catch
            {
                try
                {
                    if (second != null && other != null && !reader.HasExited &&
                        string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        second.Check();
                        Verify(other, input);
                        second.Save(root, "failure-extra");
                        Desktop.Close(second.Handle, reader, panel!.Handle);
                    }
                    if (panel != null && !reader.HasExited &&
                        string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        panel.Check();
                        panel.Save(root, "failure-settings");
                        Verify(file, input);
                        panel.Check();
                        Desktop.Close(panel.Handle, reader, main.Handle);
                    }
                }
                catch (Exception error) { log($"settingsFailureHandling={error.GetType().Name}"); }
                if (known)
                    FailedMeasurement(main.Handle, reader, file);
                else if (Desktop.Candidate(pid, 0, Path.GetFileName(file)) == main.Handle &&
                    string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                {
                    Verify(file, input);
                    main.Check();
                    Desktop.Close(main.Handle, reader);
                }
                throw;
            }
            Desktop.Close(main.Handle, reader);
            RemoveCopy(file);
            log("readerExit=0 sampleUnchanged=True");

            HashSet<string> SyntheticHistory()
            {
                var buttons = main.Children(ControlType.Button).Select(item => item.Current.Name).ToArray();
                var paths = buttons.Where(s => Path.IsPathFullyQualified(s)).ToArray();
                if (paths.Length is < 1 or > 10 || paths.Length != buttons.Count(s =>
                    s.StartsWith("从最近文档移除 ", StringComparison.Ordinal)) ||
                    !known && (mode != "positions-md" && paths.Length < 2 ||
                               !paths.Contains(file, StringComparer.OrdinalIgnoreCase)) ||
                    paths.Any(path => !Timings.BenchCopy(path, root) ||
                        !File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "trial.txt"))))
                    throw new InvalidOperationException("Require a disposable profile of known Bench files only.");
                log($"verifiedSynthetic={paths.Length}");
                var result = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (result.Count != paths.Length) throw new InvalidOperationException("Duplicate menu destinations.");
                return result;
            }

            void Settings()
            {
                main.Key(Keys.ControlKey, Keys.Oemcomma);
                panel = new(WaitForWindow(reader, "设置", main.Handle, out _), pid, "设置", new(612, 532));
                panel.Key(Keys.Right);
                panel.Key(Keys.Right);
                panel.RequireFocus("设置 隐私");
            }

            void Back()
            {
                log("closeSettings");
                main.ReturnFrom(panel!, log);
                panel = null;
            }

            void Accept(string button)
            {
                NoOtherReaders(reader);
                panel!.RequireFocus("取消");
                panel.Key(Keys.Tab);
                panel.RequireFocus(button);
                panel.Key(Keys.Enter);
                panel.Check();
            }

            void Extra(int number)
            {
                other = Write(number);
                using var sender = Start(other, out _, reader, panel!.Handle);
                second = new(WaitForWindow(reader, other, panel.Handle, out _), pid, Path.GetFileName(other), new(920, 710));
                if (!sender.WaitForExit(8000) || sender.ExitCode != 0)
                    throw new InvalidOperationException("Secondary submission failed.");
                Thread.Sleep(920);
                second.Check();
                second.Save(root, $"other-{number}");
                Verify(other, input);
                var target = second.Handle;
                second = null;
                Desktop.Close(target, reader, panel.Handle);
                RemoveCopy(other);
                Thread.Sleep(380);
                panel.Check();
                log($"extra={number} senderExit=0 unchanged=True returnedToSettings=True");
            }

            void Exercise(int initial)
            {
                var controls = panel!;
                controls.Click(positions, ControlType.CheckBox);
                controls.RequireToggle(positions, true);
                Back();
                SavePosition();
                controls = panel!;
                controls.Save(root, "05-remembered");
                controls.Click(clear);
                controls.RequireFocus("取消");
                Extra(92);
                controls.Save(root, "06-pending");
                Accept(confirm);
                controls.RequireText("记录已变化，请重新确认。");
                controls.RequireText("已保存 1 份文档的阅读位置");
                controls.Save(root, "07-stale");
                log("staleRefused=True");

                // Hold only a read handle, refusing an atomic replacement
                // while checked. Never read private record bytes or keys.
                using (PreventReplace("recent.bin"))
                {
                    controls.Click(recent, ControlType.CheckBox);
                    controls.Named("重试", ControlType.Button);
                    controls.RequireToggle(recent, true);
                    controls.Save(root, "08-recent-failure");
                }
                controls.Click("重试");
                controls.RequireToggle(recent, false);
                controls.RequireText($"已记录 {initial} 份文档");
                controls.Save(root, "09-retried");
                var recentPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Glancy", "recent.bin");
                var lastWrite = File.GetLastWriteTimeUtc(recentPath);
                Extra(93);
                if (lastWrite != File.GetLastWriteTimeUtc(recentPath))
                    throw new InvalidOperationException("Tracking wrote another record while disabled.");
                controls.RequireText($"已记录 {initial} 份文档");
                controls.RequireText("已保存 1 份文档的阅读位置");
                log("retryRecent=True disabledCountStable=True");

                controls.Click(clear);
                controls.Save(root, "10-reconfirm");
                Accept(confirm);
                Thread.Sleep(900);
                controls.RequireText("暂无最近文档");
                controls.RequireText("已保存 1 份文档的阅读位置");
                controls.Save(root, "11-cleared");
                controls.Click(recent, ControlType.CheckBox);
                controls.RequireToggle(recent, true);
                ClearAndDisable("暂无最近文档");
            }

            void ClearAndDisable(string recentStatus)
            {
                var controls = panel!;
                controls.Click("清除阅读位置…");
                controls.Save(root, "12-positions");
                using (PreventReplace("positions.bin"))
                {
                    Accept(confirm);
                    controls.Named("重试", ControlType.Button);
                    controls.Save(root, "13-positions-failure");
                }
                controls.Click("重试");
                controls.RequireText("暂无保存的阅读位置");
                controls.RequireToggle(positions, true);
                controls.Save(root, "14-positions-retried");
                controls.RequireText(recentStatus);
                if (mode == "privacy-md")
                    log("clearRecent=True positionsKept=True retryPositions=True");
                else
                    log("retryPositions=True retainedRecents=True");
                Back();
                SavePosition();
                controls = panel!;
                controls.Click(positions, ControlType.CheckBox);
                controls.Save(root, "15-turn-off");
                controls.Key(Keys.Escape);
                controls.RequireToggle(positions, true);
                controls.RequireText("已保存 1 份文档的阅读位置");
                controls.Click(positions, ControlType.CheckBox);
                Accept("关闭并清除");
                controls.RequireToggle(positions, false);
                controls.RequireToggle(recent, true);
                controls.RequireToggle(remote, false);
                controls.RequireText("暂无保存的阅读位置");
                controls.RequireText(recentStatus);
                controls.Save(root, "16-finish");
                log("disabledAndCleared=True remoteOff=True recentOn=True");
            }

            void SavePosition()
            {
                log("positionMove");
                main.Key(Keys.PageDown);
                Thread.Sleep(920);
                Settings();
                panel!.RequireText("已保存 1 份文档的阅读位置");
            }

            FileStream PreventReplace(string name)
            {
                panel!.Check();
                NoOtherReaders(reader);
                var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string folder = Path.Combine(data, "Glancy"), path = Path.Combine(folder, name);
                if (!known || !Path.IsPathFullyQualified(data) || data.StartsWith(@"\\", StringComparison.Ordinal) ||
                    new[] { data, folder, path }.Any(p => File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint)))
                    throw new InvalidOperationException("Expected a local disposable profile.");
                return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        }
    }
}
