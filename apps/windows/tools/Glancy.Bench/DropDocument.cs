namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void DropDocument()
        {
            const string caption = "方案.md", empty = "新文档 (1).MD";
            var anchorFile = Path.Combine(root, caption);
            var file = Path.Combine(root, empty);
            byte[] current = [];
            using (var writer = new FileStream(anchorFile, FileMode.CreateNew)) writer.Write(input);
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(current);
            using var process = Start(anchorFile, out _);
            var pid = process.Id;
            var anchor = WaitForWindow(process, anchorFile, 0, out _);
            var size = new Size(920, 710);
            var main = new WatchedWindow(anchor, pid, caption, new Size(555, 710));
            nint second = 0;
            bool closing = false;
            log($"drop pid={pid}");
            try
            {
                Thread.Sleep(850);
                Desktop.Check(anchor, pid, caption, size);
                Desktop.Resize(anchor, pid, 555);
                Thread.Sleep(360);
                Attempt(DragDropEffects.Move, DragDropEffects.None);
                main.Save(root, "01-rejected");
                Attempt(DragDropEffects.Copy, DragDropEffects.Copy);
                second = WaitForWindow(process, file, anchor, out _);
                var added = new WatchedWindow(second, pid, empty, size);
                Thread.Sleep(500);
                added.Save(root, "02-empty");
                added.WaitForText("这份文件是空的。", 1500);
                Verify(file, current);
                var staging = file + ".next";
                using (var writer = new FileStream(staging, FileMode.CreateNew)) writer.Write(input);
                added.Check();
                File.Replace(staging, file, null);
                current = input;
                Thread.Sleep(1500);
                added.Key(Keys.ControlKey, Keys.F);
                added.RequireFocus("在文档中查找");
                PrepareQueryClipboard(added, pid);
                Desktop.Type(second, pid, "借阅台前排着七个人");
                added.WaitForText("1 / 1", 4000);
                Thread.Sleep(440);
                added.Save(root, "03-reloaded");
                CopyQueryHit(added, pid, "借阅台前排着七个人");
                Verify(file, current);
                added.Check();
                closing = true;
                Desktop.Close(second, process, anchor);
                second = 0;
                closing = false;
                main.Save(root, "04-return");
                Verify(anchorFile, input);
                main.Check();
                Desktop.Resize(anchor, pid, size.Width);
                Desktop.Check(anchor, pid, caption, size);
                closing = true;
                Desktop.Close(anchor, process);
                log("emptyAccepted=True followed=True copyExact=True exit=0");
            }
            catch
            {
                if (second != 0)
                    FailedMeasurement(second, process, file, anchor, current, (anchorFile, input), alreadyClosing: closing);
                else FailedMeasurement(anchor, process, anchorFile, alreadyClosing: closing);
                throw;
            }
            RemoveCopy(file);
            RemoveCopy(anchorFile);

            void Attempt(DragDropEffects allowed, DragDropEffects expected)
            {
                Verify(anchorFile, input);
                Verify(file, current);
                main.Check();
                var result = Desktop.DropFile(anchor, pid, caption, file, allowed, log);
                log($"offered={allowed} received={result}");
                if (result != expected) throw new InvalidDataException("Unexpected file drop effect.");
                Thread.Sleep(360);
                Verify(file, current);
            }
        }
    }
}
