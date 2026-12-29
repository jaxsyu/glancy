using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;

namespace Glancy.View;

internal static class SelectionHit
{
    // Native WPF owns normal drags. At a transition to a different text
    // container, look up the nearest insertion edge under the real pointer.
    public static ReadingPoint? At(FlowDocumentScrollViewer viewer, Point point)
    {
        if (!viewer.IsArrangeValid || viewer.Document == null)
            return null;
        var run = viewer.InputHitTest(point) as Run;
        if (run == null)
        {
            // The rightmost insertion position sits just beyond the last glyph.
            run = viewer.InputHitTest(new Point(point.X - 4, point.Y)) as Run
                ?? viewer.InputHitTest(new Point(point.X + 4, point.Y)) as Run;
        }
        if (run?.Tag is not ReadingMark mark || mark.Length == 0)
            return null;

        var lo = 0;
        var hi = mark.Length;
        var start = run.ContentStart;
        var distance = double.PositiveInfinity;
        ReadingPoint? result = null;
        while (lo <= hi)
        {
            var mid = lo + (hi - lo) / 2;
            var direction = mid == mark.Length ? LogicalDirection.Backward : LogicalDirection.Forward;
            var pointer = start.GetPositionAtOffset(mid, direction);
            if (pointer == null || !pointer.HasValidLayout)
                return null;
            if (!pointer.IsAtInsertionPosition)
                pointer = pointer.GetInsertionPosition(LogicalDirection.Backward);
            var offset = start.GetOffsetToPosition(pointer);
            if ((uint)offset > (uint)mark.Length)
                return null;
            var rect = pointer.GetCharacterRect(direction);
            if (rect.IsEmpty || rect.Height <= 0)
                return null;
            var onLine = point.Y >= rect.Top && point.Y <= rect.Bottom;
            var gap = Math.Abs(rect.X - point.X);
            if (onLine && gap < distance)
            {
                result = new ReadingPoint(mark.BlockIndex, mark.Offset + offset);
                distance = gap;
            }
            if (rect.Bottom < point.Y || (onLine && rect.X < point.X))
                lo = mid + 1;
            else
                hi = mid - 1;
        }
        return result;
    }

    public static TextPointer Boundary(Block block, int offset, bool end)
    {
        if (block is not Paragraph paragraph)
            return end ? block.ContentEnd : block.ContentStart;
        foreach (var inline in paragraph.Inlines)
        {
            if (inline.Tag is not ReadingMark mark || offset > mark.Offset + mark.Length)
                continue;
            if (offset <= mark.Offset)
                return inline.ContentStart;
            if (inline is Run run)
                return run.ContentStart.GetPositionAtOffset(offset - mark.Offset, LogicalDirection.Backward)
                    ?? run.ContentEnd;
            return inline.ContentEnd;
        }
        return paragraph.ContentEnd;
    }

    // Only render the intersection with mounted text. Native selections on
    // different TextContainers are never joined using TextPointer.CompareTo.
    public static void Paint(FlowDocumentScrollViewer reader, BoundReadingView bound, ReadingRange range)
    {
        if (bound.BlockRoots.Count == 0 || reader.Document != bound.Document)
            return;
        var last = bound.BlockRoots[^1].Tag as ReadingMark;
        var visible = range.Clip(new(bound.First, 0), new(bound.Limit - 1, last?.Length ?? 0));
        if (visible.IsEmpty)
            Clear(reader);
        else
        {
            var from = bound.RootAt(visible.Start.Block);
            var to = bound.RootAt(visible.End.Block);
            var a = from is BlockUIContainer && visible.Start.Offset > 0
                ? from.ElementEnd : Boundary(from, visible.Start.Offset, false);
            var b = to is BlockUIContainer && to.Tag is ReadingMark mark && visible.End.Offset < mark.Length
                ? to.ElementStart : Boundary(to, visible.End.Offset, true);
            if (a.CompareTo(b) < 0)
                reader.Selection?.Select(a, b);
            else
                Clear(reader);
        }
        foreach (var (index, text, _) in bound.SizedBlocks)
        {
            if (bound.RootAt(index) is not BlockUIContainer
                { Child: ScrollViewer { Content: FlowDocumentScrollViewer viewer } }
                || text.Tag is not ReadingMark mark)
                continue;
            var part = range.Clip(new(index, 0), new(index, mark.Length));
            if (part.IsEmpty)
            {
                Clear(viewer);
                continue;
            }
            viewer.IsInactiveSelectionHighlightEnabled = true;
            viewer.Selection?.Select(Boundary(text, part.Start.Offset, false), Boundary(text, part.End.Offset, true));
        }
    }

    private static void Clear(FlowDocumentScrollViewer viewer)
    {
        if (viewer.Selection is { IsEmpty: false } selection)
            selection.Select(selection.Start, selection.Start);
    }
}
