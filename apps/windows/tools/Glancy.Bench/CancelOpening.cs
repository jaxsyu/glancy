using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        internal void CancelOpening()
        {
            // Long enough for the delayed status button, with no hooks or
            // special scheduling inside the release reader.
            var slow = new byte[checked(input.Length * 6)];
            for (int i = 0; i < 6; ++i) input.CopyTo(slow, i * input.Length);
            bool update = mode == "cancel-update-md";
            var file = CopyPath(1);
            var current = update ? Timings.Boundary(1) : slow;
            using (var stream = new FileStream(file, FileMode.CreateNew)) stream.Write(current);
            string caption = update ? Path.GetFileName(file) : "Glancy";
            log($"slowBytes={slow.Length} sha256={Convert.ToHexString(SHA256.HashData(slow))}");
            using var reader = Start(file, out var start);
            int pid = reader.Id;
            log($"loading pid={pid}");
            nint window = WaitForWindow(reader, caption, 0, out _);
            var main = new WatchedWindow(window, pid, caption, new Size(920, 710));
            try
            {
                Guard();
                if (update)
                {
                    Thread.Sleep(850);
                    main.Save(root, "01-before");
                    var staging = Path.Combine(root, "next.tmp");
                    using (var writer = new FileStream(staging, FileMode.CreateNew)) writer.Write(slow);
                    Guard();
                    Verify(file, current);
                    start = Stopwatch.GetTimestamp();
                    File.Replace(staging, file, null);
                    current = slow;
                }
                using var observer = new Observer(pid);
                observer.Follow(window);
                observer.Start();
                while (!CanCancel())
                {
                    if (Stopwatch.GetElapsedTime(start).TotalSeconds > 6)
                        throw new TimeoutException("No delayed Cancel button was visible.");
                    Thread.Sleep(32);
                }
                log($"observedCancelMs={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1}");
                main.Save(root, "02-pending");
                Guard();
                if (!CanCancel()) throw new InvalidOperationException("Cancel no longer available.");
                var cpu = reader.TotalProcessorTime;
                main.Click("取消");
                CheckResult();
                main.Save(root, "03-cancelled");
                Thread.Sleep(3500);
                CheckResult();
                main.Save(root, "04-settled");
                observer.Stop();
                log($"peakPrivate={observer.PeakPrivate} peakWS={observer.PeakWorkingSet} " +
                    $"messageN={observer.Heartbeats} maxMessageMs={observer.MaxResponse:F2} " +
                    $"cpuFromBeforeClickMs={(reader.TotalProcessorTime - cpu).TotalMilliseconds:F1}");
                if (update)
                {
                    const string query = "在文档中查找", expected = "Coast-0097";
                    main.Key(Keys.ControlKey, Keys.F);
                    main.RequireFocus(query);
                    PrepareQueryClipboard(main, pid);
                    main.RequireFocus(query);
                    Desktop.Type(window, pid, expected.ToLowerInvariant());
                    main.WaitForText("1 / 1", 4000);
                    main.Save(root, "05-old-hit");
                    CopyQueryHit(main, pid, expected);
                }
                Guard();
                Verify(file, current);
            }
            catch
            {
                try
                {
                    Guard();
                    main.Save(root, "failure");
                    Verify(file, current);
                    Guard();
                    Desktop.Close(window, reader);
                    log("normalClose=True");
                }
                catch (Exception error) { log($"failureHandling={error.GetType().Name}"); }
                throw;
            }
            Desktop.Close(window, reader);
            Verify(file, current);
            File.Delete(file);
            NoOtherReaders();
            log($"exit=0 cancelledUpdate={update} stableAfter3500=True");

            bool CanCancel() => main.Children(ControlType.Button).Any(item =>
                item.Current.Name == "取消" && !item.Current.IsOffscreen && item.Current.IsEnabled);

            void CheckResult()
            {
                Guard();
                if (CanCancel()) throw new InvalidOperationException("Cancel still visible.");
                if (!update) main.RequireText("将 Markdown 或 PDF 文件拖到这里");
            }

            void Guard()
            {
                main.Check();
                if (reader.HasExited || !string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)
                    || !update && Desktop.Titled(window, Path.GetFileName(file)))
                    throw new InvalidOperationException("Unexpected reader image or document title.");
            }
        }
    }
}
