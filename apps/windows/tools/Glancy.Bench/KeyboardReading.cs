using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void KeyboardReading(bool full)
        {
            bool pdf = mode == "keyboard-pdf";
            bool longPath = mode == "long-path-md";
            var file = longPath ? Timings.LongDocument(root) : Path.Combine(root, pdf ? "报告.pdf" : "方案.md");
            var title = Path.GetFileName(file);
            if (longPath)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                log($"pathUnits={file.Length}");
            }
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            using var reader = Start(file, out _);
            int pid = reader.Id;
            var window = WaitForWindow(reader, file, 0, out _);
            var main = new WatchedWindow(window, pid, title, new Size(920, 710));
            var narrow = new WatchedWindow(window, pid, title, new Size(580, 710));
            const string query = "在文档中查找", page = "页码，共 44 页", term = "维护成本";
            bool closing = false;
            try
            {
                Thread.Sleep(1250);
                main.Check();
                log($"keyboard pid={pid} title={title} dpi=96");
                if (longPath)
                {
                    main.Click(title + "，查看文件路径");
                    main.Save(root, "00-long-path");
                    var previous = GetClipboardSequenceNumber();
                    main.Key(Keys.ControlKey, Keys.C);
                    main.Check();
                    if (GetClipboardSequenceNumber() == previous || Clipboard.GetText() != file)
                        throw new InvalidDataException("Long document path not copied exactly.");
                    main.Key(Keys.Escape);
                    log("fullPathExact=True");
                }
                // Only the test fixture width is set externally. All navigation,
                // disclosure and reading operations below are real key sequences.
                Desktop.Resize(window, pid, 580);
                Thread.Sleep(420);
                narrow.Key(Keys.ControlKey, Keys.B);
                narrow.Key(Keys.Home);
                var first = pdf ? "晚间开放评估报告" : "北岸图书馆夜读计划";
                narrow.RequireFocus(first);
                narrow.Key(Keys.Left);
                narrow.RequireFocus(first);
                narrow.Save(root, "01-collapsed");
                narrow.Key(Keys.Right);
                narrow.Key(Keys.Down);
                var next = pdf ? "调研概览" : "开放时间";
                narrow.RequireFocus(next);
                narrow.Save(root, "02-browse");
                narrow.Key(Keys.Enter);
                narrow.RequireFocusElsewhere(first, next);
                narrow.Save(root, "03-jump");
                log($"first={first} next={next} enterLeftOutline=True");
                Desktop.Resize(window, pid, 920);
                Thread.Sleep(450);
                if (pdf)
                {
                    main.Key(Keys.ControlKey, Keys.G);
                    Type(page, "４５");
                    main.Key(Keys.Enter);
                    main.RequireFocus(page);
                    main.Save(root, "04-out-of-range");
                    Type(page, " ４２ ");
                    main.Key(Keys.Enter);
                    Thread.Sleep(450);
                    Page42();
                    main.Save(root, "05-page");
                }
                main.Key(Keys.ControlKey, Keys.F);
                Type(query, term);
                Thread.Sleep(680);
                Hit("06-first", pdf ? null : "1 / 2");
                if (full)
                {
                    main.Key(Keys.F3);
                    Hit("07-next", pdf ? null : "2 / 2");
                    main.Key(Keys.ShiftKey, Keys.F3);
                    Hit("08-back", pdf ? null : "1 / 2");
                    main.Key(Keys.ShiftKey, Keys.Enter);
                    Hit("09-wrap", pdf ? null : "2 / 2");
                    main.Key(Keys.Enter);
                    Hit("10-forward", pdf ? null : "1 / 2");
                    if (pdf)
                    {
                        main.Key(Keys.ControlKey, Keys.G);
                        Type(page, "17");
                        main.Key(Keys.Escape);
                        Page42();
                        main.RequireFocus(query);
                        main.Save(root, "11-cancel-page");
                        main.Key(Keys.ControlKey, Keys.A);
                        Type(query, "3,200");
                        Thread.Sleep(680);
                        Hit("11a-price", "1 / 2", "3,200");
                        main.Key(Keys.F3);
                        Hit("11b-total", "2 / 2", "3,200");
                        main.Key(Keys.ShiftKey, Keys.F3);
                        Hit("11c-price", "1 / 2", "3,200");
                        Page42();
                    }
                }
                main.Key(Keys.Escape);
                main.RequireFocusElsewhere(page, query);
                if (full)
                {
                    main.Key(Keys.ControlKey, Keys.Oemplus);
                    main.Save(root, "12-larger");
                    main.Key(Keys.ControlKey, Keys.OemMinus);
                    main.Key(Keys.ControlKey, Keys.D0);
                    main.Save(root, "13-reset");
                    main.Key(Keys.PageDown);
                    main.Save(root, "14-paged");
                    main.Key(Keys.PageUp);
                    main.Save(root, "15-back");
                    main.Key(Keys.F11);
                    main.Save(root, "16-focus");
                    main.Key(Keys.Escape);
                    main.Save(root, "17-return");
                }
                main.Check();
                Verify(file, input);
                closing = true;
                Desktop.Keys(window, pid, Keys.ControlKey, Keys.W);
                if (!reader.WaitForExit(8000) || reader.ExitCode != 0)
                    throw new InvalidOperationException("Ctrl+W did not exit normally.");
            }
            catch
            {
                FailedMeasurement(window, reader, file, alreadyClosing: closing);
                throw;
            }
            Verify(file, input);
            File.Delete(file);
            if (longPath)
            {
                var folder = Path.GetDirectoryName(file)!;
                Directory.Delete(folder);
                Directory.Delete(Path.GetDirectoryName(folder)!);
            }
            log("ctrlWExit=0 sampleUnchanged=True");

            void Type(string label, string text)
            {
                main.RequireFocus(label);
                if (label == query) PrepareQueryClipboard(main, pid);
                Desktop.Type(window, pid, text);
                Thread.Sleep(320);
            }

            void Page42()
            {
                var field = main.Named(page, ControlType.Edit);
                if (field.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value || value.Current.Value != "42")
                    throw new InvalidDataException("Expected page 42.");
                log("page=42");
            }

            void Hit(string name, string? count, string expected = term)
            {
                main.RequireFocus(query);
                main.Save(root, name);
                count ??= "1 / 1";
                main.RequireText(count);
                log($"verified={count} action={name}");
                CopyQueryHit(main, pid, expected, pdf);
                log($"copied={expected} action={name} count={count} querySelected=False");
            }
        }

        // A new desktop can start at sequence zero. Exercise a real,
        // selected edit before entering the test query. Never initialize
        // the clipboard by writing it from the harness.
        private void PrepareQueryClipboard(WatchedWindow main, int pid)
        {
            if (GetClipboardSequenceNumber() != 0) return;
            const string query = "在文档中查找", token = "glancy-check-031";
            main.RequireFocus(query);
            main.Key(Keys.ControlKey, Keys.A);
            main.RequireFocus(query);
            Desktop.Type(main.Handle, pid, token);
            Thread.Sleep(300);
            main.RequireFocus(query);
            main.Key(Keys.ControlKey, Keys.A);
            main.RequireFocus(query);
            main.Key(Keys.ControlKey, Keys.C);
            main.RequireFocus(query);
            if (GetClipboardSequenceNumber() == 0 || Clipboard.GetText() != token)
                throw new InvalidOperationException("The initial selection did not reach the clipboard.");
            main.Key(Keys.ControlKey, Keys.A);
            main.RequireFocus(query);
            log("clipboardStartedAtZero=True initialSelectionVerified=True");
        }

        // Ctrl+Insert follows the TextBox copy command. Ctrl+C alone is
        // intercepted by the reader when the query selection is empty.
        private void CopyQueryHit(WatchedWindow main, int pid, string expected, bool pdf = false)
        {
            const string query = "在文档中查找";
            main.RequireFocus(query);
            var field = main.Named(query, ControlType.Edit);
            if (field.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value ||
                value.Current.Value != expected.ToLowerInvariant())
                throw new InvalidDataException("Unexpected query text.");
            var typed = value.Current.Value;
            CheckQueryCopy(false);
            CopyMatch(main.Handle, pid, expected, pdf);

            // Positive control on this very field. Check the independent
            // clipboard sequence even when both strings are identical.
            main.RequireFocus(query);
            main.Key(Keys.ControlKey, Keys.A);
            CheckQueryCopy(true);
            main.Key(Keys.End);
            main.RequireFocus(query);
            log("queryCopyBefore=False hitCopy=True selectedQueryCopy=True");

            void CheckQueryCopy(bool selected)
            {
                main.RequireFocus(query);
                uint sequence = GetClipboardSequenceNumber();
                if (sequence == 0) throw new InvalidOperationException("No clipboard access.");
                main.Key(Keys.ControlKey, Keys.Insert);
                main.RequireFocus(query);
                bool copied = GetClipboardSequenceNumber() != sequence;
                if (copied != selected || copied && Clipboard.GetText() != typed)
                    throw new InvalidDataException($"Unexpected query selection. Expected selected={selected}.");
            }
        }
    }
}
