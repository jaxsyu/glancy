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
        if (!Titled(window, caption) || GetDpiForWindow(window) != 96 || IsZoomed(window) != maximized)
            throw new InvalidOperationException("Unexpected frame state.");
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
        PointAt(9, new Point(box.Right - 69, box.Top + 26), window, pid, title, box, maximized);
        Send(window, pid, [new Input { MouseFlags = 2 }, new Input { MouseFlags = 4 }]);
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
}
