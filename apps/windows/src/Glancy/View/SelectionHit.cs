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
        var hit = viewer.InputHitTest(point);
        if (hit is FrameworkElement { Tag: ReadingMark { IsAttachment: true } image } item)
            return AttachmentEdge(image, viewer.TranslatePoint(point, item).X, item.ActualWidth);
        if (hit is TextElement { Tag: ReadingMark { Kind: ReadingBlockKind.Table, Length: 0 } blank })
            return new(blank.BlockIndex, blank.Offset);
        var run = hit as Run;
        if (run == null)
        {
            // The rightmost insertion position sits just beyond the last glyph.
            run = viewer.InputHitTest(new Point(point.X - 4, point.Y)) as Run
                ?? viewer.InputHitTest(new Point(point.X + 4, point.Y)) as Run;
        }
        return run == null ? null : InRun(run, point, false).Point;
    }

    // Use the same local hit rule on mouse-down, move and release. The
    // initial edge is also needed when a drag starts in trailing padding.
    internal static ReadingPoint? DragPoint(FlowDocumentScrollViewer viewer, Point point, bool nested) =>
        At(viewer, point) ?? (nested ? LocalEdge(viewer, point) : null);

    // A wide block's host owns its outer box. Its padding still belongs
    // to a line of text, even when WPF cannot hit a Run in the blank area.
    internal static ReadingPoint? LocalEdge(FlowDocumentScrollViewer viewer, Point point)
    {
        if (viewer.Document?.Blocks.FirstBlock is not { } paragraph ||
            !viewer.IsArrangeValid || !paragraph.ContentStart.HasValidLayout)
            return null;
        var best = Insertion.None;
        foreach (var run in FlowCells.Near(paragraph, point.Y))
        {
            if (!run.ContentStart.HasValidLayout)
                break;
            var first = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (paragraph is not Table && !first.IsEmpty && first.Top > point.Y + best.Vertical)
                break;
            var candidate = Edge(run, point, first);
            if (candidate.NearerThan(best))
                best = candidate;
        }
        return best.Point;
    }

    private static ReadingPoint AttachmentEdge(ReadingMark image, double x, double width) =>
        new(image.BlockIndex, image.Offset + (x < width * .5 ? 0 : image.Length));

    private static Insertion Edge(Inline inline, Point point, Rect first)
    {
        if (first.IsEmpty || inline.Tag is not ReadingMark mark) return Insertion.None;
        if (inline is Run run && mark.Length > 0) return InRun(run, point, true);
        double x = first.X;
        if (inline is InlineUIContainer { Child: FrameworkElement picture } && mark.IsAttachment)
        {
            var edge = AttachmentEdge(mark, point.X - x, picture.ActualWidth);
            if (edge.Offset > mark.Offset) x += picture.ActualWidth;
            mark = mark with { Offset = edge.Offset };
        }
        return new(new(mark.BlockIndex, mark.Offset),
            Math.Max(0, Math.Max(first.Top - point.Y, point.Y - first.Bottom)), Math.Abs(x - point.X));
    }

    private readonly record struct Insertion(ReadingPoint? Point, double Vertical, double Horizontal)
    {
        internal static Insertion None => new(null, double.PositiveInfinity, double.PositiveInfinity);
        internal bool NearerThan(Insertion other) => Vertical < other.Vertical ||
            (Vertical == other.Vertical && Horizontal < other.Horizontal);
    }

    private static Insertion InRun(Run run, Point point, bool snap)
    {
        if (run.Tag is not ReadingMark mark || mark.Length == 0)
            return Insertion.None;
        var lo = 0;
        var hi = mark.Length;
        var start = run.ContentStart;
        var result = Insertion.None;
        while (lo <= hi)
        {
            var mid = lo + (hi - lo) / 2;
            var direction = mid == mark.Length ? LogicalDirection.Backward : LogicalDirection.Forward;
            var pointer = start.GetPositionAtOffset(mid, direction);
            if (pointer == null || !pointer.HasValidLayout)
                return result;
            if (!pointer.IsAtInsertionPosition)
                pointer = pointer.GetInsertionPosition(LogicalDirection.Backward);
            var offset = start.GetOffsetToPosition(pointer);
            if ((uint)offset > (uint)mark.Length)
                return result;
            var rect = pointer.GetCharacterRect(direction);
            if (rect.IsEmpty || rect.Height <= 0)
                return result;
            var onLine = point.Y >= rect.Top && point.Y <= rect.Bottom;
            var vertical = onLine ? 0 : Math.Min(Math.Abs(point.Y - rect.Top), Math.Abs(point.Y - rect.Bottom));
            var candidate = new Insertion(new ReadingPoint(mark.BlockIndex, mark.Offset + offset),
                vertical, Math.Abs(rect.X - point.X));
            if ((onLine || snap) && candidate.NearerThan(result))
                result = candidate;
            if (rect.Bottom < point.Y || (onLine && rect.X < point.X))
                lo = mid + 1;
            else
                hi = mid - 1;
        }
        return result;
    }

    // Dragging in a gutter must still extend the last short line. A binary
    // search by laid-out block tops avoids a full scan on every mouse move.
    internal static int BlockAt(BoundReadingView bound, double y)
    {
        int lo = 0, hi = bound.BlockRoots.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            var start = FlowCells.Start(bound.BlockRoots[mid]);
            // During incremental pagination the suffix can still be unlaid.
            if (start.HasValidLayout && start.GetCharacterRect(LogicalDirection.Forward).Top <= y)
                lo = mid + 1;
            else
                hi = mid;
        }
        return Math.Max(0, lo - 1);
    }

    public static ReadingPoint? Nearest(BoundReadingView bound, Point point)
    {
        var lo = BlockAt(bound, point.Y) + 1;
        var best = Insertion.None;
        for (var i = Math.Max(0, lo - 2); i < Math.Min(bound.BlockRoots.Count, lo + 1); ++i)
        {
            var block = bound.BlockRoots[i];
            if (block is Paragraph or Table)
            {
                foreach (var run in FlowCells.Near(block, point.Y))
                {
                    var start = run.ContentStart;
                    if (!start.HasValidLayout) continue;
                    var candidate = Edge(run, point, start.GetCharacterRect(LogicalDirection.Forward));
                    if (candidate.NearerThan(best))
                        best = candidate;
                }
            }
            if (block.Tag is not ReadingMark marker || !block.ContentStart.HasValidLayout ||
                !block.ContentEnd.HasValidLayout)
                continue;
            var first = block.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var last = block.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (!first.IsEmpty && !last.IsEmpty && (block is BlockUIContainer || marker.IsAttachment))
            {
                var before = point.Y < (first.Top + last.Bottom) / 2;
                var edge = new Insertion(new ReadingPoint(marker.BlockIndex, before ? 0 : marker.Length),
                    Math.Max(0, Math.Max(first.Top - point.Y, point.Y - last.Bottom)), 0);
                if (edge.NearerThan(best))
                    best = edge;
            }
        }
        return best.Point;
    }

    public static TextPointer Boundary(Block block, int offset, bool end)
    {
        if (block is not (Paragraph or Table))
            return end ? block.ContentEnd : block.ContentStart;
        foreach (var inline in TableLayout.Content(block))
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
        return block.ContentEnd;
    }

    // Only render the intersection with mounted text. Native selections on
    // different TextContainers are never joined using TextPointer.CompareTo.
    public static bool Paint(FlowDocumentScrollViewer reader, BoundReadingView bound, ReadingRange range,
        ReadingRange? previous = null, bool reverse = false)
    {
        if (bound.BlockRoots.Count == 0 || reader.Document != bound.Document)
            return true;
        // A clipped range has no real caret at this document's edge.
        // Selecting that edge makes WPF follow it as more blocks mount,
        // repeatedly scrolling the page on Ctrl+A. TextMarks still uses
        // the complete range and paints only visible glyphs.
        bool Clipped(ReadingRange span) => !span.IsEmpty &&
            (!bound.Contains(span.Start.Block) || !bound.Contains(span.End.Block));
        if (Clipped(range))
        {
            range = default;
            previous = null;
        }
        else if (previous is { } prior && Clipped(prior))
            previous = null;
        var ready = reader.Selection != null;
        reader.SelectionOpacity = range.IsEmpty ? .36 : 0;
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
                Select(reader.Selection, a, b, reverse);
            else
                Clear(reader);
        }
        if (previous is { } old)
        {
            // During a drag only the changed ends and newly crossed blocks
            // need work. Mount and reflow use the full mounted projection.
            if (old.Start != range.Start)
                PaintInterval(old.Start.Block, range.Start.Block);
            if (old.End != range.End)
                PaintInterval(old.End.Block, range.End.Block);
        }
        else
        {
            foreach (var (index, _, _) in bound.SizedBlocks)
                PaintLocal(index);
        }
        return ready;

        void PaintInterval(int a, int b)
        {
            var lastChanged = Math.Min(bound.Limit - 1, Math.Max(a, b));
            for (var index = Math.Max(bound.First, Math.Min(a, b)); index <= lastChanged; ++index)
                PaintLocal(index);
        }

        void PaintLocal(int index)
        {
            if (SourcePanel.Horizontal(bound.RootAt(index)) is not { Content: FlowDocumentScrollViewer viewer }
                || viewer.Document?.Blocks.FirstBlock is not { Tag: ReadingMark mark } text)
                return;
            var part = range.Clip(new(index, 0), new(index, mark.Length));
            viewer.SelectionOpacity = part.IsEmpty ? .36 : 0;
            if (part.IsEmpty)
            {
                Clear(viewer);
                return;
            }
            if (viewer.Selection == null)
            {
                ready = false;
                return;
            }
            viewer.IsInactiveSelectionHighlightEnabled = true;
            Select(viewer.Selection, Boundary(text, part.Start.Offset, false), Boundary(text, part.End.Offset, true), reverse);
        }
    }

    // WPF follows the moving end of a selection when the caret is
    // brought into view. A sorted range alone points at the old anchor
    // during a reverse drag and can undo an upward auto-scroll.
    internal static void Select(TextSelection? selection, TextPointer first, TextPointer last, bool reverse)
    {
        if (reverse) selection?.Select(last, first);
        else selection?.Select(first, last);
    }

    private static void Clear(FlowDocumentScrollViewer viewer) => Collapse(viewer.Selection);

    internal static bool Collapse(TextSelection? selection)
    {
        if (selection is not { IsEmpty: false })
            return false;
        var edge = selection.Start;
        // An upward drag ends at Start. After a downward drag the anchor
        // may already be above the viewport. Keep the visible end in place.
        if (edge.HasValidLayout && edge.GetCharacterRect(LogicalDirection.Forward) is
            { IsEmpty: false, Bottom: < 0 })
            edge = selection.End;
        selection.Select(edge, edge);
        return true;
    }
}
