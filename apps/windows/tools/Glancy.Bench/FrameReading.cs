namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void FrameReading()
        {
            const string caption = "方案.md";
            var file = Path.Combine(root, caption);
            using (var writer = new FileStream(file, FileMode.CreateNew)) writer.Write(input);
            using var reader = Start(file, out _);
            var pid = reader.Id;
            var window = WaitForWindow(reader, file, 0, out _);
            log($"frame pid={pid}");
            try
            {
                Thread.Sleep(1100);
                Desktop.Check(window, pid, caption, new Size(920, 710));
                var normal = Desktop.Frame(window, pid, caption, false);
                Desktop.Hover(window, pid, normal.Size, new Point(normal.Width - 69, 26));
                ReaderPixels.Save(window, pid, Path.Combine(root, "00-maximize-hover.png"));
                Desktop.CaptionButton(window, pid, caption, normal, false);
                var work = Desktop.Frame(window, pid, caption, true);
                log($"maximized={work.Size} dpi=96");
                var start = Shot("01-maximized");
                var left = Scroll("02-left", 35, -120);
                var back = Scroll("03-left-return", 35, 120);
                var right = Scroll("04-right", work.Width - 35, -120);
                var top = Scroll("05-right-return", work.Width - 35, 120);
                if (start == left || start != back || left != right || start != top)
                    throw new InvalidDataException("Different displacement or return at a page margin.");

                Guard();
                Desktop.CaptionButton(window, pid, caption, work, true);
                if (Desktop.Frame(window, pid, caption, false) != normal)
                    throw new InvalidDataException("Restore did not return to the normal frame.");
                ReaderPixels.Save(window, pid, Path.Combine(root, "06-restored.png"));
                var restored = new WatchedWindow(window, pid, caption, normal.Size);
                restored.Key(Keys.ControlKey, Keys.F);
                restored.RequireFocus("在文档中查找");
                Desktop.CancelCaption(window, pid, caption, normal);
                restored.Save(root, "07-cancel");
                restored.RequireFocus("在文档中查找");
                log("cancelOnReleaseOutside=True findFocusKept=True");
                restored.Key(Keys.Escape);
                restored.Check();
                Desktop.Close(window, reader);
                log("bothMargins=True sameDisplacement=True exactReturn=True normalRestored=True exit=0");

                void Guard()
                {
                    if (reader.HasExited || Desktop.Frame(window, pid, caption, true) != work)
                        throw new InvalidOperationException("Lost maximized reader.");
                }
                string Shot(string label)
                {
                    Guard();
                    var fingerprint = ReaderPixels.Maximized(window, pid, caption, Path.Combine(root, label + ".png"));
                    log($"phase={label} body={fingerprint}");
                    return fingerprint;
                }
                string Scroll(string label, int x, int delta)
                {
                    Guard();
                    var at = new Point(work.Left + x, work.Top + work.Height / 2);
                    Cursor.Position = at;
                    Thread.Sleep(100);
                    Guard();
                    Desktop.Wheel(window, pid, delta, at);
                    Thread.Sleep(580);
                    return Shot(label);
                }
            }
            catch
            {
                FailedMeasurement(window, reader, file, frame: true);
                throw;
            }
            RemoveCopy(file);
        }
    }
}
