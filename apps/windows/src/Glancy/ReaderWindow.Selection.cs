using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private ReadingPoint? _dragStart;
    private FlowDocumentScrollViewer? _dragSource;
    private ReadingRange? _joined;
    private bool _projecting;
    private bool _joining;
    private readonly DispatcherTimer _selectionScroll = new() { Interval = TimeSpan.FromMilliseconds(32) };

    private void HookSelection()
    {
        ReaderHost.AddHandler(Mouse.PreviewMouseMoveEvent, new MouseEventHandler(ExtendDrag), true);
        ReaderHost.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(EndDrag), true);
        ReaderHost.LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == ReaderHost)
                StopDrag();
        };
        ReaderView.RequestBringIntoView += (_, e) =>
        {
            if (_projecting)
                e.Handled = true;
        };
        _selectionScroll.Tick += (_, _) => ScrollDuringDrag();
        Deactivated += (_, _) => StopDrag();
        Closed += (_, _) => StopDrag();
        ReaderView.ContextMenuOpening += (_, e) =>
        {
            if (_joined is not { IsEmpty: false })
                return;
            e.Handled = true;
            OpenCopyMenu();
        };
    }

    private void BeginDrag(MouseButtonEventArgs e, FlowDocumentScrollViewer clicked)
    {
        StopDrag();
        ForgetJoined();
        if (e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None)
            return;
        _dragStart = SelectionHit.At(clicked, e.GetPosition(clicked));
        _dragSource = clicked;
    }

    private void ExtendDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            StopDrag();
            return;
        }
        if (_dragStart is not { } start || _reading == null || _bound == null)
            return;
        var point = e.GetPosition(ReaderView);
        var viewer = ViewerAt(point, out var bar);
        var outside = point.Y < 0 || point.Y >= ReaderView.ActualHeight;
        if (!_joining)
        {
            // Keep WPF's native selection inside one text container. Take
            // over only at a real boundary or when autoscroll must recycle.
            if (viewer == _dragSource && !outside || bar != null)
                return;
            if (!outside && SelectionHit.At(viewer, e.GetPosition(viewer)) == null)
                return;
            if (!Mouse.Capture(ReaderHost))
                return;
            _joining = true;
        }
        e.Handled = true;
        if (outside)
            _selectionScroll.Start();
        else
        {
            _selectionScroll.Stop();
            if (bar == null && SelectionHit.At(viewer, e.GetPosition(viewer)) is { } finish)
                SetJoined(new(start, finish));
        }
    }

    private void ScrollDuringDrag()
    {
        if (!_joining || Mouse.LeftButton != MouseButtonState.Pressed || _dragStart is not { } origin)
        {
            StopDrag();
            return;
        }
        var p = Mouse.GetPosition(ReaderView);
        var height = ReaderView.ActualHeight;
        var distance = p.Y < 0 ? p.Y : Math.Max(0, p.Y - height);
        if (distance == 0 || Viewport() is not { } view)
            return;
        var edge = distance < 0 ? 0 : height;
        var x = Math.Clamp(p.X, 0, ReaderView.ActualWidth);
        for (int step = 4; step <= 64; step += 6)
        {
            var target = new Point(x, edge - Math.Sign(distance) * step);
            var viewer = ViewerAt(target, out _);
            if (SelectionHit.At(viewer, ReaderView.TranslatePoint(target, viewer)) is not { } finish)
                continue;
            SetJoined(new(origin, finish));
            break;
        }
        view.MoveTo(view.Offset + Math.Sign(distance) * Math.Clamp(Math.Abs(distance), 6, 64));
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;
        if (_joining && _dragStart is { } start)
        {
            e.Handled = true;
            var viewer = ViewerAt(e.GetPosition(ReaderView), out var bar);
            if (bar == null && SelectionHit.At(viewer, e.GetPosition(viewer)) is { } finish)
                SetJoined(new(start, finish));
        }
        StopDrag();
    }

    private void StopDrag()
    {
        _selectionScroll.Stop();
        _dragSource = null;
        _dragStart = null;
        _joining = false;
        if (Mouse.Captured == ReaderHost)
            ReaderHost.ReleaseMouseCapture();
    }

    private void SetJoined(ReadingRange range)
    {
        if (_joined == range)
            return;
        _joined = range;
        ProjectSelection();
        CommandManager.InvalidateRequerySuggested();
    }

    private void ProjectSelection()
    {
        if (_bound == null || _joined is not { } range || _projecting)
            return;
        _projecting = true;
        try
        {
            ReaderView.IsInactiveSelectionHighlightEnabled = true;
            SelectionHit.Paint(ReaderView, _bound, range);
        }
        finally { _projecting = false; }
    }

    private void ForgetJoined()
    {
        if (_joined == null)
            return;
        _joined = default(ReadingRange);
        ProjectSelection();
        _joined = null;
    }

    private void SelectWhole()
    {
        if (_reading == null)
            return;
        StopDrag();
        UserIntervened();
        SetJoined(ReadingRange.Entire(_reading));
    }

    private ReadingRange? SelectionRange()
    {
        if (_joined != null)
            return _joined;
        if (ActiveSelection() is not { IsEmpty: false } selection ||
            !SelectionCopy.TryMap(selection.Start, out var a) ||
            !SelectionCopy.TryMap(selection.End, out var b, isEnd: true))
            return null;
        return new ReadingRange(new(a.BlockIndex, a.Offset), new(b.BlockIndex, b.Offset));
    }

    private bool HasSelection => _reading != null &&
        (_joined is { } range ? !range.IsEmpty : ActiveSelection() is { IsEmpty: false });

    private string SelectedText()
    {
        if (_reading == null)
            return "";
        if (_joined is { } range)
            return range.Text(_reading);
        return ActiveSelection() is { IsEmpty: false } selection ?
            SelectionCopy.FromSelection(_reading, selection) : "";
    }

    private void OpenCopyMenu()
    {
        var menu = new ContextMenu
        {
            PlacementTarget = ReaderView, Placement = PlacementMode.MousePoint,
            Style = (Style)FindResource("Flyout"),
        };
        menu.Items.Add(new MenuItem { Header = "复制", InputGestureText = "Ctrl+C",
            Command = ApplicationCommands.Copy, CommandTarget = this });
        var all = new MenuItem { Header = "全选", InputGestureText = "Ctrl+A" };
        all.Click += (_, _) => SelectWhole();
        menu.Items.Add(all);
        menu.IsOpen = true;
    }
}
