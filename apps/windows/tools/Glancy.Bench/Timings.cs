using System.Globalization;
using System.IO;
using System.Text;

namespace Glancy.Bench;

internal static class Timings
{
    internal const int FullCount = 30;
    internal const string PickerFile = "北岸 (Cafe\u0301) 方案.MarkDown";

    internal static string LongDocument(string root) => Path.Combine(root,
        "夜间开放 " + new string('北', 118), "第 42 页 " + new string('岸', 118), PickerFile);

    internal static bool ValidArguments(string[] args) =>
        args.Length is 7 or 8 && args[0] == "--isolated-desktop" && args[2] is "pilot" or "full" &&
        (args.Length < 8 || args[7] != "--coastal" || args[1] == "startup-md" ||
            (args[1] == "wheel-md" && args[2] == "full")) &&
        (args[1] switch
        {
            "cold-md" or "warm-md" => true,
            "startup-md" => args[2] == "pilot" && args.Length == 8,
            "startup-pdf" => args[2] == "pilot" && args.Length == 7,
            "long-path-md" or "pointer-language-md" or "layout-md" or "layout-pair-md" or "depth-md" or "retention-md" or "cancel-find-md" or "cancel-launch-md" or "cancel-open-md" or "cancel-update-md" or "explorer-md" or "handler-md" or "relocate-md" or "relocate-load-md" or "frame-md" or "size-md" or "multi-md" or "drop-md" or "compact-md" or "compact-pdf" => args[2] == "full" && args.Length == 8,
            "gaps-md" or "overlays-pdf" => args[2] == "full" && args.Length == 7,
            "pair-md" or "recent-pair" => args[2] == "full" && args.Length == 8 && args[7] == "--synthetic-pair",
            "shell-md" => args[2] == "full" && args.Length == 8 && args[7] == "--synthetic-upgrade",
            "positions-md" or "seed-md" or "seed-pdf" or "resume-md" => args[2] == "full" && args.Length == 8 && args[7] == "--synthetic-history",
            "privacy-md" => args.Length == 8 && args[7] == "--synthetic-history",
            "cycle-md" or "deep-md" or "select-md" or "trace-md" or "wheel-md" or "find-md" or "views-md" or "picker-md" or "keyboard-md" or "keyboard-pdf" or "fresh-md" or "language-md" or "hold-md" or "matches-md" or "tables-md" or "architecture-md" or "quotes-md" or "colors-md" => args.Length == 8,
            "cold-pdf" or "cycle-pdf" or "save-md" or "boundary-md" or "readonly-md" or "readonly-pdf" or "chapters-md" or "marks-md" or "arrivals-md" or "panels-md" => args.Length == 7,
            _ => false
        });

    internal static byte[] Gaps(int blankLines) =>
        Encoding.UTF8.GetBytes("1. 北岸\n2. 夜读\n" + new string('\n', blankLines) + "下一段文字");

    internal static bool ValidDepth(string metrics)
    {
        var fields = metrics.Split(' ');
        double Read(string key)
        {
            var field = fields.FirstOrDefault(f => f.StartsWith(key, StringComparison.Ordinal));
            return field != null && double.TryParse(field.AsSpan(key.Length), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double value) ? value : double.NaN;
        }
        var max = Read("globalMax=");
        return max > 0 && Read("globalOffset=") / max is >= .65 and <= .75;
    }

    internal static bool ReleasedPair(string opened, string settled)
    {
        static bool Has(string reply, string required)
        {
            var fields = reply.Split(' ').ToHashSet(StringComparer.Ordinal);
            return required.Split(' ').All(fields.Contains);
        }
        return Has(opened, "readers=3 watches=3 pdf=1 snapshots=1 closed=0") &&
            Has(settled, "readers=1 watches=1 images=0 attachedJobs=0 imageJobs=0 bitmaps=0 heldBytes=0 " +
                "pdf=0 snapshots=0 pdfWaiting=0 pdfWorker=False loading=0 tiles=0 tileBytes=0 layers=0 " +
                "closed=2 collectedThrough=2 samples=2 readerAlive=0/2 modelAlive=0/1 queryAlive=0/2 " +
                "flowAlive=0/1 bitmapAlive=0/1 displayAlive=0/1 bookAlive=0/1 recheckedThrough=2 survivingReaders=");
    }

    internal static bool VisibleGlancyTask(string? name, int state)
    {
        // MSAA focusable + has popup. Exclude unavailable, invisible and offscreen.
        const int required = 0x100000 | 0x40000000, blocked = 0x1 | 0x8000 | 0x10000;
        return name == "Glancy - 1 running window" && (state & (required | blocked)) == required;
    }

    internal static bool MaximizedBounds(System.Drawing.Rectangle work, System.Drawing.Rectangle box) =>
        work.Width is >= 960 and <= 4096 && work.Height is >= 600 and <= 2400 && box.Contains(work) &&
        work.Left - box.Left <= 24 && work.Top - box.Top <= 24 &&
        box.Right - work.Right <= 24 && box.Bottom - work.Bottom <= 24;

    internal static bool ValidReader(string mode, string name) =>
        mode is "startup-md" or "startup-pdf" ? name == "Glancy.Startup.exe" :
        mode is "trace-md" or "wheel-md" or "depth-md" or "retention-md" ? name == "Glancy.Diag.exe" :
        name == "Glancy.exe" || (mode is "deep-md" or "select-md") && name == "Glancy.LongRead.exe";

    internal static bool BenchCopy(string path, string output, bool installed = false)
    {
        if (!Path.IsPathFullyQualified(path) || Path.GetFullPath(path) != path ||
            !Path.IsPathFullyQualified(output) || Path.GetFullPath(output) != output ||
            !(path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
              path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
              Path.GetFileName(path) == PickerFile)) return false;
        var family = Directory.GetParent(output)?.Parent;
        var run = Directory.GetParent(path);
        return family?.Parent != null && run?.Parent?.Parent is { } scope &&
            string.Equals(scope.FullName, family.FullName, StringComparison.OrdinalIgnoreCase) &&
            (run.Parent.Name.StartsWith('G') || installed && run.Parent.Name.StartsWith('H')) &&
            run.Parent.Name.Length is >= 2 and <= 4 &&
            run.Parent.Name.AsSpan(1).IndexOfAnyExceptInRange('0', '9') == -1;
    }

    internal static byte[] Marks()
    {
        var text = new StringBuilder("# 航线记录\n\n~~作废报价~~ 作废报价\n\n");
        var line = string.Concat(Enumerable.Repeat("甲乙甲丙", 18));
        for (int i = 1; i <= 72; ++i)
            text.Append(i.ToString("D3", CultureInfo.InvariantCulture)).Append(' ').Append(line).Append("\n\n");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    internal static byte[] Chapters(int phase)
    {
        if (phase is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(phase));
        var text = new StringBuilder();
        for (int section = phase == 1 ? 1 : -1; section <= 6; section++)
        {
            if (section == 3 && phase == 5) continue;
            int id = section <= 0 ? section + 9 : section;
            text.Append(CultureInfo.InvariantCulture, $"# 海岸记录 · 第 {id} 节\n\n");
            for (int line = 1; line <= 34; ++line)
            {
                if (section == 3 && phase == 4)
                    text.Append(CultureInfo.InvariantCulture, $"Station-{line:D2} 船只全部归港，更新后的观测计划改在周末执行。\n\n");
                else
                {
                    text.Append(CultureInfo.InvariantCulture, $"Tide-{id:D2}-{line:D2} 沿着北岸的小路穿过灯塔，记录潮水与风向。");
                    if (section == 3 && line == 18) text.Append(CultureInfo.InvariantCulture, $" Revision-{phase}");
                    text.Append("\n\n");
                }
            }
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    internal static byte[] Boundary(int phase)
    {
        if (phase is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(phase));
        var text = new StringBuilder("# 借阅记录\n\n");
        if (phase == 2) text.Append("临时前插段落\n\n");
        for (int i = 1; i <= 190; i++)
        {
            if (i == 97) text.Append(CultureInfo.InvariantCulture, $"Revision-{phase} · ");
            text.Append(CultureInfo.InvariantCulture, $"Coast-{i:D4} · 北岸图书馆每晚九点闭馆，留意沿江末班车。\n\n");
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    internal static byte[] Prepend(byte[] previous, int revision)
    {
        if (revision is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(revision));
        var start = new StringBuilder();
        for (int i = 1; i <= 16; i++)
            start.Append(CultureInfo.InvariantCulture, $"R31-INSERT-{revision}-{i:D2} 北岸夜读新增记录，正文原样保留。\r\n\r\n");
        return [.. Encoding.UTF8.GetBytes(start.ToString()), .. previous];
    }

    internal static (double P95, double Max) Summary(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length != FullCount || sorted.Any(x => !double.IsFinite(x) || x <= 0))
            throw new ArgumentException("P95 requires all 30 successful measurements.");
        return (sorted[28], sorted[^1]);
    }

    // Stop on a UTF-8 boundary. A short final line makes the byte count
    // exact and keeps the final marker searchable.
    internal static byte[] Markdown(int revision = 0)
    {
        if (revision is < 0 or > 6) throw new ArgumentOutOfRangeException(nameof(revision));
        const int size = 100 * 1024;
        var result = new byte[size];
        var end = "\r\n\r\nCoast-100-END\r\n"u8;
        int used = 0;
        for (int n = 1; n <= 16 * revision / 6; n++)
            used += Encoding.UTF8.GetBytes(FormattableString.Invariant($"前插段落 {n:D2} · New record\r\n\r\n"), result.AsSpan(used));
        used += Encoding.UTF8.GetBytes("# 北岸海图 · Coastal notes\r\n\r\n", result.AsSpan(used));
        for (int i = 1; ; i++)
        {
            var marker = i.ToString("D4", CultureInfo.InvariantCulture);
            var heading = i % 12 == 1 ? $"## 观测区段 {marker}\r\n\r\n" : "";
            if (revision > 0 && i == 301)
                heading += FormattableString.Invariant($"Revision-{revision:D2} · ");
            var paragraph = heading + $"第 {marker} 站 ｜ At low tide the old quay opens to a stretch of sand. " +
                "沿石堤向北，先经过白色灯塔，再回望岸边的小船。记录风向、时间和泊位，核对当天的测量结果。" +
                $" Field note {marker} · Blue hour, cafe\u0301.\r\n\r\n";
            if (used + Encoding.UTF8.GetByteCount(paragraph) + end.Length > size)
                break;
            used += Encoding.UTF8.GetBytes(paragraph, result.AsSpan(used));
        }
        var rest = result.AsSpan(used, size - used - end.Length);
        var tail = "North coast, low water. "u8;
        for (int i = 0; i < rest.Length; i++) rest[i] = tail[i % tail.Length];
        end.CopyTo(result.AsSpan(size - end.Length));
        return result;
    }
}
