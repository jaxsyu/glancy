using System.Diagnostics;

namespace Glancy.Bench;

internal static partial class Program
{
    private const string Plan = "C0623DBD0CAB98EB18694432A43449D273DEA408399ADA780BF62F0A68C0F25D";

    private sealed partial class Series
    {
        internal void FindFocus(bool full)
        {
            var file = Path.Combine(root, "方案.md");
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            using var reader = Start(file, out _);
            int pid = reader.Id;
            log($"reader={Path.GetFileName(exe)} pid={pid}");
            var window = WaitForWindow(reader, file, 0, out _);
            var narrow = new Size(580, 710);
            Thread.Sleep(650);
            Desktop.Resize(window, pid, narrow.Width);
            Thread.Sleep(400);
            RequireTarget();
            using var pixels = new ReaderPixels(window, finder: true);
            pixels.PointAtDocument(window, pid);
            _ = pixels.StableFrame(window, pid);
            Key(Keys.ControlKey, Keys.F);
            Desktop.Type(window, pid, "维护成本");
            Thread.Sleep(850);
            Key(Keys.End);
            Key(Keys.Left);
            Key(Keys.ShiftKey, Keys.Left);
            Shot("01-before");
            SelectedLetter("before");

            Key(Keys.ControlKey, Keys.B);
            Shot("02-overlay");
            Desktop.ClickFind(window, pid);
            Shot("03-return");
            SelectedLetter("return");
            if (full)
            {
                Key(Keys.ControlKey, Keys.B);
                Key(Keys.F11);
                Shot("04-focus");
                Thread.Sleep(2350);
                Shot("05-settled");
                Key(Keys.Escape);
                Shot("06-close-find");
                Key(Keys.Escape);
                Shot("07-leave-focus");
            }
            else Key(Keys.Escape);
            Desktop.Resize(window, pid, 920);
            Thread.Sleep(500);
            if (Desktop.Area(window).Size != new Size(920, 710))
                throw new InvalidOperationException("The wide window did not return.");
            ReaderPixels.Save(window, pid, Path.Combine(root, "08-wide.png"));
            Desktop.Close(window, reader);
            RemoveCopy(file);
            log("exit=0 review visibility, match index and the two Esc actions in the frames");

            void RequireTarget()
            {
                Desktop.Check(window, pid);
                if (!Desktop.Titled(window, Path.GetFileName(file)) || Desktop.Area(window).Size != narrow ||
                    Desktop.GetDpiForWindow(window) != 96 ||
                    !Screen.FromHandle(window).WorkingArea.Contains(Desktop.Area(window)))
                    throw new InvalidOperationException("Unexpected title, window geometry or scale.");
            }

            void Key(params Keys[] keys)
            {
                RequireTarget();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(130);
                RequireTarget();
            }

            void Shot(string name)
            {
                Thread.Sleep(280);
                RequireTarget();
                ReaderPixels.Save(window, pid, Path.Combine(root, name + ".png"));
            }

            void SelectedLetter(string stage)
            {
                var sequence = GetClipboardSequenceNumber();
                Key(Keys.ControlKey, Keys.C);
                var timer = Stopwatch.StartNew();
                while (GetClipboardSequenceNumber() == sequence && timer.ElapsedMilliseconds < 800)
                    Thread.Sleep(15);
                RequireTarget();
                var fresh = GetClipboardSequenceNumber() != sequence;
                var exact = fresh && Clipboard.GetText() == "成";
                log($"copy={stage} changed={fresh} exact={exact}");
                if (!exact) throw new InvalidDataException("Expected a fresh copy of the selected character.");
            }
        }
    }
}
