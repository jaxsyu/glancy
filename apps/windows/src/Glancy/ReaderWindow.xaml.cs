using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;
using Microsoft.Win32;

namespace Glancy;

public partial class ReaderWindow : Window
{
    private readonly ReadingSession _session;
    private readonly DispatcherTimer _feedbackTimer;
    private readonly DispatcherTimer _captureTimer;
    private BoundReadingView? _bound;
    private ScrollViewer? _documentScroll;
    private readonly WheelMotion _vertical = new();
    private readonly WheelMotion _horizontal = new();
    private FlowDocumentScrollViewer? _selectionOwner;
    private ReadingDocument? _reading;
    private string? _documentPath;
    private readonly ReadingPosition _position = new();
    private ReadingType _type = ReadingType.Default;
    private bool _hasDocument;
    private long _captureSequence;
    private RestoreRequest? _pending;
    private DispatcherOperation? _check;

    public ReaderWindow() : this(new ReadingSession()) { }

    internal ReaderWindow(ReadingSession session)
    {
        _session = session;
        if (_session.CurrentLoadId != 0)
            DiagOnOpeningStep(_session.CurrentLoadId, "read");
        _appearance = ((App)Application.Current).Appearance;
        _appearance.Watch(this);
        TraceStartup("xaml");
        InitializeComponent();
        TraceStartup("controls");
        InitializeChrome();
        TraceStartup("chrome");
        ApplyOptions(Host.Settings, false);
        TraceStartup("options");
        HookImages();
        HookSelection();
        HookFences();
        HookFind();
        HookUpdates();
        HookHistory();
        DpiChanged += (_, _) => FitHeader();
        _feedbackTimer = new DispatcherTimer();
        _feedbackTimer.Tick += (_, _) => HideFeedback();
        _captureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _captureTimer.Tick += (_, _) =>
        {
            _captureTimer.Stop();
            if (_pending is null && _session.IsAlive)
            {
                var hit = CaptureVisible();
                _position.Store(hit, _captureSequence);
                DiagOnCapture(hit);
            }
        };
        Closed += (_, _) =>
        {
            StopRestore();
            _feedbackTimer.Stop();
            _captureTimer.Stop();
            ClearOutline();
            _session.Dispose();
            CloseFind(reset: true);
            LeavePdf();
            _position.Intervene();
            DetachText();
            DiagOnClosed();
        };
        ReaderView.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnDragStarted), true);
        ReaderView.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnDragCompleted), true);
        ReaderView.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => FinishDeferredFit()), true);
        ReaderView.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => FinishDeferredFit()), true);
        ReaderView.GotKeyboardFocus += (_, e) =>
        {
            if (_joined == null && Mouse.LeftButton == MouseButtonState.Released && Mouse.RightButton == MouseButtonState.Released
                && e.NewFocus is FlowDocumentScrollViewer viewer)
            {
                SetSelectionOwner(viewer);
            }
        };
        CommandManager.AddPreviewCanExecuteHandler(this, OnPreviewCanExecute);
        CommandManager.AddPreviewExecutedHandler(this, OnPreviewExecuted);
    }

    private App Host => (App)Application.Current;
    // The file panel owns the original strings and both copy commands.
    // A relocation can keep the very same file name in another folder.
    private void SetDocumentPath(string? path)
    {
        if (_fly == Fly.File && _documentPath != path) HideFly();
        _documentPath = path;
    }

    internal string? PathInView => _documentPath;
    internal bool Alive => _session.IsAlive;
    internal Task Opening { get; private set; } = Task.CompletedTask;
    internal int OpenVersion => _session.CurrentLoadId;
    internal bool Available => !_hasDocument && _loadingPath == null;
    internal bool Owns(string path) => DocumentPaths.Comparer.Equals(_documentPath, path) ||
        DocumentPaths.Comparer.Equals(_loadingPath, path);
    internal OpenProblem? OpenFailure => !_hasDocument && _retryPath != null ?
        new(MarkdownPath.DisplayName(_retryPath), _loadIssue) : null;

    internal Task OpenFromPath(string path, FileRevision? expected = null)
    {
        DiagOnOpen("path");
        return RequestOpen(path, keepExistingOnFailure: _hasDocument, expected: expected);
    }

    internal void SetCaption((string Window, string Header, int Difference) label)
    {
        RefreshBack();
        if (_headerLabel == label.Header && _headerDifference == label.Difference) return;
        _headerDifference = label.Difference;
        _headerLabel = label.Header;
        Title = label.Window + " — Glancy";
        AutomationProperties.SetName(this, Title);
        DescribePath();
        FileButton.ToolTip = new TextBlock { Text = _headerLabel, MaxWidth = 480, TextWrapping = TextWrapping.Wrap };
        FitHeader();
    }

    internal void ReportFailures(IReadOnlyList<OpenProblem> failures, int count)
    {
        _failures = failures;
        _failureCount = count;
        BatchDetails.Text = string.Join("\n", failures.Select(f => f.Display(Ui.English)));
        BatchLabel.Text = Ui.T($"{count} 份文件未能打开", count == 1 ? "1 file did not open" : $"{count} files did not open");
        // Leave the launcher action reachable even in a minimum-height
        // empty window. The caption still identifies the application.
        BrandMark.Visibility = HomeTitle.Visibility = Visibility.Collapsed;
        BatchBar.Visibility = Visibility.Visible;
    }

    private void DismissBatch(object sender, RoutedEventArgs e)
    {
        BatchBar.Visibility = Visibility.Collapsed;
        _failures = [];
        _failureCount = 0;
        BatchDetails.Text = "";
        BrandMark.Visibility = HomeTitle.Visibility = Visibility.Visible;
        if (Finder.IsVisible) Query.Focus();
        else if (OpenSurface.IsVisible) StartButton.Focus();
        else FocusBody();
    }

    private void OnOpen(object sender, ExecutedRoutedEventArgs e)
    {
        var relocate = e.Parameter is "relocate" && _hasDocument;
        var dialog = new OpenFileDialog
        {
            Filter = "Markdown & PDF (*.md;*.markdown;*.pdf)|*.md;*.markdown;*.pdf|" +
                "Markdown (*.md;*.markdown)|*.md;*.markdown|PDF (*.pdf)|*.pdf|" + Ui.T("所有文件", "All files") + " (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = !relocate,
            Title = relocate ? Ui.T("重新定位文档", "Locate document") : Ui.T("打开文件", "Open file"),
            AddToRecent = false,
        };
        if (dialog.ShowDialog(this) == true && Alive)
            Host.OpenDocuments(dialog.FileNames, this, relocate);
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

        DiagOnOpen(e.Parameter as string ?? "refresh");
        _ = RequestOpen(_documentPath, keepExistingOnFailure: true);
    }

    private Task RequestOpen(string path, bool keepExistingOnFailure, bool automatic = false, bool acceptEmpty = false,
        FileRevision? expected = null)
    {
        path = DocumentPaths.Absolute(path);
        int loadId;
        Task<LoadResult>? first;
        CancellationToken token;
        try
        {
            loadId = _session.BeginLoad(path, expected, out first);
            token = _session.Token;
        }
        catch (ObjectDisposedException)
        {
            return Task.CompletedTask;
        }
        if (!_hasDocument)
        {
            ShowLoading();
        }

        DiagOnOpeningStep(loadId, "begin");
        BeginOpening(path);
        _requestedPage = null;
        _linkIdentity = null;
        var operation = Opening = Files.Handoff.Pdf(path)
            ? LoadPdf(path, loadId, token, keepExistingOnFailure, automatic, expected)
            : LoadAsync(path, loadId, token, keepExistingOnFailure, automatic, acceptEmpty, expected, first);
        _ = ReleaseOpening(operation);
        return operation;
    }

    private async Task ReleaseOpening(Task operation)
    {
        try { await operation; }
        finally
        {
            if (Opening == operation)
                Opening = Task.CompletedTask;
        }
    }

    private async Task LoadAsync(string path, int loadId, CancellationToken token, bool keepExistingOnFailure,
        bool automatic, bool acceptEmpty, FileRevision? expected, Task<LoadResult>? first)
    {
        var samePath = string.Equals(_documentPath, path, StringComparison.OrdinalIgnoreCase);
        var previous = samePath ? _reading : null;
        ReadingRevision? changes = null;
        var generation = Host.Positions.Generation;
        var intent = _position.UserSequence;
        (ReadingAnchor? Anchor, bool Approximate) saved = default;
        var protectEmpty = !acceptEmpty && previous?.SourceText.Length > 0;
        LoadResult result;
        SegmentHeights? heights;
        try
        {
            for (var attempt = 0; ; ++attempt)
            {
                var initial = attempt == 0 && first != null ? await first : null;
                var prepared = await Task.Run(() =>
                {
                    var load = initial ?? ReadingSession.LoadMarkdown(path, loadId, token, automatic ? previous : null, expected);
                    var unchanged = load.Document == null || ReferenceEquals(load.Document.Document, previous);
                    var revision = !unchanged && previous != null
                        ? new ReadingRevision(previous, load.Document!.Document, token) : null;
                    var index = unchanged ? null : PrepareLongReading(load.Document!.Document, token);
                    return (load, revision, index);
                }, token);
                (result, changes, heights) = prepared;
                if (!_session.IsCurrent(loadId))
                    return;

                if (result.Document is { } candidate)
                {
                    DiagOnOpeningStep(loadId, "model");
                    if (!samePath)
                        saved = await SavedLocation(path, candidate.Document, _position.Version + 1, token);
                    // Let pending input and its arrange pass reach the old document.
                    if (_hasDocument)
                        await Dispatcher.Yield(DispatcherPriority.Background);
                    var epoch = Volatile.Read(ref _watchEpoch);
                    var valid = await Task.Run(() => DocumentMonitor.Matches(path, candidate.Revision), token);
                    if (!_session.IsCurrent(loadId))
                        return;
                    if (IdentityChanged(loadId, candidate.Revision))
                    {
                        result = ReadingSession.Changed(loadId);
                        break;
                    }
                    if (!valid || samePath && epoch != Volatile.Read(ref _watchEpoch))
                        result = ReadingSession.Changed(loadId);
                }
                if (expected.HasValue || attempt >= 3 || !(result.Status == DocumentReadStatus.Changed ||
                    samePath && result.Status == DocumentReadStatus.Missing ||
                    protectEmpty && result.Status == DocumentReadStatus.Empty))
                    break;
                await Task.Delay(70 << attempt, token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!_session.IsCurrent(loadId))
            return;

        FinishOpening();
        if (result.Succeeded && result.Document != null && ReferenceEquals(result.Document.Document, previous))
        {
            StartMonitoring(path, result.Document.Revision);
            return;
        }
        if (protectEmpty && result.Status == DocumentReadStatus.Empty)
        {
            ShowLoadIssue(path, "新版暂时为空，仍显示原来的内容。", true);
            return;
        }
        if (!result.Succeeded || result.Document is null)
        {
            if (!keepExistingOnFailure)
            {
                ShowOpenSurface();
            }

            _registration = null;
            ShowLoadIssue(path, MarkdownPath.IsMarkdownFile(path) ? result.Feedback : "请选择 Markdown 或 PDF 文件。", false);
            return;
        }

        if (generation != Host.Positions.Generation || intent != _position.UserSequence)
            saved = default;
        if (!samePath)
            CommitPosition();
        LeavePdf();
        DiagOnOpeningStep(loadId, "build");
        var recovery = Present(result.Document, saved.Anchor, changes, heights);
        DiagOnOpeningStep(loadId, "commit");
        StartMonitoring(path, result.Document.Revision);
        if (!samePath)
            RegisterShown(path);
        if (recovery == Recovery.Section)
            ShowFeedback("原段落已变更，已回到原章节。", "The passage changed. Returned to its section.");
        else if (recovery == Recovery.Nearby)
            ShowFeedback("已恢复到接近上次阅读的位置。", "Returned near your previous reading position.");
        else if (saved.Approximate)
            ShowFeedback("已回到上次阅读位置附近。");
        else if (!string.IsNullOrEmpty(result.Feedback))
        {
            ShowFeedback(result.Feedback);
        }
        else
        {
            HideFeedback();
        }
    }

    private Recovery Present(SessionDocument session, ReadingAnchor? saved,
        ReadingRevision? changes, SegmentHeights? heights)
    {
        DiscardExpiredHistory();
        var historyGeneration = saved != null ? Host.Positions.Generation :
            _pending?.HistoryGeneration;
        var keepFocus = _hasDocument;
        var samePath = string.Equals(_documentPath, session.Path, StringComparison.OrdinalIgnoreCase);
        var folds = samePath && _reading != null && _resources?.Folds is { } previous
            ? previous.Next(_reading, session.Document) : new HtmlFolds();
        BeginDiagrams(session.Document, samePath ? changes : null);
        var images = BeginImages(session, folds);
        TraceStartup("images");
        var bound =
            heights != null ? null :
            ReadingDocumentView.Build(session.Document, images);
        var live = samePath ? CaptureVisible() : null;
        var progress = samePath ? ReadingFraction() : 0;
        var selected = changes?.Manual(SelectionRange());
        var offsets = WideOffsets(changes);
        var recovery = Recovery.Exact;
        DiagBeforeLayout();
        var restore = _position.Commit(samePath, live, _pending, out var progressTarget) ?? saved;
        if (progressTarget.HasValue)
            recovery = Recovery.Nearby;
        else if (changes != null && !_position.FollowEnd)
        {
            var mapped = changes.Restore(restore, _position.Version, progress);
            restore = mapped.Anchor;
            progressTarget = mapped.Progress;
            if (mapped.Approximate)
                recovery = mapped.Section ? Recovery.Section : Recovery.Nearby;
        }
        LocationMatch? match = null;
        StopRestore();
        _captureTimer.Stop();
        if (bound == null)
        {
            if (restore != null && !_position.FollowEnd)
                match = LocationMatcher.Match(session.Document, restore, _position.Version);
            bound = CreateSegments(session.Document, images, heights!, match, restore);
        }
        else if (Segmented)
            ResetSegments();

        StopDrag();
        CancelProjection();
        _joined = null;
        ReaderView.SelectionOpacity = .36;
        TraceStartup("bound");
        _marks.InvalidateVisual();
        _hasDocument = true;
        SetDocumentPath(session.Path);
        var previousModel = _reading;
        _contextPoint = null;
        EndFences();
        _reading = session.Document;
        if (!samePath)
        {
            ShowDocumentHeader(session.DisplayName);
            Host.UpdateCaptions();
        }
        ReaderView.Visibility = Visibility.Visible;
        _bound = bound;
        ResetOutline(samePath);
        SetSelectionOwner(ReaderView);
        ReaderView.Document = _bound.Document;
        TraceStartup("attached");
        HookDocumentScroll();
        FitReaderWidth();
        ApplyReaderLayout();
        TraceStartup("layout");

        if (!samePath)
            CloseFind(reset: true);
        else if (Finding)
            FindText(previousModel);
        if (selected.HasValue)
            SetJoined(selected.Value);
        RestoreOffsets(offsets);

        if (!keepFocus && IsActive)
            ReaderView.Focus();

        DiagOnPresented(live, restore);
        if (!samePath && saved == null)
        {
            Schedule(new RestoreRequest(_position, Destination.Start));
        }
        else if (_position.EndTarget is { } end)
        {
            Schedule(end);
        }
        else if (progressTarget is { } fraction)
            RestoreProgress(fraction);
        else
        {
            RestoreCharacter(restore, match, historyGeneration);
        }
        return recovery;
    }

    static partial void TraceStartup(string phase);
    partial void DiagOnOpeningStep(int id, string stage);
    partial void DiagOnOpen(string source);
    partial void DiagBeforeLayout();
    partial void DiagOnQueue();
    partial void DiagOnCheck(ReadingViewport? viewport);
    partial void DiagOnTarget(bool laidOut);
    partial void DiagOnScroll(ScrollChangedEventArgs change);
    partial void DiagOnStop(bool queued);
    partial void DiagOnFinish();
    partial void DiagOnPresented(ReadingAnchor? live, ReadingAnchor? restore);
    partial void DiagOnCapture(ReadingAnchor? hit);
    partial void DiagOnClosed();
    partial void DiagOnRestore(string stage, ReadingAnchor? anchor, double y = double.NaN, double sent = double.NaN);
    partial void DiagOnMatch(string kind, string reason);

    // Closing a reader must retire its document even if WPF still holds
    // a control, for example while moving keyboard focus to another window.
    private void DetachText()
    {
        UnhookDocumentScroll();
        _bound = null;
        _reading = null;
        _selectionOwner = null;
        _joined = null;
        _contextPoint = null;
        ResetSegments();
        ReaderView.Document = null;
        ReaderView.Visibility = Visibility.Collapsed;
    }

    private void BrandVisibility(object sender, DependencyPropertyChangedEventArgs e)
    {
        // A direct document launch need not decode the empty-window image.
        if (e.NewValue is true && sender is Image { Source: null } mark)
            mark.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Glancy-256.png"));
    }

    private void ShowOpenSurface()
    {
        LeavePdf();
        StopDrag();
        CancelProjection();
        DetachText();
        ReaderView.SelectionOpacity = .36;
        _marks.InvalidateVisual();
        StopMonitoring();
        _hasDocument = false;
        EndFences();
        BeginDiagrams();
        ResetOutline(false);
        CloseFind(reset: true);
        SetDocumentPath(null);
        StopRestore();
        _position.Intervene();
        _closeOnFirstCancel = false;
        _fileName = _headerLabel = "";
        FitHeader();
        EndImages();
        OpenSurface.Visibility = Visibility.Visible;
    }

    private void OnReaderHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_bound is null)
        {
            return;
        }

        var next = ReaderWidth();
        if (next <= 0 || Near(next, ReaderView.Width))
        {
            return;
        }

        if (Near(ViewportLayout.CappedReaderWidth(next, _type.Width), _bound.Document.PageWidth))
        {
            FitReaderWidth();
            return;
        }

        DiscardExpiredHistory();
        // ReaderView still has its old width here. Subsequent resize events
        // reuse the first valid character until the reader takes over.
        if (_bound.First == 0 && !_position.FollowEnd && _pending == null &&
            _documentScroll is { VerticalOffset: <= .5 })
        {
            // At the document start the top padding, not the old heading
            // baseline, is the reference when crossing a width breakpoint.
            Schedule(new RestoreRequest(_position, Destination.Start));
        }
        else if (!_position.FollowEnd && _pending?.Destination is not (Destination.Start or Destination.Progress))
        {
            _position.BeforeResize(_pending?.Anchor ??
                (_position.ResizeOrigin is null && _position.Cached is null ? CaptureVisible() : null));
        }
        DiagBeforeLayout();
        FitReaderWidth();
        ApplyReaderLayout();
        RestoreAfterResize();
    }

    private void RestoreAfterResize()
    {
        if (_position.EndTarget is { } end)
        {
            Schedule(end);
        }
        else if (_pending is { Destination: Destination.Progress } progress && progress.IsCurrent(_position))
            RestoreProgress(progress.Fraction);
        else if (_pending is not null)
        {
            QueueCheck();
        }
        else if (_position.ResizeOrigin is { } origin)
        {
            RestoreCharacter(origin);
        }
        else
        {
            RequestCapture();
        }
    }

    private bool ApplyReaderLayout()
    {
        if (_bound is null || !double.IsFinite(ReaderView.Width) || ReaderView.Width <= 0)
        {
            return false;
        }

        var width = ViewportLayout.CappedReaderWidth(ReaderView.Width, _type.Width);
        if (_documentScroll is { } viewer &&
            viewer.Template?.FindName("PART_ScrollContentPresenter", viewer) is ScrollContentPresenter presenter)
            presenter.MaxWidth = ViewportLayout.CappedReaderWidth(double.PositiveInfinity, _type.Width);
        if (_reading != null)
            _bound.ApplyType(_reading, _type, ReaderView.Width);
        var changed = ViewportLayout.TryApply(_bound.Document, width, _type.Width);
        if (Segmented)
        {
            SegmentWidthChanged(_bound.Document.ColumnWidth);
        }
        RefreshPanels();
        FitImages();
        _bound.FitBlocks(_bound.Document.ColumnWidth, _joined == null ? _selectionOwner : null);
        ProjectSelection();
        QueueFindReveal();
        return changed;
    }

    private void FinishDeferredFit()
    {
        if (_bound?.DeferredFit == true)
        {
            ApplyReaderLayout();
        }
    }

    private double ReaderWidth() => ReaderHost.ActualWidth;

    private void FitReaderWidth()
    {
        var width = ReaderWidth();
        if (width <= 0)
        {
            return;
        }

        ReaderView.Width = width;
    }

    private static bool BlockDuringConfirmation(ICommand command) =>
        command == ApplicationCommands.Open || command == NavigationCommands.Refresh ||
        Keyboard.FocusedElement is not TextBoxBase &&
        (command == ApplicationCommands.Copy || command == ApplicationCommands.SelectAll);

    private void OnPreviewCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (Prompt.Showing && BlockDuringConfirmation(e.Command))
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBoxBase)
            return;
        if (e.Command == ApplicationCommands.Copy)
        {
            OnCopyCanExecute(sender, e);
        }
    }

    private void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (Prompt.Showing && BlockDuringConfirmation(e.Command))
        {
            e.Handled = true;
            return;
        }
        if (Keyboard.FocusedElement is TextBoxBase)
            return;
        if (_hasDocument && e.Command == ApplicationCommands.SelectAll)
        {
            SelectWhole();
            e.Handled = true;
            return;
        }
        if (e.Command == ApplicationCommands.Copy)
        {
            OnCopy(sender, e);
        }
        else if (_documentScroll is { } viewer && e.OriginalSource == viewer
            && (e.Command == ScrollBar.ScrollToVerticalOffsetCommand
                || e.Command == ScrollBar.DeferScrollToVerticalOffsetCommand)
            && e.Parameter is double value)
        {
            _position.TrackVerticalDrag(value, viewer.ScrollableHeight);
        }
    }

    private void OnCopyCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = PdfShown != null ? CanCopyPdf : HasSelection;
        e.Handled = true;
    }

    private void OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        e.Handled = true;
        if (PdfShown != null)
        {
            if (_pdfView!.Selection is { IsEmpty: false } range) CopyPdf(range, false);
            else if (CurrentHit is { } hit) CopyPdf(hit, true);
            return;
        }
        var text = SelectedText();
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
            ShowFeedback("未能复制，请重试。");
        }
    }

    private void SetSelectionOwner(FlowDocumentScrollViewer next)
    {
        if (_selectionOwner != null && _selectionOwner != next)
        {
            _selectionOwner.IsInactiveSelectionHighlightEnabled = false;
            if (_selectionOwner.Selection is { IsEmpty: false } selection)
                selection.Select(selection.Start, selection.Start);
        }
        _selectionOwner = next;
        next.IsInactiveSelectionHighlightEnabled = true;
    }

    private TextSelection? ActiveSelection() =>
        _selectionOwner?.Document is null ? null : _selectionOwner.Selection;

    private FlowDocumentScrollViewer ViewerAt(Point point, out ScrollBar? bar)
    {
        bar = null;
        // Visual hit-testing still works when OriginalSource is a Run or a
        // template child and when opening a menu temporarily moves focus.
        var visual = VisualTreeHelper.HitTest(ReaderView, point)?.VisualHit;
        while (visual is not null)
        {
            if (visual is ScrollBar scrollBar)
            {
                bar = scrollBar;
            }
            if (visual is FlowDocumentScrollViewer viewer)
            {
                return viewer;
            }
            visual = VisualTreeHelper.GetParent(visual);
        }
        return ReaderView;
    }

    private static IScrollInfo? ClientOf(ScrollViewer host)
    {
        if (host.Content is IScrollInfo client && client.ScrollOwner == host)
            return client;
        var presenter = host.Template?.FindName("PART_ScrollContentPresenter", host) as IScrollInfo;
        return presenter?.ScrollOwner == host ? presenter : null;
    }

    private bool ScrollAcross(Point point, double delta)
    {
        var viewer = ViewerAt(point, out var bar);
        var host = bar is { Orientation: Orientation.Horizontal, TemplatedParent: ScrollViewer trackOwner }
            ? trackOwner : viewer.Parent as ScrollViewer;
        if (host == null && _math != null)
            host = FormulaPanel.From(ReaderView.InputHitTest(point))?.ScrollSurface;
        if (host == null || ClientOf(host) is not { } client || client.ExtentWidth <= client.ViewportWidth)
            return false;
        StopFollowingHit();
        client.SetHorizontalOffset(_horizontal.Next(client, client is UIElement { IsArrangeValid: true },
            client.HorizontalOffset, client.ExtentWidth - client.ViewportWidth, delta * .65));
        return true;
    }

    private void OnUserScrollInput(object sender, MouseWheelEventArgs e)
    {
        if (PdfShown != null)
        {
            _pdfView!.Wheel(e);
            return;
        }
        if (!_hasDocument || _documentScroll == null || e.Handled || e.Delta == 0)
            return;

        if (_diagrams != null && DiagramView.From(e.OriginalSource)?.Canvas.Wheel(e) == true)
        {
            UserIntervened();
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            ZoomWheel(e.Delta);
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) &&
            ScrollAcross(e.GetPosition(ReaderView), -e.Delta))
        {
            e.Handled = true;
            return;
        }
        UserIntervened();
        ReadingAction();

        // Route once, before an embedded horizontal document can swallow a
        // vertical wheel. Retain partial deltas from precision touchpads.
        var lines = SystemParameters.WheelScrollLines;
        var step = lines < 0 ? _documentScroll.ViewportHeight : lines * _type.LineHeight;
        if (ClientOf(_documentScroll) is not { } client)
            return;
        client.SetVerticalOffset(_vertical.Next(client, client is UIElement { IsArrangeValid: true },
            client.VerticalOffset, client.ExtentHeight - client.ViewportHeight, -e.Delta * step / 120));
        e.Handled = true;
    }

    private void OnUserPointerInput(object sender, MouseButtonEventArgs e)
    {
        if (_math != null && e.ChangedButton == MouseButton.Left &&
            FormulaPanel.From(e.OriginalSource)?.IsTool(e.OriginalSource) == true) return;
        if (_diagrams != null && DiagramView.From(e.OriginalSource) != null)
        {
            StopDrag();
            UserIntervened();
            return;
        }
        var point = e.GetPosition(ReaderView);
        var clicked = ViewerAt(point, out var bar);
        var location = ReaderView.TranslatePoint(point, clicked);
        var source = TableLayout.SourcePoint(clicked, location);
        bool fixedColumn = location != source && bar == null;
        var hit = fixedColumn ? clicked.InputHitTest(source) : e.OriginalSource;
        if (RetryAt(hit) is { } retry)
        {
            if (fixedColumn && e.ChangedButton == MouseButton.Left)
            {
                e.Handled = true;
                StopDrag();
                if (Mouse.Capture(ReaderHost)) _pinnedRetry = retry;
            }
            return;
        }
        if (!fixedColumn && e.ChangedButton == MouseButton.Left)
            for (var visual = hit as Visual; visual != null && visual != ReaderView;
                visual = VisualTreeHelper.GetParent(visual) as Visual)
                if (visual is DisclosureButton) return;
        if (fixedColumn) e.Handled = true;
        if (bar?.Orientation == Orientation.Horizontal)
        {
            StopFollowingHit();
            return;
        }

        if (bar == null && e.ChangedButton == MouseButton.Right && _reading != null)
        {
            e.Handled = true;
            OpenCopyMenu();
            return;
        }
        if (bar == null && e.ChangedButton == MouseButton.Left)
        {
            // Resolve projected glyphs before focus, caret movement or
            // capture can invalidate the embedded viewer's arrangement.
            var mark = fixedColumn ? TextMarks.FixedLink(clicked, source) : null;
            if (!fixedColumn && !clicked.IsKeyboardFocusWithin) clicked.Focus();
            BeginDrag(e, clicked, point, fixedColumn, mark);
        }

        if (bar == null)
            SetSelectionOwner(clicked);
        else
            ReadingAction();
        UserIntervened();
        if (bar == null && e.ChangedButton == MouseButton.Left)
            _contextPoint = _dragStart;
    }

    private void OnUserKeyInput(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Tab) _contextPoint = null;
        if (_math != null && EquationKeyDown(e)) return;
        if (_diagrams != null && DiagramView.From(e.OriginalSource) is { } chart)
        {
            if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                // The switch button may still have focus immediately
                // after a partial source selection became a chart.
                e.Handled = true;
                if (e.OriginalSource == chart.Canvas || !HasSelection)
                    chart.CopySource();
                else ApplicationCommands.Copy.Execute(null, ReaderView);
                return;
            }
            if (e.OriginalSource == chart.Canvas && Keyboard.Modifiers == ModifierKeys.None &&
                chart.Canvas.Arrow(e.Key))
            {
                e.Handled = true;
                return;
            }
            if (e.Key is Key.Enter or Key.Space) return;
        }
        if (e.OriginalSource is DisclosureButton && e.Key is Key.Enter or Key.Space) return;
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
            e.OriginalSource is Inline { Tag: ReadingMark { Link: { } link } })
        {
            e.Handled = true;
            QueueLink(link, mouse: false);
            return;
        }
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SelectWhole();
            e.Handled = true;
            return;
        }
        // A drag inside one text container stays native. Leaving that
        // selection active makes a subsequent press on the selected code
        // drag the old text instead of starting a fresh selection.
        if (_joined == null && e.Key == Key.Escape && SelectionHit.Collapse(ActiveSelection()))
        {
            _marks.InvalidateVisual();
            CommandManager.InvalidateRequerySuggested();
            e.Handled = true;
            return;
        }
        if (_joined != null && e.Key is Key.Escape or Key.Left or Key.Right or Key.Up or Key.Down)
        {
            ForgetJoined();
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                return;
            }
        }
        if (e.Key is Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Up or Key.Down or Key.Space
            || (e.Key is Key.Left or Key.Right && _selectionOwner == ReaderView))
        {
            UserIntervened();
            ReadingAction();
            if (e.Key is Key.PageUp or Key.PageDown && Keyboard.Modifiers == ModifierKeys.None &&
                Viewport() is { } view)
            {
                // The page belongs to the outer reader, even if a horizontal
                // text host received focus or the thumb just changed segments.
                var distance = Math.Max(_type.LineHeight, view.Height - _type.LineHeight);
                view.MoveTo(view.Offset + (e.Key == Key.PageUp ? -distance : distance));
                e.Handled = true;
                return;
            }
            if (Segmented && (e.Key is Key.Home or Key.End) && _selectionOwner == ReaderView)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
                {
                    NavigateEdge(e.Key == Key.End);
                    e.Handled = true;
                }
                else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    if (_reading?.Blocks.Count > 0)
                    {
                        var all = ReadingRange.Entire(_reading);
                        var anchor = ActiveSelection()?.Start;
                        var start = anchor != null && SelectionCopy.TryMap(anchor, out var mark)
                            ? new ReadingPoint(mark.BlockIndex, mark.Offset) : all.Start;
                        SetJoined(new(start, e.Key == Key.End ? all.End : all.Start));
                        NavigateEdge(e.Key == Key.End);
                        e.Handled = true;
                    }
                }
            }
        }
    }

    private void UserIntervened()
    {
        _contextPoint = null;
        StopFollowingHit();
        StopRestore();
        _position.Intervene();
        DiagOnRestore("input", null);
        if (Segmented)
        {
            SegmentInput();
        }
        RequestCapture();
    }

    private void HookDocumentScroll()
    {
        UnhookDocumentScroll();
        ReaderView.ApplyTemplate();
        _documentScroll = ReaderView.Template?.FindName("PART_ContentHost", ReaderView) as ScrollViewer;
        if (_documentScroll is not null)
        {
            _documentScroll.ApplyTemplate();
            _documentScroll.ScrollChanged += OnReaderScrollChanged;
        }
    }

    private void UnhookDocumentScroll()
    {
        _vertical.Reset();
        _horizontal.Reset();
        if (_documentScroll is not null)
        {
            _documentScroll.ScrollChanged -= OnReaderScrollChanged;
            _documentScroll = null;
        }
    }

    private bool MainThumb(object source) =>
        _documentScroll is { } viewer
        && viewer.Template?.FindName("PART_VerticalScrollBar", viewer) is ScrollBar bar
        && bar.Track?.Thumb == source;

    private void OnDragStarted(object sender, DragStartedEventArgs e)
    {
        if (MainThumb(e.OriginalSource))
        {
            StopRestore();
            ReadingAction();
            StopFollowingHit();
            _position.BeginVerticalDrag();
            DiagOnRestore("thumb-down", null);
        }
    }

    private void OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!MainThumb(e.OriginalSource))
        {
            return;
        }

        _position.EndVerticalDrag(e.Canceled);
        if (!e.Canceled)
        {
            ReadingAction();
            PositionMoved();
        }
        DiagBeforeLayout();
        DiagOnRestore("thumb-up", null);
        if (_position.EndTarget is { } end)
        {
            Schedule(end);
        }
        else
        {
            RequestCapture();
        }
    }

    private void OnReaderScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange != 0 || e.HorizontalChange != 0 || e.ViewportWidthChange != 0)
            CloseReaderHint(keepToolbar: true);
        if (e.OriginalSource != _documentScroll)
        {
            return;
        }

        DocumentBar.BorderThickness = new Thickness(0, 0, 0, e.VerticalOffset > 0 ? 1 : 0);
        TrackChapter();
        QueueImages();
        QueueFences();
        QueueCodeHeaders();
        DiagOnScroll(e);
        if (Segmented)
        {
            WatchSegmentFrame();
        }
        if (e.VerticalChange != 0)
        {
            CloseEquation();
            PositionMoved();
            // Accessibility scroll providers can bypass input previews.
            var stableRange = e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0
                && e.ViewportWidthChange == 0;
            if (stableRange && _position.FollowEnd && e.VerticalChange < 0
                && (!Segmented || _pending is null)
                )
            {
                UserIntervened();
                return;
            }
            _position.Moved(external: stableRange && _pending is null && !_position.FollowEnd);
        }
        if (e.ViewportWidthChange != 0 && ApplyReaderLayout())
        {
            RestoreAfterResize();
        }
        else if (_position.EndTarget is { } end && (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0))
        {
            Schedule(end);
        }
        else if (_pending is null)
        {
            RequestCapture();
        }
        else
        {
            QueueCheck();
        }
    }

    private ReadingViewport? Viewport() => ReadingViewport.Ready(ReaderView, _documentScroll);

    private ReadingAnchor? CaptureVisible() =>
        _bound == null || _reading == null || Viewport() is not { } view ? null :
            FindAnchor(view) ?? view.Capture(_bound, _reading, _position.Version);

    private void RequestCapture()
    {
        if (_pending is not null || _reading is null || !_session.IsAlive)
        {
            return;
        }

        _captureSequence = _position.UserSequence;
        _captureTimer.Stop();
        _captureTimer.Start();
    }

    private void RestoreCharacter(ReadingAnchor? anchor, LocationMatch? match = null, long? history = null)
    {
        if (_reading is null || anchor is null)
        {
            DiagOnRestore("no-anchor", null);
            RequestCapture();
            return;
        }

        match ??= LocationMatcher.Match(_reading, anchor, _position.Version);
        DiagOnMatch(match.Kind.ToString(), match.Reason);
        if (match.Kind is not (LocationMatchKind.ExactSameVersion or LocationMatchKind.UniqueContext))
        {
            DiagOnRestore("unmatched", null);
            RequestCapture();
            return;
        }

        Schedule(new RestoreRequest(_position, Destination.Character, anchor with
        {
            ContentVersion = _position.Version,
            BlockIndex = match.BlockIndex,
            CharOffset = match.CharOffset,
        }) { HistoryGeneration = history });
    }

    private void Schedule(RestoreRequest request)
    {
        if (_pending != request)
        {
            StopRestore();
            _captureTimer.Stop();
            _pending = request;
            DiagOnRestore("waiting-" + request.Destination, request.Anchor);
            ReaderView.LayoutUpdated += OnLayoutReady;
        }
        QueueCheck();
    }

    private void StopRestore()
    {
        DiagOnStop(_check is not null);
        ReaderView.LayoutUpdated -= OnLayoutReady;
        _check?.Abort();
        _pending?.CancelCheck();
        _check = null;
        _pending = null;
    }

    private void OnLayoutReady(object? sender, EventArgs e)
    {
        if (Segmented)
        {
            CheckSegmentLayout();
            return;
        }
        QueueCheck();
    }

    private void QueueCheck()
    {
        if (Segmented)
        {
            WatchSegmentFrame();
            return;
        }
        if (_pending is not { } request || !request.TryQueue())
        {
            return;
        }

        // Run after arrange and alongside input, before the next Background
        // formatting slice can invalidate this layout. Never self-post a retry.
        DiagOnQueue();
        _check = Dispatcher.BeginInvoke(() =>
        {
            if (_pending != request)
            {
                return;
            }
            _check = null;
            if (!request.TryEnter(_position, _session.IsAlive))
            {
                StopRestore();
                return;
            }
            var viewport = Viewport();
            DiagOnCheck(viewport);
            if (viewport is not null)
            {
                CheckRestore(request, viewport);
            }
        }, DispatcherPriority.Input);
    }

    private void CheckRestore(RestoreRequest request, ReadingViewport viewport)
    {
        if (DiscardExpiredHistory() || _bound is null)
        {
            return;
        }

        if (_bound.BlockRoots.Count == 0)
        {
            FinishRestore("empty");
            return;
        }

        if (request.Destination == Destination.Progress)
        {
            if (Segmented)
            {
                PlaceSegment(request, viewport);
                return;
            }
            var progress = request.CheckProgress(_bound.Document.PageWidth, viewport.Offset, viewport.Maximum,
                viewport.Height, _bound.BlockRoots[^1].ContentEnd.HasValidLayout, out var desired);
            if (progress == CharacterStep.Stop)
                FinishRestore("progress");
            else if (progress != CharacterStep.Wait)
                viewport.MoveTo(desired);
            return;
        }
        if (request.Destination == Destination.End)
        {
            if (Segmented && _bound.Limit != _reading?.Blocks.Count)
            {
                FinishRestore("local-end-only");
                return;
            }
            // A temporary maximum can be thousands of paragraphs before the
            // end. Only measure the final insertion point after layout reaches it.
            var tail = _bound.BlockRoots[^1].ContentEnd;
            var laidOut = tail.HasValidLayout;
            DiagOnTarget(laidOut);
            var maximum = viewport.Maximum;
            var tailRect = Rect.Empty;
            var shown =
                Segmented ? TailVisible(viewport, out tailRect) :
                laidOut && Near(viewport.Offset, maximum)
                && viewport.TryRect(tail.GetInsertionPosition(LogicalDirection.Backward),
                    out tailRect, LogicalDirection.Backward) && viewport.Visible(tailRect);
            switch (request.CheckEnd(viewport.Offset, maximum, laidOut, shown))
            {
                case EndStep.Move:
                    viewport.MoveTo(maximum);
                    DiagOnRestore("sent-end", null, sent: maximum);
                    break;
                case EndStep.Visible:
                    FinishRestore("end-visible", tailRect.Top);
                    break;
                case EndStep.Wait:
                    DiagOnRestore(!laidOut ? "unlaid-end" : tailRect.IsEmpty ? "unmeasured-end" : "offscreen-end",
                        null, tailRect.IsEmpty ? double.NaN : tailRect.Top);
                    break;
            }
            return;
        }

        if (Segmented && request.Destination == Destination.Character && request.Anchor is null)
        {
            PlaceSegment(request, viewport);
            return;
        }
        if (request.Anchor is not { } anchor)
        {
            if (Segmented && _bound.First != 0)
            {
                FinishRestore("local-start-only");
                return;
            }
            if (!Near(viewport.Offset, 0) && request.Moves == 0)
            {
                request.Moves++;
                viewport.MoveTo(0);
                DiagOnRestore("sent-start", null, sent: 0);
                return;
            }
            var boundary = _bound.Document.ContentStart;
            var ready = boundary.HasValidLayout;
            DiagOnTarget(ready);
            if (!ready)
            {
                return;
            }
            var pointer = boundary.GetInsertionPosition(LogicalDirection.Forward);
            var shown = Near(viewport.Offset, 0) && viewport.TryRect(pointer, out var edgeRect)
                && edgeRect.Bottom > 0 && edgeRect.Top < viewport.Height;
            FinishRestore(shown ? "start-visible" : "edge-unverified");
            return;
        }

        if (!_bound.Contains(anchor.BlockIndex))
        {
            FinishRestore("outside-view");
            return;
        }
        var root = _bound.RootAt(anchor.BlockIndex);
        FlowDocumentScrollViewer? owner = null;
        if (SourcePanel.Horizontal(root) is { Content: FlowDocumentScrollViewer inner } &&
            inner.Document?.Blocks.FirstBlock is { } local)
        {
            root = local;
            owner = inner;
        }
        Rect rect;
        if (root is Paragraph or Table && InlineMap.Of(root).At(anchor.CharOffset)
            is InlineUIContainer { Child: FrameworkElement item, Tag: ReadingMark { IsAttachment: true } mark }
            && mark.BlockIndex == anchor.BlockIndex)
        {
            // An attachment occupies one layout box regardless of the
            // number of characters in its accessible alternate text.
            if (!viewport.TryAttachment(item, out rect))
                return;
        }
        else
        {
            var target = SelectionCopy.PointerAt(root, anchor.CharOffset);
            if (target is null || !ReadingViewport.SameCharacter(target, anchor))
            {
                FinishRestore("no-character");
                return;
            }
            var formatted = target.HasValidLayout;
            DiagOnTarget(formatted);
            if (!formatted)
            {
                DiagOnRestore("unlaid-character", anchor);
                return; // Background formatting has not reached this paragraph.
            }
            if (!viewport.TryRect(target, out rect, owner: owner))
            {
                FinishRestore("invalid-rect");
                return;
            }
        }

        var delta = rect.Top - anchor.ViewportY;
        var tolerance = double.IsFinite(anchor.LineHeight) ? anchor.LineHeight : 0.5;
        var visible = viewport.Visible(rect);
        if (visible && Math.Abs(delta) <= 0.5)
        {
            FinishRestore("visible", rect.Top);
            return;
        }

        var step = request.CheckCharacter(_bound.Document.PageWidth, viewport.Offset, viewport.Maximum,
            viewport.Height, delta, _bound.BlockRoots[^1].ContentEnd.HasValidLayout, out var offset);
        if (step == CharacterStep.Wait)
        {
            DiagOnRestore("waiting-range", anchor, rect.Top);
            return;
        }
        if (step is CharacterStep.Place or CharacterStep.Adjust)
        {
            viewport.MoveTo(offset);
            DiagOnRestore(step == CharacterStep.Place ? "sent" : "adjusted", anchor, rect.Top, offset);
            return;
        }

        FinishRestore(visible && Math.Abs(delta) <= tolerance ? "visible" : "missed", rect.Top);
    }

    private void FinishRestore(string state, double y = double.NaN)
    {
        TrackChapter();
        QueueFindReveal();
        if (_pending?.Destination == Destination.Progress && _locationChanged)
            PositionMoved();
        DiagOnRestore(state, _pending?.Anchor, y);
        DiagOnFinish();
        StopRestore();
        RequestCapture();
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.5;

    private void ShowFeedback(string message, string? english = null, int milliseconds = 4000)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            HideFeedback();
            return;
        }

        _feedback = message;
        _englishFeedback = english;
        UpdateFeedbackLanguage();
        FeedbackBar.Visibility = Visibility.Visible;
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(FeedbackText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        _feedbackTimer.Stop();
        _feedbackTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _feedbackTimer.Start();
    }

    private void HideFeedback()
    {
        _feedbackTimer.Stop();
        FeedbackBar.Visibility = Visibility.Collapsed;
    }
}
