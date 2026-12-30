using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private enum Recovery { Exact, Section, Nearby }

    private void RestoreProgress(double fraction)
    {
#if GLANCY_LONG_READING
        if (Segmented && _bound != null && _reading?.Blocks.Count > 0)
        {
            var heights = _segments.Heights;
            var max = Math.Max(0, heights.Total + _bound.Document.PagePadding.Top +
                ReadingTheme.BottomPadding - ReaderHost.ActualHeight);
            var target = SegmentTarget.At(heights, max * fraction - _bound.Document.PagePadding.Top);
            Mount(WindowAround(target.Block));
            _segments.Target = target;
            _segments.TargetY = 0;
        }
#endif
        Schedule(new RestoreRequest(_position, Destination.Progress) { Fraction = fraction });
    }

    private double ReadingFraction()
    {
        if (_pending is { Destination: Destination.Progress } job && job.IsCurrent(_position))
            return job.Fraction;
#if GLANCY_LONG_READING
        if (Segmented && _globalBar is { Maximum: > 0 } bar)
            return bar.Value / bar.Maximum;
#endif
        return Viewport() is { Maximum: > 0 } view ? view.Offset / view.Maximum : 0;
    }

    private ReadingAnchor? FindAnchor(ReadingViewport view)
    {
        if (!_followingHit || CurrentHit is not { Start: var at } || _reading == null ||
            _bound == null || !_bound.Contains(at.Block) ||
            !TextMarks.TrySurface(_bound.RootAt(at.Block), ReaderView, out var text, out var owner, out _) ||
            SelectionCopy.PointerAt(text, at.Offset) is not { } target || !target.HasValidLayout ||
            !view.TryRect(target, out var rect, owner: owner == ReaderView ? null : owner) ||
            !view.Visible(rect))
            return null;
        return LocationMatcher.Capture(_reading, _position.Version, at.Block, at.Offset, rect.Y, _type.LineHeight);
    }

    private List<(int Index, double Left)>? WideOffsets(ReadingRevision? changes)
    {
        if (changes == null || _bound == null)
            return null;
        List<(int, double)>? offsets = null;
        foreach (var (index, _, _) in _bound.SizedBlocks)
        {
            // Drawing coordinates are independent from source code offsets
            // and survive a delayed typesetting pass via FormulaState.
            if (CurrentFormula(index) is { Source: null }) continue;
            if (SourcePanel.Horizontal(_bound.RootAt(index)) is { HorizontalOffset: > 0 } host &&
                changes.ExactBlock(index) is var target && target >= 0)
                (offsets ??= []).Add((target, host.HorizontalOffset));
        }
        return offsets;
    }

    private void RestoreOffsets(List<(int Index, double Left)>? offsets)
    {
        if (offsets == null)
            return;
        var version = _position.Version;
        var movement = _findMovement;
        Dispatcher.InvokeAsync(() =>
        {
            if (!Alive || _bound == null || _position.Version != version || _findMovement != movement)
                return;
            foreach (var (index, left) in offsets)
            {
                if (!_bound.Contains(index) || SourcePanel.Horizontal(_bound.RootAt(index)) is not { } host)
                    continue;
                if (!Place())
                {
                    host.SizeChanged += Arranged;
                    host.ScrollChanged += Measured;
                    host.Unloaded += Removed;
                }

                bool Place()
                {
                    if (!Alive || _position.Version != version || _findMovement != movement ||
                        _bound == null || !_bound.Contains(index) ||
                        SourcePanel.Horizontal(_bound.RootAt(index)) != host)
                        return true;
                    if (ClientOf(host) is not { } view || !host.IsArrangeValid || view.ViewportWidth < 1)
                        return false;
                    if (view.ExtentWidth > view.ViewportWidth)
                        view.SetHorizontalOffset(Math.Min(left, view.ExtentWidth - view.ViewportWidth));
                    return true;
                }
                void Retry()
                {
                    if (!Place())
                        return;
                    Detach();
                    QueueFindReveal();
                }
                void Arranged(object sender, SizeChangedEventArgs e) => Retry();
                void Measured(object sender, ScrollChangedEventArgs e) => Retry();
                void Removed(object sender, RoutedEventArgs e) => Detach();
                void Detach()
                {
                    host.SizeChanged -= Arranged;
                    host.ScrollChanged -= Measured;
                    host.Unloaded -= Removed;
                }
            }
            QueueFindReveal();
        }, DispatcherPriority.Loaded);
    }
}
