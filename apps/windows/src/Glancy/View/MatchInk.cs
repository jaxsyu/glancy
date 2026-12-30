using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Glancy.View;

// Keep the exact shaping and fallback fonts of the live document. Each
// painted surface gets at most one visible-ink lookup per render. It holds
// neither the viewer nor a copy of its content between frames.
internal sealed class MatchInk
{
    private readonly record struct Part(Rect Bounds, GlyphRun Run, Vector Shift);
    // A common single-character query can hit every line. Look only
    // through runs crossing the same short vertical band as each hit.
    private readonly Dictionary<int, List<Part>> _bands = [];
    private static int Band(double y) => (int)Math.Floor(y / 32);
    private int _remaining = 4096;

    internal MatchInk(Visual surface, Rect visible)
    {
        Visit(surface, default, visible, 0);
        foreach (var parts in _bands.Values)
            parts.Sort(static (a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
    }

    private void Visit(Visual visual, Vector shift, Rect visible, int depth)
    {
        if (--_remaining < 0 || depth > 64) return;
        if (depth > 0)
        {
            if (visual is FlowDocumentScrollViewer or Button || VisualTreeHelper.GetOpacity(visual) == 0 ||
                !Translate(VisualTreeHelper.GetTransform(visual), ref shift)) return;
            shift += VisualTreeHelper.GetOffset(visual);
            // GetDescendantBounds would recursively scan even off-screen
            // paragraphs before the limit above had a chance to stop it.
            if (visual is UIElement { ClipToBounds: true } element &&
                !visible.IntersectsWith(new Rect((Point)shift, element.RenderSize))) return;
        }
        var content = VisualTreeHelper.GetContentBounds(visual);
        if (!content.IsEmpty && visible.IntersectsWith(Rect.Offset(content, shift)) &&
            VisualTreeHelper.GetDrawing(visual) is { } group)
            Add(group, shift, visible, 0);
        int count = VisualTreeHelper.GetChildrenCount(visual);
        for (int i = 0; i < count && _remaining > 0; i++)
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                Visit(child, shift, visible, depth + 1);
    }

    private void Add(Drawing drawing, Vector shift, Rect visible, int depth)
    {
        if (--_remaining < 0 || depth > 32) return;
        if (drawing is GlyphRunDrawing { GlyphRun: { } run, ForegroundBrush: { Opacity: > 0 } })
        {
            // Enormous single-line code should never be replayed once per hit.
            if (run.GlyphIndices.Count > 4096) return;
            var bounds = run.ComputeAlignmentBox();
            bounds.Offset((Vector)run.BaselineOrigin + shift);
            if (bounds.Height > 256 || !bounds.IntersectsWith(visible)) return;
            int start = Band(bounds.Top), end = Band(bounds.Bottom);
            for (int i = start; i <= end; i++)
            {
                if (!_bands.TryGetValue(i, out var parts)) _bands.Add(i, parts = []);
                parts.Add(new(bounds, run, shift));
            }
        }
        else if (drawing is DrawingGroup group && group.Opacity > 0 && Translate(group.Transform, ref shift))
            foreach (var child in group.Children)
            {
                if (_remaining <= 0) break;
                Add(child, shift, visible, depth + 1);
            }
    }

    private static bool Translate(Transform? transform, ref Vector shift)
    {
        if (transform == null || transform.Value.IsIdentity) return true;
        var m = transform.Value;
        if (m.M11 != 1 || m.M22 != 1 || m.M12 != 0 || m.M21 != 0) return false;
        shift += new Vector(m.OffsetX, m.OffsetY);
        return true;
    }

    // Dense matches in one unshaped left-to-right run share native
    // advances. Confirm the text, both caret edges and the baseline before
    // reusing a line. Never carry coordinates across arrange or scroll.
    internal sealed record Advances(int Start, double[] Edges, double Top, double Height)
    {
        internal bool Box(int from, int to, out Rect rect)
        {
            rect = Rect.Empty;
            if (from < Start || to <= from || to - Start >= Edges.Length) return false;
            double x = Edges[from - Start];
            rect = new Rect(x, Top, Edges[to - Start] - x, Height);
            return true;
        }
    }

    internal Advances? Measure(Run text, int from)
    {
        if (text.FlowDirection != FlowDirection.LeftToRight || text.Text.Length > 512 ||
            (uint)from >= (uint)text.Text.Length) return null;
        var point = text.ContentStart.GetPositionAtOffset(from, LogicalDirection.Forward);
        if (point is not { HasValidLayout: true, IsAtInsertionPosition: true }) return null;
        var caret = point.GetCharacterRect(LogicalDirection.Forward);
        if (caret.IsEmpty) return null;
        double center = caret.Top + caret.Height / 2;
        if (!_bands.TryGetValue(Band(center), out var parts)) return null;
        foreach (var part in parts)
        {
            var box = part.Bounds;
            if (box.Left > caret.X + .05) break;
            if (box.Top > center || box.Bottom <= center || box.Right <= caret.X + .05) continue;
            var run = part.Run;
            if (run.BidiLevel != 0 || run.IsSideways || run.Characters is not { Count: > 0 and <= 512 } chars ||
                chars.Count != run.AdvanceWidths.Count) continue;
            double x = box.Left;
            int begin = 0;
            while (begin < chars.Count && x < caret.X - .05) x += run.AdvanceWidths[begin++];
            int count = Math.Min(chars.Count - begin, text.Text.Length - from);
            if (count < 2 || Math.Abs(x - caret.X) > .05) continue;
            var edges = new double[count + 1];
            edges[0] = x;
            for (int i = 0; i < count; ++i)
            {
                int j = begin + i;
                char letter = chars[j];
                if (letter != text.Text[from + i] ||
                    letter is not (>= ' ' and <= '~' or >= '\u4E00' and <= '\u9FFF') ||
                    run.ClusterMap is { Count: > 0 } map && (map.Count != chars.Count || map[j] != j) ||
                    run.AdvanceWidths[j] <= 0) return null;
                edges[i + 1] = edges[i] + run.AdvanceWidths[j];
            }
            var end = text.ContentStart.GetPositionAtOffset(from + count, LogicalDirection.Backward);
            if (end is not { HasValidLayout: true, IsAtInsertionPosition: true }) return null;
            var last = end.GetCharacterRect(LogicalDirection.Backward);
            if (!last.IsEmpty && Math.Abs(last.Top - caret.Top) < .05 && Math.Abs(last.X - edges[count]) < .05)
                return new(from, edges, caret.Top, caret.Height);
        }
        return null;
    }

    // Never cover original text if the drawing isn't ready, part of the
    // line is missing or we reached the work limit on a large surface.
    internal bool Paint(DrawingContext dc, Rect target, Vector offset, double centerY, Brush paper, Brush ink)
    {
        if (!_bands.TryGetValue(Band(centerY), out var parts)) return false;
        double left = target.Left - offset.X, right = target.Right - offset.X;
        bool OnLine(Rect b) => b.Top <= centerY && b.Bottom > centerY && b.Right > left && b.Left < right;
        double covered = left;
        int first = -1, last = -1;
        for (int i = 0; i < parts.Count; i++)
        {
            var box = parts[i].Bounds;
            if (box.Left >= right || box.Left > covered + .5) break;
            if (!OnLine(box)) continue;
            if (first == -1) first = i;
            last = i;
            covered = Math.Max(covered, box.Right);
        }
        if (first == -1 || covered < right - .5) return false;

        dc.DrawRoundedRectangle(paper, null, target, 3, 3);
        dc.PushClip(new RectangleGeometry(target));
        for (int i = first; i <= last; i++)
        {
            var part = parts[i];
            if (!OnLine(part.Bounds)) continue;
            var shift = part.Shift + offset;
            dc.PushTransform(new TranslateTransform(shift.X, shift.Y));
            dc.DrawGlyphRun(ink, part.Run);
            dc.Pop();
        }
        dc.Pop();
        return true;
    }
}
