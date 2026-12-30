using System.Runtime.InteropServices;
using System.Windows;

namespace Glancy.View;

// Keep the original target throughout a zoom gesture. A detached drawing
// must not keep its reader alive or redirect later deltas to the document.
internal sealed class ReaderPinch
{
    private double _scale;
    private WeakReference<DiagramCanvas>? _chart;

    internal bool Handle(nint handle, FrameworkElement surface, double percent = 0, Action<double>? document = null)
    {
        var gesture = new Gesture { Size = Marshal.SizeOf<Gesture>() };
        if (!GetGestureInfo(handle, ref gesture) || gesture.Id != 3) return false;
        var screen = new Point(gesture.X, gesture.Y);
        var local = surface.PointFromScreen(screen);
        bool first = (gesture.Flags & 1) != 0 || _scale == 0;
        if (first && !new Rect(surface.RenderSize).Contains(local)) return false;
        try
        {
            var distance = (uint)gesture.Arguments;
            if (first)
            {
                var chart = (surface as DiagramView ?? DiagramView.From(surface.InputHitTest(local)))?.Canvas;
                _chart = chart?.Drawing == null ? null : new(chart);
                _scale = distance == 0 ? 0 : (_chart != null ? chart!.Percent : percent) / distance;
            }
            else if (distance > 0)
            {
                if (_chart == null) document?.Invoke(distance * _scale);
                else if (_chart.TryGetTarget(out var chart) && chart.IsVisible && chart.Drawing != null &&
                    surface.IsAncestorOf(chart))
                    chart.Scale(distance * _scale, chart.PointFromScreen(screen));
            }
        }
        finally
        {
            if ((gesture.Flags & 4) != 0)
            {
                _scale = 0;
                _chart = null;
            }
            CloseGestureInfoHandle(handle);
        }
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Gesture
    {
        public int Size, Flags, Id;
        public nint Target;
        public short X, Y;
        public uint Instance, Sequence;
        public ulong Arguments;
        public uint Extra;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetGestureInfo(nint handle, ref Gesture gesture);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool CloseGestureInfoHandle(nint handle);
}
