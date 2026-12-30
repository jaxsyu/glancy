using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace Glancy.View;

// Position is relative to the center, so a reflow does not turn a centered
// diagram into a left-aligned one. A null scale keeps fitting on resize.
internal sealed class DiagramZoom
{
    private static readonly double[] Steps = [25, 50, 75, 100, 125, 150, 175, 200, 250, 300, 400];
    private double? _scale;
    private Size _content, _viewport;
    internal Vector Pan { get; private set; }
    internal double Percent => _scale ?? (_content.Width <= 0 || _content.Height <= 0 ||
        _viewport.Width <= 0 || _viewport.Height <= 0 ? 100 : Math.Clamp(Math.Floor(100 *
            Math.Min(_viewport.Width / _content.Width, _viewport.Height / _content.Height)), 25, 100));

    internal void Layout(Size content, Size viewport)
    {
        _content = content;
        _viewport = viewport;
        Move(default);
    }

    private Vector Limit => new(Math.Max(0, _content.Width * Percent / 100 - _viewport.Width) / 2,
        Math.Max(0, _content.Height * Percent / 100 - _viewport.Height) / 2);
    internal bool CanPan => Limit.X > 0 || Limit.Y > 0;

    internal bool Move(Vector distance)
    {
        var previous = Pan;
        var limit = Limit;
        Pan = new(Math.Clamp(previous.X + distance.X, -limit.X, limit.X),
            Math.Clamp(previous.Y + distance.Y, -limit.Y, limit.Y));
        return previous != Pan;
    }

    internal void Scale(double percent, Vector focus)
    {
        if (!double.IsFinite(percent)) return;
        double old = Percent;
        _scale = Math.Clamp(percent, 25, 400);
        Move((Pan - focus) * (Percent / old - 1));
    }

    internal void Step(int step, Vector focus)
    {
        if (step == 0)
        {
            Pan = default;
            _scale = 100;
            return;
        }
        var current = Percent;
        Scale(step > 0 ? Steps.FirstOrDefault(n => n > current, 400) :
            Steps.LastOrDefault(n => n < current, 25), focus);
    }
}

internal sealed class DiagramCanvas : FrameworkElement
{
    private readonly DiagramZoom _zoom;
    private readonly bool _standalone;
    private Point? _drag;
    private int _wheel;
    internal Action? Changed;
    internal DiagramDrawing? Drawing { get; private set; }
    internal double Percent => _zoom.Percent;

    internal DiagramCanvas(DiagramZoom zoom, bool standalone)
    {
        _zoom = zoom;
        _standalone = standalone;
        FocusVisualStyle = null;
        Focusable = false;
        ClipToBounds = true;
        LostMouseCapture += (_, _) => { _drag = null; UpdateCursor(); };
        IsKeyboardFocusWithinChanged += (_, _) => InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ChartPeer(this);

    private sealed class ChartPeer(DiagramCanvas owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => "Diagram";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
    }

    internal void Show(DiagramDrawing? drawing, string name)
    {
        Drawing = drawing;
        Focusable = drawing != null;
        AutomationProperties.SetName(this, name);
        Update();
    }

    private void Update()
    {
        if (Drawing != null && RenderSize.Width > 0 && RenderSize.Height > 0)
            _zoom.Layout(Drawing.Size, RenderSize);
        UpdateCursor();
        InvalidateVisual();
        Changed?.Invoke();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Update();
    }

    private void UpdateCursor() => Cursor = _drag.HasValue ? Cursors.SizeAll :
        _zoom.CanPan ? Cursors.Hand : Cursors.Arrow;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (_zoom.CanPan && CaptureMouse())
        {
            _drag = e.GetPosition(this);
            UpdateCursor();
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is not { } start || !IsMouseCaptured) return;
        if (e.LeftButton == MouseButtonState.Released) { ReleaseMouseCapture(); return; }
        var next = e.GetPosition(this);
        if (_zoom.Move(next - start)) InvalidateVisual();
        _drag = next;
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        e.Handled = true;
    }

    private Vector FocusAt(Point? point) => point is { } p ?
        new(p.X - ActualWidth / 2, p.Y - ActualHeight / 2) : default;

    internal void Step(int step)
    {
        _zoom.Step(step, default);
        Update();
    }

    internal void Scale(double scale, Point center)
    {
        _zoom.Scale(scale, FocusAt(center));
        Update();
    }

    internal bool Wheel(MouseWheelEventArgs e)
    {
        if (Drawing == null || e.Delta == 0) return false;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _wheel += e.Delta;
            while (Math.Abs(_wheel) >= 120)
            {
                int sign = Math.Sign(_wheel);
                _zoom.Step(sign, FocusAt(e.GetPosition(this)));
                _wheel -= sign * 120;
            }
            Update();
            return true;
        }
        bool horizontal = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (!_standalone && !horizontal && Percent <= 100) return false;
        var amount = .52 * e.Delta;
        if (!_zoom.Move(horizontal ? new(amount, 0) : new(0, amount))) return false;
        InvalidateVisual();
        return true;
    }

    internal bool Across(double delta)
    {
        if (Drawing == null || !_zoom.Move(new(-.52 * delta, 0))) return false;
        InvalidateVisual();
        return true;
    }

    internal bool Arrow(Key key)
    {
        Vector delta = key switch
        {
            Key.Left => new(42, 0), Key.Right => new(-42, 0),
            Key.Up => new(0, 42), Key.Down => new(0, -42), _ => default
        };
        if (delta == default || !_zoom.Move(delta)) return false;
        InvalidateVisual();
        return true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Drawing is not { } chart) return;
        var scale = Percent / 100;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            (ActualWidth - chart.Size.Width * scale) / 2 + _zoom.Pan.X,
            (ActualHeight - chart.Size.Height * scale) / 2 + _zoom.Pan.Y));
        dc.DrawDrawing(chart.Vector);
        dc.Pop();
        if (IsKeyboardFocused && ActualWidth >= 3 && ActualHeight >= 3)
            dc.DrawRoundedRectangle(null, new Pen((Brush)FindResource("AccentBrush"), 1),
                new Rect(.5, .5, ActualWidth - 1, ActualHeight - 1), 5, 5);
    }
}
