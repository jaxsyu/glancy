using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    // Both phases use the same two copies in a disposable test family.
    // Never stage them under the install directory or in a user's library.
    private static string UpgradePlan(string output)
    {
        var trial = Directory.GetParent(output);
        if (trial?.Parent?.Parent == null || trial.Name.Length is < 2 or > 4 || trial.Name[0] != 'H' ||
            trial.Name.AsSpan(1).IndexOfAnyExceptInRange('0', '9') != -1)
            throw new InvalidDataException("Use a numbered H trial under the isolated suite.");
        var folder = Path.Combine(trial.Parent.FullName, "handoff");
        foreach (var part in new[] { trial.Parent.FullName, folder, Path.Combine(folder, "资料") })
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Unexpected fixture redirection.");
        var file = Path.Combine(folder, "方案.md");
        foreach (var path in new[] { file, Path.Combine(folder, "资料", "报告.pdf") })
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Unexpected document redirection.");
        return file;
    }

    private sealed partial class Series
    {
        // First cross-window activation in a fresh process. Repeating the click
        // can mask a focus bounce that still moves the chosen file to the top.
        internal void RecentPair(string plan)
        {
            var report = Path.Combine(Path.GetDirectoryName(plan)!, "资料", "报告.pdf");
            var pdf = Verified(report, 152641, "C38B297B678FE70D45D09AEAAC5D846904EE41D0813109B8EAB04ACC29CE6D65");
            using var reader = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })
                ?? throw new InvalidOperationException("Cannot open the reader.");
            int pid = reader.Id;
            var home = WaitForWindow(reader, "Glancy", 0, out _);
            reader.Refresh();
            if (!string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected reader process.");
            var empty = new WatchedWindow(home, pid, "Glancy", new(510, 368));
            empty.Named("打开文件", ControlType.Button);
            var first = Deliver(plan, true);
            if (first.Handle != home) throw new InvalidOperationException("The empty window was not reused.");
            var second = Deliver(report, false);
            Menu(second, report, plan);
            second.OpenRecent(plan);
            if (WaitForWindow(reader, plan, second.Handle, out _) != home)
                throw new InvalidOperationException("The original reader must be reused.");
            Thread.Sleep(600);
            first.Check();
            Menu(first, plan, report);
            first.Key(Keys.Escape);
            first.Check();
            log("firstSwitch=True originalWindow=True order=True unique=True");
            Desktop.Close(home, reader, second.Handle);
            second.Check();
            Desktop.Close(second.Handle, reader);
            Verify(plan, input);
            Verify(report, pdf);
            NoOtherReaders();

            WatchedWindow Deliver(string file, bool reuse)
            {
                using var sender = Start(file, out _, reader, home);
                if (!sender.WaitForExit(8000) || sender.ExitCode != 0)
                    throw new InvalidOperationException("Document delivery failed.");
                var handle = WaitForWindow(reader, file, reuse ? 0 : home, out _);
                Thread.Sleep(1100);
                var result = new WatchedWindow(handle, pid, Path.GetFileName(file), new(920, 710));
                result.Check();
                return result;
            }

            static void Menu(WatchedWindow window, string top, string next)
            {
                window.Click("更多");
                window.Click("打开文件…");
                var rows = window.Children(ControlType.Button).Where(b => Path.IsPathFullyQualified(b.Current.Name))
                    .OrderBy(b => b.Current.BoundingRectangle.Top).Select(b => b.Current.Name).ToArray();
                if (rows.Length is < 2 or > 10 || rows.Distinct(StringComparer.OrdinalIgnoreCase).Count() != rows.Length ||
                    rows[0] != top || rows[1] != next)
                    throw new InvalidDataException("Unexpected recent order or duplicate.");
            }
        }

        internal void InstalledReading(string plan, bool resume)
        {
            var report = Path.Combine(Path.GetDirectoryName(plan)!, "资料", "报告.pdf");
            var pdf = Verified(report, 152641, "C38B297B678FE70D45D09AEAAC5D846904EE41D0813109B8EAB04ACC29CE6D65");
            log($"resume={resume} reportSha256={Convert.ToHexString(SHA256.HashData(pdf))}");
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            var shortcut = FixedPath(Path.Combine(programs, "Glancy.lnk"));
            if (!string.Equals(exe, FixedPath(Path.Combine(local, "Programs", "Glancy", "Glancy.exe")),
                    StringComparison.OrdinalIgnoreCase) || File.GetAttributes(shortcut).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Expected the ordinary per-user installation.");
            // The shell can request write access while resolving a .lnk.
            // Check its bytes around resolution and again at each launch,
            // without holding a deny-write handle across GetLink.
            byte[] ShortcutDigest()
            {
                if (File.GetAttributes(shortcut).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("Shortcut redirected.");
                using var file = File.Open(shortcut, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (file.Length is < 1 or > 65536) throw new InvalidDataException("Unexpected shortcut size.");
                return SHA256.HashData(file);
            }

            var digest = ShortcutDigest();
            log("shortcut=local");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            dynamic item = shell.NameSpace(programs).ParseName("Glancy.lnk");
            log("shortcut=found");
            dynamic link = item.GetLink;
            if ((string)item.ExtendedProperty("System.AppUserModel.ID") != "Glancy.Reader" ||
                !string.Equals((string)link.Path, exe, StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty((string?)link.Arguments))
                throw new InvalidDataException("Invalid Start menu destination.");
            log("shortcut=verified");
            if (mode != "seed-pdf") Read(plan, input, false);
            Read(report, pdf, true);
            Verify(plan, input);
            Verify(report, pdf);
            log("startMenu=True originalCopiesUnchanged=True");

            void Read(string file, byte[] content, bool document)
            {
                var prefix = document ? "pdf-" : "md-";
                var name = Path.GetFileName(file);
                NoOtherReaders();
                Verify(file, content);
                if (!ShortcutDigest().AsSpan().SequenceEqual(digest))
                    throw new InvalidDataException("Shortcut changed after verification.");
                log("shortcut=launch");
                using var reader = Process.Start(new ProcessStartInfo(shortcut) { UseShellExecute = true })
                    ?? throw new InvalidOperationException("No shortcut owner.");
                int pid = reader.Id;
                log($"startMenuPid={pid} sample={name}");
                // Process.Start can return before the first module is mapped.
                // Wait by PID only. Verify the image before all input/capture.
                var window = WaitForWindow(reader, "Glancy", 0, out _);
                reader.Refresh();
                if (!SameImage()) throw new InvalidOperationException("Unexpected shortcut process.");
                log("shortcut=installedImage");
                var home = new WatchedWindow(window, pid, "Glancy", new(510, 368));
                var main = new WatchedWindow(window, pid, name, new(920, 710));
                WatchedWindow? settings = null;
                const string remember = "记住阅读位置";
                var known = false;
                var closing = false;
                try
                {
                    Thread.Sleep(1150);
                    NoOtherReaders(reader);
                    home.Check();
                    home.Save(root, prefix + "01-start");
                    home.Click("打开文件");
                    CheckHistory(home, resume || document, resume);
                    known = true;
                    home.Save(root, prefix + "02-recent");
                    if (resume)
                        home.OpenRecent(file);
                    else
                    {
                        home.Key(Keys.Escape);
                        using var sender = Start(file, out _, reader, window);
                        if (!sender.WaitForExit(8000) || sender.ExitCode != 0)
                            throw new InvalidOperationException("Installed delivery failed.");
                    }
                    if (WaitForWindow(reader, file, 0, out _) != window)
                        throw new InvalidOperationException("Home was not reused.");
                    Thread.Sleep(1600);
                    main.Check();
                    main.Save(root, prefix + "03-open");
                    if (!resume && document)
                    {
                        Privacy(1);
                        Back();
                    }
                    if (!resume && !document)
                    {
                        Privacy(0);
                        settings!.Click(remember, ControlType.CheckBox);
                        settings.RequireToggle(remember, true);
                        Back();
                    }
                    if (!resume)
                    {
                        if (document)
                        {
                            main.Key(Keys.ControlKey, Keys.G);
                            main.RequireFocus("页码，共 44 页");
                            Desktop.Type(window, pid, "42");
                            Thread.Sleep(320);
                            main.Key(Keys.Enter);
                            Thread.Sleep(750);
                            main.Key(Keys.ControlKey, Keys.Oemplus);
                        }
                        else
                        {
                            main.Key(Keys.PageDown);
                            main.Key(Keys.PageDown);
                        }
                    }
                    Thread.Sleep(1450);
                    if (document)
                    {
                        var field = main.Named("页码，共 44 页", ControlType.Edit);
                        if (field.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value || value.Current.Value != "42")
                            throw new InvalidDataException("Expected report page 42.");
                        var zoom = main.Children(ControlType.Button).Select(b => b.Current.Name)
                            .Single(s => s.StartsWith("缩放 ", StringComparison.Ordinal));
                        log($"page=42 {zoom}");
                    }
                    main.Save(root, prefix + "04-position");
                    log($"{prefix}rows={ReaderPixels.PreviewRows(window, window, pid, name)}");
                    Privacy(resume || document ? 2 : 1);
                    Back();
                    Verify(file, content);
                    main.Check();
                    closing = true;
                    Desktop.Close(window, reader);
                    log($"{prefix}readerExit=0");
                }
                catch
                {
                    if (!closing && SameImage())
                    {
                        if (settings != null && Desktop.GetForegroundWindow() == settings.Handle)
                        {
                            settings.Save(root, prefix + "failure-settings");
                            Back();
                        }
                        if (Desktop.Candidate(pid, 0, name) == window)
                            FailedMeasurement(window, reader, file, expected: content, screenshot: prefix + "failure.png");
                        else if (Desktop.Candidate(pid, 0, "Glancy") == window)
                        {
                            home.Check();
                            if (known) home.Save(root, prefix + "failure-home");
                            Desktop.Close(window, reader);
                        }
                    }
                    throw;
                }

                bool SameImage() => !reader.HasExited &&
                    string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase);

                void Privacy(int count)
                {
                    main.Key(Keys.ControlKey, Keys.Oemcomma);
                    settings = new(WaitForWindow(reader, "设置", window, out _), pid, "设置", new(612, 532));
                    settings.Key(Keys.Right);
                    settings.Key(Keys.Right);
                    settings.RequireFocus("设置 隐私");
                    settings.RequireToggle("记录最近打开的文档", true);
                    settings.RequireToggle("自动加载远程图片", false);
                    settings.RequireToggle(remember, count > 0);
                    settings.RequireText(count == 0 ? "暂无保存的阅读位置" : $"已保存 {count} 份文档的阅读位置");
                    settings.Save(root, prefix + "privacy-" + count);
                    log($"positions={count} recentOn=True remoteOff=True");
                }

                void Back()
                {
                    main.ReturnFrom(settings!, log);
                    settings = null;
                }
            }

            void CheckHistory(WatchedWindow home, bool expectPlan, bool expectReport)
            {
                var buttons = home.Children(ControlType.Button).Select(b => b.Current.Name).ToArray();
                var paths = buttons.Where(Path.IsPathFullyQualified).ToArray();
                var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (paths.Length is < 1 or > 10 || set.Count != paths.Length || paths.Length != buttons.Count(s =>
                        s.StartsWith("从最近文档移除 ", StringComparison.Ordinal)) ||
                    set.Remove(plan) != expectPlan || set.Remove(report) != expectReport ||
                    set.Any(p => !Timings.BenchCopy(p, root, installed: true) ||
                        !File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "trial.txt"))))
                    throw new InvalidDataException("Expected only synthetic history and the exact upgrade pair.");
                log($"history={paths.Length} hasPlan={expectPlan} hasReport={expectReport}");
            }
        }
    }
}
