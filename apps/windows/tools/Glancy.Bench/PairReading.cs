using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Program
{
    private sealed partial class Series
    {
        // The handoff fixtures stay immutable. Every replacement, including
        // the relative target, happens inside this trial's fresh directory.
        internal void PairReading(string source)
        {
            var original = Path.Combine(Path.GetDirectoryName(source)!, "资料", "报告.pdf");
            var longPdf = Verified(original, 152641, "C38B297B678FE70D45D09AEAAC5D846904EE41D0813109B8EAB04ACC29CE6D65");
            var shortPdf = new byte[124755];
            using (var embedded = typeof(Series).Assembly.GetManifestResourceStream("short-report.pdf")!)
            {
                if (embedded.Length != shortPdf.Length) throw new InvalidDataException("Expected a 40-page sample.");
                embedded.ReadExactly(shortPdf);
            }
            if (Convert.ToHexString(SHA256.HashData(shortPdf)) != "42D064E5D630D2C231AEC115734B177E0497E6E6B14DD00C157B905DF36AAE93")
                throw new InvalidDataException("Unexpected shorter report.");
            var plan = Path.Combine(root, "方案.md");
            var subfolder = Directory.CreateDirectory(Path.Combine(root, "资料"));
            var report = Path.Combine(subfolder.FullName, "报告.pdf");
            var md = input;
            var pdf = longPdf;
            Write(plan, md);
            Write(report, pdf);
            int? firstRow = null;
            string? zoom = null;
            Session(false);
            Session(true);
            Verify(source, input);
            Verify(original, longPdf);
            NoOtherReaders();
            Verify(plan, md);
            Verify(report, pdf);
            File.Delete(plan);
            File.Delete(report);
            Directory.Delete(subfolder.FullName);
            log("pair=True originalsUnchanged=True");

            static void Write(string path, byte[] bytes)
            {
                using var writer = new FileStream(path, FileMode.CreateNew);
                writer.Write(bytes);
            }

            void Replace(string path, ref byte[] current, byte[] next)
            {
                var staging = path + ".next";
                Write(staging, next);
                Verify(staging, next);
                Verify(path, current);
                File.Replace(staging, path, null);
                current = next;
                Verify(path, current);
                log($"revision={Path.GetFileName(path)} bytes={next.Length} sha256={Convert.ToHexString(SHA256.HashData(next))}");
            }

            void Session(bool resume)
            {
                Verify(plan, md);
                Verify(report, pdf);
                using var reader = Start(plan, out _);
                int pid = reader.Id;
                log($"resume={resume} pid={pid}");
                var home = WaitForWindow(reader, plan, 0, out _);
                var page = new WatchedWindow(home, pid, Path.GetFileName(plan), new(920, 710));
                WatchedWindow? target = null, settings = null;
                var closing = false;
                try
                {
                    Thread.Sleep(1200);
                    if (!resume)
                    {
                        Remember(true);
                        Find(page, "维护成本", "1 / 2", "02-cost");
                        Open("03-source");
                        Page(1, 44, "04-new");
                        target!.Key(Keys.ControlKey, Keys.G);
                        target.RequireFocus("页码，共 44 页");
                        Desktop.Type(target.Handle, pid, "４２");
                        Thread.Sleep(300);
                        target.Key(Keys.Enter);
                        Thread.Sleep(720);
                        Page(42, 44, "05-manual");
                        Find(target, "维护成本", "1 / 1", "06-maintenance");
                        Find(target, "3,200", "1 / 2", "07-price");
                        var before = Zoom();
                        target.Key(Keys.ControlKey, Keys.Oemplus);
                        Thread.Sleep(880);
                        Page(42, 44, "08-zoom");
                        zoom = Zoom();
                        if (!before.EndsWith('%') || !int.TryParse(before.AsSpan(3, before.Length - 4), out var fit) ||
                            zoom != $"缩放 {fit + 10}%")
                            throw new InvalidDataException("Manual zoom did not increase by ten percentage points.");
                        log($"zoom={before} -> {zoom}");
                        var revised = "# 增补一\n\n新增第一段。\n\n# 增补二\n\n新增第二段。\n\n" + Encoding.UTF8.GetString(input);
                        BehindReport(Encoding.UTF8.GetBytes(revised));
                        Back();
                        Open("09-return", reuse: true);
                        Page(42, 44, "10-reused");
                        CloseReport();
                        Open("11-close");
                        Page(42, 44, "12-reopened");
                        CloseReport();
                    }
                    else
                    {
                        Open("13-restarted");
                        Page(42, 44, "14-restored");
                        Swap(shortPdf, 40, "15-short");
                        Swap(longPdf, 44, "16-long");
                        var link = Encoding.UTF8.GetString(md);
                        const string end = "报告.pdf)";
                        if (!link.Contains(end, StringComparison.Ordinal)) throw new InvalidDataException("Missing link.");
                        BehindReport(Encoding.UTF8.GetBytes(link.Replace(end, "报告.pdf#page=42)")));
                        Back();
                        Open("17-explicit", reuse: true);
                        Page(42, 44, "18-jumped");
                        BehindReport(Encoding.UTF8.GetBytes(link.Replace(end, "报告.pdf#page=99)")));
                        Back();
                        Open("19-invalid", reuse: true);
                        target!.RequireText("链接页码超出范围，共 44 页。");
                        Page(42, 44, "20-kept");
                        CloseReport();
                        Remember(false);
                    }
                    Guard(page);
                    closing = true;
                    Desktop.Close(home, reader);
                    log($"exit=0 resume={resume}");
                }
                catch
                {
                    if (closing || reader.HasExited) throw;
                    log($"pairFailure resume={resume} pid={pid}");
                    if (settings != null && Desktop.GetForegroundWindow() == settings.Handle)
                    {
                        settings.Save(root, "failure-settings");
                        page.ReturnFrom(settings, log);
                    }
                    if (target != null && Desktop.Candidate(pid, home, Path.GetFileName(report)) == target.Handle)
                        FailedMeasurement(target.Handle, reader, report, home, pdf, (plan, md));
                    else if (Desktop.Candidate(pid, 0, Path.GetFileName(plan)) == home)
                    {
                        if (target != null && Desktop.Owned(target.Handle, pid))
                            FailedMeasurement(home, reader, plan, target.Handle, md, (report, pdf));
                        else
                            FailedMeasurement(home, reader, plan, expected: md);
                    }
                    throw;
                }

                void Guard(WatchedWindow active)
                {
                    active.Check();
                    if (reader.HasExited || !string.Equals(reader.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase) ||
                        Desktop.Title(active.Handle) != Path.GetFileName(active == page ? plan : report) + " — Glancy")
                        throw new InvalidOperationException("Unexpected paired reader or title.");
                    NoOtherReaders(reader);
                    Verify(plan, md);
                    Verify(report, pdf);
                }

                void Remember(bool enable)
                {
                    const string toggle = "记住阅读位置";
                    Guard(page);
                    page.Key(Keys.ControlKey, Keys.Oemcomma);
                    settings = new(WaitForWindow(reader, "设置", home, out _), pid, "设置", new(612, 532));
                    settings.Key(Keys.Right);
                    settings.Key(Keys.Right);
                    settings.RequireFocus("设置 隐私");
                    settings.RequireToggle("记录最近打开的文档", true);
                    settings.RequireToggle("自动加载远程图片", false);
                    settings.RequireToggle(toggle, !enable);
                    settings.RequireText(enable ? "暂无保存的阅读位置" : "已保存 2 份文档的阅读位置");
                    settings.Save(root, enable ? "01-empty" : "21-pair");
                    NoOtherReaders(reader);
                    settings.Click(toggle, ControlType.CheckBox);
                    if (!enable)
                    {
                        settings.RequireFocus("取消");
                        settings.Key(Keys.Tab);
                        settings.RequireFocus("关闭并清除");
                        NoOtherReaders(reader);
                        settings.Key(Keys.Enter);
                        settings.WaitForText("暂无保存的阅读位置", 3500);
                        settings.Save(root, "22-cleared");
                    }
                    settings.RequireToggle(toggle, enable);
                    settings.RequireToggle("记录最近打开的文档", true);
                    settings.RequireToggle("自动加载远程图片", false);
                    page.ReturnFrom(settings, log);
                    settings = null;
                    log($"positionEnabled={enable}");
                }

                void Find(WatchedWindow current, string term, string count, string shot)
                {
                    const string query = "在文档中查找";
                    Guard(current);
                    current.Key(Keys.ControlKey, Keys.F);
                    current.RequireFocus(query);
                    PrepareQueryClipboard(current, pid);
                    current.Key(Keys.ControlKey, Keys.A);
                    current.RequireFocus(query);
                    Desktop.Type(current.Handle, pid, term);
                    current.WaitForText(count, 6000);
                    Thread.Sleep(580);
                    current.RequireFocus(query);
                    current.RequireText(count);
                    current.Save(root, shot);
                    CopyQueryHit(current, pid, term, current != page);
                    log($"copied={term} count={count}");
                    current.Key(Keys.Escape);
                }

                void Open(string shot, bool reuse = false)
                {
                    Guard(page);
                    page.Save(root, shot);
                    var y = ReportLine(Path.Combine(root, shot + ".png"));
                    firstRow ??= y;
                    log($"source={shot} linkY={y} delta={y - firstRow}");
                    if (Math.Abs(y - firstRow.Value) > 30)
                        throw new InvalidDataException("Moved more than one line from the linked passage.");
                    Desktop.Press(home, pid, new(920, 710), new(140, y), beforePress: () => Guard(page));
                    var handle = WaitForWindow(reader, report, home, out _);
                    if (reuse && target?.Handle != handle)
                        throw new InvalidDataException("The report was duplicated.");
                    target = new(handle, pid, Path.GetFileName(report), new(920, 710));
                    Thread.Sleep(1450);
                    Guard(target);
                    log($"opened={shot} separate=True reused={reuse}");
                }

                void Back()
                {
                    Guard(target!);
                    target!.LeaveThrough("返回来源");
                    if (WaitForWindow(reader, plan, target.Handle, out _) != home)
                        throw new InvalidDataException("Expected the original source.");
                    Thread.Sleep(600);
                    Guard(page);
                }

                void CloseReport()
                {
                    Guard(target!);
                    Desktop.Close(target!.Handle, reader, home);
                    target = null;
                    Thread.Sleep(580);
                    Guard(page);
                    log("reportClosed=True");
                }

                string Zoom() => target!.Children(ControlType.Button).Select(b => b.Current.Name)
                    .Single(s => s.StartsWith("缩放 ", StringComparison.Ordinal));

                void Page(int number, int total, string shot)
                {
                    Guard(target!);
                    target!.Save(root, shot);
                    var body = target.Named($"PDF 正文，第 {number} 页，共 {total} 页", ControlType.Document);
                    var field = target.Named($"页码，共 {total} 页", ControlType.Edit);
                    if (body.Current.IsOffscreen || body.Current.BoundingRectangle.IsEmpty ||
                        field.GetCurrentPattern(ValuePattern.Pattern) is not ValuePattern value || value.Current.Value != number.ToString())
                        throw new InvalidDataException("Unexpected visible PDF page.");
                    var size = Zoom();
                    log($"shot={shot} page={number}/{total} {size}");
                    if (zoom != null && size != zoom)
                        throw new InvalidDataException("Manual zoom was lost.");
                }

                void BehindReport(byte[] revised)
                {
                    Guard(target!);
                    Replace(plan, ref md, revised);
                    var timer = Stopwatch.StartNew();
                    int checks = 0;
                    do
                    {
                        target!.Check();
                        checks++;
                        Thread.Sleep(16);
                    } while (timer.ElapsedMilliseconds < 2100);
                    Guard(target!);
                    log($"foregroundSamples={checks} throughMs={timer.ElapsedMilliseconds}");
                }

                void Swap(byte[] bytes, int total, string shot)
                {
                    Guard(target!);
                    Replace(report, ref pdf, bytes);
                    Thread.Sleep(2200);
                    Page(40, total, shot);
                }
            }
        }

        // The only blue text at the left margin in the verified passage
        // is the four-character link. Reject a shifted or obscured target.
        private static int ReportLine(string path)
        {
            using var image = new Bitmap(path);
            if (image.Width != 920 || image.Height != 710)
                throw new InvalidDataException("Unexpected source frame.");
            var ink = new List<Point>();
            for (int y = 175; y <= 488; y++)
                for (int x = 108; x < 176; x++)
                {
                    var c = image.GetPixel(x, y);
                    if (c.B > 145 && c.B - c.R > 85 && c.B - c.G > 42)
                        ink.Add(new Point(x, y));
                }
            if (ink.Count < 60 || ink.Min(p => p.X) > 114 || ink.Max(p => p.X) < 168)
                throw new InvalidDataException("Cannot locate the report link.");
            int top = ink.Min(p => p.Y), bottom = ink.Max(p => p.Y);
            if (bottom - top is < 10 or > 22)
                throw new InvalidDataException("Ambiguous report link.");
            return (top + bottom) / 2;
        }
    }
}
