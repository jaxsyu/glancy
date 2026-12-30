namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void OpenBatch()
        {
            const string name = "方案.md", good = Timings.PickerFile;
            const string query = "维护成本";
            var first = Path.Combine(root, name);
            var other = Path.Combine(root, good);
            var broken = Path.Combine(root, "故障 (UTF8).md");
            byte[] bad = [0xc3, 0x28];
            using (var writer = new FileStream(first, FileMode.CreateNew)) writer.Write(input);
            using (var writer = new FileStream(broken, FileMode.CreateNew)) writer.Write(bad);
            using (var writer = new FileStream(other, FileMode.CreateNew)) writer.Write(input);

            using var reader = Start(first, out _);
            var pid = reader.Id;
            var anchor = WaitForWindow(reader, first, 0, out _);
            var size = new Size(920, 710);
            var main = new WatchedWindow(anchor, pid, name, size);
            nint dialog = 0, second = 0;
            log($"batch pid={pid}");
            bool closing = false;
            try
            {
                Thread.Sleep(900);
                main.Key(Keys.ControlKey, Keys.F);
                main.RequireFocus("在文档中查找");
                Desktop.Type(anchor, pid, query);
                main.WaitForQuery(query, 4000);
                main.WaitForText("1 / 2", 4000);
                main.Key(Keys.F3);
                main.WaitForText("2 / 2", 4000);
                main.Save(root, "01-before");
                main.Key(Keys.ControlKey, Keys.O);
                dialog = WaitForWindow(reader, "打开文件", anchor, out _);
                Thread.Sleep(640);
                // Only the verified, empty file-name editor. Never inspect
                // shell histories, click a list item or capture the dialog.
                WatchedWindow.CheckFileName(dialog, anchor, pid, "");
                string names = $"\"{broken}\" \"{other}\"";
                Desktop.Type(dialog, pid, names);
                Thread.Sleep(520);
                CheckFiles();
                WatchedWindow.CheckFileName(dialog, anchor, pid, names);
                Desktop.Keys(dialog, pid, Keys.Enter);
                second = WaitForWindow(reader, other, anchor, out _);
                if (Desktop.Owned(dialog, pid)) throw new InvalidDataException("File picker is still open.");
                var target = new WatchedWindow(second, pid, good, size);
                Thread.Sleep(850);
                target.Save(root, "02-batch");
                target.WaitForText("1 份文件未能打开", 3500);
                target.Key(Keys.ControlKey, Keys.F);
                target.RequireFocus("在文档中查找");
                PrepareQueryClipboard(target, pid);
                Desktop.Type(second, pid, "断开桌面电源");
                target.WaitForText("1 / 1", 4000);
                Thread.Sleep(400);
                target.Save(root, "03-independent");
                CopyQueryHit(target, pid, "断开桌面电源");
                const string dismiss = "关闭批量打开提示";
                target.Check();
                Desktop.Resize(second, pid, 360);
                var narrow = new WatchedWindow(second, pid, good, new Size(360, 710));
                Thread.Sleep(640);
                narrow.Save(root, "03-narrow");
                var close = narrow.Named(dismiss, System.Windows.Automation.ControlType.Button).Current;
                var edit = narrow.Named("在文档中查找", System.Windows.Automation.ControlType.Edit).Current;
                if (close.IsOffscreen || close.BoundingRectangle.IsEmpty ||
                    edit.IsOffscreen || edit.BoundingRectangle.IsEmpty ||
                    close.BoundingRectangle.Bottom >= edit.BoundingRectangle.Top)
                    throw new InvalidDataException("The find field overlaps the batch controls.");
                narrow.Click(dismiss);
                narrow.WaitForQuery("断开桌面电源", 2500);
                narrow.RequireText("1 / 1");
                narrow.Save(root, "03-dismissed");
                narrow.Check();
                Desktop.Resize(second, pid, 920);
                Thread.Sleep(610);
                target.Key(Keys.Escape);
                log("batchClearOfQuery=True focusAfterDismiss=True");
                CheckFiles();
                target.Check();
                closing = true;
                Desktop.Close(second, reader, anchor);
                second = 0;
                closing = false;
                main.WaitForText("2 / 2", 4000);
                main.WaitForQuery(query, 4000);
                main.Save(root, "04-return");
                CheckFiles();
                main.Check();
                closing = true;
                Desktop.Close(anchor, reader);
                log("multiselect=True badCount=1 exactCopy=True anchorRestored=2/2 exit=0");
            }
            catch
            {
                if (dialog != 0 && Desktop.Owned(dialog, pid) && !reader.HasExited &&
                    string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        CheckFiles();
                        Desktop.CheckPicker(dialog, anchor, pid);
                        Desktop.Keys(dialog, pid, Keys.Escape);
                        Thread.Sleep(480);
                    }
                    catch (Exception e) { log($"pickerFailureHandling={e.GetType().Name}"); }
                }
                if (second != 0) FailedMeasurement(second, reader, other, anchor, input, (first, input), alreadyClosing: closing);
                else FailedMeasurement(anchor, reader, first, alreadyClosing: closing);
                throw;
            }

            CheckFiles();
            File.Delete(broken);
            RemoveCopy(other);
            RemoveCopy(first);
            log("allSamplesUnchanged=True");

            void CheckFiles()
            {
                Verify(first, input);
                Verify(broken, bad);
                Verify(other, input);
            }
        }
    }
}
