using System.Security.Cryptography;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // Switch strategy twice in the same window. A changed neighbouring
        // line distinguishes a restored anchor from an unchanged old frame.
        internal void CrossLayoutBoundary(bool full)
        {
            const string anchor = "Coast-0096";
            var file = Write(1);
            var current = input;
            using var owner = Start(file, out _);
            int pid = owner.Id;
            log($"boundary pid={pid}");
            nint window = WaitForWindow(owner, file, 0, out _);
            try
            {
                Guard();
                using var pixels = new ReaderPixels(window, finder: true);
                pixels.PointAtDocument(window, pid);
                Thread.Sleep(850);
                Key(Keys.ControlKey, Keys.F);
                Desktop.Type(window, pid, "coast-0096");
                Observe("01-short");
                Switch("02-long", Timings.Boundary(2));
                if (full)
                {
                    Switch("03-broken", [0xff, 0xff, 0x80]);
                    Switch("04-empty", []);
                }
                Switch("05-restored", Timings.Boundary(3));
                Key(Keys.ControlKey, Keys.A);
                Desktop.Type(window, pid, "revision-3");
                CopyMatch(window, pid, "Revision-3");
                log("lastRevision=True");
                Key(Keys.Escape);
                Key(Keys.ControlKey, Keys.End);
                Shot("06-end");
                Key(Keys.ControlKey, Keys.Home);
                Shot("07-home");
            }
            catch
            {
                FailedMeasurement(window, owner, file, expected: current);
                throw;
            }
            Desktop.Close(window, owner);
            Verify(file, current);
            File.Delete(file);
            log("exit=0 verify same anchor and revision labels in frames");

            void Guard()
            {
                Desktop.Check(window, pid);
                var box = Desktop.Area(window);
                if (!Desktop.Titled(window, Path.GetFileName(file)) ||
                    box.Size != new Size(920, 710) || Desktop.GetDpiForWindow(window) != 96 ||
                    !Screen.FromHandle(window).WorkingArea.Contains(box))
                    throw new InvalidOperationException("Unexpected title or geometry.");
            }

            void Key(params Keys[] keys)
            {
                Guard();
                Desktop.Keys(window, pid, keys);
                Thread.Sleep(280);
                Guard();
            }

            void Shot(string name)
            {
                Guard();
                ReaderPixels.Save(window, pid, Path.Combine(root, name + ".png"));
            }

            void Observe(string phase)
            {
                Thread.Sleep(1250);
                Shot(phase);
                CopyMatch(window, pid, anchor);
                log($"phase={phase} anchor={anchor} bytes={current.Length} sha256={Convert.ToHexString(SHA256.HashData(current))}");
            }

            void Switch(string phase, byte[] next)
            {
                Guard();
                Verify(file, current);
                string replacement = file + ".next";
                using (var stream = new FileStream(replacement, FileMode.CreateNew)) stream.Write(next);
                File.Replace(replacement, file, null);
                current = next;
                Observe(phase);
            }
        }
    }
}
