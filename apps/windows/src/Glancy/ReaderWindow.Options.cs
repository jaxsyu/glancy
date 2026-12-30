using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private int _textZoom = 100;
    private int _zoomWheel;
    private Size? _beforeSizing;
    private bool _sized;
    private double _pinchScale;

    internal void PreferenceFailure() => ShowFeedback("偏好暂时无法保存，原有设置已保留。");

    internal void ApplyOptions(Options options, bool resetZoom)
    {
        ImagePreferences(Host.Settings);
        LanguageChanged();
        if (resetZoom)
            _textZoom = 100;
        var type = new ReadingType(options.Face, options.Size * _textZoom / 100.0, options.Spacing, options.Width);
        if (type == _type)
            return;
        if (_bound == null)
        {
            _type = type;
            return;
        }

        DiscardExpiredHistory();
        var atTop = _bound.First == 0 && _documentScroll is { VerticalOffset: <= .5 } &&
            (_pending == null || _pending.Destination == Destination.Start) && !_position.FollowEnd;
        if (!atTop && !_position.FollowEnd && _pending?.Destination != Destination.Progress)
            _position.BeforeResize(_pending?.Anchor ?? CaptureVisible());
        _type = type;
        DiagBeforeLayout();
        ApplyReaderLayout();
        if (atTop)
            Schedule(new RestoreRequest(_position, Destination.Start));
        else
            RestoreAfterResize();
    }

    private bool ZoomKey(KeyEventArgs e)
    {
        if (!_hasDocument || _composing || _fly != Fly.None ||
            DocumentZoom(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement, Query) is not { } step)
            return false;
        ChangeZoom(step);
        return true;
    }

    // The find editor belongs to the document. Numeric preference and
    // page editors keep their editing keys and composition undisturbed.
    internal static int? DocumentZoom(Key key, ModifierKeys modifiers, IInputElement? focus, TextBoxBase query)
    {
        return focus is TextBoxBase && focus != query ? null : ZoomShortcut(key, modifiers);
    }

    internal static int? ZoomShortcut(Key key, ModifierKeys modifiers)
    {
        if (modifiers is not (ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)))
            return null;
        return key switch
        {
            Key.Add or Key.OemPlus => 1,
            Key.Subtract or Key.OemMinus => -1,
            Key.D0 or Key.NumPad0 => 0,
            _ => null,
        };
    }

    private void ZoomTo(int zoom)
    {
        _textZoom = Math.Clamp(zoom, 65, 200);
        ApplyOptions(Host.Settings, false);
        ShowFeedback($"字号 {_type.Size:0.#}　{_textZoom}%", $"Size {_type.Size:0.#} · {_textZoom}%");
    }

    private void ZoomWheel(int delta)
    {
        _zoomWheel += delta;
        var steps = _zoomWheel / 120;
        _zoomWheel %= 120;
        if (steps != 0)
            ChangeZoom(steps);
    }

    private void TrackSizing(nint hwnd, int message)
    {
        switch (message)
        {
            case 0x0231: // WM_ENTERSIZEMOVE
                _beforeSizing = _hasDocument && WindowState == WindowState.Normal && !Arranged(hwnd) ?
                    new Size(ActualWidth, ActualHeight) : null;
                _sized = false;
                break;
            case 0x0214: // WM_SIZING, sent for sizing borders and corners only
                _sized = true;
                break;
            case 0x02E0: // WM_DPICHANGED
                _beforeSizing = null;
                break;
            case 0x0232: // WM_EXITSIZEMOVE
                var before = _beforeSizing;
                _beforeSizing = null;
                if (_sized && before is { } size && _hasDocument && WindowState == WindowState.Normal &&
                    !Arranged(hwnd) && (!Near(size.Width, ActualWidth) || !Near(size.Height, ActualHeight)))
                    Host.ApplyOptions(Host.Settings with
                    {
                        WindowWidth = (int)Math.Round(ActualWidth),
                        WindowHeight = (int)Math.Round(ActualHeight),
                    });
                break;
        }
    }

    private static bool Arranged(nint hwnd) => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362) &&
        IsWindowArranged(hwnd);

    private bool Pinch(nint handle)
    {
        var gesture = new Gesture { Size = Marshal.SizeOf<Gesture>() };
        if (!_hasDocument || !GetGestureInfo(handle, ref gesture) || gesture.Id != 3 ||
            !new Rect(ReaderHost.RenderSize).Contains(ReaderHost.PointFromScreen(new Point(gesture.X, gesture.Y))))
            return false;
        try
        {
            var distance = (uint)gesture.Arguments;
            if (distance > 0)
            {
                if ((gesture.Flags & 1) != 0 || _pinchScale == 0)
                    _pinchScale = (double)(PdfShown?.Pages.Percent ?? _textZoom) / distance;
                else if (PdfShown != null)
                    _pdfView!.Zoom(Pdf.PdfZoom.ManualScale(distance * _pinchScale / 100));
                else
                    ZoomTo((int)Math.Clamp(Math.Round(distance * _pinchScale), 65, 200));
            }
            if ((gesture.Flags & 4) != 0)
                _pinchScale = 0;
        }
        finally { CloseGestureInfoHandle(handle); }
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
    private static extern bool IsWindowArranged(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetGestureInfo(nint handle, ref Gesture gesture);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool CloseGestureInfoHandle(nint handle);
}
