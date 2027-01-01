using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

// The native viewer owns text, selection, local
// scrolling and capture. Its single visible sibling scrollbar owns global DIPs.
public partial class ReaderWindow
{
    private ScrollBar? _globalBar;
    private bool Segmented => _segments != null;

#if GLANCY_DIAG
    private bool _forceSegments;
    private SegmentHeights? PrepareLongReading(ReadingDocument document, CancellationToken token) =>
        _forceSegments && document.Blocks.Count > 0 ? new SegmentHeights(document, token) : null;
#else
    private static SegmentHeights? PrepareLongReading(ReadingDocument document, CancellationToken token) =>
        SegmentHeights.Prepare(document, token);
#endif

    partial void DiagSegmentInput(SegmentState state);
    partial void DiagSegmentRelease(SegmentState state);
    partial void DiagSegmentRequest(SegmentState state, double value, double maximum);
    partial void DiagSegmentMount(SegmentState state, SegmentRange old, SegmentRange next);

    private bool _segmentFrame;
    private SegmentState _segments = null!;

    private sealed partial class SegmentState
    {
        public required SegmentHeights Heights;
        public required InlineResources Images;
        public SegmentRange Range;
        public SegmentTarget Target;
        public double TargetY, Estimate;
        public bool Tracking, Measure = true, Pinned, Trim;
    }

    private void EnableSegments()
    {
        ReaderView.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        if (_globalBar != null)
            return;
        var bar = _globalBar = new ScrollBar
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Right,
            Style = (Style)FindResource("ReadingBar"),
            Margin = new Thickness(0, 2, 5, 5),
            Visibility = Visibility.Collapsed,
            Focusable = false,
            SmallChange = _type.LineHeight,
        };
        ReaderHost.Children.Add(bar);
        bar.PreviewMouseDown += (_, _) =>
        {
            UserIntervened();
            ReadingAction();
            if (!ReaderView.IsKeyboardFocusWithin)
                ReaderView.Focus();
        };
        bar.Scroll += GlobalScroll;
        bar.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) =>
        {
            if (!Segmented || !Alive)
                return;
            _segments.Tracking = true;
            _segments.Heights.Freeze();
        }), true);
        bar.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(GlobalRelease), true);
        ReaderView.LostMouseCapture += (_, _) => WatchSegmentFrame();
        ReaderView.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((_, _) => WatchSegmentFrame()), true);
        ReaderView.AddHandler(Keyboard.KeyUpEvent, new KeyEventHandler((_, _) => WatchSegmentFrame()), true);
    }

    private void CloseSegments()
    {
        if (_segmentFrame)
        {
            CompositionTarget.Rendering -= SegmentFrame;
            _segmentFrame = false;
        }
    }

    private void ResetSegments()
    {
        CloseSegments();
        _segments = null!;
        if (_globalBar == null)
            return;
        _globalBar.Visibility = Visibility.Collapsed;
        ReaderView.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
    }

    private BoundReadingView CreateSegments(ReadingDocument document,
        InlineResources images, SegmentHeights heights,
        LocationMatch? match, ReadingAnchor? restore)
    {
        EnableSegments();
        if (images.Folds != null) heights.ApplyFolds(images.Folds);
        heights.SetWidth(ReadingTheme.ColumnMetrics(ReaderWidth(), _type.Width).Column, _type.Size, _type.LineHeight, _type.Face);
        var total = document.Blocks.Count;
        var center = 0;
        if (_position.FollowEnd)
            center = total - 1;
        else if (match != null && restore != null)
        {
            center = match.Kind is LocationMatchKind.UniqueContext or LocationMatchKind.ExactSameVersion
                ? match.BlockIndex : restore.BlockIndex;
        }

        var range = SegmentRange.Around(heights, total, center, ReaderHost.ActualHeight);
        _segments = new SegmentState { Heights = heights, Images = images, Range = range };
        DiagSegmentMount(_segments, default, range);
        _globalBar!.Visibility = Visibility.Visible;
        WatchSegmentFrame();
        return SegmentBlocks.CreateRange(document, images, range.First, range.Limit);
    }

    private void SegmentWidthChanged(double column)
    {
        _globalBar!.SmallChange = _type.LineHeight;
        if (!_segments.Heights.SetWidth(column, _type.Size, _type.LineHeight, _type.Face))
            return;
        _segments.Measure = true;
        WatchSegmentFrame();
    }

    private void SegmentInput()
    {
        var state = _segments;
        DiagSegmentInput(state);
        if (state.Tracking)
        {
            state.Tracking = false;
            state.Heights.Thaw();
            state.Measure = true;
        }
        WatchSegmentFrame();
    }

    private void GlobalRelease(object sender, DragCompletedEventArgs e)
    {
        var state = _segments;
        if (!_session.IsAlive || state == null)
            return;
        if (!state.Tracking)
        {
            // A reload replaced the range while the native thumb was captured.
            WatchSegmentFrame();
            return;
        }
        state.Tracking = false;
        state.Heights.Thaw();
        state.Measure = true;
        if (!e.Canceled && IsActive && !ReaderView.IsKeyboardFocusWithin &&
            (Keyboard.FocusedElement == null || Keyboard.FocusedElement == this || _globalBar?.IsKeyboardFocusWithin == true))
            ReaderView.Focus();
        DiagSegmentRelease(state);
        if (e.Canceled)
            UserIntervened();
        DiagOnRestore("thumb-up", _pending?.Anchor);
        WatchSegmentFrame();
    }

    private void GlobalScroll(object sender, ScrollEventArgs e)
    {
        if (!Segmented || _globalBar is not { } bar || _reading == null || !_session.IsAlive
            || e.ScrollEventType == ScrollEventType.EndScroll)
            return;

        var state = _segments;
        if (!state.Tracking && bar.Track?.Thumb?.IsDragging == true)
            return; // another input or document superseded this drag
        if (state.Tracking && _position.FollowEnd && e.NewValue >= bar.Maximum)
            return;
        StopFollowingHit();
        StopRestore();
        _position.Intervene();
        DiagSegmentInput(state);
        DiagSegmentRequest(state, e.NewValue, bar.Maximum);
        WatchSegmentFrame();

        // Line and page gestures are relative to actual content, not the height model.
        if (e.ScrollEventType is ScrollEventType.SmallDecrement or ScrollEventType.SmallIncrement
            or ScrollEventType.LargeDecrement or ScrollEventType.LargeIncrement)
        {
            state.Target = new SegmentTarget(-1, 0);
            if (Viewport() is { } v)
            {
                var step = e.ScrollEventType switch
                {
                    ScrollEventType.SmallDecrement => -bar.SmallChange,
                    ScrollEventType.SmallIncrement => bar.SmallChange,
                    ScrollEventType.LargeDecrement => -v.Height,
                    _ => v.Height,
                };
                v.MoveTo(v.Offset + step);
            }
            return;
        }

        if (e.NewValue <= 0 || e.NewValue >= bar.Maximum)
        {
            NavigateEdge(e.NewValue > 0);
            return;
        }

        // The index and native thumb range stay fixed for the entire drag.
        var target = SegmentTarget.At(state.Heights, e.NewValue - _bound!.Document.PagePadding.Top);
        if (target.Block < 0)
            return;
        DiagBeforeLayout();
        var local = e.NewValue - state.Heights.Top(state.Range.First);
        var length = state.Heights.Top(state.Range.Limit) - state.Heights.Top(state.Range.First);
        if (!state.Range.Contains(target.Block)
            || state.Range.NearEdge(_reading.Blocks.Count, local, length - bar.ViewportSize, bar.ViewportSize))
            Mount(WindowAround(target.Block));
        SeekBlock(target, 0);
    }

    private void NavigateEdge(bool end)
    {
        if (_reading == null)
            return;
        DiagBeforeLayout();
        var index = end ? _reading.Blocks.Count - 1 : 0;
        var state = _segments;
        state.Target = new SegmentTarget(index, end ? 1 : 0);
        DiagSegmentRequest(state, end ? _globalBar!.Maximum : 0, _globalBar!.Maximum);
        if (!state.Range.Contains(index))
            Mount(WindowAround(index));
        if (end)
        {
            // Arm as soon as the thumb reaches the track end, not on release.
            Schedule(_position.RequestEnd());
        }
        else
            Schedule(new RestoreRequest(_position, Destination.Start));
    }

    private SegmentRange WindowAround(int block) => SegmentRange.Around(_segments.Heights,
        _reading!.Blocks.Count, block, ReaderHost.ActualHeight);

    private bool SelectionPinned() => _joined == null &&
        (ReaderView.IsMouseCaptureWithin || ReaderView.Selection is { IsEmpty: false }
            || _selectionOwner?.Selection is { IsEmpty: false });

    private bool Mount(SegmentRange wanted)
    {
        var state = _segments;
        var old = state.Range;
        if (_joined == null && !ReaderView.IsMouseCaptureWithin)
            _joined = SelectionRange();
        state.Pinned = SelectionPinned();
        var next = wanted.Retain(old, state.Pinned);
        state.Trim |= next != wanted;
        if (next == old)
            return false;

        SegmentBlocks.SetRange(_bound!, _reading!, state.Images, next.First, next.Limit);
        _bound!.FitBlocks(_bound.Document.ColumnWidth, _joined == null ? _selectionOwner : null);
        if (_selectionOwner != ReaderView && _selectionOwner?.Document?.Blocks.FirstBlock?.Tag is ReadingMark mark
            && !next.Contains(mark.BlockIndex))
            SetSelectionOwner(ReaderView);
        ProjectSelection();
        state.Range = next;
        RefreshPanels();
        DiagSegmentMount(state, old, next);
        state.Measure = true;
        WatchSegmentFrame();
        return true;
    }

    // Geometry reads are driven by actual layout and one-shot pre-render callbacks.
    // Never post another check just because a pointer has no layout yet.
    private void WatchSegmentFrame()
    {
        if (_segmentFrame || !_session.IsAlive || _segments == null)
            return;
        _segmentFrame = true;
        CompositionTarget.Rendering += SegmentFrame;
    }

    private void CheckSegmentLayout(bool fromFrame = false)
    {
        if (_pending is not { } request || !request.TryQueue())
            return;
        DiagOnQueue();
        if (!request.TryEnter(_position, _session.IsAlive))
        {
            StopRestore();
            return;
        }
        if (!fromFrame)
            WatchSegmentFrame();
        var v = Viewport();
        DiagOnCheck(v);
        if (v != null)
            CheckRestore(request, v);
    }

    private void SegmentFrame(object? sender, EventArgs e)
    {
        CloseSegments();
        if (!Segmented || !_session.IsAlive || _bound == null || _reading == null)
            return;
        CheckSegmentLayout(fromFrame: true);
        if (_pending != null || _segments.Tracking || Viewport() is not { } v)
            return;

        SyncGlobalBar(v);
        var state = _segments;
        state.Pinned = SelectionPinned();
        if (_position.FollowEnd || state.Range.Count == 0 ||
            (!state.Range.NearEdge(_reading.Blocks.Count, v.Offset, v.Maximum, v.Height)
                && (!state.Trim || state.Pinned)))
            return;

        // Read *after* the user's scroll. Never use the cached, pre-scroll anchor
        // to compensate a prepend or removal above the viewport.
        var hit = v.Capture(_bound, _reading, _position.Version);
        var index = hit?.BlockIndex ?? NearestBlock(v);
        if (index < 0)
            return;
        var y = 0.0;
        if (hit == null && !TryTop(v, index, out y))
            return;
        if (!state.Pinned)
            state.Trim = false;
        var range = WindowAround(index);
        var first = state.Range.First;
        DiagBeforeLayout();
        if (!Mount(range))
            return;
        if (first == state.Range.First)
            return; // only added or removed distant content below the viewport
        if (hit != null)
            Schedule(new RestoreRequest(_position, Destination.Character, hit));
        else
            SeekBlock(new SegmentTarget(index, 0), y);
    }

    private void SeekBlock(SegmentTarget target, double y)
    {
        _segments.Target = target;
        _segments.TargetY = y;
        Schedule(new RestoreRequest(_position, Destination.Character));
    }

    private void PlaceSegment(RestoreRequest request, ReadingViewport v)
    {
        var state = _segments;
        var target = state.Target;
        var ready = TryTop(v, target.Block, out var top);
        DiagOnTarget(ready);
        if (!ready)
            return;
        var span = state.Heights.Height(target.Block);
        if (target.Fraction != 0)
        {
            if (TryTop(v, target.Block + 1, out var next) && next > top)
                span = next - top;
            else if (target.Block == _reading!.Blocks.Count - 1 && _bound!.RootAt(target.Block).ContentEnd.HasValidLayout)
                span = Math.Max(0, v.Maximum + v.Height - v.Offset - top - ReadingTheme.BottomPadding);
        }

        var delta = top + span * target.Fraction - state.TargetY;
        var step = request.CheckCharacter(_bound!.Document.PageWidth, v.Offset, v.Maximum, v.Height,
            delta, _bound.BlockRoots[^1].ContentEnd.HasValidLayout, out var offset);
        if (step == CharacterStep.Wait)
            return;
        if (step is CharacterStep.Place or CharacterStep.Adjust)
        {
            v.MoveTo(offset);
            DiagOnRestore("sent-block", null, top, offset);
            return;
        }
        FinishRestore(Math.Abs(delta) < 1 ? "block-placed" : "block-clamped", top);
    }

    private bool TryTop(ReadingViewport v, int index, out double top)
    {
        top = double.NaN;
        if (_bound == null || !_bound.Contains(index))
            return false;
        var root = _bound.RootAt(index);
        if (!v.TryBlockTop(root, out top)) return false;
        if (root.Tag is not Disclosure)
            top = _segments.Heights.LayoutTop(index, top, _bound.Type.LineHeight);
        return true;
    }

    // Object-only screens may not have a readable Run. Use a measured block
    // boundary in that case; never invent a character identity.
    private int NearestBlock(ReadingViewport v)
    {
        var range = _segments.Range;
        var best = -1;
        var distance = double.PositiveInfinity;
        var guess = Math.Clamp(_segments.Heights.Find(_segments.Heights.Top(range.First) + v.Offset),
            range.First, range.Limit - 1);
        for (var i = Math.Max(range.First, guess - SegmentRange.SideLimit);
            i < Math.Min(range.Limit, guess + SegmentRange.SideLimit + 1); i++)
        {
            if (!TryTop(v, i, out var top) || Math.Abs(top) >= distance)
                continue;
            distance = Math.Abs(top);
            best = i;
        }
        return best;
    }

    private void SyncGlobalBar(ReadingViewport v)
    {
        var state = _segments;
        var range = state.Range;
        var heights = state.Heights;
        if (state.Measure && range.Count > 0)
        {
            // A selection can pin far more than one window. Never traverse all of it to measure.
            var start = Math.Clamp(heights.Find(heights.Top(range.First) + v.Offset) - SegmentRange.SideLimit,
                range.First, range.Limit - 1);
            double previous = double.NaN;
            for (var i = start; i < Math.Min(range.Limit, start + 2 * SegmentRange.SideLimit + 1); i++)
            {
                if (TryTop(v, i, out var top) && double.IsFinite(previous))
                    heights.Measure(i - 1, top - previous);
                previous = top;
            }
            state.Measure = !_bound!.BlockRoots[^1].ContentEnd.HasValidLayout;
        }

        var bar = _globalBar!;
        var total = _reading!.Blocks.Count;
        var completeTail = range.Count > 0 && range.Limit == total
            && _bound!.BlockRoots[^1].ContentEnd.HasValidLayout;
        var maximum = completeTail ? heights.Top(range.First) + v.Maximum
            : Math.Max(0, heights.Total + _bound!.Document.PagePadding.Top + ReadingTheme.BottomPadding - v.Height);
        state.Estimate = heights.Top(range.First) + v.Offset;
        bar.ViewportSize = bar.LargeChange = v.Height;
        bar.Maximum = maximum;
        bar.IsEnabled = maximum > 0;
        // Don't strand a thumb at its stop when a temporary local extent
        // happens to exhaust the estimate. The last command must stay reachable.
        bar.Value = completeTail && Near(v.Offset, v.Maximum) && TailVisible(v, out _)
            ? maximum : Math.Clamp(state.Estimate, 0, Math.Max(0, maximum - 0.5));
    }

    private bool TailVisible(ReadingViewport? v, out Rect rect)
    {
        rect = Rect.Empty;
        if (v == null || _reading == null || _bound == null || _segments.Range.Count == 0
            || _bound.Limit != _reading.Blocks.Count)
            return false;
        var last = _bound.BlockRoots[^1];
        var end = last.ContentEnd;
        if (!end.HasValidLayout)
            return false;
        var length = (last.Tag as ReadingMark)?.Length ?? 0;
        var glyph = SelectionCopy.PointerAt(last, length - 1);
        var visible = glyph != null
            ? glyph.HasValidLayout && v.TryRect(glyph.GetInsertionPosition(LogicalDirection.Backward), out rect)
                && v.Visible(rect)
            : v.TryRect(end.GetInsertionPosition(LogicalDirection.Backward), out rect,
                LogicalDirection.Backward) && v.Visible(rect);
        return _segments.Range.ShowsEnd(_reading.Blocks.Count, Near(v.Offset, v.Maximum), visible);
    }
}
