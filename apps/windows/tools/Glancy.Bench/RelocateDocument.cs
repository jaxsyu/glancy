using System.Security.Cryptography;
using System.Text;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void RelocateDocument()
        {
            const string query = "在文档中查找", phrase = "借阅台前排着七个人";
            string file = Path.Combine(root, "方案.md"), moved = Path.Combine(root, Timings.PickerFile);
            var expected = input;
            using (var copy = new FileStream(file, FileMode.CreateNew)) copy.Write(input);
            using var reader = Start(file, out _);
            int pid = reader.Id;
            var window = WaitForWindow(reader, file, 0, out _);
            var main = new WatchedWindow(window, pid, Path.GetFileName(file), new Size(920, 710));
            nint dialog = 0;
            bool renamed = false, closing = false;
            try
            {
                Thread.Sleep(1000);
                main.Check();
                Verify(file, input);
                File.Move(file, moved);
                renamed = true;
                main.WaitForText("找不到这份文件。", 7500);
                main.Save(root, "01-missing");
                Search(phrase);
                main.Save(root, "02-old-readable");
                main.Key(Keys.Escape);
                main.OpenRelocation();
                dialog = WaitForWindow(reader, "重新定位文档", window, out _);
                Thread.Sleep(730);
                WatchedWindow.CheckFileName(dialog, window, pid, "", relocate: true);
                Desktop.Type(dialog, pid, moved);
                Thread.Sleep(550);
                Verify(moved, input);
                WatchedWindow.CheckFileName(dialog, window, pid, moved, relocate: true);
                Desktop.Keys(dialog, pid, Keys.Enter);
                if (WaitForWindow(reader, moved, dialog, out _) != window || Desktop.Owned(dialog, pid))
                    throw new InvalidOperationException("Relocation did not reuse the original reader.");
                main = new WatchedWindow(window, pid, Timings.PickerFile, new Size(920, 710));
                Thread.Sleep(750);
                main.Save(root, "03-rebound");
                var unrelated = "# Former path\n\nOld-Path-Only"u8.ToArray();
                using (var old = new FileStream(file, FileMode.CreateNew)) old.Write(unrelated);
                Thread.Sleep(1200);
                main.Check();
                Search(phrase);
                main.Save(root, "04-old-path-ignored");

                var changed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(input).Replace(phrase, "North-After-Move"));
                using (var next = new FileStream(moved + ".next", FileMode.CreateNew)) next.Write(changed);
                main.Check();
                Verify(moved, input);
                File.Move(moved + ".next", moved, overwrite: true);
                expected = changed;
                main.WaitForText("无匹配", 7500);
                main.RequireFocus(query);
                ExpectNoHitCopy(window, pid);
                main.Save(root, "05-no-stale-hit");
                Search("North-After-Move");
                main.Save(root, "06-new-path-watched");
                main.Key(Keys.Escape);
                var folder = Directory.CreateDirectory(Path.Combine(root, "Next"));
                var target = Path.Combine(folder.FullName, Timings.PickerFile);
                main.Check();
                Verify(moved, expected);
                File.Move(moved, target);
                moved = target;
                main.WaitForText("找不到这份文件。", 7500);
                main.OpenRelocation();
                dialog = WaitForWindow(reader, "重新定位文档", window, out _);
                Thread.Sleep(730);
                WatchedWindow.CheckFileName(dialog, window, pid, "", relocate: true);
                Desktop.Type(dialog, pid, moved);
                Thread.Sleep(550);
                Verify(moved, expected);
                bool panelPending = false;
                SlowImage.HoldRelocatedPlan(folder.FullName, Convert.ToHexString(SHA256.HashData(expected)), log,
                    () =>
                    {
                        WatchedWindow.CheckFileName(dialog, window, pid, moved, relocate: true);
                        Desktop.Keys(dialog, pid, Keys.Enter);
                    },
                    _ =>
                    {
                        // The picker itself may have triggered the first read.
                        // Never direct input at the reader while it owns focus.
                        Thread.Sleep(900);
                        if (Desktop.Owned(dialog, pid)) return;
                        main.Check();
                        main.Click(Timings.PickerFile + "，查看文件路径");
                        main.Save(root, "07-path-pending");
                        panelPending = true;
                    });
                if (WaitForWindow(reader, moved, dialog, out _) != window || Desktop.Owned(dialog, pid))
                    throw new InvalidOperationException("Same-name relocation lost the original reader.");
                Thread.Sleep(1150);
                main.Check();
                main.Save(root, "08-same-name");
                log($"panelDuringRead={panelPending}");
                main.Click(Timings.PickerFile + "，查看文件路径");
                main.Save(root, "09-new-location");
                uint previous = GetClipboardSequenceNumber();
                main.Key(Keys.ControlKey, Keys.C);
                main.Check();
                if (GetClipboardSequenceNumber() == previous || Clipboard.GetText() != moved)
                    throw new InvalidDataException("Expected the new full path after a same-name relocation.");
                log("sameNameNewPath=True");
                main.Key(Keys.Escape);
                Verify(file, unrelated);
                Verify(moved, expected);
                closing = true;
                Desktop.Close(window, reader);
                Verify(file, unrelated);
                Verify(moved, expected);
                File.Delete(file);
                File.Delete(moved);
                Directory.Delete(folder.FullName);
                log("sameWindow=True oldPathIgnored=True hitRetired=True newPathActive=True exit=0");
            }
            catch
            {
                try
                {
                    if (!reader.HasExited && !closing &&
                        string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        Verify(renamed ? moved : file, expected);
                        if (dialog != 0 && Desktop.Owned(dialog, pid))
                        {
                            Desktop.CheckPicker(dialog, window, pid, relocate: true);
                            Desktop.Keys(dialog, pid, Keys.Escape);
                            Thread.Sleep(600);
                        }
                        main.Check();
                        main.Save(root, "failure");
                        main.Check();
                        Desktop.Close(window, reader);
                        log("normalExitAfterFailure=0");
                    }
                }
                catch (Exception error) { log($"relocationFailureHandling={error.GetType().Name}"); }
                throw;
            }

            void Search(string term)
            {
                main.Key(Keys.ControlKey, Keys.F);
                main.RequireFocus(query);
                PrepareQueryClipboard(main, pid);
                main.Key(Keys.ControlKey, Keys.A);
                main.RequireFocus(query);
                Desktop.Type(window, pid, term.ToLowerInvariant());
                Thread.Sleep(620);
                main.RequireText("1 / 1");
                CopyQueryHit(main, pid, term);
                log($"hit={term}");
            }
        }
    }
}
