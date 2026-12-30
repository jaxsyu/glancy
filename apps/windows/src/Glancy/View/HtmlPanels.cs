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

        // Keep each native selection endpoint. Draw only visible runs,
        // above the HTML background and across the inter-paragraph space.
        if (view.HasQuotes)
        {
            for (int i = first; i < limit; ++i)
            {
                var root = view.RootAt(i);
                if (root.Tag is not ReadingMark { Kind: ReadingBlockKind.Quote }) continue;
                double top = Edge(root, false, quote: true);
                i = LastQuoteParagraph(view, model, i, limit);
                if (!double.IsFinite(top) || top >= ActualHeight) continue;
                double bottom = Edge(view.RootAt(i), true, quote: true);
                if (!double.IsFinite(bottom)) bottom = ActualHeight + 48;
                if (bottom <= top || bottom <= 0) continue;
                dc.DrawRoundedRectangle(root.BorderBrush, null,
                    new Rect(left + root.Margin.Left, top, 3, bottom - top), 1.5, 1.5);
            }
        }

        // Native paragraphs keep their original copy endpoints. Their
        // rounded code background sits above any enclosing HTML box.
        if (view.HasCode)
        {
            var paper = (Brush)FindResource(ReadingTheme.Soft.Key);
            var rule = new Pen((Brush)FindResource(ReadingTheme.Rule.Key), 1);
            for (int i = first; i < limit; ++i)
            {
                var box = CodeBox(view, i, _reader);
                if (box.IsEmpty || box.Width < 2 || box.Height < 2) continue;
                box.Offset(origin.X, origin.Y);
                box.Inflate(-.5, -.5);
                dc.DrawRoundedRectangle(paper, rule, box, 8, 8);
            }
        }

        double Edge(Block root, bool after, bool quote = false)
        {
            if (root is BlockUIContainer { Child: FrameworkElement child } && child.IsArrangeValid && child.IsVisible &&
                _reader.IsAncestorOf(child))
                return child.TranslatePoint(default, this).Y + (after ? child.ActualHeight : 0);
            var pointer = after ? root.ContentEnd : root.ContentStart;
            if (!pointer.HasValidLayout) return double.NaN;
            var rect = pointer.GetCharacterRect(after ? LogicalDirection.Backward : LogicalDirection.Forward);
            if (rect.IsEmpty) return double.NaN;
            return origin.Y + (quote ? QuoteBarEdge(rect, root.LineHeight, after) : after ? rect.Bottom : rect.Top);
        }
    }

    // WPF's insertion rectangle stops at the glyph row, above the line's
    // trailing space. Inset the rule one DIP from each full line edge.
    internal static double QuoteBarEdge(Rect rect, double lineHeight, bool after) => after
        ? rect.Top + (double.IsFinite(lineHeight) ? Math.Max(rect.Height, lineHeight) : rect.Height) - 1
        : rect.Top + 1;

    internal static int LastQuoteParagraph(BoundReadingView view, ReadingDocument model, int start, int limit)
    {
        int end = start;
        while (end + 1 < limit && model.Blocks[end + 1] is { Kind: ReadingBlockKind.Quote, Continuation: true } next &&
            ReferenceEquals(model.Blocks[start].Html?.Box, next.Html?.Box) &&
            view.RootAt(end + 1).Tag is ReadingMark { Kind: ReadingBlockKind.Quote })
            ++end;
        return end;
    }

    internal static Rect CodeBox(BoundReadingView view, int index, FlowDocumentScrollViewer reader)
    {
        var root = view.RootAt(index);
        if (root.Tag is not ReadingMark { Kind: ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode })
            return Rect.Empty;
        if (root is BlockUIContainer { Child: ScrollViewer host })
            return host.IsArrangeValid && host.IsVisible && reader.IsAncestorOf(host)
                ? new(host.TranslatePoint(default, reader), host.RenderSize) : Rect.Empty;
        if (root is not Paragraph code || !code.ContentStart.HasValidLayout) return Rect.Empty;
        var column = view.Document.ColumnWidth;
        if (!double.IsFinite(column)) return Rect.Empty;
        var first = code.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        if (first.IsEmpty) return Rect.Empty;
        double top = first.Top - code.Padding.Top;
        // An unformatted suffix cannot require synchronous pagination.
        var last = code.ContentEnd.HasValidLayout
            ? code.ContentEnd.GetCharacterRect(LogicalDirection.Backward) : Rect.Empty;
        double end = last.IsEmpty ? reader.ActualHeight + 48 : last.Bottom + code.Padding.Bottom;
        double left = Math.Floor((reader.ActualWidth - column) * .5) + code.Margin.Left;
        return new(left, top, view.InnerWidth(index, column), Math.Max(0, end - top));
    }
}
