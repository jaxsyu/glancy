using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;
using Microsoft.Win32;

namespace Glancy;

public partial class ReaderWindow : Window
{
    private readonly ReadingSession _session = new();
    private readonly DispatcherTimer _feedbackTimer;
    private readonly DispatcherTimer _captureTimer;
    private BoundReadingView? _bound;
    private ScrollViewer? _documentScroll;
    private FlowDocumentScrollViewer? _selectionOwner;
    private ReadingDocument? _reading;
    private string? _documentPath;
    private int _contentVersion;
    private int _restoreEpoch;
    private bool _hasDocument;
    private bool _muteScroll;
    private bool _endIntent;
    private bool _draggingThumb;
    private ReadingAnchor? _lastValid;
    private ReadingAnchor? _restoreTarget;
    private LocationMatchKind? _lastMatchKind;

    public ReaderWindow()
    {
        InitializeComponent();
        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _feedbackTimer.Tick += (_, _) => HideFeedback();
        _captureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _captureTimer.Tick += (_, _) =>
        {
            _captureTimer.Stop();
            TryStoreValidAnchor();
        };
        Closed += (_, _) => _session.Dispose();
        ReaderView.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => FinishDeferredFit()), true);
        ReaderView.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => FinishDeferredFit()), true);
        ReaderView.GotKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is FlowDocumentScrollViewer viewer)
            {
                _selectionOwner = viewer;
            }
        };
        CommandManager.AddPreviewCanExecuteHandler(this, OnPreviewCanExecute);
        CommandManager.AddPreviewExecutedHandler(this, OnPreviewExecuted);
    }

    public void OpenFromPath(string path)
    {
        RequestOpen(path, keepExistingOnFailure: _hasDocument);
    }

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Markdown (*.md;*.markdown)|*.md;*.markdown|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            Title = "打开 Markdown",
            AddToRecent = false,
        };

        var confirmed = dialog.ShowDialog(this) == true;
        if (!confirmed)
        {
            if (_hasDocument)
            {
                ShowFeedback("已取消，仍显示当前正文。");
            }

            return;
        }

        RequestOpen(dialog.FileName, keepExistingOnFailure: _hasDocument);
    }

    private void OnReloadCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = _hasDocument && !string.IsNullOrEmpty(_documentPath);
    }

    private void OnReload(object sender, ExecutedRoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_documentPath))
        {
            return;
        }

        RequestOpen(_documentPath, keepExistingOnFailure: true);
    }

    private void RequestOpen(string path, bool keepExistingOnFailure)
    {
        int loadId;
        CancellationToken token;
        try
        {
            loadId = _session.BeginLoad();
            token = _session.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            // Resolve once, before any asynchronous read (including sibling images).
            path = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            if (!keepExistingOnFailure)
            {
                ShowOpenSurface();
            }
            ShowFeedback("无法打开这份文件。");
            return;
        }

        CancelRestore(clearEndIntent: false);
        if (!_hasDocument)
        {
            TitleLabel.Text = "正在打开…";
            OpenSurface.Visibility = Visibility.Collapsed;
        }

        _ = LoadAsync(path, loadId, token, keepExistingOnFailure);
    }

    private async Task LoadAsync(string path, int loadId, CancellationToken token, bool keepExistingOnFailure)
    {
        LoadResult result;
        IReadOnlyDictionary<string, BitmapSource>? images;
        try
        {
            (result, images) = await Task.Run(() =>
            {
                var load = ReadingSession.LoadMarkdown(path, loadId, token);
                var batch = load.Document is null ? null : LocalImageLoader.Load(load.Document, token);
                return (load, batch);
            }, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!_session.IsCurrent(loadId))
        {
            return;
        }

        if (!result.Succeeded || result.Document is null || images is null)
        {
            if (!keepExistingOnFailure)
            {
                ShowOpenSurface();
            }

            ShowFeedback(result.Feedback);
            return;
        }

        Present(result.Document, images);
        if (!string.IsNullOrEmpty(result.Feedback))
        {
            ShowFeedback(result.Feedback);
        }
        else
        {
            HideFeedback();
        }
    }

    private void Present(SessionDocument session, IReadOnlyDictionary<string, BitmapSource> images)
    {
        var keepFocus = _hasDocument;
        var samePath = string.Equals(_documentPath, session.Path, StringComparison.OrdinalIgnoreCase);
        var restore = samePath ? _lastValid : null;
        if (!samePath)
        {
            _lastValid = null;
            _endIntent = false;
        }

        _hasDocument = true;
        _documentPath = session.Path;
        _reading = session.Document;
        _contentVersion++;
        Title = session.DisplayName;
        TitleLabel.Text = session.DisplayName;
        TitleLabel.ToolTip = session.DisplayName;
        OpenSurface.Visibility = Visibility.Collapsed;
        ReaderView.Visibility = Visibility.Visible;
        _bound = ReadingDocumentView.Create(session.Document, images);
        _selectionOwner = ReaderView;
        ReaderView.Document = _bound.Document;
        HookDocumentScroll();
        FitReaderWidth();
        if (_bound.Document is not null)
        {
            ApplyReaderLayout();
        }

        if (!keepFocus)
        {
            ReaderView.Focus();
        }

        DiagOnPresented();
        _restoreTarget = restore;
        ScheduleRestore();
    }

    partial void DiagOnPresented();
    partial void DiagOnMatch(string kind, string reason);

    private void ShowOpenSurface()
    {
        _hasDocument = false;
        _bound = null;
        _reading = null;
        _documentPath = null;
        _lastValid = null;
        _restoreTarget = null;
        Title = "Glancy";
        TitleLabel.Text = "打开一份 Markdown 文件";
        TitleLabel.ToolTip = null;
        UnhookDocumentScroll();
        _selectionOwner = null;
        ReaderView.Document = null;
        ReaderView.Visibility = Visibility.Collapsed;
        OpenSurface.Visibility = Visibility.Visible;
    }

    private void OnReaderHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_bound is null)
        {
            return;
        }

        var next = ViewportLayout.CappedReaderWidth(ReaderHost.ActualWidth);
        if (next <= 0 || Near(next, ReaderView.Width))
        {
            return;
        }

        var keep = _lastValid;
        FitReaderWidth();
        var reflowed = ApplyReaderLayout();
        if (reflowed && keep is not null)
        {
            _restoreTarget = keep;
            ScheduleRestore();
        }
    }

    private bool ApplyReaderLayout()
    {
        if (_bound is null || !double.IsFinite(ReaderView.Width) || ReaderView.Width <= 0)
        {
            return false;
        }

        var width = _documentScroll is { ViewportWidth: > 0 } scroll
            ? Math.Min(ReaderView.Width, scroll.ViewportWidth) : ReaderView.Width;
        var changed = ViewportLayout.TryApply(_bound.Document, width);
        _bound.FitBlocks(ReadingTheme.ColumnMetrics(width).Column, ReaderView.Selection);
        return changed;
    }

    private void FinishDeferredFit()
    {
        if (_bound?.DeferredFit == true && ActiveSelection() is not { IsEmpty: false })
        {
            ApplyReaderLayout();
        }
    }

    private void FitReaderWidth()
    {
        var width = ViewportLayout.CappedReaderWidth(ReaderHost.ActualWidth);
        if (width <= 0)
        {
            return;
        }

        ReaderView.Width = width;
    }

    private void OnPreviewCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Copy)
        {
            OnCopyCanExecute(sender, e);
        }
    }

    private void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Copy)
        {
            OnCopy(sender, e);
        }
    }

    private void OnCopyCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = _reading is not null && ActiveSelection() is { IsEmpty: false };
        e.Handled = true;
    }

    private void OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        if (_reading is null || ActiveSelection() is not { IsEmpty: false } selection)
        {
            return;
        }

        var text = SelectionCopy.FromSelection(_reading, selection);
        if (text.Length == 0)
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (ExternalException)
        {
        }
    }

    private TextSelection? ActiveSelection() =>
        _selectionOwner?.Document is null ? null : _selectionOwner.Selection;

    private FlowDocumentScrollViewer ViewerAt(Point point)
    {
        // Visual hit-testing still works when OriginalSource is a Run or a
        // template child and when opening a menu temporarily moves focus.
        var visual = VisualTreeHelper.HitTest(ReaderView, point)?.VisualHit;
        while (visual is not null)
        {
            if (visual is FlowDocumentScrollViewer viewer)
            {
                return viewer;
            }
            visual = VisualTreeHelper.GetParent(visual);
        }
        return ReaderView;
    }

    private void OnUserScrollInput(object sender, MouseWheelEventArgs e) =>
        CancelRestore(clearEndIntent: true);

    private void OnUserPointerInput(object sender, MouseButtonEventArgs e)
    {
        _selectionOwner = ViewerAt(e.GetPosition(ReaderView));
        if (e.OriginalSource is Thumb or RepeatButton or Track)
        {
            _draggingThumb = true;
        }

        CancelRestore(clearEndIntent: e.OriginalSource is not Thumb);
    }

    private void OnUserKeyInput(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Up or Key.Down or Key.Space)
        {
            CancelRestore(clearEndIntent: true);
        }
    }

    private void HookDocumentScroll()
    {
        UnhookDocumentScroll();
        ReaderView.UpdateLayout();
        _documentScroll = FindScrollViewer();
        if (_documentScroll is not null)
        {
            _documentScroll.ScrollChanged += OnReaderScrollChanged;
            _documentScroll.PreviewMouseLeftButtonUp += OnDocumentMouseUp;
        }
    }

    private void UnhookDocumentScroll()
    {
        if (_documentScroll is not null)
        {
            _documentScroll.ScrollChanged -= OnReaderScrollChanged;
            _documentScroll.PreviewMouseLeftButtonUp -= OnDocumentMouseUp;
            _documentScroll = null;
        }
    }

    private void OnDocumentMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_documentScroll is not null && _draggingThumb && AtDocumentEnd(_documentScroll))
        {
            _endIntent = true;
        }

        _draggingThumb = false;
    }

    private void OnReaderScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != _documentScroll || _documentScroll is not { } viewer)
        {
            return;
        }
        if (e.ViewportWidthChange != 0)
        {
            ApplyReaderLayout();
        }

        if (_draggingThumb && Mouse.LeftButton == MouseButtonState.Released)
        {
            if (AtDocumentEnd(viewer))
            {
                _endIntent = true;
            }

            _draggingThumb = false;
        }

        if (_muteScroll)
        {
            return;
        }

        if (e.ExtentHeightChange != 0 && _endIntent)
        {
            _muteScroll = true;
            viewer.ScrollToBottom();
            _muteScroll = false;
            return;
        }

        if (e.VerticalChange != 0 && !AtDocumentEnd(viewer))
        {
            _endIntent = false;
        }

        RequestCapture();
    }

    private void CancelRestore(bool clearEndIntent)
    {
        _restoreEpoch++;
        _restoreTarget = null;
        if (clearEndIntent)
        {
            _endIntent = false;
        }
    }

    private void ScheduleRestore()
    {
        var epoch = _restoreEpoch;
        Dispatcher.BeginInvoke(() =>
        {
            if (epoch != _restoreEpoch)
            {
                return;
            }

            TryRestore(epoch);
        }, DispatcherPriority.Loaded);
    }

    private void TryRestore(int epoch)
    {
        if (epoch != _restoreEpoch || _restoreTarget is null || _reading is null || _bound is null)
        {
            return;
        }

        var match = LocationMatcher.Match(_reading, _restoreTarget, _contentVersion);
        _lastMatchKind = match.Kind;
        DiagOnMatch(match.Kind.ToString(), match.Reason);
        if (match.Kind is LocationMatchKind.FallbackNotFound)
        {
            return;
        }

        if (match.BlockIndex < 0 || match.BlockIndex >= _bound.BlockRoots.Count)
        {
            return;
        }

        var pointer = SelectionCopy.PointerAt(_bound.BlockRoots[match.BlockIndex], match.CharOffset);
        if (pointer is null)
        {
            return;
        }

        _muteScroll = true;
        pointer.Paragraph?.BringIntoView();
        UpdateLayout();
        var viewer = FindScrollViewer();
        var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
        if (viewer is not null && rect.Height > 0 && !double.IsNaN(rect.Y))
        {
            var delta = rect.Y - _restoreTarget.ViewportY;
            var bound = Math.Max(ReadingTheme.BodyLineHeight, viewer.ViewportHeight);
            if (Math.Abs(delta) > 0.5 && Math.Abs(delta) <= bound)
            {
                viewer.ScrollToVerticalOffset(viewer.VerticalOffset + delta);
            }
        }

        _muteScroll = false;
        _restoreTarget = null;
        RequestCapture();
    }

    private void RequestCapture()
    {
        if (_muteScroll || _reading is null)
        {
            return;
        }

        _captureTimer.Stop();
        _captureTimer.Start();
    }

    private void TryStoreValidAnchor()
    {
        if (_muteScroll || _reading is null || _bound is null)
        {
            return;
        }

        var viewer = FindScrollViewer();
        if (viewer is null || viewer.ViewportHeight <= 1)
        {
            return;
        }

        var targetY = viewer.ViewportHeight * 0.25;
        var hit = HitAnchor(targetY);
        if (hit is null)
        {
            return;
        }

        var (blockIndex, offset, rect) = hit.Value;
        if (rect.Height < 4 || double.IsNaN(rect.Y) || rect.Y < -1 || rect.Y > viewer.ViewportHeight + 1)
        {
            return;
        }

        _lastValid = LocationMatcher.Capture(
            _reading,
            _contentVersion,
            blockIndex,
            offset,
            rect.Y,
            rect.Height > 1 ? rect.Height : ReadingTheme.BodyLineHeight);
    }

    private (int BlockIndex, int Offset, Rect Rect)? HitAnchor(double targetY)
    {
        if (_bound is null || _bound.BlockRoots.Count == 0)
        {
            return null;
        }

        var lo = 0;
        var hi = _bound.BlockRoots.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            var midRect = _bound.BlockRoots[mid].ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (midRect.Height <= 0 || double.IsNaN(midRect.Y) || midRect.Y < targetY)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        var root = _bound.BlockRoots[lo];
        var pointer = root.ContentStart;
        var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
        if (rect.Height <= 0 || double.IsNaN(rect.Y))
        {
            return null;
        }

        if (SelectionCopy.TryMap(pointer, out var mark))
        {
            return (mark.BlockIndex, mark.Offset, rect);
        }

        return (lo, 0, rect);
    }

    private ScrollViewer? FindScrollViewer()
    {
        ScrollViewer? best = null;
        WalkScroll(ReaderView, viewer =>
        {
            if (viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled)
            {
                return;
            }

            if (best is null || viewer.ExtentHeight > best.ExtentHeight)
            {
                best = viewer;
            }
        });
        return best;
    }

    private static void WalkScroll(DependencyObject root, Action<ScrollViewer> found)
    {
        if (root is ScrollViewer viewer)
        {
            found(viewer);
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            WalkScroll(VisualTreeHelper.GetChild(root, i), found);
        }
    }

    private static bool AtDocumentEnd(ScrollViewer viewer)
    {
        var remain = viewer.ExtentHeight - viewer.ViewportHeight - viewer.VerticalOffset;
        return remain <= 2;
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.5;

    private void ShowFeedback(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            HideFeedback();
            return;
        }

        FeedbackText.Text = message;
        FeedbackBar.Visibility = Visibility.Visible;
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void HideFeedback()
    {
        _feedbackTimer.Stop();
        FeedbackBar.Visibility = Visibility.Collapsed;
    }
}
