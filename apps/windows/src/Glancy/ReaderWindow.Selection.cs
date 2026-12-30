using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Documents;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private TextMarks _marks = null!;
    private ReadingPoint? _dragStart;
    private FlowDocumentScrollViewer? _dragSource;
    private ReadingRange? _joined;
    private bool _projecting;
    private bool _joining;
    private bool _pinnedDrag;
    private ImageSite? _pinnedRetry;
    private bool _reverseSelection;
    private DispatcherOperation? _deferredSelection;
    private readonly DispatcherTimer _selectionScroll = new() { Interval = TimeSpan.FromMilliseconds(32) };

    private WeakReference<ToolTip>? _readerHint;

    private void CloseReaderHint(bool keepToolbar = false)
    {
        if (_readerHint == null || !_readerHint.TryGetTarget(out var hint) || !hint.IsOpen) return;
        if (keepToolbar && hint.PlacementTarget is { } target && DocumentBar.IsAncestorOf(target)) return;
        hint.IsOpen = false;
    }

    static ReaderWindow()
    {
        // ToolTipOpening is direct, so a handler on the reader would
        // miss both the link Run and an image's retry button.
        // A tip may already be open when Ctrl+F brings the finder up.
        // WPF creates the popup for string content, so remember the
        // actual tip, scoped to this reader, only while it is alive.
        EventManager.RegisterClassHandler(typeof(ToolTip), System.Windows.Controls.ToolTip.OpenedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is ToolTip { PlacementTarget: { } target } tip &&
                    Window.GetWindow(target) is ReaderWindow window)
                    window._readerHint = new(tip);
            }));
        var guard = new ToolTipEventHandler(GuardHint);
        EventManager.RegisterClassHandler(typeof(Inline), ToolTipService.ToolTipOpeningEvent, guard);
        EventManager.RegisterClassHandler(typeof(ImageSite), ToolTipService.ToolTipOpeningEvent, guard);
        EventManager.RegisterClassHandler(typeof(Button), ToolTipService.ToolTipOpeningEvent, guard);
        EventManager.RegisterClassHandler(typeof(TextBox), ToolTipService.ToolTipOpeningEvent, guard);
    }

    private static void GuardHint(object sender, ToolTipEventArgs e)
    {
        if (sender is not DependencyObject target || Window.GetWindow(target) is not ReaderWindow window)
            return;
        var input = InputManager.Current.MostRecentInputDevice;
        var finder = window.Finder;
        if (finder.IsVisible && finder.IsKeyboardFocusWithin && input == Keyboard.PrimaryDevice &&
            target is not IInputElement { IsKeyboardFocusWithin: true })
        {
            // A stationary pointer can outlive a toolbar visit or a jump
            // past a waiting image. Keep the focused field's own hints.
            e.Handled = true;
            return;
        }
        if (target is Control control && window.DocumentBar.IsAncestorOf(control))
        {
            PlaceToolbarTip(control, finder.IsVisible && finder.VerticalAlignment == VerticalAlignment.Top
                ? finder.TranslatePoint(new Point(0, finder.ActualHeight), control).Y : null);
            return;
        }
        if (input != Mouse.PrimaryDevice || window._bound?.HasWideTables != true) return;
        var point = Mouse.GetPosition(window.ReaderView);
        var viewer = window.ViewerAt(point, out var bar);
        if (viewer == window.ReaderView || bar != null) return;
        var local = window.ReaderView.TranslatePoint(point, viewer);
        if (TableLayout.SourcePoint(viewer, local) != local) e.Handled = true;
    }

    // Prefer above the button. At the top edge of a maximized window WPF
    // flips below the placement rectangle, clear of the entire query field.
    internal static void PlaceToolbarTip(Control button, double? findBottom)
    {
        if (findBottom > button.ActualHeight)
        {
            ToolTipService.SetPlacement(button, PlacementMode.Top);
            ToolTipService.SetPlacementRectangle(button, new Rect(0, 0, button.ActualWidth, findBottom.Value + 4));
        }
        else
        {
            button.ClearValue(ToolTipService.PlacementProperty);
            button.ClearValue(ToolTipService.PlacementRectangleProperty);
        }
    }

    private void HookSelection()
    {
        _marks = new TextMarks { Reader = ReaderView, Content = () => _bound, Selection = () => _joined, Manual = SelectionRange };
        ReaderHost.Children.Add(_marks);
        ReaderHost.AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler((_, e) =>
        {
            if (_bound?.HasWideTables != true) return;
            var point = e.GetPosition(ReaderView);
            var viewer = ViewerAt(point, out var bar);
            if (viewer == ReaderView || bar != null) return;
            var local = ReaderView.TranslatePoint(point, viewer);
            if (TableLayout.SourcePoint(viewer, local) == local) return;
            e.Cursor = LinkHit(point)?.Link == null ? Cursors.IBeam : Cursors.Hand;
            e.Handled = true;
        }), true);
        ReaderHost.AddHandler(Mouse.MouseMoveEvent, new MouseEventHandler((_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && _marks.Matches.Count > 0)
                _marks.InvalidateVisual();
        }), true);
        ReaderHost.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) =>
        {
            if (_marks.Matches.Count > 0)
                _marks.InvalidateVisual();
        }), true);
        ReaderHost.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) =>
        {
            if (_marks.Needed)
                _marks.InvalidateVisual();
            if (_bound?.HasPanels == true) _panels?.InvalidateVisual();
        }), true);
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
        Closed += (_, _) =>
        {
            StopDrag();
            CancelProjection();
        };
        // A local null suppresses WPF's editor fallback (including English
        // labels in a Chinese reader on an English installation).
        ReaderView.ContextMenu = null;
    }

    private ImageSite? RetryAt(object? hit)
    {
        for (var visual = hit as Visual; visual != null && visual != ReaderView;
            visual = VisualTreeHelper.GetParent(visual) as Visual)
            if (visual is Button { Tag: ImageSite retry }) return retry;
        return null;
    }

    private void BeginDrag(MouseButtonEventArgs e, FlowDocumentScrollViewer clicked,
        Point point, bool pinned, ReadingMark? mark)
    {
        StopDrag();
        ForgetJoined();
        if (e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None)
            return;
        _dragStart = DragPoint(clicked, point);
        _dragSource = clicked;
        var link = pinned ? mark : LinkHit(point);
        if (link != null && (link.Link != null || SummaryAt(link.BlockIndex) != null))
            _linkPress = (link, point);
        if (!pinned) return;

        // The live glyph is outside the horizontal clip. Giving the
        // concealed editor a caret before mouse-up lets WPF move focus
        // or start its own selection beneath the projected column.
        if (clicked.Selection is { IsEmpty: false } selection)
            selection.Select(selection.Start, selection.Start);
        if (mark == null) clicked.Focus();
        _pinnedDrag = Mouse.Capture(ReaderHost);
        DiagLink(_pinnedDrag ? mark == null ? "blank" : "press" : "capture-lost");
        if (!_pinnedDrag) StopDrag();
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
        if (_linkPress != null)
        {
            if (StillClick(point)) return;
            _linkPress = null;
        }
        var viewer = ViewerAt(point, out var bar);
        var outside = point.Y < 0 || point.Y >= ReaderView.ActualHeight;
        if (!_joining)
        {
            // WPF normally extends a drag in a table into a rectangle.
            // Use the same linear reading range as keyboard copy and Find.
            if (bar != null) return;
            if (!_pinnedDrag && viewer == _dragSource && !outside && !InGrid(start.Block) &&
                (!(viewer.Parent is ScrollViewer) || TableLayout.Pinned(viewer) == 0) &&
                (!_bound.HasFlowCells || DragPoint(viewer, point) is not { } over || !InGrid(over.Block)))
                return;

            bool InGrid(int index) => _bound.Contains(index) && _bound.RootAt(index) is Table or
                BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer
                    { Document.Blocks.FirstBlock: Table } } };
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
            if (bar == null && DragEndAt(point) is { } finish)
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
        if (DragEndAt(p) is { } finish)
            SetJoined(new(origin, finish));
        view.MoveTo(view.Offset + Math.Sign(distance) * Math.Clamp(Math.Abs(distance), 6, 64));
    }

    private ReadingPoint? DragEndAt(Point point)
    {
        if (_bound == null || _reading == null || ReaderView.ActualHeight <= 2)
            return null;
        if (Viewport() is { } view)
        {
            if (point.Y <= 0 && _bound.First == 0 && view.Offset <= .5)
                return new ReadingPoint(0, 0);
            if (point.Y >= ReaderView.ActualHeight && _bound.Limit == _reading.Blocks.Count &&
                view.Offset >= view.Maximum - .5 && _bound.BlockRoots.Count > 0)
            {
                var tail = _bound.BlockRoots[^1].ContentEnd;
                if (tail.HasValidLayout &&
                    view.TryRect(tail.GetInsertionPosition(LogicalDirection.Backward), out var rect,
                        LogicalDirection.Backward) && view.Visible(rect))
                    return ReadingRange.Entire(_reading).End;
            }
        }
        point.Y = Math.Clamp(point.Y, 1, ReaderView.ActualHeight - 1);
        var viewer = ViewerAt(point, out _);
        return DragPoint(viewer, point);
    }

    private ReadingPoint? DragPoint(FlowDocumentScrollViewer viewer, Point point)
    {
        var local = TableLayout.SourcePoint(viewer, ReaderView.TranslatePoint(point, viewer));
        return SelectionHit.DragPoint(viewer, local, viewer != ReaderView) ??
            (_bound == null ? null : SelectionHit.Nearest(_bound, point));
    }

    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;
        var point = e.GetPosition(ReaderView);
        if (_pinnedRetry is { } retry)
        {
            var view = ViewerAt(point, out var bar);
            var local = ReaderView.TranslatePoint(point, view);
            var source = TableLayout.SourcePoint(view, local);
            e.Handled = true;
            bool same = bar == null && source != local && RetryAt(view.InputHitTest(source)) == retry;
            StopDrag();
            if (same) retry.Retry();
            return;
        }
        if (_pinnedDrag)
        {
            e.Handled = true;
            DiagLink(_joining ? "drag" : _linkPress == null ? "none" : "miss");
        }
        if (!_joining && _linkPress is { } press && StillClick(point) &&
            Keyboard.Modifiers == ModifierKeys.None && ReferenceEquals(LinkHit(point), press.Mark))
        {
            DiagLink("release");
            if (press.Mark.Link is { } link) QueueLink(link, mouse: true);
            else if (SummaryAt(press.Mark.BlockIndex) is { } group) ClickSummary(group);
        }
        if (_joining && _dragStart is { } start)
        {
            e.Handled = true;
            if (DragEndAt(e.GetPosition(ReaderView)) is { } finish)
                SetJoined(new(start, finish));
            // A pinned link defers focus so a click never exposes the
            // offscreen caret. A completed drag owns the next Ctrl+C,
            // including when it started with the find box focused.
            if (_pinnedDrag && _joined is { IsEmpty: false })
                FocusSelection();
        }
        StopDrag();
    }

    private void StopDrag()
    {
        _selectionScroll.Stop();
        _dragSource = null;
        if (_dragStart != null && (_diagrams != null || _math != null)) QueueFences();
        _dragStart = null;
        FlushPictures();
        _linkPress = null;
        _joining = false;
        _pinnedDrag = false;
        _pinnedRetry = null;
        if (Mouse.Captured == ReaderHost)
            ReaderHost.ReleaseMouseCapture();
    }

    private void SetJoined(ReadingRange range)
    {
        if (_joined == range)
            return;
        var previous = _joined;
        _reverseSelection = _dragStart is { } origin && origin == range.End && !range.IsEmpty;
        _joined = range;
        ProjectSelection(previous);
        CommandManager.InvalidateRequerySuggested();
    }

    private void CancelProjection()
    {
        _deferredSelection?.Abort();
        _deferredSelection = null;
    }

    private void ProjectSelection(ReadingRange? previous = null, bool retry = true)
    {
        if (_bound == null || _joined is not { } range || _projecting)
            return;
        _marks.InvalidateVisual();
        _projecting = true;
        try
        {
            ReaderView.IsInactiveSelectionHighlightEnabled = true;
            if (!SelectionHit.Paint(ReaderView, _bound, range, previous, _reverseSelection) && retry && _deferredSelection == null)
            {
                var current = _bound;
                _deferredSelection = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    _deferredSelection = null;
                    if (_session.IsAlive && _bound == current)
                        ProjectSelection(retry: false);
                });
            }
        }
        finally { _projecting = false; }
    }

    private void ForgetJoined()
    {
        if (_joined == null)
            return;
        CancelProjection();
        _joined = default(ReadingRange);
        ProjectSelection(retry: false);
        _joined = null;
        _reverseSelection = false;
    }

    private void SelectWhole()
    {
        if (PdfShown != null)
        {
            _pdfView!.SelectAll();
            return;
        }
        if (_reading == null)
            return;
        StopDrag();
        UserIntervened();
        SetJoined(ReadingRange.Entire(_reading));
        FocusSelection();
    }

    private void FocusSelection()
    {
        if (!ReaderView.IsKeyboardFocusWithin ||
            _diagrams != null && DiagramView.From(Keyboard.FocusedElement) != null)
            Keyboard.Focus(ReaderView);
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

    private bool HasSelection => _reading != null && SelectionRange() is { } range &&
        !range.Visible(_reading, _resources?.Folds).IsEmpty;

    private string SelectedText()
    {
        if (_reading == null)
            return "";
        if (_joined is { } range)
            return range.Text(_reading, _resources?.Folds);
        return ActiveSelection() is { IsEmpty: false } selection ?
            SelectionCopy.FromSelection(_reading, selection, _resources?.Folds) : "";
    }

    internal static void PlaceCopyMenu(ContextMenu menu, UIElement surface, bool keyboard, IInputElement? focus)
    {
        // A keyboard menu on a small in-document control belongs beside
        // that control, even when the mouse is parked elsewhere.
        var target = keyboard && focus is ButtonBase or FormulaGlyph ? (UIElement)focus : null;
        menu.PlacementTarget = target ?? surface;
        menu.Placement = !keyboard ? PlacementMode.MousePoint :
            target != null ? PlacementMode.Bottom : PlacementMode.Center;
    }

    private void OpenCopyMenu(bool keyboard = false)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("Flyout") };
        PlaceCopyMenu(menu, PdfShown != null ? _pdfView! : ReaderView, keyboard, Keyboard.FocusedElement);
        menu.Items.Add(new MenuItem { Header = Ui.T("复制", "Copy"), InputGestureText = "Ctrl+C",
            Command = ApplicationCommands.Copy, CommandTarget = this });
        var all = new MenuItem { Header = Ui.T("全选", "Select all"), InputGestureText = "Ctrl+A" };
        all.Click += (_, _) => SelectWhole();
        menu.Items.Add(all);
        AddSourceMenu(menu, keyboard);
        Ui.ShowMenu(menu);
    }
}
