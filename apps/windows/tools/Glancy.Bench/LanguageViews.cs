using System.Diagnostics;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // Disposable profile only. Switch via the visible WPF language menu.
        // Read back names, keyboard focus and pixels across a full process exit.
        internal void LanguageViews(bool full)
        {
            var file = Path.Combine(root, "方案.md");
            using (var stream = new FileStream(file, FileMode.CreateNew)) stream.Write(input);
            Visit(false);
            if (full) Visit(true);
            RemoveCopy(file);

            void Visit(bool reopen)
            {
                using var reader = Start(file, out _);
                int pid = reader.Id;
                log($"language pid={pid} reopen={reopen}");
                var hwnd = WaitForWindow(reader, file, 0, out _);
                var main = Reader(920);
                WatchedWindow? panel = null;
                try
                {
                    Thread.Sleep(1050);
                    if (!reopen)
                    {
                        Settings(false);
                        Switch(true);
                        panel!.Save(root, "01-general");
                        panel.Click("Settings Reading", ControlType.RadioButton);
                        panel.RequireFocus("Settings Reading");
                        panel.Save(root, "02-reading");
                        panel.Key(Keys.Right);
                        panel.RequireFocus("Settings Privacy");
                        panel.RequireToggle("Load remote images automatically", false);
                        panel.Save(root, "03-privacy");
                        panel.Key(Keys.Right);
                        panel.RequireFocus("Settings About");
                        panel.Save(root, "04-about");
                        Back();
                        main.Click("Reading preferences");
                        main.RequireText("Reading");
                        main.Save(root, "05-aa");
                        main.Key(Keys.Escape);
                        Resize(360);
                        main.Click("More");
                        main.Save(root, "06-folded");
                        main.Key(Keys.Escape);
                        Resize(920);
                        main.Click("More");
                        main.Save(root, "07-more");
                        main.Key(Keys.Escape);
                        if (full) log("languageChanged=True");
                        else RestoreChinese();
                    }
                    else
                    {
                        main.Named("Find", ControlType.Button);
                        main.Save(root, "08-reopened");
                        RestoreChinese();
                    }
                    main.Check();
                    Verify(file, input);
                    Desktop.Close(hwnd, reader);
                    log($"languageExit=0 reopen={reopen} originalUnchanged=True");
                }
                catch
                {
                    try
                    {
                        if (!reader.HasExited && panel != null &&
                            string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                        {
                            panel.Save(root, "failure-settings");
                            Verify(file, input);
                            panel.Check();
                            Desktop.Close(panel.Handle, reader, hwnd);
                        }
                    }
                    catch (Exception error) { log($"failureSettings={error.GetType().Name}"); }
                    FailedMeasurement(hwnd, reader, file);
                    throw;
                }

                WatchedWindow Reader(int width) => new(hwnd, pid, Path.GetFileName(file), new(width, 710));
                WatchedWindow SettingsPanel(nint handle, bool english) =>
                    new(handle, pid, english ? "Settings" : "设置", new(612, 532));

                void Resize(int width)
                {
                    main.Check();
                    Desktop.Resize(hwnd, pid, width);
                    main = Reader(width);
                    Thread.Sleep(600);
                    main.Check();
                }

                void Settings(bool english)
                {
                    main.Key(Keys.ControlKey, Keys.Oemcomma);
                    var handle = WaitForWindow(reader, english ? "Settings" : "设置", hwnd, out _);
                    panel = SettingsPanel(handle, english);
                    panel.RequireFocus(english ? "Settings General" : "设置 通用");
                }

                void Back()
                {
                    panel!.Key(Keys.Escape);
                    main.Check();
                    panel = null;
                }

                void Switch(bool toEnglish)
                {
                    var picker = toEnglish ? "语言 简体中文" : "Language English";
                    var after = toEnglish ? "Language English" : "语言 简体中文";
                    panel!.Click(picker);
                    panel.Key(toEnglish ? Keys.End : Keys.Home);
                    if (!toEnglish) panel.Key(Keys.Down);
                    panel.RequireFocus(toEnglish ? "English" : "简体中文");
                    panel.Key(Keys.Enter);
                    panel = SettingsPanel(panel.Handle, toEnglish);
                    panel.Named(after, ControlType.Button);
                }

                void RestoreChinese()
                {
                    Settings(true);
                    Switch(false);
                    panel!.Save(root, "09-zh");
                    Back();
                    main.Named("更多", ControlType.Button);
                    log("restoredChinese=True");
                }
            }
        }
    }
}
