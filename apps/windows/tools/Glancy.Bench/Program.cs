using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Glancy.Tests;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed record Sample(double Open, double Wheel, double Reverse);
    private const string Baseline = "39C457CB2551BF80E10108182560BF65C9B6AD38E466B07E07E3EF8C225A34D5";

    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            if (args is ["--isolated-desktop", "slow-image", var folder])
                return SlowImage.Run(folder);
            if (!Timings.ValidArguments(args))
            {
                Console.Error.WriteLine("Glancy.Bench --isolated-desktop cold-md|warm-md|cold-pdf|startup-md|startup-pdf|cycle-md|cycle-pdf|save-md|readonly-md|readonly-pdf|overlays-pdf|boundary-md|chapters-md|matches-md|marks-md|arrivals-md|panels-md|privacy-md|positions-md|seed-md|seed-pdf|resume-md|shell-md|pair-md|recent-pair|gaps-md|explorer-md|tables-md|architecture-md|quotes-md|colors-md|cancel-find-md|cancel-launch-md|cancel-open-md|cancel-update-md|depth-md|retention-md|deep-md|select-md|trace-md|wheel-md|find-md|language-md|pointer-language-md|layout-md|layout-pair-md|fresh-md|handler-md|hold-md|picker-md|multi-md|drop-md|relocate-md|relocate-load-md|frame-md|size-md|keyboard-md|long-path-md|keyboard-pdf|compact-md|compact-pdf|views-md pilot|full " +
                    "<reader.exe> <exe SHA256> <dll SHA256> <new output> [A0 mix-100k.md, startup-md pilot or wheel-md full --coastal, cycle-md/cancel-find-md/cancel-launch-md/cancel-open-md/cancel-update-md/depth-md/retention-md/deep-md/select-md/trace-md sample.md or find-md/views-md/language-md/pointer-language-md/layout-md/layout-pair-md/fresh-md/handler-md/hold-md/matches-md/picker-md/multi-md/drop-md/relocate-md/relocate-load-md/frame-md/size-md/keyboard-md/long-path-md/compact-md/explorer-md 方案.md or keyboard-pdf/compact-pdf 报告.pdf or tables-md 表格综合测试.md or architecture-md Glancy_架构设计.md or quotes-md 引用与分隔线.md or colors-md HTML 颜色.md or privacy-md/positions-md/seed-md/seed-pdf/resume-md --synthetic-history or shell-md --synthetic-upgrade or pair-md/recent-pair --synthetic-pair]");
                return 2;
            }
            if (!Application.SetHighDpiMode(HighDpiMode.PerMonitorV2) || !Environment.UserInteractive)
                throw new InvalidOperationException("Interactive x64 desktop required.");
            string exe = FixedPath(args[3]), root = FixedPath(args[6]);
            using var host = File.OpenRead(exe);
            using var assembly = File.OpenRead(Path.ChangeExtension(exe, ".dll"));
            if (!Timings.ValidReader(args[1], Path.GetFileName(exe)) || !Matches(host, args[4]) || !Matches(assembly, args[5]))
                throw new InvalidDataException("Verify the approved reader executable and assembly hashes.");
            if (Path.Exists(root)) throw new IOException("Use a fresh output directory.");
            NoOtherReaders();
            byte[]? trail = null, seats = null;
            var input = args[1] switch
            {
                "find-md" or "views-md" or "layout-pair-md" or "language-md" or "pointer-language-md" or "layout-md" or "fresh-md" or "handler-md" or "hold-md" or "matches-md" or "picker-md" or "multi-md" or "drop-md" or "relocate-md" or "relocate-load-md" or "frame-md" or "size-md" or "keyboard-md" or "long-path-md" or "compact-md" or "explorer-md" => Verified(FixedPath(args[7]), 3158, Plan),
                "seed-md" or "seed-pdf" or "resume-md" or "shell-md" or "pair-md" or "recent-pair" => Verified(UpgradePlan(root), 3158, Plan),
                "depth-md" or "retention-md" or "cancel-find-md" or "cancel-launch-md" or "cancel-open-md" or "cancel-update-md" or "cycle-md" or "deep-md" or "select-md" or "trace-md" => ReadLong(FixedPath(args[7]), out trail),
                "gaps-md" => Timings.Gaps(1),
                "chapters-md" => Timings.Chapters(1),
                "arrivals-md" or "panels-md" => SlowImage.Markdown(),
                "marks-md" or "privacy-md" or "positions-md" => Timings.Marks(),
                "keyboard-pdf" or "compact-pdf" => Verified(FixedPath(args[7]), 152641,
                    "C38B297B678FE70D45D09AEAAC5D846904EE41D0813109B8EAB04ACC29CE6D65"),
                "quotes-md" => Verified(FixedPath(args[7]), 2488,
                    "25782CFEEB0E39B9498674C46E51D89FDF0A451C274E9C125020A7350D84D725"),
                "colors-md" => Verified(FixedPath(args[7]), 1586,
                    "6EC17E57C2B90FAB45394931D0DDA4E4E2AB0BA45868DF7B4D74C145134DF80C"),
                "architecture-md" => Verified(FixedPath(args[7]), 80051,
                    "AC76941C0E26DFD9B16744FD71B3DFF77CCDEDA9D89BD80C9198E261CFEB24E3"),
                "tables-md" => ReadTables(FixedPath(args[7]), out seats),
                "boundary-md" or "readonly-md" => Timings.Boundary(1),
                "readonly-pdf" => PdfSamples.Booklet(false),
                "overlays-pdf" => PdfSamples.Simple("研发部 Q4 预算 6400 元"),
                "cycle-pdf" => PdfSamples.Journal(500, false),
                "cold-pdf" or "startup-pdf" => PdfSamples.Journal(50, true),
                "startup-md" or "wheel-md" when args[7] == "--coastal" => Timings.Markdown(),
                _ => args.Length == 8 ? BaselineCopy(FixedPath(args[7])) : Timings.Markdown()
            };
            Directory.CreateDirectory(root);
            using var log = new StreamWriter(Path.Combine(root, "trial.txt")) { AutoFlush = true };
            void Log(string line) { log.WriteLine(line); Console.WriteLine(line); }
            Log($"mode={args[1]} run={args[2]} os={Environment.OSVersion.Version} exe={args[4]} dll={args[5]}");
            Log($"bytes={input.Length} sha256={Convert.ToHexString(SHA256.HashData(input))} utc={DateTime.UtcNow:O}");
            try
            {
                var series = new Series(exe, root, args[1], input, Log);
                if (args[1] == "explorer-md")
                {
                    NoOtherReaders(name: "Glancy.Preview");
                    Desktop.ExplorerPreview(exe, root, input, Log);
                    NoOtherReaders(name: "Glancy.Preview");
                    NoOtherReaders();
                }
                else if (args[1] == "overlays-pdf")
                    series.PdfOverlays();
                else if (args[1] == "gaps-md")
                    series.ListSpacing();
                else if (args[1] == "recent-pair")
                    series.RecentPair(UpgradePlan(root));
                else if (args[1] == "pair-md")
                    series.PairReading(UpgradePlan(root));
                else if (args[1] == "shell-md")
                    series.ShellHistory(UpgradePlan(root));
                else if (args[1] is "seed-md" or "seed-pdf" or "resume-md")
                    series.InstalledReading(UpgradePlan(root), args[1] == "resume-md");
                else if (args[1] is "privacy-md" or "positions-md")
                    series.Privacy(args[2] == "full");
                else if (args[1] is "tables-md" or "architecture-md" or "quotes-md" or "colors-md")
                    series.TableViews(seats, args[2] == "full");
                else if (args[1] is "arrivals-md" or "panels-md")
                    series.Arrivals(args[2] == "full");
                else if (args[1] is "matches-md" or "chapters-md" or "marks-md")
                    series.RevisionSequence(args[2] == "full");
                else if (args[1] is "readonly-md" or "readonly-pdf")
                    series.ReadOnlyDocument(args[2] == "full");
                else if (args[1] == "wheel-md")
                    series.WheelTrace(args[2] == "full");
                else if (args[1] == "boundary-md")
                    series.CrossLayoutBoundary(args[2] == "full");
                else if (args[1] == "size-md")
                    series.SizeReading();
                else if (args[1] == "frame-md")
                    series.FrameReading();
                else if (args[1] is "relocate-md" or "relocate-load-md")
                    series.RelocateDocument();
                else if (args[1] == "drop-md")
                    series.DropDocument();
                else if (args[1] == "multi-md")
                    series.OpenBatch();
                else if (args[1] == "picker-md")
                    series.OpenFromHome(args[2] == "full");
                else if (args[1] is "compact-md" or "compact-pdf")
                    series.CompactHeader();
                else if (args[1] is "keyboard-md" or "long-path-md" or "keyboard-pdf")
                    series.KeyboardReading(args[2] == "full");
                else if (args[1] is "layout-pair-md")
                    series.LayoutPair();
                else if (args[1] is "language-md" or "pointer-language-md" or "layout-md" or "fresh-md" or "handler-md" or "hold-md")
                    series.SettingsViews(args[2] == "full");
                else if (args[1] == "views-md")
                    series.Views(args[2] == "full");
                else if (args[1] == "find-md")
                    series.FindFocus(args[2] == "full");
                else if (args[1] is "cancel-find-md" or "cancel-launch-md" or "cancel-open-md" or "cancel-update-md")
                    series.CancelOpening();
                else if (args[1] == "retention-md")
                    series.Retention(trail!);
                else if (args[1] is "depth-md" or "deep-md" or "select-md" or "trace-md")
                    series.DeepRead(trail!, args[2] == "full");
                else if (args[1] is "cycle-md" or "cycle-pdf")
                    series.Cycle(args[2] == "full" ? 20 : 2, trail);
                else if (args[1] == "save-md")
                    series.Saves(args[2] == "full");
                else series.Measure(args[2] == "full" ? Timings.FullCount : 3);
                Log($"cleanExit utc={DateTime.UtcNow:O}");
                return 0;
            }
            catch (Exception error)
            {
                // Keep the failure next to the frames even if the reader
                // outlives a test host that is waiting for redirected output.
                log.WriteLine($"STOP {error.GetType().Name} {error.Message}");
                throw;
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"STOP {error.GetType().Name} {error.Message}");
            return 1;
        }
    }

    internal static string FixedPath(string input)
    {
        if (!Path.IsPathFullyQualified(input) || !char.IsAsciiLetter(input[0]) || input[1] != ':')
            throw new ArgumentException("Use an absolute path on a local drive.");
        var path = Path.GetFullPath(input);
        if (new DriveInfo(path).DriveType != DriveType.Fixed)
            throw new ArgumentException("Use a fixed local drive.");
        return path;
    }

    private static bool Matches(Stream file, string hash) =>
        Convert.ToHexString(SHA256.HashData(file)).Equals(hash, StringComparison.OrdinalIgnoreCase);

    private static byte[] BaselineCopy(string file)
    {
        if (new FileInfo(file).Length != 102400) throw new InvalidDataException("Expected the A0 fixture.");
        var data = File.ReadAllBytes(file);
        if (Convert.ToHexString(SHA256.HashData(data)) != Baseline)
            throw new InvalidDataException("Unexpected A0 digest.");
        return data;
    }

    private static void NoOtherReaders(Process? anchor = null, string name = "Glancy")
    {
        using var current = Process.GetCurrentProcess();
        bool found = false, unexpected = false;
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                if (p.SessionId != current.SessionId) continue;
                if (p.Id == anchor?.Id) found = true;
                else unexpected = true;
            }
        }
        if (unexpected || (anchor != null && (!found || anchor.HasExited)))
            throw new InvalidOperationException("Unexpected readers in this test session.");
    }

    private sealed partial class Series(string exe, string root, string mode, byte[] input, Action<string> log)
    {
        private static double Ms(long a, long b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds;

        private string CopyPath(int index)
        {
            string ext = mode is "cold-pdf" or "cycle-pdf" or "startup-pdf" ? "pdf" : "md";
            return Path.Combine(root, $"海图 ({index:D2}).{ext}");
        }

        private string Write(int index)
        {
            var file = CopyPath(index);
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(input);
            return file;
        }

        private void RemoveCopy(string file)
        {
            if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(input))
                throw new InvalidDataException("Changed sample after close.");
            File.Delete(file);
        }

        private Process Start(string file, out long start, Process? anchor = null, nint excluded = 0)
        {
            NoOtherReaders(anchor);
            if (anchor != null) Desktop.Check(excluded, anchor.Id);
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { file } };
            if (mode is "startup-md" or "startup-pdf")
            {
                NoOtherReaders(name: "Glancy.Startup");
                info.RedirectStandardOutput = true;
            }
            start = Stopwatch.GetTimestamp();
            if (mode is "trace-md" or "wheel-md" or "depth-md")
            {
                NoOtherReaders(name: "Glancy.Diag");
                info.ArgumentList.Add("--segmented");
            }
            return Process.Start(info) ?? throw new InvalidOperationException("Unable to deliver file.");
        }

        private nint WaitForWindow(Process owner, string file, nint excluded, out long visible, Observer? observer = null)
        {
            long t = Stopwatch.GetTimestamp();
            visible = 0;
            while (Stopwatch.GetElapsedTime(t).TotalSeconds < 15)
            {
                if (owner.HasExited) throw new InvalidOperationException("Reader exited before showing the document.");
                var active = Desktop.GetForegroundWindow();
                if (visible == 0 && active != 0 && active != excluded && Desktop.Owned(active, owner.Id))
                {
                    visible = Stopwatch.GetTimestamp();
                    observer?.Follow(active);
                }
                var window = Desktop.Candidate(owner.Id, excluded, Path.GetFileName(file));
                if (window != 0)
                {
                    if (visible == 0) visible = Stopwatch.GetTimestamp();
                    observer?.Follow(window);
                    return window;
                }
                Thread.Sleep(1);
            }
            owner.Refresh();
            var main = owner.MainWindowHandle;
            bool visibleMain = main != 0 && main != excluded && Desktop.Owned(main, owner.Id);
            bool titled = visibleMain && Desktop.Titled(main, Path.GetFileName(file));
            var message = "No foreground window titled for the requested sample. " +
                $"pid={owner.Id} foregroundSeen={visible != 0} mainVisible={visibleMain} mainTitled={titled}";
            log($"windowTimeout {message}");
            throw new TimeoutException(message);
        }

        internal void Measure(int count)
        {
            bool warm = mode == "warm-md";
            var first = Write(0);
            using var calibration = Start(first, out _);
            nint window = WaitForWindow(calibration, first, 0, out _);
            using var pixels = new ReaderPixels(window);
            log($"calibration pid={calibration.Id} sample={Path.GetFileName(first)}");
            try
            {
                pixels.Calibrate(window, calibration.Id, root);
                log($"control={pixels.Window.Width}x{pixels.Window.Height} dpi={pixels.Dpi} wheelLines={SystemInformation.MouseWheelScrollLines}");
                if (warm)
                {
                    // The new HWND and title can precede its DWM frame. Never
                    // leave identical pixels behind a window being timed.
                    Desktop.Wheel(window, calibration.Id, -120, pixels.Center);
                    pixels.Await(window, calibration.Id, pixels.Below, "keep open");
                    ReaderPixels.Save(window, calibration.Id, Path.Combine(root, "anchor.png"));
                }
            }
            catch
            {
                FailedMeasurement(window, calibration, first);
                throw;
            }
            if (!warm) Desktop.Close(window, calibration);
            var rows = new List<Sample>(count);
            log("n,visibleMs,captionMs,bodyMs,firstMs,reverseMs,peakPrivate,peakWS,idlePrivate,idleWS,handles,cpuMs,maxMessageMs,messageN,closeMs");
            for (int i = 1; i <= count; i++)
            {
                var file = Write(i);
                if (warm) pixels.Await(window, calibration.Id, pixels.Below, "anchor before launch");
                rows.Add(MeasureOne(i, pixels, file, warm ? calibration : null, warm ? window : 0));
                RemoveCopy(file);
            }
            if (warm) Desktop.Close(window, calibration);
            RemoveCopy(first);
            NoOtherReaders();
            log($"n={rows.Count} maxCaptureIntervalMs={pixels.Gap:F2}");
            if (rows.Count != Timings.FullCount) return;
            Report("open", rows.Select(r => r.Open));
            Report("first", rows.Select(r => r.Wheel));
            Report("reverse", rows.Select(r => r.Reverse));

            void Report(string name, IEnumerable<double> values)
            {
                var (p95, max) = Timings.Summary(values);
                log($"{name} p95={p95:F2} max={max:F2}");
            }
        }

        // Preserve the first error even if the display or process changed.
        // Never activate a window, cross to an unrelated process, or force exit.
        private void FailedMeasurement(nint window, Process owner, string file, nint anchor = 0, byte[]? expected = null,
            (string Path, byte[] Bytes)? keeper = null, string screenshot = "failure.png", bool alreadyClosing = false, bool frame = false)
        {
            int pid = owner.Id;
            log($"measurementFailure pid={pid} sample={Path.GetFileName(file)}");
            try
            {
                if (!Active()) return;
                if (frame && Desktop.IsZoomed(window))
                    ReaderPixels.Maximized(window, pid, Path.GetFileName(file), Path.Combine(root, screenshot));
                else
                    ReaderPixels.Save(window, pid, Path.Combine(root, screenshot));
                if (alreadyClosing) return;
                Verify(file, expected ?? input);
                if (!Active()) return;
                Desktop.Close(window, owner, anchor);
                log($"normalClose pid={pid} anchorKept={anchor != 0}");
                if (anchor == 0) return;
                var (first, bytes) = keeper ?? (CopyPath(0), input);
                Verify(first, bytes);
                if (!SameOwner() || Desktop.Candidate(pid, 0, Path.GetFileName(first)) != anchor) return;
                Desktop.Close(anchor, owner);
                log($"anchorExit pid={pid} code={owner.ExitCode}");
            }
            catch (Exception error) { log($"failureHandling={error.GetType().Name}"); }

            bool SameOwner() => !owner.HasExited && string.Equals(owner.MainModule?.FileName, exe,
                StringComparison.OrdinalIgnoreCase);
            bool Active() => window != 0 && SameOwner() && Desktop.Candidate(pid, anchor, Path.GetFileName(file)) == window;
        }

        private Sample MeasureOne(int index, ReaderPixels pixels, string file, Process? anchor, nint excluded)
        {
            var cpuBefore = anchor?.TotalProcessorTime ?? TimeSpan.Zero;
            using var sender = Start(file, out long start, anchor, excluded);
            var owner = anchor ?? sender;
            using var observation = new Observer(owner.Id);
            observation.Start();
            var window = WaitForWindow(owner, file, excluded, out long visible, observation);
            long caption = Stopwatch.GetTimestamp();
            long body, down, back, first, reverse;
            try
            {
                pixels.PointAtDocument(window, owner.Id);
                body = pixels.Await(window, owner.Id, pixels.Top, "open");
                down = Stopwatch.GetTimestamp();
                Desktop.Wheel(window, owner.Id, -120, pixels.Center);
                first = pixels.Await(window, owner.Id, pixels.Below, "wheel");
                back = Stopwatch.GetTimestamp();
                Desktop.Wheel(window, owner.Id, 120, pixels.Center);
                reverse = pixels.Await(window, owner.Id, pixels.Top, "reverse");
                Thread.Sleep(680);
                pixels.Await(window, owner.Id, pixels.Top, "settled");
                if (index == 1) ReaderPixels.Save(window, owner.Id, Path.Combine(root, "first-return.png"));
            }
            catch (Exception original)
            {
                log($"measurement={original.GetType().Name} {original.Message}");
                // End polling before closing the reader. An observer error
                // during teardown must not replace the first frame failure.
                try { observation.Stop(); }
                catch (Exception error) { log($"polling={error.GetType().Name} {error.Message}"); }
                FailedMeasurement(window, owner, file, excluded);
                throw;
            }
            observation.Stop();
            if (anchor != null && (!sender.WaitForExit(5000) || sender.ExitCode != 0))
                throw new InvalidOperationException("Warm submission did not exit successfully.");
            owner.Refresh();
            var cpu = (owner.TotalProcessorTime - cpuBefore).TotalMilliseconds;
            var row = new Sample(Ms(start, body), Ms(down, first), Ms(back, reverse));
            string metrics = $"{index},{Ms(start, visible):F2},{Ms(start, caption):F2},{row.Open:F2}," +
                $"{row.Wheel:F2},{row.Reverse:F2},{observation.PeakPrivate},{observation.PeakWorkingSet}," +
                $"{owner.PrivateMemorySize64},{owner.WorkingSet64},{owner.HandleCount},{cpu:F2}," +
                $"{observation.MaxResponse:F2},{observation.Heartbeats}";
            long close = Stopwatch.GetTimestamp();
            Desktop.Close(window, owner, excluded);
            log($"{metrics},{Stopwatch.GetElapsedTime(close).TotalMilliseconds:F2}");
            if (mode is "startup-md" or "startup-pdf") RecordStages(sender, index, start, close);
            return row;
        }

        private void RecordStages(Process child, int index, long start, long close)
        {
            // Stopwatch on Windows uses the same performance counter across processes.
            // The child only writes fixed labels and ticks on exit, never file names.
            var stages = new Dictionary<string, long>();
            while (child.StandardOutput.ReadLine() is { } line)
            {
                if (line.Split(' ') is not [var key, var value] || key.Length is < 1 or > 24 ||
                    !key.All(char.IsAsciiLetter) || !long.TryParse(value, out long tick) ||
                    tick < start || tick > close || !stages.TryAdd(key, tick))
                    throw new InvalidDataException("Invalid startup report.");
                log($"stage n={index} {key}={Ms(start, tick):F2}");
            }
            if (!stages.ContainsKey("main") || !stages.ContainsKey("commit") || !stages.ContainsKey("render"))
                throw new InvalidDataException("Incomplete startup report.");
        }
    }
}
