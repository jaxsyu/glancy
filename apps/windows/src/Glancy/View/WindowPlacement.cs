using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Glancy.View;

internal static class WindowPlacement
{
    internal static bool OwnsPoint(nint window, Point screen) =>
        WindowFromPoint(new Pixel { X = (int)screen.X, Y = (int)screen.Y }) == window;

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Pixel point);

    internal static bool InButton(Point at, Size size) =>
        at.X >= 0 && at.X < size.Width && at.Y >= 0 && at.Y < size.Height;

    // Translate the original non-client press back to this same WPF
    // window, in physical client pixels. Button still owns capture,
    // release, cancellation, keyboard activation and the system command.
    internal static void PressButton(nint hwnd, Point screen)
    {
        var point = new Pixel { X = (int)screen.X, Y = (int)screen.Y };
        if (ScreenToClient(hwnd, ref point) && point.X is >= 0 and <= short.MaxValue &&
            point.Y is >= 0 and <= short.MaxValue)
            SendMessageW(hwnd, 0x0201, 1, (point.Y << 16) | point.X); // WM_LBUTTONDOWN, MK_LBUTTON
    }

    internal static bool TrackCaptionLeave(nint hwnd)
    {
        var request = new Tracking
        {
            Size = Marshal.SizeOf<Tracking>(), Window = hwnd,
            Flags = 0x12 // TME_LEAVE | TME_NONCLIENT
        };
        return TrackMouseEvent(ref request);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Tracking
    {
        public int Size, Flags;
        public nint Window;
        public uint HoverTime;
    }

    [DllImport("user32.dll")]
    private static extern bool TrackMouseEvent(ref Tracking request);

    [StructLayout(LayoutKind.Sequential)]
    private struct Pixel { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(nint hwnd, ref Pixel point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    internal static Rect WorkArea(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } source)
            return SystemParameters.WorkArea;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(source.Handle, 2), ref info))
            return SystemParameters.WorkArea;
        var scale = target.TransformFromDevice;
        return new Rect(scale.Transform(new Point(info.Work.Left, info.Work.Top)),
            scale.Transform(new Point(info.Work.Right, info.Work.Bottom)));
    }

    // The non-client region may be clipped to the monitor work area when
    // maximized. Inset only the portion actually outside that rectangle.
    internal static Thickness ClippedEdges(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } source
            || !GetWindowRect(source.Handle, out var rect))
            return default;
        var area = WorkArea(window);
        var scale = target.TransformFromDevice;
        var start = scale.Transform(new Point(rect.Left, rect.Top));
        var end = scale.Transform(new Point(rect.Right, rect.Bottom));
        return new Thickness(Math.Max(0, area.Left - start.X), Math.Max(0, area.Top - start.Y),
            Math.Max(0, end.X - area.Right), Math.Max(0, end.Y - area.Bottom));
    }

    internal static Rect Fit(Rect work, Rect original, double width, double height)
    {
        width = Math.Min(work.Width, width);
        height = Math.Min(work.Height, height);
        var left = original.Left + (original.Width - width) / 2;
        var top = original.Top + (original.Height - height) / 2;
        return new Rect(Math.Clamp(left, work.Left, work.Left + (work.Width - width)),
            Math.Clamp(top, work.Top, work.Top + (work.Height - height)), width, height);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Bounds Monitor, Work;
        public int Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Bounds bounds);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
}
