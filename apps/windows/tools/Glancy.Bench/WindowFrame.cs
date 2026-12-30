using System.Runtime.InteropServices;

namespace Glancy.Bench;

internal static partial class Desktop
{
    [DllImport("user32.dll")] internal static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, nint lParam,
        uint flags, uint timeout, out nint result);

    internal static Rectangle Frame(nint window, int pid, string caption, bool maximized)
    {
        Check(window, pid);
        bool title = Titled(window, caption), zoom = IsZoomed(window);
        var dpi = GetDpiForWindow(window);
        if (!title || dpi != 96 || zoom != maximized)
            throw new InvalidOperationException($"Unexpected frame state. title={title} dpi={dpi} maximized={zoom} expected={maximized}");
        var work = Screen.FromHandle(window).WorkingArea;
        if (!maximized)
        {
            var normal = Area(window);
            if (!work.Contains(normal)) throw new InvalidOperationException("Window extends outside work area.");
            return normal;
        }
        // Windows can place the invisible resize border outside the screen.
        // Only capture a maximized window filling the *entire* working area.
        if (!GetWindowRect(window, out var r) ||
            !Timings.MaximizedBounds(work, Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom)))
            throw new InvalidOperationException("Maximized frame does not cover the work area.");
        foreach (int x in new[] { work.Left + 14, work.Right - 14, work.Left + work.Width / 2 })
        foreach (int y in new[] { work.Top + 14, work.Bottom - 14, work.Top + work.Height / 2 })
            if (GetAncestor(WindowFromPoint(new Point(x, y)), 2) != window)
                throw new InvalidOperationException("Another window obscures the frame.");
        Check(window, pid);
        return work;
    }

    internal static void CaptionButton(nint window, int pid, string title, Rectangle box, bool maximized)
    {
        var point = new Point(box.Right - 69, box.Top + 26);
        PointAt(9, point, window, pid, title, box, maximized);
        Send(window, pid, [new Input { MouseFlags = 2 }, new Input { MouseFlags = 4 }], point);
        Thread.Sleep(760);
    }

    private static void PointAt(int hit, Point point, nint window, int pid, string title, Rectangle box, bool maximized)
    {
        if (Frame(window, pid, title, maximized) != box || !box.Contains(point))
            throw new InvalidOperationException("Caption or sizing border moved.");
        Cursor.Position = point;
        Thread.Sleep(90);
        // Ask the actual window about this exact pixel. Never click the
        // neighboring close/minimize button or a translated title control.
        var packed = (nint)((point.X & 0xffff) | point.Y << 16);
        if (Cursor.Position != point || GetAncestor(WindowFromPoint(point), 2) != window ||
            SendMessageTimeoutW(window, 0x84, 0, packed, 2, 500, out var actual) == 0 || actual != hit ||
            Frame(window, pid, title, maximized) != box)
            throw new InvalidOperationException($"Expected native non-client hit {hit}.");
    }

    private static bool AdditionalInput() =>
        new[] { 2, 4, 16, 17, 18, 91, 92 }.Any(k => GetAsyncKeyState(k) < 0);

    internal static void CancelCaption(nint window, int pid, string title, Rectangle box)
    {
        var start = new Point(box.Right - 69, box.Top + 26);
        var margin = new Point(start.X, box.Top + 365);
        PointAt(9, start, window, pid, title, box, false);
        Send(window, pid, [new Input { MouseFlags = 2 }], start);
        try
        {
            Thread.Sleep(130);
            CheckHold(start);
            Cursor.Position = margin;
            Thread.Sleep(160);
            CheckHold(margin);
        }
        finally { Release(); }
        Thread.Sleep(480);
        if (Frame(window, pid, title, false) != box)
            throw new InvalidOperationException("Releasing off the button changed the window.");

        void CheckHold(Point point)
        {
            if (Frame(window, pid, title, false) != box || GetAsyncKeyState(1) >= 0 ||
                Cursor.Position != point || GetAncestor(WindowFromPoint(point), 2) != window || AdditionalInput())
                throw new InvalidOperationException("Caption press interrupted.");
        }
    }

    internal static long DragFrame(nint window, int pid, string title, Rectangle from, Rectangle to)
    {
        if (!Screen.FromHandle(window).WorkingArea.Contains(to))
            throw new InvalidOperationException("Insufficient room for drag.");
        var move = from.Size == to.Size;
        if (!move && from.Location != to.Location)
            throw new InvalidOperationException("Only bottom-right sizing is supported.");
        var start = move ? new Point(from.Left + 296, from.Top + 26) : new Point(from.Right - 3, from.Bottom - 3);
        var dx = to.Right - from.Right;
        var dy = to.Bottom - from.Bottom;
        if (dx == 0 && dy == 0) throw new InvalidOperationException("Empty frame movement.");
        PointAt(move ? 2 : 17, start, window, pid, title, from, false);
        Send(window, pid, [new Input { MouseFlags = 2 }], start);
        try
        {
            var previous = start;
            Thread.Sleep(100);
            for (int step = 1; step <= 8; ++step)
            {
                Held(previous);
                previous = new Point(start.X + dx * step / 8, start.Y + dy * step / 8);
                Cursor.Position = previous;
                Thread.Sleep(45);
            }
            Held(previous);
        }
        finally { Release(); }
        var released = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            var end = Frame(window, pid, title, false);
            if (end == to) return released;
            if (System.Diagnostics.Stopwatch.GetElapsedTime(released).TotalMilliseconds > 800)
                throw new InvalidDataException($"Drag ended at {end.Size}, expected {to.Size}.");
            Thread.Sleep(8);
        }

        void Held(Point expected)
        {
            Check(window, pid);
            if (!Titled(window, title) || GetDpiForWindow(window) != 96 ||
                Cursor.Position != expected || GetAsyncKeyState(1) >= 0 || IsZoomed(window) ||
                AdditionalInput())
                throw new InvalidOperationException("Frame drag interrupted.");
        }
    }
}
