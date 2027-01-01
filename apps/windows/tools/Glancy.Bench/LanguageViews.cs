using System.Diagnostics;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // Disposable profile only. Use the real controls and read back names,
        // keyboard focus and pixels before and after the interaction.
        internal void SettingsViews(bool full)
        {
            var file = Path.Combine(root, "方案.md");
            using (var stream = new FileStream(file, FileMode.CreateNew)) stream.Write(input);
            Visit(false);
            if (full && mode is "language-md" or "pointer-language-md" or "fresh-md" or "handler-md") Visit(true);
            RemoveCopy(file);
            if (mode == "handler-md") Directory.Delete(Path.GetDirectoryName(file)!);

            void Visit(bool reopen)
            {
                using var reader = Start(file, out _);
                int pid = reader.Id;
                log($"settings pid={pid} reopen={reopen}");
                var hwnd = WaitForWindow(reader, file, 0, out _);
                var main = Reader(920);
                WatchedWindow? panel = null;
                try
                {
                    Thread.Sleep(1050);
                    if (mode is "fresh-md" or "pointer-language-md")
                    {
                        if (!reopen && mode == "pointer-language-md") PointerLanguage();
                        else if (!reopen) FirstUse();
                        else
                        {
                            main.Named("更多", ControlType.Button);
                            Settings(false);
                            panel!.Named("语言 简体中文", ControlType.Button);
                            ExpectAppearance("外观 浅色");
                            panel.Key(Keys.Right);
                            panel.Key(Keys.Right);
                            panel.RequireToggle("自动加载远程图片", false);
                            panel.Save(root, "06-privacy-reopened");
                            Back();
                            log("reopenedChinese=True remoteOff=True");
                        }
                    }
                    else if (mode == "handler-md") Handlers();
                    else if (mode == "hold-md") Previews();
                    else if (mode == "layout-md")
                    {
                        main.Key(Keys.ControlKey, Keys.Oemplus);
                        Settings(false);
                        CheckLayoutSettings(panel!, pid);
                        Back();
                        CheckReadingSize(main, pid);
                    }
                    else if (!reopen)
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
                    log($"settingsExit=0 reopen={reopen} originalUnchanged=True");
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
                    main.ReturnFrom(panel!, log);
                    panel = null;
                }

                // Use only on the explicitly requested disposable, English
                // first-run profile with a verified offline plan. Observe all
                // original switches before changing any preference.
                void FirstUse()
                {
                    main.Named("More", ControlType.Button);
                    main.Save(root, "01-first-en");
                    Settings(true);
                    panel!.Named("Language System default", ControlType.Button);
                    ExpectAppearance("Appearance System");
                    panel.Save(root, "02-defaults");
                    panel.Key(Keys.Right);
                    panel.Key(Keys.Right);
                    panel.RequireFocus("Settings Privacy");
                    panel.RequireToggle("Keep recent documents", true);
                    panel.RequireToggle("Remember reading position", false);
                    const string remote = "Load remote images automatically";
                    panel.RequireToggle(remote, true);
                    panel.Save(root, "03-default-privacy");
                    log("firstSystemLanguage=True systemTheme=True recentOn=True positionOff=True remoteOn=True");
                    panel.Click(remote, ControlType.CheckBox);
                    panel.RequireToggle(remote, false);
                    panel.Click("Settings General", ControlType.RadioButton);
                    panel.Click("Appearance Light", ControlType.RadioButton);
                    ExpectAppearance("Appearance Light");
                    ChooseChinese();
                    Back();
                    main.Named("更多", ControlType.Button);
                    log("chinese=True lightChosen=True remoteOff=True");
                }

                void PointerLanguage()
                {
                    if (System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "en")
                        throw new InvalidOperationException("Expected an English Windows desktop.");
                    Settings(false);
                    panel!.Named("语言 简体中文", ControlType.Button);
                    ExpectAppearance("外观 浅色");
                    panel.Save(root, "01-before");
                    var expected = Cards();
                    panel.Click("语言 简体中文");
                    panel.Key(Keys.Home);
                    panel.RequireMenuFocus("跟随系统", new Point(468, 260));
                    panel.Key(Keys.Enter);
                    panel = SettingsPanel(panel.Handle, true);
                    panel.Named("Language System default", ControlType.Button);
                    panel.Save(root, "02-system");
                    ChooseChinese();
                    var early = Cards() == expected;
                    Thread.Sleep(1200);
                    panel.Save(root, "05b-settled");
                    var settled = Cards() == expected;
                    log($"pointerChinese=True earlyCards={early} settledCards={settled}");
                    Back();
                    main.Named("更多", ControlType.Button);
                    if (!early || !settled) throw new InvalidDataException("Settings appearance rows changed after the round trip.");

                    string Cards() => ReaderPixels.PreviewRows(panel!.Handle, hwnd, pid, Path.GetFileName(file));
                }

                void ChooseChinese()
                {
                    panel!.Click("Language System default");
                    panel.Key(Keys.Home);
                    panel.Key(Keys.Down);
                    panel.Save(root, "04-choose");
                    panel.ObserveLanguageMenu("简体中文", log);
                    // Exercise real pointer activation. The separate keyboard
                    // trial still requires keyboard focus before Enter.
                    panel.ChooseFromMenu("简体中文", new Point(468, 260));
                    panel = SettingsPanel(panel.Handle, false);
                    panel.Named("语言 简体中文", ControlType.Button);
                    panel.Save(root, "05-chinese");
                }

                void Handlers()
                {
                    const string selected = "使用 Notepad 打开", unassigned = "用其他应用打开";
                    Settings(false);
                    var title = reopen ? "Markdown Notepad" : "Markdown 未指定";
                    panel!.Named("PDF 未指定", ControlType.Button);
                    panel.Named(title, ControlType.Button);
                    panel.Save(root, reopen ? "05-remembered" : "01-initial");
                    panel.Click(title);
                    Thread.Sleep(620);
                    panel.ChooseMarkdownHandler(reopen ? "未指定" : "Notepad");
                    panel.Named(reopen ? "Markdown 未指定" : "Markdown Notepad", ControlType.Button);
                    panel.Named("PDF 未指定", ControlType.Button);
                    panel.Save(root, reopen ? "06-cleared" : "02-chosen");
                    Back();
                    main.Named(reopen ? unassigned : selected, ControlType.Button);
                    if (reopen)
                    {
                        log("remembered=True cleared=True pdfUnassigned=True");
                        return;
                    }

                    // The second process opens the moved copy directly.
                    // Never repopulate the original path, even after failure:
                    // the Shell could still be enumerating applications.
                    Verify(file, input);
                    var original = file;
                    var folder = Directory.CreateDirectory(Path.Combine(root, "detached"));
                    var moved = Path.Combine(folder.FullName, Path.GetFileName(file));
                    File.Move(original, moved);
                    file = moved;
                    Verify(file, input);
                    Thread.Sleep(1350);
                    main.Click("选择其他应用");
                    Thread.Sleep(600);
                    main.Save(root, "03-list");
                    main.Key(Keys.Escape);
                    main.Named(selected, ControlType.Button);
                    main.Key(Keys.ControlKey, Keys.F);
                    main.RequireFocus("在文档中查找");
                    Desktop.Type(hwnd, pid, "维护成本");
                    Thread.Sleep(620);
                    main.Key(Keys.F3);
                    main.RequireText("2 / 2");
                    Verify(file, input);
                    main.Check();
                    if (Path.Exists(original)) throw new IOException("The original path must remain empty.");
                    main.Click(selected);
                    const string rejected = "无法交给所选应用。请确认文件与应用仍可用。";
                    main.WaitForText(rejected, 4500);
                    main.RequireText("2 / 2");
                    if (!main.Named(selected, ControlType.Button).Current.IsEnabled || Path.Exists(original))
                        throw new InvalidDataException("The handler did not return to its ready state.");
                    main.Save(root, "04-missing");
                    log("cancelPreserved=True missingRejected=True hit=2/2");
                }

                void ExpectAppearance(string name)
                {
                    var radio = panel!.Named(name, ControlType.RadioButton);
                    if (radio.GetCurrentPattern(SelectionItemPattern.Pattern) is not SelectionItemPattern selected ||
                        !selected.Current.IsSelected)
                        throw new InvalidDataException("Expected selected appearance: " + name);
                }

                void Switch(bool toEnglish)
                {
                    var picker = toEnglish ? "语言 简体中文" : "Language English";
                    var after = toEnglish ? "Language English" : "语言 简体中文";
                    panel!.Click(picker);
                    panel.Key(toEnglish ? Keys.End : Keys.Home);
                    if (!toEnglish) panel.Key(Keys.Down);
                    panel.Save(root, toEnglish ? "00-select-en" : "08-select-zh");
                    panel.ObserveLanguageMenu(toEnglish ? "English" : "简体中文", log);
                    panel.RequireMenuFocus(toEnglish ? "English" : "简体中文", new Point(468, 260));
                    panel.Key(Keys.Enter);
                    panel = SettingsPanel(panel.Handle, toEnglish);
                    panel.Named(after, ControlType.Button);
                }

                void Previews()
                {
                    const string hold = "按住看原样", glimpse = "按住看正文";
                    main.Click("阅读偏好");
                    ExpectPaper(false);
                    main.Click("外观 暖白", ControlType.RadioButton);
                    ExpectPaper(true);
                    main.Click(hold);
                    main.RequireFocus(hold);
                    Desktop.HoldKey(hwnd, pid, Keys.Space, () =>
                    {
                        main.RequireFocus("松开看调整");
                        ExpectPaper(false);
                        main.Save(root, "01-space");
                        main.Key(Keys.Escape);
                        main.RequireFocus(hold);
                        ExpectPaper(true);
                        main.Save(root, "02-escape");
                    });
                    Desktop.HoldKey(hwnd, pid, Keys.Enter, () =>
                    {
                        ExpectPaper(false);
                        main.Save(root, "03-enter");
                    });
                    ExpectPaper(true);
                    main.Save(root, "04-restored");
                    log("aaSpaceEsc=True aaEnterRelease=True");
                    if (full)
                    {
                        main.TabDuringPress(hold, () =>
                        {
                            main.RequireFocus("松开看调整");
                            ExpectPaper(false);
                            main.Save(root, "04b-mouse");
                        }, () =>
                        {
                            main.Save(root, "05-mouse-tab");
                            main.RequireFocusElsewhere(hold, "松开看调整");
                            ExpectPaper(true);
                        });
                        log("aaMouseTab=True");
                    }
                    main.Click("外观 浅色", ControlType.RadioButton);
                    main.Key(Keys.Escape);
                    ExpectPaper(false);
                    var original = ReaderPixels.PreviewRows(hwnd, hwnd, pid, Path.GetFileName(file));
                    Settings(false);
                    var reading = panel!;
                    reading.Key(Keys.Right);
                    reading.RequireFocus("设置 阅读");
                    var settings = Rows();
                    if (settings == original) throw new InvalidDataException("Reading settings did not open.");
                    log($"documentRows={original} settingsRows={settings}");
                    reading.Click(glimpse);
                    reading.RequireFocus(glimpse);
                    Desktop.HoldKey(reading.Handle, pid, Keys.Enter, () =>
                    {
                        Preview("06-reading");
                        reading.Key(Keys.Escape);
                        reading.RequireFocus(glimpse);
                        Restored("07-escape");
                    });
                    Desktop.HoldKey(reading.Handle, pid, Keys.Space, () =>
                    {
                        Preview("08-space");
                        reading.Key(Keys.Tab);
                        reading.RequireFocusElsewhere(glimpse);
                        Restored("09-tab");
                    });
                    if (full)
                    {
                        reading.TabDuringPress(glimpse, () => Preview("09b-mouse"), () =>
                        {
                            Restored("10-mouse-tab");
                            reading.RequireFocusElsewhere(glimpse);
                        });
                    }
                    log($"readingEnterEsc=True readingSpaceTab=True readingMouseTab={full}");
                    Back();
                    ExpectPaper(false);
                    main.Save(root, "11-return");

                    string Rows()
                    {
                        reading.Check();
                        var digest = ReaderPixels.PreviewRows(reading.Handle, hwnd, pid, Path.GetFileName(file));
                        reading.Check();
                        return digest;
                    }

                    void Restored(string name)
                    {
                        reading.Save(root, name);
                        if (Rows() != settings) throw new InvalidDataException("Reading settings did not return.");
                    }

                    void Preview(string name)
                    {
                        bool visible = Rows() == original;
                        ReaderPixels.Save(reading.Handle, pid, Path.Combine(root, name + ".png"), hwnd);
                        if (!visible) throw new InvalidDataException("Preview did not reveal the document.");
                    }

                    void ExpectPaper(bool warm)
                    {
                        main.Check();
                        bool same = ReaderPixels.Paper(hwnd, pid, warm ? 0xFCF7EC : 0xFFFFFF);
                        main.Check();
                        if (!same)
                            throw new InvalidDataException("Expected " + (warm ? "warm" : "light") + " paper.");
                    }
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
