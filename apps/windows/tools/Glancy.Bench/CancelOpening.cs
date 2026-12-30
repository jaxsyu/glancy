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
            // Size alone does not guarantee a chance to cancel. Keep the
            // original workload and delay only its first read on this volume.
            var slow = new byte[checked(input.Length * 6)];
            for (int i = 0; i < 6; ++i) input.CopyTo(slow, i * input.Length);
            const string query = "在文档中查找";
            bool finding = mode == "cancel-find-md";
            bool update = finding || mode == "cancel-update-md";
            int width = 920;
            bool launch = mode == "cancel-launch-md";
            var file = Path.Combine(root, SlowImage.DocumentName);
            var current = update ? Timings.Boundary(1) : slow;
            using (var stream = new FileStream(file, FileMode.CreateNew)) stream.Write(current);
            string caption = update ? Path.GetFileName(file) : "Glancy";
            string digest = Convert.ToHexString(SHA256.HashData(slow));
            log($"slowBytes={slow.Length} sha256={digest}");
            Process? process = null;
            Observer? observation = null;
            long start = 0;
            nint window = 0;
            int pid = 0;
            TimeSpan cpu = default;
            bool closing = false;
            try
            {
                if (update)
                {
                    Launch();
                    Ready();
                    Thread.Sleep(850);
                    if (finding)
                    {
                        Guard();
                        Resize(415);
                        var narrow = Main();
                        narrow.Key(Keys.ControlKey, Keys.F);
                        narrow.RequireFocus(query);
                        Desktop.Type(window, pid, "借阅记录");
                        narrow.WaitForText("1 / 1", 4000);
                        Thread.Sleep(400);
                    }
                    Main().Save(root, "01-before");
                    var staging = Path.Combine(root, "next.tmp");
                    using (var writer = new FileStream(staging, FileMode.CreateNew)) writer.Write(slow);
                    Guard();
                    Verify(file, current);
                    start = Stopwatch.GetTimestamp();
                    File.Replace(staging, file, null);
                    current = slow;
                }
                if (!launch && !update)
                {
                    NoOtherReaders();
                    process = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })
                        ?? throw new InvalidOperationException("Could not open the home window.");
                    pid = process.Id;
                    window = WaitForWindow(process, caption, 0, out _);
                    Thread.Sleep(900);
                    var empty = new WatchedWindow(window, pid, caption, new(510, 368));
                    empty.Check();
                    if (Desktop.Title(window) != caption ||
                        !string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Unexpected home window.");
                    empty.Save(root, "01-home");
                }
                Verify(file, slow);
                SlowImage.HoldDocument(root, digest, log, update ? null : Deliver, DuringRead);
                var main = Main();
                var reader = process!;
                var observer = observation!;
                Thread.Sleep(3500);
                if (launch)
                {
                    if (!reader.HasExited || reader.ExitCode != 0 || Desktop.Owned(window, pid))
                        throw new InvalidOperationException("The file-only reader did not exit normally.");
                    NoOtherReaders();
                    Verify(file, current);
                    File.Delete(file);
                    log("exit=0 loadingWindowClosed=True stableAfter3500=True");
                    return;
                }
                CheckResult();
                main.Save(root, "04-settled");
                observer.Stop();
                log($"peakPrivate={observer.PeakPrivate} peakWS={observer.PeakWorkingSet} " +
                    $"messageN={observer.Heartbeats} maxMessageMs={observer.MaxResponse:F2} " +
                    $"cpuFromBeforeClickMs={(reader.TotalProcessorTime - cpu).TotalMilliseconds:F1}");
                if (update)
                {
                    if (finding)
                    {
                        main.RequireFocus(query);
                        main.WaitForQuery("借阅记录", 1500);
                        main.Key(Keys.Escape);
                        Resize(920);
                        main = Main();
                    }
                    const string expected = "Coast-0097";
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
                closing = true;
                Desktop.Close(window, reader);
                Verify(file, current);
                File.Delete(file);
                NoOtherReaders();
                log($"exit=0 cancelledUpdate={update} stableAfter3500=True");
            }
            catch
            {
                if (closing || process == null || window == 0) throw;
                try
                {
                    if (!launch && !update && Desktop.Area(window).Size == new Size(510, 368))
                    {
                        var home = new WatchedWindow(window, pid, caption, new(510, 368));
                        home.Check();
                        if (Desktop.Title(window) != caption || process.HasExited ||
                            !string.Equals(process.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("Unexpected home.");
                        home.Save(root, "failure-home");
                        Verify(file, current);
                        home.Check();
                    }
                    else
                    {
                        Guard(allowCompleted: true);
                        Main().Save(root, "failure");
                        Verify(file, current);
                        Guard(allowCompleted: true);
                        if (width != 920) Resize(920);
                    }
                    Desktop.Close(window, process);
                    log("normalClose=True");
                }
                catch (Exception error) { log($"failureHandling={error.GetType().Name}"); }
                throw;
            }
            finally
            {
                process?.Dispose();
                observation?.Dispose();
            }

            WatchedWindow Main() => new(window, pid, caption, new Size(width, 710));

            void Resize(int target)
            {
                Desktop.Resize(window, pid, target);
                width = target;
                Thread.Sleep(580);
                Guard();
            }

            void Launch()
            {
                process = Start(file, out start);
                pid = process.Id;
                log($"loading pid={pid}");
            }

            void Deliver()
            {
                if (launch) { Launch(); return; }
                using var sender = Start(file, out start, process!, window);
                if (!sender.WaitForExit(3000) || sender.ExitCode != 0)
                    throw new InvalidOperationException("Home delivery failed.");
                log($"home pid={pid} senderExit=0");
            }

            void Ready()
            {
                var next = WaitForWindow(process!, caption, 0, out _);
                if (window != 0 && next != window)
                    throw new InvalidOperationException("The empty window was not reused.");
                window = next;
                Guard();
            }

            void DuringRead(long blocked)
            {
                if (!update) Ready();
                var main = Main();
                observation = new Observer(pid);
                observation.Follow(window);
                observation.Start();
                while (!CanCancel())
                {
                    if (Stopwatch.GetElapsedTime(blocked).TotalSeconds >= 4)
                        throw new TimeoutException("No delayed Cancel button was visible before release.");
                    Thread.Sleep(32);
                }
                log($"observedCancelMs={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1}");
                main.Save(root, "02-pending");
                if (finding)
                {
                    main.RequireFocus(query);
                    var field = main.Named(query, ControlType.Edit).Current.BoundingRectangle;
                    var cancel = main.Named("取消", ControlType.Button).Current.BoundingRectangle;
                    int top = Desktop.Area(window).Top;
                    log($"queryY={field.Top - top} cancelBottom={cancel.Bottom - top}");
                    if (field.IsEmpty || cancel.IsEmpty || field.Top - top < 630 || cancel.Bottom >= field.Top)
                        throw new InvalidOperationException("Expected the cancel action above bottom-docked search.");
                }
                var label = main.Named(update ? "正在更新文档，当前显示上次读取的内容。" : "正在打开…", ControlType.Text);
                if (label.Current.IsOffscreen || label.Current.BoundingRectangle.IsEmpty ||
                    main.Children(ControlType.Button).Any(b => b.Current.Name == "查看文件状态" && !b.Current.IsOffscreen))
                    throw new InvalidOperationException("Expected a single readable status and no secondary alert.");
                Guard();
                if (!CanCancel() || Stopwatch.GetElapsedTime(blocked).TotalSeconds >= 4)
                    throw new InvalidOperationException("Cancel no longer available within the delay.");
                cpu = process!.TotalProcessorTime;
                if (launch) observation.Stop();
                main.ClickPending("取消", "CancelLoad", launch);
                if (!launch)
                {
                    CheckResult();
                    main.Save(root, "03-cancelled");
                }
                var elapsed = Stopwatch.GetElapsedTime(blocked).TotalMilliseconds;
                log($"cancelledDuringReadMs={elapsed:F1}");
                if (elapsed >= 5000) throw new TimeoutException("Cancel did not finish before release.");
            }

            bool CanCancel() => Main().Children(ControlType.Button).Any(item =>
                item.Current.Name == "取消" && !item.Current.IsOffscreen && item.Current.IsEnabled);

            void CheckResult()
            {
                Guard();
                var main = Main();
                if (main.Children(ControlType.Button).Any(button =>
                    !button.Current.IsOffscreen && button.Current.Name is "取消" or "查看文件状态" or "重试"))
                    throw new InvalidOperationException("Pending action or error bar still visible.");
                if (!update)
                {
                    var hint = main.Named("将 Markdown 或 PDF 文件拖到这里", ControlType.Text).Current;
                    if (hint.IsOffscreen || hint.BoundingRectangle.IsEmpty)
                        throw new InvalidOperationException("The empty reader did not return.");
                }
            }

            void Guard(bool allowCompleted = false)
            {
                Main().Check();
                var reader = process!;
                if (reader.HasExited || !string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)
                    || !ExpectedTitle())
                    throw new InvalidOperationException("Unexpected reader image or document title.");

                bool ExpectedTitle()
                {
                    var title = Desktop.Title(window);
                    return !update && title == "Glancy" ||
                        (update || allowCompleted) && title == Path.GetFileName(file) + " — Glancy";
                }
            }
        }
    }
}
