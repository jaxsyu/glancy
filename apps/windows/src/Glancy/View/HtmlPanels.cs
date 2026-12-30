using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

// Paint a continuous rounded container behind native text. In particular,
// never wrap a group in a separate viewer just to supply a background.
internal sealed class HtmlPanels : FrameworkElement
{
    private readonly FlowDocumentScrollViewer _reader;
    private readonly Func<BoundReadingView?> _bound;
    private readonly Func<ReadingDocument?> _document;
    private static readonly DependencyProperty Palette = DependencyProperty.Register(
        "Palette", typeof(HtmlPaint), typeof(HtmlPanels),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    internal HtmlPanels(FlowDocumentScrollViewer reader, Func<BoundReadingView?> bound,
        Func<ReadingDocument?> document)
    {
        _reader = reader;
        _bound = bound;
        _document = document;
        IsHitTestVisible = false;
        ClipToBounds = true;
        SetResourceReference(Palette, HtmlPaint.Key);
        reader.IsVisibleChanged += (_, _) => InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (!_reader.IsVisible || !_reader.IsArrangeValid || _bound() is not { HasPanels: true } view ||
            view.BlockRoots.Count == 0 || view.Document != _reader.Document || _document() is not { } model ||
            GetValue(Palette) is not HtmlPaint palette) return;
        double width = view.Document.ColumnWidth;
        if (!double.IsFinite(width) || width <= 1) return;
        var origin = _reader.TranslatePoint(default, this);
        double left = origin.X + Math.Floor((_reader.ActualWidth - width) * .5);
        int first = view.First + Math.Max(0, SelectionHit.BlockAt(view, -origin.Y) - 1);
        int limit = Math.Min(view.Limit, view.First + SelectionHit.BlockAt(view, ActualHeight - origin.Y) + 2);
        for (int i = first; i < limit; ++i)
        {
            if (model.Blocks[i].Html is not { Box: { } box } info || view.RootAt(i).Tag is Disclosure) continue;
            double inset = box.Padding + box.Border * .5;
            double top = info.First ? Edge(view.RootAt(i), false) - inset : -48;
            int last = i;
            while (i + 1 < limit && ReferenceEquals(model.Blocks[i + 1].Html?.Box, box))
            {
                ++i;
                if (view.RootAt(i).Tag is not Disclosure) last = i;
            }
            bool end = model.Blocks[i].Html?.Last == true;
            double bottom = end ? Edge(view.RootAt(last), true) + inset : ActualHeight + 48;
            double side = box.Side + box.Border * .5;
            if (!(bottom > top) || width <= 2 * side) continue;
            Brush? fill = box.Background is { } rgb ? palette.Background(rgb) : null;
            Pen? pen = box.BorderColor is { } edge && box.Border > 0 ? new Pen(palette.Edge(edge), box.Border) : null;
            dc.DrawRoundedRectangle(fill, pen, new Rect(left + side, top, width - 2 * side, bottom - top),
                box.Radius, box.Radius);
        }

        double Edge(Block root, bool after)
        {
            if (root is BlockUIContainer { Child: FrameworkElement child } && child.IsArrangeValid && child.IsVisible &&
                _reader.IsAncestorOf(child))
                return child.TranslatePoint(default, this).Y + (after ? child.ActualHeight : 0);
            var pointer = after ? root.ContentEnd : root.ContentStart;
            if (!pointer.HasValidLayout) return double.NaN;
            var rect = pointer.GetCharacterRect(after ? LogicalDirection.Backward : LogicalDirection.Forward);
            if (rect.IsEmpty) return double.NaN;
            return origin.Y + (after ? rect.Bottom : rect.Top);
        }
    }
}
