#if GLANCY_DIAG
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly Stopwatch _diagClock = Stopwatch.StartNew();
    // First load only, on the dispatcher. Times start at ReaderWindow
    // construction, not process launch. A commit does not prove visibility.
    private readonly Dictionary<string, long> _openingSteps = new();

    partial void DiagOnOpeningStep(int id, string stage)
    {
        if (id == 1) _openingSteps[stage] = _diagClock.ElapsedMilliseconds;
    }

    private long _firstPresentedMs = -1;
    private string _restore = "none";
    private long _restoreMs;
    private long _captureMs = -1;
    private long _matchMs = -1;
    private string _loadSource = "none";
    private string _previousLoad = "none";
    private long _loadMs = -1;
    private long _beforeMs = -1;
    private double _beforeOffset = double.NaN;
    private RestoreTrace _trace = new();

    // One operation can span many temporary limits. Only collect scalar
    // observations on the UI thread. Format them when metrics is requested.
    private sealed class RestoreTrace
    {
        public RestoreRequest? Request;
        public int Id, Version, Queued, Entered, Invalid, Unlaid, Applied, Aborted, Visible;
        public long User, BeforeMs = -1, RequestMs = -1, CheckMs = -1, ShiftMs = -1,
            UnlaidMs = -1, ReadyMs = -1, MoveMs = -1, AppliedMs = -1, VisibleMs = -1, CancelMs = -1;
        public double BeforeOffset = double.NaN, ShiftOffset = double.NaN, Sent = double.NaN;
        public bool Finished;
    }

    private string _linkState = "none";
    partial void DiagLink(string state) => _linkState = state;
    private string _commitSource = "none";
    private bool _captureHit;
    private ReadingAnchor? _diagTarget;
    private double _observedY = double.NaN;
    private string _lastMatch = string.Empty;
    private static int _nextDiagnosticWindow;
    private CancellationTokenSource? _diagCts;

    // Observe a wheel at the native boundary and at both ends of the
    // routed preview. Never retain an input element or its text.
    private int _nativeWheel, _previewWheel, _hostWheel, _moves, _shifts;
    private bool _overHost, _wheelHandled, _activeBeforeWheel, _overBeforeWheel;
    private short _nativeDelta;
    private string _overType = "-";
    private double _firstOffset, _lastOffset;

    private void ObserveWheel()
    {
        if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource source)
        {
            source.AddHook(WatchMouse);
            Closed += (_, _) => source.RemoveHook(WatchMouse);
        }
        AddHandler(Mouse.PreviewMouseWheelEvent, new MouseWheelEventHandler((_, e) =>
        {
            _previewWheel++;
            _overHost = ReaderHost.IsMouseOver;
            _overType = e.OriginalSource?.GetType().Name ?? "-";
        }), true);
        ReaderHost.AddHandler(Mouse.PreviewMouseWheelEvent, new MouseWheelEventHandler((_, e) =>
        {
            _hostWheel++;
            _wheelHandled = e.Handled;
        }), true);

        nint WatchMouse(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == 0x0200) _moves++;
            if (message == 0x020a)
            {
                _nativeWheel++;
                _activeBeforeWheel = Mouse.PrimaryDevice.ActiveSource == PresentationSource.FromVisual(this);
                _overBeforeWheel = ReaderHost.IsMouseOver;
                _nativeDelta = (short)((long)wParam >> 16);
                _shifts = 0;
                _firstOffset = _lastOffset = double.NaN;
                _overHost = _wheelHandled = false;
                _overType = "-";
            }
            return 0;
        }
    }

    private string WheelReport()
    {
        var client = _documentScroll == null ? null : ClientOf(_documentScroll);
        return FormattableString.Invariant(
            $"ok native={_nativeWheel} delta={_nativeDelta} moves={_moves} activeBefore={_activeBeforeWheel} overBefore={_overBeforeWheel} window={_previewWheel} host={_hostWheel} hit={_overType} over={_overHost} handled={_wheelHandled} shifts={_shifts} first={_firstOffset:F2} last={_lastOffset:F2} offset={client?.VerticalOffset:F2} height={client?.ViewportHeight:F2} extent={client?.ExtentHeight:F2} pending={_pending?.Destination} segmented={Segmented}");
    }

    internal void StartDiagnostics(bool segmented)
    {
        _forceSegments = segmented;
        ObserveWheel();
        if (Environment.GetCommandLineArgs().Contains("--retention", StringComparer.Ordinal))
            Closing += CaptureClosing;
        // Attribute actual routed commands, even when multiple loads occur
        // before the next sample. Only the diagnostic viewer labels bindings.
        for (var i = 0; i < InputBindings.Count; i++)
        {
            if (InputBindings[i] is KeyBinding binding && binding.Command == NavigationCommands.Refresh)
            {
                if (binding.IsFrozen)
                {
                    binding = (KeyBinding)binding.Clone();
                    InputBindings[i] = binding;
                }
                binding.CommandParameter = binding.Key == Key.F5 ? "F5" : "Ctrl+R";
            }
        }
        _diagCts = new CancellationTokenSource();
        var name = "glancy-w31-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        var ordinal = _windowOrdinal = Interlocked.Increment(ref _nextDiagnosticWindow);
        if (ordinal > 1)
            name += "-" + ordinal.ToString(CultureInfo.InvariantCulture);
        TitleLabel.ToolTip = name;
        var token = _diagCts.Token;
        _ = Task.Run(() => DiagLoop(name, token));
    }

    partial void DiagOnClosed()
    {
        TrackClosed();
        _diagCts?.Cancel();
        _diagCts?.Dispose();
    }

    partial void DiagOnCapture(ReadingAnchor? hit)
    {
        _captureMs = _diagClock.ElapsedMilliseconds;
        _captureHit = hit is not null;
    }

    partial void DiagOnOpen(string source)
    {
        _previousLoad = $"{_session.CurrentLoadId}/{_loadSource}/{_loadMs}";
        _loadSource = source;
        _loadMs = _diagClock.ElapsedMilliseconds;
    }

    partial void DiagBeforeLayout()
    {
        _beforeMs = _diagClock.ElapsedMilliseconds;
        _beforeOffset = _documentScroll?.VerticalOffset ?? double.NaN;
    }

    partial void DiagOnPresented(ReadingAnchor? live, ReadingAnchor? restore)
    {
        _commitSource = _position.FollowEnd ? "end" : restore is null ? "none"
            : ReferenceEquals(live, restore) ? "live"
            : ReferenceEquals(_trace.Request?.Anchor, restore) ? "pending" : "cache";
        _captureMs = _matchMs = -1;
        _captureHit = false;
        _lastMatch = string.Empty;
        if (_firstPresentedMs < 0)
        {
            _firstPresentedMs = _diagClock.ElapsedMilliseconds;
        }
    }

    partial void DiagOnRestore(string stage, ReadingAnchor? anchor, double y, double sent)
    {
        var now = _diagClock.ElapsedMilliseconds;
        if (_pending is { } request && request != _trace.Request)
        {
            _trace = new RestoreTrace
            {
                Request = request, Id = _trace.Id + 1,
                Version = _position.Version, User = _position.UserSequence, RequestMs = now,
                BeforeMs = _beforeMs, BeforeOffset = _beforeOffset,
            };
            _restoreMs = now;
        }
        if (_restore != stage)
        {
            _restoreMs = now;
            _restore = stage;
        }
        if (double.IsFinite(sent))
        {
            _trace.Sent = sent;
            if (_trace.MoveMs < 0)
            {
                _trace.MoveMs = now;
            }
        }
        _diagTarget = anchor;
        _observedY = y;
    }

    partial void DiagOnQueue()
    {
        _trace.Queued++;
        _trace.Finished = false;
    }

    partial void DiagOnScroll(ScrollChangedEventArgs change)
    {
        if (_nativeWheel != 0 && change.VerticalChange != 0)
        {
            if (_shifts++ == 0) _firstOffset = change.VerticalOffset;
            _lastOffset = change.VerticalOffset;
        }
        if (_pending is not null && change.VerticalChange != 0 && _trace.ShiftMs < 0)
        {
            _trace.ShiftMs = _diagClock.ElapsedMilliseconds;
            _trace.ShiftOffset = change.VerticalOffset;
        }
    }

    partial void DiagOnCheck(ReadingViewport? viewport)
    {
        _trace.Entered++;
        if (_trace.CheckMs < 0)
        {
            _trace.CheckMs = _diagClock.ElapsedMilliseconds;
        }
        if (viewport is null)
        {
            _trace.Invalid++;
            DiagOnRestore("viewport-invalid", _pending?.Anchor);
        }
        else if (Near(viewport.Offset, _trace.Sent))
        {
            // Count an applied command only on a later valid check, never at SetVerticalOffset.
            _trace.Applied++;
            if (_trace.AppliedMs < 0)
            {
                _trace.AppliedMs = _diagClock.ElapsedMilliseconds;
            }
            _trace.Sent = double.NaN;
        }
    }

    partial void DiagOnTarget(bool laidOut)
    {
        if (!laidOut)
        {
            _trace.Unlaid++;
            if (_trace.UnlaidMs < 0)
            {
                _trace.UnlaidMs = _diagClock.ElapsedMilliseconds;
            }
        }
        else if (_trace.ReadyMs < 0)
        {
            _trace.ReadyMs = _diagClock.ElapsedMilliseconds;
        }
    }

    partial void DiagOnStop(bool queued)
    {
        if (_pending is null)
        {
            return;
        }
        if (queued)
        {
            _trace.Aborted++;
        }
        if (!_trace.Finished)
        {
            _trace.CancelMs = _diagClock.ElapsedMilliseconds;
        }
    }

    partial void DiagOnFinish()
    {
        _trace.Finished = true;
        if (_restore is "visible" or "start-visible" or "end-visible")
        {
            _trace.Visible++;
            if (_trace.VisibleMs < 0)
            {
                _trace.VisibleMs = _diagClock.ElapsedMilliseconds;
            }
        }
    }

    partial void DiagOnMatch(string kind, string reason)
    {
        _lastMatch = kind + " " + reason;
        _matchMs = _diagClock.ElapsedMilliseconds;
    }

    private async Task DiagLoop(string name, CancellationToken token)
    {
        var failures = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                failures = 0;
                using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                string? line;
                while ((line = await reader.ReadLineAsync(token)) is not null)
                {
                    var reply = await Dispatcher.InvokeAsync(() => DiagCommand(line), System.Windows.Threading.DispatcherPriority.Normal, token);
                    await writer.WriteLineAsync(reply.AsMemory(), token);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or
                InvalidOperationException or UnauthorizedAccessException)
            {
                if (token.IsCancellationRequested || ++failures >= 4)
                    return;
                await Task.Delay(50 * failures);
            }
        }
    }

    private string DiagCommand(string line)
    {
        var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var cmd = parts.Length == 0 ? string.Empty : parts[0];
        return cmd switch
        {
            "ping" => "ok",
            "wheel" => WheelReport(),
            "metrics" => DiagMetrics(),
            "resources" => DiagResources(),
            "opening" => "ok " + string.Join(' ', _openingSteps.Select(p => $"{p.Key}={p.Value}")),
            "anchor" => DiagAnchor("cache", _position.Cached),
            "hit" => DiagAnchor("live", CaptureVisible()),
            "target" => DiagAnchor("target", _diagTarget),
            "map" => DiagMap(),
            "selection" => DiagSelection(),
            "feedback" => "ok text=" + Escape(LoadingLabel.IsVisible ? LoadingLabel.Text : UpdateBar.IsVisible ? IssueText.Text : FeedbackText.Text)
                + " visible=" + (FeedbackBar.IsVisible || UpdateBar.IsVisible),
            "spot" => parts.Length == 2 ? DiagSpot(parts[1]) : "err",
            "char" => parts.Length == 2 ? DiagChar(parts[1]) : "err",
            _ => "err unknown",
        };
    }

    private string DiagMetrics()
    {
        var viewer = _documentScroll;
        var source = PresentationSource.FromVisual(this);
        var dpi = source?.CompositionTarget?.TransformToDevice.M11 * 96 ?? 96;
        var remain = viewer is null ? -1 : viewer.ExtentHeight - viewer.ViewportHeight - viewer.VerticalOffset;
        return string.Join(' ',
            "ok",
            "load=" + _session.CurrentLoadId,
            "loadSource=" + _loadSource,
            "loadMs=" + _loadMs,
            "previousLoad=" + _previousLoad,
            "version=" + _position.Version,
            "user=" + _position.UserSequence,
            "linkState=" + _linkState,
            "chartViews=" + (_diagrams?.Keys.Count(key => CurrentPanel(key)?.Drawing != null) ?? 0),
            "chartCache=" + (_diagramCache?.Count ?? 0),
            "commitSource=" + _commitSource,
            "captureMs=" + _captureMs,
            "captureHit=" + _captureHit,
            "matchMs=" + _matchMs,
            "restore=" + _restore,
            "op=" + _trace.Id,
            "opVersion=" + _trace.Version,
            "opUser=" + _trace.User,
            "beforeMs=" + _trace.BeforeMs,
            "beforeOffset=" + _trace.BeforeOffset.ToString("G17", CultureInfo.InvariantCulture),
            "shiftMs=" + _trace.ShiftMs,
            "shiftOffset=" + _trace.ShiftOffset.ToString("G17", CultureInfo.InvariantCulture),
            "requestMs=" + _trace.RequestMs,
            "checkMs=" + _trace.CheckMs,
            "unlaidMs=" + _trace.UnlaidMs,
            "readyMs=" + _trace.ReadyMs,
            "moveMs=" + _trace.MoveMs,
            "appliedMs=" + _trace.AppliedMs,
            "visibleMs=" + _trace.VisibleMs,
            "cancelMs=" + _trace.CancelMs,
            "queued=" + _trace.Queued,
            "entered=" + _trace.Entered,
            "aborted=" + _trace.Aborted,
            "invalid=" + _trace.Invalid,
            "unlaid=" + _trace.Unlaid,
            "moves=" + (_trace.Request?.Moves ?? 0),
            "applied=" + _trace.Applied,
            "visibleCount=" + _trace.Visible,
            "restoreMs=" + _restoreMs,
            "observedY=" + _observedY.ToString("G17", CultureInfo.InvariantCulture),
            "pending=" + (_pending is not null),
            "blocks=" + (_reading?.Blocks.Count ?? 0),
            "path=" + Escape(_documentPath ?? string.Empty),
            "extent=" + (viewer?.ExtentHeight ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "viewport=" + (viewer?.ViewportHeight ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "offset=" + (viewer?.VerticalOffset ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "scrollable=" + (viewer is null ? -1 : Math.Max(0, viewer.ExtentHeight - viewer.ViewportHeight)).ToString("G17", CultureInfo.InvariantCulture),
            "remain=" + remain.ToString("G17", CultureInfo.InvariantCulture),
            "dpi=" + dpi.ToString("G17", CultureInfo.InvariantCulture),
            "line=" + (_position.Cached?.LineHeight ?? double.NaN).ToString("G17", CultureInfo.InvariantCulture),
            "column=" + (_bound?.Document.ColumnWidth ?? double.NaN).ToString("G17", CultureInfo.InvariantCulture),
            "width=" + ReaderView.Width.ToString("G17", CultureInfo.InvariantCulture),
            "host=" + ReaderHost.ActualWidth.ToString("G17", CultureInfo.InvariantCulture),
            "firstMs=-1",
            "presentedMs=" + _firstPresentedMs.ToString(CultureInfo.InvariantCulture),
            "endIntent=" + _position.FollowEnd,
            "match=" + Escape(_lastMatch),
            "clock=" + _diagClock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture)) + SegmentMetrics();
    }

    private string DiagAnchor(string source, ReadingAnchor? a)
    {
        var stamp = $"ok source={source} user={_position.UserSequence} clock={_diagClock.ElapsedMilliseconds}";
        if (a is null)
        {
            return stamp + " missing=1";
        }

        return string.Join(' ',
            stamp,
            "version=" + a.ContentVersion,
            "block=" + a.BlockIndex,
            "offset=" + a.CharOffset,
            "y=" + a.ViewportY.ToString("G17", CultureInfo.InvariantCulture),
            "line=" + a.LineHeight.ToString("G17", CultureInfo.InvariantCulture),
            "kind=" + a.Kind,
            "text=" + Escape(a.BlockText),
            "prefix=" + Escape(a.Prefix),
            "suffix=" + Escape(a.Suffix),
            "heading=" + Escape(a.Heading ?? string.Empty));
    }

    // Snapshot only. Never change the selection, focus or the viewport.
    private string DiagSelection()
    {
        string owner = _selectionOwner == null ? "none" : _selectionOwner == ReaderView ? "main" : "local";
        var range = SelectionRange();
        return string.Join(' ',
            $"ok t={_diagClock.ElapsedMilliseconds} owner={owner}",
            $"focus={Keyboard.FocusedElement?.GetType().Name} inReader={ReaderView.IsKeyboardFocusWithin}",
            $"down={Mouse.LeftButton} capture={Mouse.Captured?.GetType().Name}",
            $"drag={_dragStart?.Block} joining={_joining} joined={_joined.HasValue}",
            $"main={ReaderView.Selection is { IsEmpty: false }} local={ActiveSelection() is { IsEmpty: false }}",
            $"start={range?.Start.Block}:{range?.Start.Offset} end={range?.End.Block}:{range?.End.Offset}",
            $"user={_position.UserSequence} offset={_documentScroll?.VerticalOffset.ToString("F1", CultureInfo.InvariantCulture)}",
            $"first={_bound?.First} limit={_bound?.Limit}");
    }

    private string DiagMap()
    {
        if (_reading is null)
        {
            return "ok empty=1";
        }

        if (_joined is { } range)
        {
            var selected = range.Text(_reading);
            return $"ok empty={(range.IsEmpty ? 1 : 0)} owner=joined startBlock={range.Start.Block} startOff={range.Start.Offset} " +
                $"endBlock={range.End.Block} endOff={range.End.Offset} length={selected.Length} " +
                (selected.Length <= 8192 ? "mapped64=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(selected)) :
                    "sha256=" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(selected))));
        }
        var selection = ActiveSelection();
        var owner = _selectionOwner == ReaderView ? "main" : "local";
        var ownerBlock = owner == "local" && _selectionOwner?.Document?.Blocks.FirstBlock?.Tag is ReadingMark tag
            ? tag.BlockIndex : -1;
        var scope = $"owner={owner} ownerBlock={ownerBlock} mainSelected={ReaderView.Selection is { IsEmpty: false }}";
        if (selection is null || selection.IsEmpty)
        {
            return $"ok empty=1 {scope} mapped=";
        }

        SelectionCopy.TryMap(selection.Start, out var start);
        SelectionCopy.TryMap(selection.End, out var end, isEnd: true);
        var mapped = SelectionCopy.FromSelection(_reading, selection);
        return string.Join(' ',
            "ok",
            "empty=0",
            scope,
            "startParent=" + selection.Start.Parent.GetType().Name,
            "endParent=" + selection.End.Parent.GetType().Name,
            "startNext=" + selection.Start.GetPointerContext(LogicalDirection.Forward),
            "endPrev=" + selection.End.GetPointerContext(LogicalDirection.Backward),
            "startBlock=" + (start?.BlockIndex ?? -1),
            "startOff=" + (start?.Offset ?? -1),
            "endBlock=" + (end?.BlockIndex ?? -1),
            "endOff=" + (end?.Offset ?? -1),
            "mapped64=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(mapped)),
            "mapped=" + Escape(mapped));
    }

    // Observation only. No path to change a selection, scroll, or inject input.
    private string DiagSpot(string needle)
    {
        if (_bound == null || _reading == null || needle.Length is 0 or > 160)
            return "err";
        for (var i = _bound.First; i < _bound.Limit; i++)
        {
            var text = ReadingPlain.BlockText(_reading.Blocks[i]);
            var start = text.IndexOf(needle, StringComparison.Ordinal);
            if (start < 0)
                continue;
            var block = _bound.RootAt(i);
            var viewer = ReaderView;
            ScrollViewer? host = null;
            if (block is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer local } wrap })
            {
                host = wrap;
                viewer = local;
                block = local.Document.Blocks.FirstBlock!;
            }
            var a = SelectionCopy.PointerAt(block, start);
            var b = SelectionHit.Boundary(block, start + needle.Length, true);
            if (a?.HasValidLayout != true || !b.HasValidLayout)
                return "err unmeasured";
            var left = a.GetCharacterRect(LogicalDirection.Forward);
            var right = b.GetCharacterRect(LogicalDirection.Backward);
            if (left.IsEmpty || right.IsEmpty)
                return "err unmeasured";
            var x = viewer.PointToScreen(new Point(left.X, left.Y + left.Height / 2));
            var y = viewer.PointToScreen(new Point(right.X, right.Y + right.Height / 2));
            bool In(FrameworkElement target, Point screen) =>
                new Rect(target.RenderSize).Contains(target.PointFromScreen(screen));
            bool Visible(Point screen) => In(ReaderHost, screen) && (host == null || In(host, screen));
            return FormattableString.Invariant($"ok block={i} offset={start} x1={x.X} y1={x.Y} x2={y.X} y2={y.Y} startVisible={Visible(x)} endVisible={Visible(y)} horizontal={host?.HorizontalOffset} max={host?.ScrollableWidth}");
        }
        return "err not-mounted";
    }

    private string DiagChar(string spec)
    {
        if (_bound is null || _reading is null)
        {
            return "err";
        }

        var tokens = spec.Split(',');
        if (tokens.Length < 2
            || !int.TryParse(tokens[0], CultureInfo.InvariantCulture, out var block)
            || !int.TryParse(tokens[1], CultureInfo.InvariantCulture, out var offset)
            || !_bound.Contains(block))
        {
            return "err";
        }

        var pointer = SelectionCopy.PointerAt(_bound.RootAt(block), offset);
        if (pointer is null)
        {
            return "err";
        }

        if (Viewport() is not { } viewport || !viewport.TryRect(pointer, out var rect))
        {
            return "err unmeasured";
        }
        var screen = viewport.Screen(rect.Location);
        var text = ReadingPlain.BlockText(_reading.Blocks[block]);
        var ch = offset >= 0 && offset < text.Length ? text[offset].ToString() : string.Empty;
        return string.Join(' ',
            "ok",
            "version=" + _position.Version,
            "user=" + _position.UserSequence,
            "visible=" + viewport.Visible(rect),
            "clock=" + _diagClock.ElapsedMilliseconds,
            "block=" + block,
            "offset=" + offset,
            "y=" + rect.Y.ToString("G17", CultureInfo.InvariantCulture),
            "h=" + rect.Height.ToString("G17", CultureInfo.InvariantCulture),
            "x=" + rect.X.ToString("G17", CultureInfo.InvariantCulture),
            "w=" + rect.Width.ToString("G17", CultureInfo.InvariantCulture),
            "screenX=" + screen.X.ToString("G17", CultureInfo.InvariantCulture),
            "screenY=" + screen.Y.ToString("G17", CultureInfo.InvariantCulture),
            "char=" + Escape(ch),
            "text=" + Escape(text));
    }

    private static string Escape(string value) =>
        value.Replace('\\', '/')
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace(' ', '·');
}
#endif
