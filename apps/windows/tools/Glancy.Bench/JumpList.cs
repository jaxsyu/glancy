using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Glancy.Bench;

internal static partial class Desktop
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string className, string? name);

    private static (nint Tray, int Owner) ExplorerTaskbar()
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == 0 || !IsWindowVisible(tray)) throw new InvalidOperationException("Taskbar unavailable.");
        GetWindowThreadProcessId(tray, out int shell);
        using var owner = Process.GetProcessById(shell);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.Equals(owner.MainModule?.FileName, Path.Combine(windows, "explorer.exe"),
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected taskbar owner.");
        return (tray, shell);
    }

    // Observe the real per-app Jump List. Only operate the application's
    // unique task button, never click a destination, pin, or shell command.
    internal static void JumpList(WatchedWindow main, int pid, string root, string name, string sample,
        nint taskList, bool expected, Action<string> log, bool empty = false)
    {
        Thread.Sleep(1200);
        main.Check();
        var (tray, shell) = ExplorerTaskbar();
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var taskbar = AutomationElement.FromHandle(tray);
        var buttons = taskbar.FindAll(TreeScope.Descendants, new PropertyCondition(
            AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>().ToArray();
        bool Ours(AutomationElement candidate)
        {
            var button = candidate.Current;
            return button.ProcessId == shell && !button.IsOffscreen && button.IsEnabled &&
                (button.AutomationId.Replace(" ", "") == "Appid:Glancy.Reader" ||
                 button.Name.Contains(sample, StringComparison.Ordinal) &&
                 button.Name.Contains("Glancy", StringComparison.Ordinal));
        }
        var matches = buttons.Where(Ours).ToArray();
        log($"jump={name} identifiedButtons={matches.Length}");
        if (matches.Length > 1) throw new InvalidOperationException("Cannot isolate the reader task button.");
        var area = ButtonBounds();
        System.Windows.Rect ButtonBounds()
        {
            if (matches.Length == 0)
            {
                var old = ClassicButton(tray, shell, taskList);
                if (old.IsEmpty) throw new InvalidOperationException("Cannot identify the reader task button.");
                log($"classicButton={old.X},{old.Y},{old.Width},{old.Height}");
                return new(old.X, old.Y, old.Width, old.Height);
            }
            if (!Ours(matches[0])) throw new InvalidOperationException("Task button changed.");
            return matches[0].Current.BoundingRectangle;
        }
        if (area.IsEmpty || area.Width < 12 || area.Height < 12)
            throw new InvalidOperationException("Task button bounds unavailable.");
        var point = new Point((int)(area.X + area.Width / 2), (int)(area.Y + area.Height / 2));
        main.Check();
        Cursor.Position = point;
        Thread.Sleep(140);
        main.Check();
        if (ButtonBounds() != area ||
            GetAncestor(WindowFromPoint(point), 2) != tray || !Owned(tray, shell))
            throw new InvalidOperationException("Task button moved.");
        Send(main.Handle, pid, [new Input { MouseFlags = 8 }, new Input { MouseFlags = 16 }], point, tray);
        Thread.Sleep(1050);
        var menu = GetForegroundWindow();
        if (menu == 0 || menu == main.Handle) throw new InvalidOperationException("No active Jump List.");
        GetWindowThreadProcessId(menu, out int host);
        using var view = Process.GetProcessById(host);
        var image = view.MainModule?.FileName;
        var experience = Path.Combine(windows, "SystemApps", "ShellExperienceHost_cw5n1h2txyewy", "ShellExperienceHost.exe");
        var trusted = host == shell || string.Equals(image, experience, StringComparison.OrdinalIgnoreCase);
        log($"shellMenu={host == shell} experienceHost={trusted && host != shell}");
        if (!trusted) throw new InvalidOperationException("Unknown foreground host.");
        Check(menu, host);
        var popup = AutomationElement.FromHandle(menu);
        var labels = popup.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
            .Select(item => item.Current).Where(c => !c.IsOffscreen).Select(c => c.Name).ToArray();
        var ours = labels.Any(l => l.Equals("Glancy", StringComparison.OrdinalIgnoreCase));
        var commands = labels.Any(l => l is "Close window" or "关闭窗口" or "Pin to taskbar" or "固定到任务栏");
        var visible = labels.Any(s => s.Contains(sample, StringComparison.Ordinal));
        var category = labels.Any(s => s is "最近文档" or "Recent documents");
        var plan = labels.Any(s => s.Contains("方案.md"));
        var report = labels.Any(s => s.Contains("报告.pdf"));
        var other = plan || report;
        log($"app={ours} commands={commands} sample={visible} category={category} plan={plan} report={report}");
        if (!ours || !commands) throw new InvalidOperationException("Jump List identity not confirmed.");
        try
        {
            Check(menu, host);
            if (GetWindowRect(menu, out var r))
            {
                var box = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (box.Width is >= 128 and <= 480 && box.Height is >= 60 and <= 728 &&
                    Screen.FromHandle(menu).Bounds.Contains(box))
                {
                    using var bitmap = new Bitmap(box.Width, box.Height);
                    using (var graphics = Graphics.FromImage(bitmap))
                        graphics.CopyFromScreen(box.Location, Point.Empty, box.Size);
                    Check(menu, host);
                    using var file = new FileStream(Path.Combine(root, name + ".png"), FileMode.CreateNew);
                    bitmap.Save(file, ImageFormat.Png);
                }
            }
            if (visible != expected || (empty ? category || other : !category || !other))
                throw new InvalidDataException("Jump List disagrees with current history.");
        }
        finally
        {
            if (!view.HasExited && Owned(main.Handle, pid) && Owned(tray, shell))
            {
                ReturnToReader();
            }
        }
        main.Check();

        // Escape can leave focus on the taskbar. Dismiss by clicking the
        // verified blank part of this reader's non-client title instead.
        void ReturnToReader()
        {
            var reader = main.Handle;
            var box = Area(reader);
            var target = new Point(box.Left + 420, box.Top + 26);
            Verify();
            Cursor.Position = target;
            Thread.Sleep(110);
            var packed = (nint)((target.X & 0xffff) | target.Y << 16);
            if (SendMessageTimeoutW(reader, 0x84, 0, packed, 2, 500, out var hit) == 0 || hit != 2)
                throw new InvalidOperationException("Expected the reader caption.");
            Verify();
            Send(menu, host, [new Input { MouseFlags = 2 }, new Input { MouseFlags = 4 }], target, reader);
            if (!SpinWait.SpinUntil(() => GetForegroundWindow() == reader, 1800))
            {
                var current = GetForegroundWindow();
                log($"returnFailed tray={current == tray} menu={current == menu} none={current == 0}");
                throw new InvalidOperationException("Reader did not regain focus.");
            }
            main.Check();

            void Verify()
            {
                Check(menu, host);
                if (!Owned(tray, shell) || !Owned(reader, pid) || !Titled(reader, sample) ||
                    GetDpiForWindow(reader) != 96 || box.Size != new Size(920, 710) || Area(reader) != box ||
                    !GetWindowRect(menu, out var popupRect) ||
                    Rectangle.FromLTRB(popupRect.Left, popupRect.Top, popupRect.Right, popupRect.Bottom).Contains(target) ||
                    GetAncestor(WindowFromPoint(target), 2) != reader)
                    throw new InvalidOperationException("Reader not reachable behind the Jump List.");
            }
        }
    }
}
