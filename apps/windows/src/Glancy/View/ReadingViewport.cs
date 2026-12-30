using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using Glancy.Reading;

namespace Glancy.View;

// GetCharacterRect on this FlowDocument is in the owning reader's DIPs.
// Convert exactly once to the scroll content presenter, including for Diag.
internal sealed class ReadingViewport
{
    private readonly FlowDocumentScrollViewer _reader;
    private readonly ScrollContentPresenter _viewport;
    private readonly IScrollInfo _scroll;

    private ReadingViewport(FlowDocumentScrollViewer reader, ScrollContentPresenter viewport, IScrollInfo scroll)
    {
        _reader = reader;
        _viewport = viewport;
        _scroll = scroll;
    }

    public double Height => _viewport.ActualHeight;
    public double Width => _viewport.ActualWidth;
    public double Offset => _scroll.VerticalOffset;
    public double Maximum => Math.Max(0, _scroll.ExtentHeight - _scroll.ViewportHeight);

    public static ReadingViewport? Ready(FlowDocumentScrollViewer reader, ScrollViewer? host)
    {
        if (host is null || !reader.IsMeasureValid || !reader.IsArrangeValid || !host.IsArrangeValid
            || host.Template?.FindName("PART_ScrollContentPresenter", host) is not ScrollContentPresenter viewport
            || !viewport.IsArrangeValid || viewport.ActualHeight <= 1 || viewport.ActualWidth <= 1)
        {
            return null;
        }

        var scroll = host.Content is IScrollInfo info && info.ScrollOwner == host ? info : (IScrollInfo)viewport;
        // The scroll client can still be awaiting arrange even when the host
        // is valid. Do not count its requested offset as an applied movement.
        if (scroll.ScrollOwner != host || scroll is UIElement { IsArrangeValid: false }
            || !double.IsFinite(scroll.VerticalOffset) || !double.IsFinite(scroll.ExtentHeight)
            || !double.IsFinite(scroll.ViewportHeight) || scroll.ViewportHeight <= 1)
        {
            return null;
        }
        return new ReadingViewport(reader, viewport, scroll);
    }

    public Point Screen(Point point) => _viewport.PointToScreen(point);

#if GLANCY_LONG_READING
    // Block edges (including short rules and overflow objects) are suitable
    // for distance measurements, but do not establish a character hit.
    public bool TryBlockTop(Block block, out double top)
    {
        top = double.NaN;
        if (block is BlockUIContainer { Child: FrameworkElement child })
        {
            if (!child.IsArrangeValid || !child.IsVisible || !_viewport.IsAncestorOf(child))
                return false;
            top = child.TranslatePoint(new Point(), _viewport).Y;
        }
        else
        {
            var start = FlowCells.Start(block);
            if (!start.HasValidLayout)
                return false;
            var rect = start.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty || rect.Height <= 0)
                return false;
            top = _reader.TranslatePoint(rect.Location, _viewport).Y;
        }
        return double.IsFinite(top);
    }
#endif

    public void MoveTo(double offset)
    {
        // Apply on the current dispatcher turn. ScrollViewer.ScrollTo... queues
        // another command that cannot be withdrawn on a subsequent user input.
        _scroll.SetVerticalOffset(Math.Clamp(offset, 0, Maximum));
    }

    public bool TryRect(TextPointer pointer, out Rect rect, LogicalDirection direction = LogicalDirection.Forward,
        FlowDocumentScrollViewer? owner = null)
    {
        rect = Rect.Empty;
        // GetCharacterRect would synchronously format up to an unready pointer.
        if (!pointer.HasValidLayout || !pointer.IsAtInsertionPosition)
        {
            return false;
        }

        var raw = pointer.GetCharacterRect(direction);
        if (raw.IsEmpty || !double.IsFinite(raw.Height) || !double.IsFinite(raw.Width) || raw.Height < 4)
        {
            return false;
        }
        if (owner != null && (!owner.IsArrangeValid || !_reader.IsAncestorOf(owner)))
            return false;
        var origin = (owner ?? _reader).TranslatePoint(raw.Location, _viewport);
        if (!double.IsFinite(origin.X) || !double.IsFinite(origin.Y))
        {
            return false;
        }
        rect = new Rect(origin, raw.Size);
        return true;
    }

    public bool TryAttachment(FrameworkElement element, out Rect rect)
    {
        rect = Rect.Empty;
        if (!element.IsArrangeValid || !element.IsVisible || !_viewport.IsAncestorOf(element) ||
            element.ActualHeight <= 0 || element.ActualWidth <= 0)
            return false;
        var origin = element.TranslatePoint(default, _viewport);
        if (!double.IsFinite(origin.X) || !double.IsFinite(origin.Y))
            return false;
        rect = new Rect(origin, element.RenderSize);
        return true;
    }

    public bool Visible(Rect rect) =>
        rect.Left >= 0 && rect.Left < Width && rect.Top >= 0 && rect.Bottom <= Height;

    public static bool SameCharacter(TextPointer pointer, ReadingAnchor anchor)
    {
        if (!SelectionCopy.TryMap(pointer, out var actual) || actual.BlockIndex != anchor.BlockIndex
            || actual.Offset != anchor.CharOffset || actual.Length <= 0
            || (uint)actual.Offset >= (uint)anchor.BlockText.Length)
        {
            return false;
        }

        var unit = new char[1];
        return pointer.GetTextInRun(LogicalDirection.Forward, unit, 0, 1) == 1
            && unit[0] == anchor.BlockText[actual.Offset];
    }

    public ReadingAnchor? Capture(BoundReadingView bound, ReadingDocument document, int version, double? near = null)
    {
        // Prefer a visible body line. Gaps and short lines may miss at the
        // first point. Only a hit on an actual Run can supply a character.
        ReadingAnchor? other = null;
        foreach (var dy in new[] { 0, -8, 8, -18, 18, -32, 32, -56, 56 })
        {
            var y = (near ?? ReadingPosition.ReadingLine(Height)) + dy;
            if (y < 0 || y >= Height)
            {
                continue;
            }
            foreach (var x in new[] { Width * 0.35, bound.Document.PagePadding.Left + 5 })
            {
                var point = _viewport.TranslatePoint(new Point(x, y), _reader);
                if (_reader.InputHitTest(point) is not Run { Tag: ReadingMark mark } run
                    || !bound.Contains(mark.BlockIndex))
                    continue;
                var root = bound.RootAt(mark.BlockIndex);
                var inner = SourcePanel.Horizontal(root) is { Content: FlowDocumentScrollViewer local }
                    ? local : null;
                if (inner != null)
                {
                    var localPoint = _reader.TranslatePoint(point, inner);
                    if (TableLayout.SourcePoint(inner, localPoint) != localPoint) continue;
                }
                var text = inner?.Document?.Blocks.FirstBlock ?? root;
                if (run.Parent != text && !(text is Table && run.Parent is Paragraph { Parent: TableCell } &&
                        ReferenceEquals(InlineMap.Of(text).At(mark.Offset), run)) ||
                    !FindOnLine(run, mark, x, y, inner, out var offset, out var rect))
                {
                    continue;
                }

                var pointer = run.ContentStart.GetPositionAtOffset(offset, LogicalDirection.Forward);
                if (pointer is null)
                {
                    continue;
                }
                var line = LineSpacing(pointer, inner);
                var hit = LocationMatcher.Capture(document, version, mark.BlockIndex, mark.Offset + offset, rect.Y, line);
                if (!SameCharacter(pointer, hit))
                {
                    continue;
                }
                if (hit.Kind == ReadingBlockKind.Paragraph)
                {
                    return hit;
                }
                other ??= hit;
                break;
            }
        }
        return other;
    }

    private bool FindOnLine(Run run, ReadingMark mark, double x, double y, FlowDocumentScrollViewer? owner,
        out int offset, out Rect rect)
    {
        offset = -1;
        rect = Rect.Empty;
        var start = run.ContentStart;
        var lo = 0;
        var hi = mark.Length;
        var text = run.Text;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            var pointer = start.GetPositionAtOffset(mid, LogicalDirection.Forward);
            if (pointer is null || !pointer.HasValidLayout)
            {
                return false;
            }
            if (!pointer.IsAtInsertionPosition)
            {
                pointer = pointer.GetInsertionPosition(LogicalDirection.Backward);
            }
            if (pointer.Parent != run || !TryRect(pointer, out var here, owner: owner))
            {
                return false;
            }

            var onLine = y >= here.Top && y < here.Bottom;
            var index = start.GetOffsetToPosition(pointer);
            if (onLine && Visible(here) && (uint)index < (uint)text.Length
                && !char.IsWhiteSpace(text[index]) && !char.IsLowSurrogate(text[index])
                && (offset < 0 || Math.Abs(here.X - x) < Math.Abs(rect.X - x)))
            {
                offset = index;
                rect = here;
            }

            if (here.Bottom <= y || (onLine && here.X < x))
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        return offset >= 0;
    }

    private double LineSpacing(TextPointer pointer, FlowDocumentScrollViewer? owner)
    {
        var line = pointer.GetLineStartPosition(0);
        if (line is not null && TryRect(line, out var current, owner: owner))
        {
            foreach (var step in new[] { 1, -1 })
            {
                var adjacent = pointer.GetLineStartPosition(step, out var moved);
                if (moved == step && adjacent is not null && adjacent.Paragraph == pointer.Paragraph
                    && TryRect(adjacent, out var next, owner: owner) && Math.Abs(next.Y - current.Y) > 1)
                {
                    return Math.Abs(next.Y - current.Y);
                }
            }
        }
        return double.NaN; // A single line has no measurable baseline interval.
    }
}
