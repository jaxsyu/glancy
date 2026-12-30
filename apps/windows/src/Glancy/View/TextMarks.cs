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
    internal bool Needed => HasMarks || Content()?.HasWideTables == true;
    private bool HasMarks => Matches.Count > 0 || Selection() is { IsEmpty: false };

    private static readonly DependencyProperty PaperProperty = DependencyProperty.Register(
        "Paper", typeof(Brush), typeof(TextMarks),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    internal TextMarks()
    {
        SetResourceReference(PaperProperty, "PaperBrush");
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
        var highlight = HasMarks;
        var projected = Selection();
        var manual = projected ?? Manual?.Invoke();
        var contrast = SystemParameters.HighContrast;
        var underline = new Pen((Brush)FindResource("PickLineBrush"), contrast ? 2 : 1.5);
        var outline = new Pen((Brush)FindResource("AccentBrush"), contrast ? 2 : 1);
        var foundInk = (Brush)FindResource("FoundInkBrush");
        var pickedInk = (Brush)FindResource("PickInkBrush");
        MatchInk? outerInk = null;
        var found = (Brush)FindResource("FoundBrush");
        var picked = (Brush)FindResource("PickBrush");
        var selection = (Brush)FindResource("SelectionBrush");

        // Walk visible runs, not the Cartesian product of hits and runs.
        for (int index = first.Block; index < limit; ++index)
        {
            var root = bound.RootAt(index);
            if (!TrySurface(root, Reader, out var paragraph, out var owner, out var scroll))
            {
                // Displayed equations and diagrams are atomic. Their toolbar
                // never takes part in selection or contributes to the text.
                if (projected is { IsEmpty: false } part &&
                    root is BlockUIContainer { Child: SourcePanel { Source: null } panel, Tag: ReadingMark block } &&
                    !part.Clip(new(index, 0), new(index, block.Length)).IsEmpty)
                {
                    FrameworkElement? surface = panel is DiagramPanel chart ? chart.Tools?.Canvas :
                        panel.ScrollSurface?.Content as FormulaGlyph;
                    if (surface is { IsVisible: true, IsArrangeValid: true } && Reader.IsAncestorOf(surface))
                    {
                        var area = new Rect(surface.TranslatePoint(default, this), surface.RenderSize);
                        area.Intersect(new Rect(panel.TranslatePoint(default, this), panel.RenderSize));
                        if (!area.IsEmpty)
                        {
                            context.PushOpacity(.32);
                            context.DrawRectangle(selection, null, area);
                            context.Pop();
                        }
                    }
                }
                continue;
            }
            var offset = owner.TranslatePoint(default, this);
            var clip = scroll == null ? new Rect(origin, Reader.RenderSize) :
                new Rect(scroll.TranslatePoint(default, this), new Size(scroll.ViewportWidth, scroll.ActualHeight));
            clip.Intersect(new Rect(RenderSize));
            if (clip.IsEmpty)
                continue;
            double pin = scroll is { HorizontalOffset: > 0 } ? TableLayout.Pinned(owner) : 0;
            double edge = pin > 0 ? offset.X + scroll!.HorizontalOffset : 0;
            if (pin > 0)
            {
                // Reuse the live WPF surface at its original scale. No
                // second document, duplicate images or selection owner.
                var area = new Rect(edge, offset.Y, pin, owner.ActualHeight);
                area.Intersect(clip);
                if (!area.IsEmpty && area.Width > 0 && area.Height > 0)
                {
                    var brush = TableLayout.FixedSurface(owner,
                        new Rect(area.Left - edge, area.Top - offset.Y, area.Width, area.Height));
                    context.DrawRectangle((Brush)GetValue(PaperProperty), null, area);
                    context.DrawRectangle(brush, null, area);
                    context.DrawLine(new Pen((Brush)FindResource(ReadingTheme.QuoteBar.Key), 1),
                        area.TopRight, area.BottomRight);
                }
            }
            if (scroll is { ScrollableWidth: > 1 } && TableLayout.For(paragraph) != null &&
                !SystemParameters.HighContrast)
            {
                // Keep the scrollbar, pinned column and current hit untouched.
                var (left, right) = TableColumns.HiddenEdges(scroll.HorizontalOffset, scroll.ScrollableWidth, pin);
                double width = Math.Min(TableColumns.FadeWidth, clip.Width / 2);
                double y = Math.Max(clip.Top, offset.Y);
                double height = Math.Min(clip.Bottom, offset.Y + owner.ActualHeight) - y;
                if (height > 0 && left)
                    context.DrawRectangle((Brush)FindResource("TableEdgeLeft"), null, new Rect(clip.Left, y, width, height));
                if (height > 0 && right)
                    context.DrawRectangle((Brush)FindResource("TableEdgeRight"), null, new Rect(clip.Right - width, y, width, height));
            }
            if (!highlight) continue;
            MatchInk? innerInk = null;
            var local = clip;
            local.Offset(-offset.X, -offset.Y);
            if (pin > 0) local.Union(new Rect(0, local.Top, pin, local.Height));
            MatchInk Glyphs() => owner == Reader ? outerInk ??= new(owner, local) : innerInk ??= new(owner, local);
            int start = int.MaxValue, end = int.MinValue;
            if (manual is { IsEmpty: false } range && index >= range.Start.Block && index <= range.End.Block)
            {
                start = index == range.Start.Block ? range.Start.Offset : 0;
                end = index == range.End.Block ? range.End.Offset : int.MaxValue;
            }
            var items = InlineMap.Of(paragraph);
            var stop = items.VisibleLimit(local.Bottom);
            for (int i = items.FirstVisible(local.Top); i < stop; ++i)
            {
                var (inline, mark) = items[i];
                if (!inline.ContentStart.HasValidLayout)
                    break;
                var line = inline.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (line.IsEmpty)
                    continue;
                if (line.Top > local.Bottom && !mark.IsAttachment)
                {
                    if (paragraph is not Table) break;
                    continue;
                }
                int a = mark.Offset, b = mark.Offset + mark.Length;
                if (inline is Run run && mark.Length > 512)
                {
                    a += VisibleEdge(run, mark.Length, local, false);
                    b = Math.Min(b, mark.Offset + VisibleEdge(run, mark.Length, local, true));
                }
                if (a >= b)
                    continue;
                int initial = FirstMatch(Matches, new(index, a));
                MatchInk.Advances? advances = null;
                bool dense = initial + 4 < Matches.Count && Matches[initial + 4].Start.CompareTo(new(index, b)) < 0 &&
                    mark.Length <= 512 && CanRepaint(inline);
                if (projected.HasValue && start < b && end > a)
                    Draw(Math.Max(a, start), Math.Min(b, end), selection, null, false);
                for (int m = initial; m < Matches.Count; m++)
                {
                    var hit = Matches[m];
                    if (hit.Start.Block != index || hit.Start.Offset >= b)
                        break;
                    int left = Math.Max(hit.Start.Offset, a);
                    int right = Math.Min(hit.End.Offset, b);
                    bool current = m == Current;
                    var brush = current ? picked : found;
                    var ink = current ? pickedInk : foundInk;
                    if (left >= end || right <= start)
                        Draw(left, right, brush, ink, current);
                    else
                    {
                        Draw(left, Math.Min(start, right), brush, ink, current);
                        if (current)
                            Draw(Math.Max(left, start), Math.Min(end, right), null, null, true);
                        Draw(Math.Max(left, end), right, brush, ink, current);
                    }
                }

                void Draw(int from, int to, Brush? brush, Brush? ink, bool current)
                {
                    if (to <= from)
                        return;
                    if (inline is InlineUIContainer { Child: FrameworkElement image } && mark.IsAttachment && image.IsVisible)
                        Fill(new Rect(image.TranslatePoint(default, this), image.RenderSize));
                    else if (inline is Run text)
                    {
                        int begin = from - mark.Offset, finish = to - mark.Offset;
                        if (dense && ink != null)
                        {
                            if (advances == null || begin - advances.Start >= advances.Edges.Length - 1)
                            {
                                advances = Glyphs().Measure(text, begin);
                                dense = advances != null;
                            }
                            if (advances != null && advances.Box(begin, finish, out var box))
                            {
                                Fill(Rect.Offset(box, (Vector)offset));
                                return;
                            }
                        }
                        foreach (var part in LineBoxes(text, begin, finish, local.Top, local.Bottom))
                        {
                            var rect = part;
                            rect.Offset(offset.X, offset.Y);
                            Fill(rect);
                        }
                    }
                    void Fill(Rect rect)
                    {
                        double centerY = rect.Top + rect.Height / 2 - offset.Y;
                        var shift = (Vector)offset;
                        if (pin > 0)
                        {
                            bool fixedCell = rect.Left < offset.X + pin;
                            if (fixedCell)
                            {
                                rect.Offset(edge - offset.X, 0);
                                shift.X = edge;
                            }
                            var strip = fixedCell ? new Rect(edge, clip.Top, pin, clip.Height) :
                                new Rect(edge + pin, clip.Top, Math.Max(0, clip.Right - edge - pin), clip.Height);
                            rect.Intersect(strip);
                        }
                        rect.Intersect(clip);
                        if (rect.IsEmpty || rect.Width < .5 || rect.Height <= 0)
                            return;
                        bool painted = false;
                        if (ink != null && brush != null)
                        {
                            if (CanRepaint(inline))
                                painted = Glyphs().Paint(context, rect, shift, centerY, brush, ink);
                            if (!painted || contrast)
                                context.DrawRoundedRectangle(null, outline, rect, 3, 3);
                        }
                        else if (brush != null)
                        {
                            context.PushOpacity(.36);
                            context.DrawRectangle(brush, null, rect);
                            context.Pop();
                        }
                        if (current)
                        {
                            var line = painted ? underline : outline;
                            var y = rect.Bottom - line.Thickness / 2;
                            context.DrawLine(line, new(rect.Left, y), new(rect.Right, y));
                        }
                    }
                }
            }
        }
    }

    // Underlines and strike-throughs are separate WPF drawings. Preserve
    // these and raised/lowered baselines by outlining the match in place.
    internal static bool CanRepaint(Inline inline) =>
        inline is Run { TextDecorations: not { Count: > 0 }, BaselineAlignment: BaselineAlignment.Baseline };

    internal static int FirstMatch(IReadOnlyList<ReadingRange> matches, ReadingPoint edge)
    {
        int lo = 0, hi = matches.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (matches[mid].End.CompareTo(edge) <= 0)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    // Do not paint every occurrence on the other hundreds of soft-wrapped
    // lines of a very long paragraph. Keep adjacent graphemes for clipping.
    internal static int VisibleEdge(Run run, int length, Rect clip, bool end)
    {
        int lo = 0, hi = length;
        var start = run.ContentStart;
        // Within one left-to-right code line geometry is monotonic in X.
        // Keep the vertical path for wraps and bidirectional content.
        var horizontal = false;
        if (start.HasValidLayout && run.ContentEnd.HasValidLayout && run.FlowDirection == FlowDirection.LeftToRight)
        {
            var first = start.GetCharacterRect(LogicalDirection.Forward);
            var last = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            horizontal = !first.IsEmpty && !last.IsEmpty && Math.Abs(first.Top - last.Top) < .5 &&
                last.X - first.X > clip.Width && run.Text.AsSpan().IndexOfAnyExceptInRange((char)9, (char)126) < 0;
        }
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            var at = start.GetPositionAtOffset(mid, LogicalDirection.Forward);
            if (at == null || !at.HasValidLayout)
            {
                hi = mid;
                continue;
            }
            var rect = at.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty)
                return end ? length : 0;
            if (horizontal ? end ? rect.X <= clip.Right : rect.X < clip.Left
                : end ? rect.Top <= clip.Bottom : rect.Bottom < clip.Top)
                lo = mid + 1;
            else
                hi = mid;
        }
        return end ? Math.Min(length, lo + 2) : Math.Max(0, lo - 2);
    }

    internal static bool TrySurface(Block root, FlowDocumentScrollViewer reader, out Block paragraph,
        out FlowDocumentScrollViewer owner, out ScrollViewer? scroll)
    {
        owner = reader;
        scroll = null;
        if (SourcePanel.Horizontal(root) is { Content: FlowDocumentScrollViewer inner } host &&
            inner.Document?.Blocks.FirstBlock is { } local)
        {
            paragraph = local;
            owner = inner;
            scroll = host;
            return inner.IsArrangeValid && inner.IsVisible && reader.IsAncestorOf(inner);
        }
        paragraph = root;
        return root is Paragraph or Table;
    }

    // A glyph outside the host's clip can be absent from native input
    // hit testing. Only accept actual ink boxes in the projected strip.
    internal static ReadingMark? FixedLink(FlowDocumentScrollViewer owner, Point source)
    {
        if (owner.Document?.Blocks.FirstBlock is not { } text) return null;
        var items = InlineMap.Of(text);
        var stop = items.VisibleLimit(source.Y);
        for (int i = items.FirstVisible(source.Y); i < stop; i++)
        {
            var (inline, mark) = items[i];
            if (!inline.ContentStart.HasValidLayout) break;
            var first = inline.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (first.IsEmpty) continue;
            if (text is not Table && first.Top > source.Y && !mark.IsAttachment) break;
            if (mark.Link == null) continue;
            if (inline is Run run && LineBoxes(run, 0, mark.Length, source.Y, source.Y + 1)
                .Any(box => box.Contains(source))) return mark;
            if (inline is InlineUIContainer { Child: FrameworkElement image } && image.IsArrangeValid &&
                owner.IsAncestorOf(image) && new Rect(image.TranslatePoint(default, owner), image.RenderSize)
                    .Contains(source)) return mark;
        }
        return null;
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
