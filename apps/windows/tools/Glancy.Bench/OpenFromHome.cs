using System.Diagnostics;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void OpenFromHome(bool full)
        {
            const string name = "北岸 (Cafe\u0301) 方案.MarkDown";
            var file = Path.Combine(root, name);
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            NoOtherReaders();
            using var reader = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })
                ?? throw new InvalidOperationException("Cannot open the reader.");
            int pid = reader.Id;
            log($"picker pid={pid}");
            var window = WaitForWindow(reader, "Glancy", 0, out _);
            var home = new WatchedWindow(window, pid, "Glancy", new Size(510, 368));
            nint dialog = 0;
            bool closing = false;
            try
            {
                Thread.Sleep(900);
                home.Check();
                if (full)
                {
                    OpenPicker();
                    Desktop.Keys(dialog, pid, Keys.Escape);
                    BackToHome();
                    home.Save(root, "01-cancel");
                    log("cancelled=True");
                }
                OpenPicker();
                WatchedWindow.CheckFileName(dialog, window, pid, "");
                Desktop.Type(dialog, pid, file);
                Thread.Sleep(600);
                WatchedWindow.CheckFileName(dialog, window, pid, file);
                Verify(file, input);
                Desktop.CheckPicker(dialog, window, pid);
                Desktop.Keys(dialog, pid, Keys.Enter);
                if (WaitForWindow(reader, file, dialog, out _) != window || Desktop.Owned(dialog, pid))
                    throw new InvalidOperationException("The original empty window must accept the document.");
                Thread.Sleep(800);
                var main = new WatchedWindow(window, pid, name, new Size(920, 710));
                main.Save(root, "02-open");
                main.Key(Keys.ControlKey, Keys.F);
                main.RequireFocus("在文档中查找");
                Desktop.Type(window, pid, "开放时间");
                Thread.Sleep(600);
                main.Save(root, "03-search");
                CopyMatch(window, pid, "开放时间");
                main.Key(Keys.Escape);
                Verify(file, input);
                main.Check();
                closing = true;
                Desktop.Keys(window, pid, Keys.ControlKey, Keys.W);
                if (!reader.WaitForExit(8000) || reader.ExitCode != 0)
                    throw new InvalidOperationException("Expected normal close after file dialog.");
                log("homeReused=True copy=True ctrlWExit=0");
            }
            catch
            {
                try
                {
                    Verify(file, input);
                    if (!reader.HasExited && !closing &&
                        string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    {
                        if (dialog != 0 && Desktop.Owned(dialog, pid))
                        {
                            Desktop.CheckPicker(dialog, window, pid);
                            Desktop.Keys(dialog, pid, Keys.Escape);
                            BackToHome();
                        }
                        if (Desktop.Candidate(pid, 0, name) == window)
                            FailedMeasurement(window, reader, file);
                        else
                        {
                            home.Check();
                            Desktop.Close(window, reader);
                            log("homeClosedAfterFailure=True");
                        }
                    }
                }
                catch (Exception error) { log($"pickerFailureHandling={error.GetType().Name}"); }
                throw;
            }
            RemoveCopy(file);
            log("originalUnchanged=True");

            void OpenPicker()
            {
                home.Key(Keys.ControlKey, Keys.O);
                dialog = WaitForWindow(reader, "打开文件", window, out _);
                Thread.Sleep(640);
                Desktop.CheckPicker(dialog, window, pid);
                // No screenshots of shell dialogs, directory listings or histories.
            }

            void BackToHome()
            {
                if (WaitForWindow(reader, "Glancy", dialog, out _) != window || Desktop.Owned(dialog, pid))
                    throw new InvalidOperationException("Cancel did not return to the original window.");
                Thread.Sleep(440);
                home.Check();
            }
        }
    }
}
