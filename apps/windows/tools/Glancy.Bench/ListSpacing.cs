using System.Security.Cryptography;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void ListSpacing()
        {
            var file = Write(1);
            var current = input;
            using var reader = Start(file, out _);
            nint window = 0;
            bool closing = false;
            try
            {
                window = WaitForWindow(reader, file, 0, out _);
                var main = new WatchedWindow(window, reader.Id, Path.GetFileName(file), new Size(920, 710));
                Thread.Sleep(1200);
                main.Save(root, "01-normal");
                var next = Timings.Gaps(7);
                using (var staging = new FileStream(file + ".next", FileMode.CreateNew)) staging.Write(next);
                main.Check();
                Verify(file, input);
                Verify(file + ".next", next);
                File.Replace(file + ".next", file, null);
                current = next;
                log($"revision={Convert.ToHexString(SHA256.HashData(next))}");
                Thread.Sleep(1800);
                main.Save(root, "02-extra");
                main.Key(Keys.ControlKey, Keys.A);
                uint sequence = GetClipboardSequenceNumber();
                main.Key(Keys.ControlKey, Keys.C);
                main.Check();
                if (sequence == GetClipboardSequenceNumber() ||
                    Clipboard.GetText().Replace("\r\n", "\n") != "1. 北岸\n2. 夜读\n下一段文字")
                    throw new InvalidDataException("Expected three copied lines without layout spacing.");
                main.Save(root, "03-all");
                Verify(file, current);
                main.Check();
                closing = true;
                Desktop.Close(window, reader);
                Verify(file, current);
                File.Delete(file);
                log("copyExact=True exit=0");
            }
            catch
            {
                FailedMeasurement(window, reader, file, expected: current, alreadyClosing: closing);
                throw;
            }
        }
    }
}
