using System.Security.Cryptography;
using System.Windows.Automation;
using Glancy.Tests;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void PdfOverlays()
        {
            Inspect("01-mixed", input, "研发部 Q4 预算 6400 元");
            Inspect("02-blue", PdfSamples.Simple("6400", supplied: true), "6400");
            Inspect("03-highlight", PdfSamples.Highlight(), "Budget 72846");

            void Inspect(string name, byte[] bytes, string expected)
            {
                var file = Path.Combine(root, name + ".pdf");
                using (var output = new FileStream(file, FileMode.CreateNew)) output.Write(bytes);
                log($"sample={name} bytes={bytes.Length} sha256={Convert.ToHexString(SHA256.HashData(bytes))}");
                using var reader = Start(file, out _);
                int pid = reader.Id;
                nint window = 0;
                bool closing = false;
                try
                {
                    window = WaitForWindow(reader, file, 0, out _);
                    var main = new WatchedWindow(window, pid, Path.GetFileName(file), new Size(920, 710));
                    Thread.Sleep(1200);
                    // The fixture is 612 pt wide in a 920 DIP window with two 19 DIP margins.
                    main.Key(Keys.ControlKey, Keys.D0);
                    main.Named("缩放 144%", ControlType.Button);
                    main.Save(root, name + "-width");
                    main.Key(Keys.ControlKey, Keys.F);
                    PrepareQueryClipboard(main, pid);
                    main.RequireFocus("在文档中查找");
                    string query = expected.ToLowerInvariant();
                    Desktop.Type(window, pid, query);
                    main.WaitForQuery(query, 3000);
                    main.WaitForText("1 / 1", 5000);
                    CopyQueryHit(main, pid, expected, pdf: true);
                    main.Save(root, name + "-hit");
                    main.Key(Keys.ControlKey, Keys.Oemplus);
                    Thread.Sleep(700);
                    main.Named("缩放 154%", ControlType.Button);
                    main.RequireText("1 / 1");
                    main.Save(root, name + "-zoom");
                    CopyQueryHit(main, pid, expected, pdf: true);
                    main.Key(Keys.Escape);
                    main.Save(root, name + "-clear");
                    Verify(file, bytes);
                    main.Check();
                    closing = true;
                    Desktop.Close(window, reader);
                    Verify(file, bytes);
                    log($"sample={name} fit=144 manual=154 twoExactCopies=True unchanged=True exit={reader.ExitCode}");
                    File.Delete(file);
                }
                catch
                {
                    FailedMeasurement(window, reader, file, expected: bytes, alreadyClosing: closing);
                    throw;
                }
            }
        }
    }
}
