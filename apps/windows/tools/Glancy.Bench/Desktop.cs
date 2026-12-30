using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Glancy.Bench;

// All input and capture stay outside the product. Fail closed on focus,
// geometry or session changes. Never activate an unrelated window.
internal static partial class Desktop
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { internal int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] internal uint Type;
        [FieldOffset(8)] internal int X;
        [FieldOffset(12)] internal int Y;
        [FieldOffset(8)] internal ushort Key;
        [FieldOffset(10)] internal ushort Scan;
        [FieldOffset(12)] internal uint KeyFlags;
        [FieldOffset(16)] internal int Delta;
        [FieldOffset(20)] internal uint MouseFlags;
    }

    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect area);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint kind);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder value, int length);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    internal static bool Owned(nint window, int process)
    {
        GetWindowThreadProcessId(window, out int pid);
        return pid == process && IsWindowVisible(window) && !IsIconic(window);
    }

    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, StringBuilder value, int length);

    internal static void CheckPicker(nint dialog, nint owner, int pid, bool relocate = false)
    {
        Check(dialog, pid);
        var type = new StringBuilder(32);
        var title = new StringBuilder(64);
        GetClassName(dialog, type, type.Capacity);
        GetWindowText(dialog, title, title.Capacity);
        if (dialog == owner || !Owned(owner, pid) || GetWindow(dialog, 4) != owner ||
            type.ToString() != "#32770" || title.ToString() != (relocate ? "重新定位文档" : "打开文件"))
            throw new InvalidOperationException("Unverified file picker.");
    }

    internal static nint PopupAt(nint owner, int pid, Point offset)
    {
        Check(owner, pid);
        var area = Area(owner);
        var point = new Point(area.Left + offset.X, area.Top + offset.Y);
        if (!area.Contains(point)) throw new InvalidDataException("Popup point outside owner.");
        var target = GetAncestor(WindowFromPoint(point), 2);
        if (target == owner || !Owned(target, pid))
            throw new InvalidOperationException("No separate menu at the expected position.");
        Check(owner, pid);
        return target;
    }

    internal static nint Candidate(int pid, nint excluded, string file)
    {
        nint window = GetForegroundWindow();
        if (window == 0 || window == excluded || !Owned(window, pid)) return 0;
        return Titled(window, file) ? window : 0;
    }

    internal static string Title(nint window)
    {
        var caption = new StringBuilder(512);
        GetWindowText(window, caption, caption.Capacity);
        return caption.ToString();
    }

    internal static bool Titled(nint window, string file) => Title(window).Contains(file, StringComparison.Ordinal);

    internal static Rectangle Area(nint window)
    {
        if (!GetWindowRect(window, out var box)) throw new InvalidOperationException("Reader bounds unavailable.");
        var rect = Rectangle.FromLTRB(box.Left, box.Top, box.Right, box.Bottom);
        if (rect.Width < 360 || rect.Height < 320 || !Screen.FromHandle(window).Bounds.Contains(rect))
            throw new InvalidOperationException("A complete visible window is required.");
        return rect;
    }

    internal static void Check(nint window, int pid)
    {
        if (GetForegroundWindow() != window || !Owned(window, pid))
            throw new InvalidOperationException("Lost the test reader. Stopping input.");
    }

    internal static void Check(nint target, int process, string caption, Size expected)
    {
        Check(target, process);
        var box = Area(target);
        if (box.Size != expected || !Titled(target, caption) || GetDpiForWindow(target) != 96 ||
            !Screen.FromHandle(target).WorkingArea.Contains(box))
            throw new InvalidOperationException("Check the visible reader and reference layout.");
    }

    private static void Send(nint window, int pid, Input[] inputs, Point? requirePoint = null, nint menu = 0)
    {
        Check(window, pid);
        foreach (var key in new[] { 1, 2, 4, 16, 17, 18, 91, 92 })
            if (GetAsyncKeyState(key) < 0) throw new InvalidOperationException("Mouse button or modifier held.");
        if (requirePoint is { } point && (GetAncestor(WindowFromPoint(point), 2) != (menu == 0 ? window : menu) ||
            GetForegroundWindow() != window || Cursor.Position != point))
            throw new InvalidOperationException("Target changed before pointer input.");
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
            throw new Win32Exception();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);

    internal static void Resize(nint window, int pid, int width)
    {
        Check(window, pid);
        var box = Area(window);
        if (box.Height != 710 || width is not (360 or 415 or 430 or 460 or 555 or 575 or 580 or 685 or 740 or 850 or 920) || GetDpiForWindow(window) != 96 ||
            !Screen.FromHandle(window).WorkingArea.Contains(new Rectangle(box.Location, new Size(width, 710))))
            throw new InvalidOperationException("Use a 96 DPI desktop with space for the complete reader.");
        if (!SetWindowPos(window, 0, 0, 0, width, 710, 0x16)) throw new Win32Exception();
        Check(window, pid);
    }

    internal static void ClickFind(nint window, int pid) =>
        Press(window, pid, new Size(580, 710), new Point(381, 26));

    // Logical points are used only at 96 DPI on an isolated desktop.
    // Check the native hit window at the new location before pressing.
    internal static (Rectangle Box, Point Pointer) Hover(nint window, int pid, Size size, Point offset, nint menu = 0)
    {
        Check(window, pid);
        var box = Area(window);
        if (box.Size != size || !new Rectangle(Point.Empty, size).Contains(offset) ||
            GetDpiForWindow(window) != 96 || !Screen.FromHandle(window).WorkingArea.Contains(box))
            throw new InvalidOperationException("Unexpected button geometry.");
        var point = new Point(box.Left + offset.X, box.Top + offset.Y);
        Cursor.Position = point;
        Thread.Sleep(105);
        if (menu != 0 && PopupAt(window, pid, offset) != menu)
            throw new InvalidOperationException("The open menu changed.");
        if (Cursor.Position != point || GetAncestor(WindowFromPoint(point), 2) != (menu == 0 ? window : menu) ||
            Area(window) != box)
            throw new InvalidOperationException("Button is not reachable.");
        Check(window, pid);
        return (box, point);
    }

    internal static void Press(nint window, int pid, Size size, Point offset, Action? held = null,
        Action? afterTab = null, nint menu = 0, Action? beforePress = null)
    {
        if (menu != 0 && (held != null || afterTab != null))
            throw new InvalidOperationException("Cannot hold a menu entry.");
        var (box, point) = Hover(window, pid, size, offset, menu);
        beforePress?.Invoke();
        if (held == null)
        {
            Send(window, pid, [new Input { MouseFlags = 2 }, new Input { MouseFlags = 4 }], point, menu);
            return;
        }
        Send(window, pid, [new Input { MouseFlags = 2 }], point);
        try
        {
            Thread.Sleep(400);
            CheckPress();
            held();
            if (afterTab != null)
            {
                const ushort tab = (ushort)System.Windows.Forms.Keys.Tab;
                foreach (int key in new[] { 2, 4, 16, 17, 18, 91, 92, tab })
                    if (GetAsyncKeyState(key) < 0) throw new InvalidOperationException("Unexpected input during preview.");
                CheckPress();
                if (SendInput(1, [new Input { Type = 1, Key = tab }], Marshal.SizeOf<Input>()) != 1)
                    throw new Win32Exception();
                try { Thread.Sleep(25); }
                finally { ReleaseKey(tab); }
                Thread.Sleep(400);
                CheckPress();
                afterTab();
                CheckPress();
            }
        }
        finally { Release(); }

        void CheckPress()
        {
            Check(window, pid);
            if (Cursor.Position != point || Area(window) != box || GetAsyncKeyState(1) >= 0 ||
                GetDpiForWindow(window) != 96 || !Screen.FromHandle(window).WorkingArea.Contains(box))
                throw new InvalidOperationException("Preview interrupted.");
        }
    }

    private static void Release()
    {
        if (GetAsyncKeyState(1) < 0 &&
            SendInput(1, [new Input { MouseFlags = 4 }], Marshal.SizeOf<Input>()) != 1)
            throw new Win32Exception();
    }

    internal static void DragToSeventyPercent(nint window, int pid) =>
        DragThumb(window, pid, 58, 508);

    internal static void DragToEnd(nint window, int pid, int thumb) =>
        DragThumb(window, pid, thumb + 4, 705);

    private static void DragThumb(nint window, int pid, int from, int to)
    {
        Check(window, pid);
        var box = Area(window);
        if (Screen.PrimaryScreen is not { } screen || !screen.WorkingArea.Contains(box) ||
            box.Size != new Size(920, 710) || GetDpiForWindow(window) != 96)
            throw new InvalidOperationException("Use a visible 920 x 710 window on the primary 96 DPI desktop.");
        var start = new Point(box.Right - 9, box.Top + from);
        Cursor.Position = start;
        Thread.Sleep(100);
        if (Cursor.Position != start || GetAncestor(WindowFromPoint(start), 2) != window || Area(window) != box)
            throw new InvalidOperationException("Cannot reach the thumb.");
        // Keep the press, motion and release together. Moving from 58 to 508
        // traverses 450 of the bar's 643 available pixels at 96 DPI.
        static int Absolute(int value, int size) => (int)((value + .5) * 65536 / size);
        Send(window, pid, [
            new Input { MouseFlags = 2 },
            new Input { MouseFlags = 0x8001, X = Absolute(box.Right - 9, screen.Bounds.Width),
                Y = Absolute(box.Top + to, screen.Bounds.Height) },
            new Input { MouseFlags = 4 }
        ]);
    }

    // Only the test reader at the reference scale accepts these text
    // coordinates. Release our own press even if a capture fails.
    internal static void Select(nint window, int pid, Point start, Point through,
        int notches, Point end, Action guard, Action<string> capture)
    {
        Check(window, pid);
        var box = Area(window);
        if (box.Size != new Size(920, 710) || GetDpiForWindow(window) != 96 ||
            !Screen.FromHandle(window).WorkingArea.Contains(box) ||
            SystemInformation.MouseWheelScrollLines != 3 || Math.Abs(notches) > 6)
            throw new InvalidOperationException("Unexpected selection geometry.");

        void Move(Point point)
        {
            Check(window, pid);
            if (!new Rectangle(100, 55, 710, 645).Contains(point) || box != Area(window))
                throw new InvalidOperationException("Cannot reach the expected text.");
            var target = new Point(box.Left + point.X, box.Top + point.Y);
            Cursor.Position = target;
            Thread.Sleep(105);
            Check(window, pid);
            if (Cursor.Position != target || GetAncestor(WindowFromPoint(target), 2) != window)
                throw new InvalidOperationException("Pointer left the reader.");
        }

        Move(start);
        guard();
        Send(window, pid, [new Input { MouseFlags = 2 }]);
        try
        {
            Thread.Sleep(90);
            Held(start);
            Move(through);
            Held(through);
            capture("held");
            for (int i = 0; i < Math.Abs(notches); ++i)
            {
                Held(through);
                if (GetAncestor(WindowFromPoint(Cursor.Position), 2) != window)
                    throw new InvalidOperationException("No longer over the document.");
                Input[] wheel = [new Input { MouseFlags = 0x0800, Delta = Math.Sign(notches) * 120 }];
                if (SendInput(1, wheel, Marshal.SizeOf<Input>()) != 1) throw new Win32Exception();
                Thread.Sleep(145);
            }
            Held(through);
            Move(end);
            Held(end);
            capture("end");
            Held(end);
        }
        finally { Release(); }
        Thread.Sleep(180);
        Check(window, pid);

        void Held(Point point)
        {
            guard();
            if (Cursor.Position != new Point(box.Left + point.X, box.Top + point.Y) ||
                box != Area(window) || GetAsyncKeyState(1) >= 0 ||
                new[] { 2, 4, 16, 17, 18, 91, 92 }.Any(key => GetAsyncKeyState(key) < 0))
                throw new InvalidOperationException("Drag interrupted.");
        }
    }

    internal static void Wheel(nint window, int pid, int delta, Point? expected = null)
    {
        var point = Cursor.Position;
        if (expected.HasValue && point != expected.Value)
            throw new InvalidOperationException($"Pointer moved by {point.X - expected.Value.X},{point.Y - expected.Value.Y} before wheel.");
        if (GetAncestor(WindowFromPoint(point), 2) != window)
            throw new InvalidOperationException("Pointer is outside the reading window.");
        Send(window, pid, [new Input { Delta = delta, MouseFlags = 0x0800 }], point);
    }

    internal static void Keys(nint window, int pid, params Keys[] keys)
    {
        var press = keys.Select(k => new Input { Type = 1, Key = (ushort)k });
        var release = keys.Reverse().Select(k => new Input { Type = 1, Key = (ushort)k, KeyFlags = 2 });
        Send(window, pid, [.. press, .. release]);
    }

    internal static void HoldKey(nint window, int pid, Keys key, Action held)
    {
        if (key is not (System.Windows.Forms.Keys.Space or System.Windows.Forms.Keys.Enter)
            || GetAsyncKeyState((int)key) < 0)
            throw new InvalidOperationException("Unexpected preview key.");
        Input down = new() { Type = 1, Key = (ushort)key };
        Send(window, pid, [down]);
        try
        {
            Thread.Sleep(420);
            Check(window, pid);
            if (GetAsyncKeyState((int)key) >= 0)
                throw new InvalidOperationException("Preview key released early.");
            held();
        }
        finally { ReleaseKey((ushort)key); }
        Thread.Sleep(420);
        Check(window, pid);
    }

    private static void ReleaseKey(ushort key)
    {
        if (SendInput(1, [new Input { Type = 1, Key = key, KeyFlags = 2 }], Marshal.SizeOf<Input>()) != 1)
            throw new Win32Exception();
    }

    internal static void Type(nint window, int pid, string value)
    {
        // KEYEVENTF_UNICODE with wVk = 0, independent of keyboard layout.
        var input = new Input[value.Length * 2];
        for (int i = 0; i < value.Length; ++i)
        {
            input[2 * i] = new Input { Type = 1, Scan = value[i], KeyFlags = 4 };
            input[2 * i + 1] = new Input { Type = 1, Scan = value[i], KeyFlags = 6 };
        }
        Send(window, pid, input);
    }

    internal static void Close(nint window, Process reader, nint anchor = 0)
    {
        Keys(window, reader.Id, System.Windows.Forms.Keys.Menu, System.Windows.Forms.Keys.F4);
        var time = Stopwatch.StartNew();
        if (anchor == 0)
        {
            if (!reader.WaitForExit(8000) || reader.ExitCode != 0)
                throw new InvalidOperationException("The reader did not exit normally.");
        }
        else
        {
            while ((IsWindow(window) || GetForegroundWindow() != anchor) && !reader.HasExited &&
                time.ElapsedMilliseconds < 5000) Thread.Sleep(10);
            if (IsWindow(window) || reader.HasExited)
                throw new InvalidOperationException("The second reader did not close independently.");
            Check(anchor, reader.Id);
        }
    }
}
