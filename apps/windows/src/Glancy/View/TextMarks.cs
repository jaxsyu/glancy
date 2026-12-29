using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

// A single visual spans the different FlowDocuments. WPF only guarantees
// active highlighting in the focused editor. Draw the projected range in
// viewport coordinates so its visible endpoints always agree with copying.
internal sealed class TextMarks : FrameworkElement
{
    internal required FlowDocumentScrollViewer Reader { get; init; }
    internal required Func<BoundReadingView?> Content { get; init; }
    internal required Func<ReadingRange?> Selection { get; init; }
    internal Func<ReadingRange?>? Manual { get; init; }
    internal IReadOnlyList<ReadingRange> Matches { get; set; } = [];
    internal int Current { get; set; } = -1;
    internal bool Needed => Matches.Count > 0 || Selection() is { IsEmpty: false };

    internal TextMarks()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Focusable = false;
    }

    protected override void OnRender(DrawingContext context)
    {
        if (!Needed || Content() is not { } bound || bound.BlockRoots.Count == 0 ||
            !Reader.IsVisible || !Reader.IsArrangeValid || Reader.Document != bound.Document)
            return;
        var origin = Reader.TranslatePoint(default, this);
        var top = SelectionHit.BlockAt(bound, -origin.Y);
        var first = new ReadingPoint(bound.First + Math.Max(0, top - 1), 0);
        var limit = bound.First + Math.Min(bound.BlockRoots.Count,
            SelectionHit.BlockAt(bound, ActualHeight - origin.Y) + 1);
        var projected = Selection();
        var selected = projected ?? Manual?.Invoke();
        var lo = 0;
        var hi = Matches.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (Matches[mid].End.Block < first.Block)
                lo = mid + 1;
            else
                hi = mid;
        }
        for (int i = lo; i < Matches.Count && Matches[i].Start.Block < limit; ++i)
        {
            var hit = Matches[i];
            if (selected is { IsEmpty: false } manual && manual.Start.CompareTo(hit.End) < 0 &&
                manual.End.CompareTo(hit.Start) > 0)
                continue;
            Draw(hit, i == Current ? "PickBrush" : "FoundBrush", i == Current, .53);
        }
        if (projected is { IsEmpty: false } joined)
            Draw(joined, "SelectionBrush", false, .36);

        void Draw(ReadingRange range, string color, bool underline, double opacity)
        {
            var brush = (Brush)FindResource(color);
            var pen = underline || SystemParameters.HighContrast ? new Pen((Brush)FindResource("AccentBrush"), 2) : null;
            var last = Math.Min(range.End.Block, limit - 1);
            for (int index = Math.Max(range.Start.Block, first.Block); index <= last; ++index)
            {
                if (!TrySurface(bound.RootAt(index), Reader, out var paragraph, out var owner, out var scroll))
                    continue;
                var offset = owner.TranslatePoint(default, this);
                var clip = scroll == null ? new Rect(origin, Reader.RenderSize) :
                    new Rect(scroll.TranslatePoint(default, this), new Size(scroll.ViewportWidth, scroll.ActualHeight));
                clip.Intersect(new Rect(RenderSize));
                if (clip.IsEmpty)
                    continue;
                var begin = index == range.Start.Block ? range.Start.Offset : 0;
                var end = index == range.End.Block ? range.End.Offset : int.MaxValue;
                foreach (var inline in paragraph.Inlines)
                {
                    if (inline.Tag is not ReadingMark mark || mark.Offset + mark.Length <= begin)
                        continue;
                    if (mark.Offset >= end)
                        break;
                    if (inline is InlineUIContainer { Child: FrameworkElement image } && mark.IsImage && image.IsVisible)
                        Fill(new Rect(image.TranslatePoint(default, this), image.RenderSize));
                    else if (inline is Run run && mark.Length > 0)
                    {
                        var a = Math.Max(0, begin - mark.Offset);
                        var b = Math.Min(mark.Length, end - mark.Offset);
                        foreach (var line in LineBoxes(run, a, b, clip.Top - offset.Y, clip.Bottom - offset.Y))
                        {
                            var rect = line;
                            rect.Offset(offset.X, offset.Y);
                            Fill(rect);
                        }
                    }
                }
                void Fill(Rect rect)
                {
                    rect.Intersect(clip);
                    if (rect.IsEmpty || rect.Width < .5 || rect.Height <= 0)
                        return;
                    context.PushOpacity(opacity);
                    context.DrawRectangle(brush, null, rect);
                    context.Pop();
                    if (pen != null)
                        context.DrawLine(pen, rect.BottomLeft, rect.BottomRight);
                }
            }
        }
    }

    internal static bool TrySurface(Block root, FlowDocumentScrollViewer reader, out Paragraph paragraph,
        out FlowDocumentScrollViewer owner, out ScrollViewer? scroll)
    {
        owner = reader;
        scroll = null;
        if (root is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer inner } host } &&
            inner.Document?.Blocks.FirstBlock is Paragraph local)
        {
            paragraph = local;
            owner = inner;
            scroll = host;
            return inner.IsArrangeValid && inner.IsVisible && reader.IsAncestorOf(inner);
        }
        paragraph = (root as Paragraph)!;
        return paragraph != null;
    }

    // Split at soft wraps without inserting line breaks into the model.
    // Skip offscreen prefixes of a very long run by binary search.
    internal static IEnumerable<Rect> LineBoxes(Run run, int begin, int end, double top, double bottom)
    {
        if (begin >= end || !run.ContentStart.HasValidLayout)
            yield break;
        TextPointer? At(int offset, LogicalDirection direction)
        {
            var edge = run.ContentStart.GetPositionAtOffset(offset, direction);
            if (edge == null || !edge.HasValidLayout)
                return null;
            return edge.IsAtInsertionPosition ? edge : edge.GetInsertionPosition(direction);
        }
        var start = At(begin, LogicalDirection.Forward);
        var finish = At(end, LogicalDirection.Backward);
        if (start == null || finish == null || start.CompareTo(finish) >= 0)
            yield break;
        var right = finish.GetCharacterRect(LogicalDirection.Backward);
        if (right.IsEmpty || right.Bottom < top)
            yield break;
        if (start.GetCharacterRect(LogicalDirection.Forward).Bottom < top)
        {
            int lo = begin, hi = end;
            while (lo + 1 < hi)
            {
                var m = lo + (hi - lo) / 2;
                var middle = At(m, LogicalDirection.Forward);
                if (middle == null)
                    yield break;
                if (middle.GetCharacterRect(LogicalDirection.Forward).Bottom < top)
                    lo = m;
                else
                    hi = m;
            }
            start = At(lo, LogicalDirection.Forward);
        }
        while (start != null && start.CompareTo(finish) < 0 && start.HasValidLayout)
        {
            var left = start.GetCharacterRect(LogicalDirection.Forward);
            if (left.IsEmpty || left.Top >= bottom)
                yield break;
            var next = right.Top >= left.Bottom - .5 ? start.GetLineStartPosition(1) : null;
            var last = next == null || next.CompareTo(finish) >= 0;
            if (!last && (!next!.HasValidLayout || next.CompareTo(start) <= 0))
                yield break;
            var edge = last ? right : next!.GetCharacterRect(LogicalDirection.Backward);
            if (!edge.IsEmpty && left.Bottom >= top)
                yield return new Rect(Math.Min(left.X, edge.X), left.Y, Math.Abs(edge.X - left.X), left.Height);
            if (last)
                yield break;
            start = next;
        }
    }
}
