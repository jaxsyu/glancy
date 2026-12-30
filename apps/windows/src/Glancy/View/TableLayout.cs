using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Reading;

namespace Glancy.View;

// Keep native runs in the same TextContainer as their neighbours. A
// measured gap represents one logical column separator, never copied spaces.
internal sealed class TableLayout
{
    private sealed class Cell(TableCellContent source, Border gap, Inline[] content)
    {
        public readonly TableCellContent Source = source;
        public readonly Border Gap = gap;
        public readonly Inline[] Content = content;
        public double Width;
    }

    private static readonly DependencyProperty LayoutProperty = DependencyProperty.RegisterAttached(
        "Layout", typeof(TableLayout), typeof(TableLayout));
    private static readonly DependencyProperty HeaderProperty = SurfaceBrush("Header");
    private static readonly DependencyProperty LineProperty = SurfaceBrush("Line");
    private static readonly DependencyProperty Palette = DependencyProperty.RegisterAttached(
        "Palette", typeof(HtmlPaint), typeof(TableLayout), new PropertyMetadata(null,
            (target, _) => For((Paragraph)target)?.Paint((Paragraph)target)));

    private static DependencyProperty SurfaceBrush(string name) => DependencyProperty.RegisterAttached(
        name, typeof(Brush), typeof(TableLayout), new PropertyMetadata(null,
            (target, _) => For((Paragraph)target)?.Paint((Paragraph)target)));

    internal static TableLayout? For(Block paragraph) => (TableLayout?)paragraph.GetValue(LayoutProperty);

    internal static IEnumerable<Inline> Content(Block text) => text switch
    {
        Paragraph p => p.Inlines,
        Table grid => grid.RowGroups[0].Rows.SelectMany(row => row.Cells)
            .SelectMany(cell => ((Paragraph)cell.Blocks.FirstBlock!).Inlines),
        _ => []
    };

    private readonly FlowCells? _cells;

    internal TableLayout(Table table, ReadingBlock block, int index, InlineResources? images)
    {
        _cells = new FlowCells(table, block, index, images);
        _columns = [];
        table.SetValue(LayoutProperty, this);
    }

    private readonly List<Cell[]> _rows = [];
    private readonly double[] _columns;
    private readonly bool _header;
    private double _natural;
    private double _width;
    private bool _plain;
    private double _firstWidth;
    internal double FirstWidth => _cells?.FirstWidth ?? _firstWidth;

    internal static double Pinned(FlowDocumentScrollViewer owner) =>
        owner.Parent is ScrollViewer scroll && owner.Document?.Blocks.FirstBlock is { } text &&
        For(text) is { } table && double.IsFinite(owner.Width)
            ? TableColumns.Pinned(table.FirstWidth, owner.Width, scroll.ViewportWidth) : 0;

    // VisualBrush samples the outer coordinate space, including the
    // scroll presenter's negative arrange offset. Input uses inner space.
    internal static VisualBrush FixedSurface(Visual owner, Rect region)
    {
        region.Offset(VisualTreeHelper.GetOffset(owner));
        return new(owner)
        {
            AutoLayoutContent = false,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = region
        };
    }

    // Incoming points are already local to the scrolled text viewer.
    // Translate only the pinned strip, never a neighbouring visible column.
    internal static Point SourcePoint(FlowDocumentScrollViewer owner, Point point)
    {
        if (owner.Parent is ScrollViewer { HorizontalOffset: > 0 } host &&
            point.X >= host.HorizontalOffset && point.X < host.HorizontalOffset + Pinned(owner))
            point.X -= host.HorizontalOffset;
        return point;
    }

    internal TableLayout(Paragraph paragraph, ReadingBlock block, int index,
        InlineResources? images)
    {
        var rows = block.Rows!;
        _columns = new double[rows.Max(row => row.Cells.Count)];
        _header = rows[0].Header;
        // A tab in a code span is not a separator. The parser supplies
        // actual cell boundaries, including adjacent and final empty cells.
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var cells = new Cell[row.Cells.Count];
            if (r != 0 && row.Cells.Count != 0)
                paragraph.Inlines.Add(new LineBreak
                {
                    Tag = new ReadingMark(index, row.Cells[0].Offset - 1, 1, block.Kind, false),
                });
            for (var c = 0; c < cells.Length; ++c)
            {
                var cell = row.Cells[c];
                var length = c == 0 ? 0 : 1;
                var gap = new Border { Height = 1, IsHitTestVisible = false, Focusable = false };
                paragraph.Inlines.Add(new InlineUIContainer(gap)
                {
                    BaselineAlignment = c == 0 ? BaselineAlignment.Baseline : BaselineAlignment.Center,
                    Tag = new ReadingMark(index, cell.Offset - length, length, block.Kind, false),
                });
                var content = new Inline[cell.SpanCount];
                var offset = cell.Offset;
                for (var i = 0; i < content.Length; ++i)
                {
                    var span = block.Inlines[cell.FirstSpan + i];
                    var inline = content[i] = ReadingDocumentView.CreateInline(span, index, offset, block.Kind, images);
                    offset += span.Text.Length;
                    if (row.Header && inline is Run run)
                        run.FontWeight = FontWeights.SemiBold;
                    paragraph.Inlines.Add(inline);
                }
                cells[c] = new(cell, gap, content);
            }
            _rows.Add(cells);
        }
        paragraph.SetValue(LayoutProperty, this);
        if (block.Html != null) paragraph.SetResourceReference(Palette, HtmlPaint.Key);
        paragraph.SetResourceReference(HeaderProperty, ReadingTheme.Soft.Key);
        paragraph.SetResourceReference(LineProperty, ReadingTheme.Rule.Key);
    }

    // In the prototype a single-line row is 1.6 em plus .64 em on each side.
    private static double RowHeight(Block paragraph) => (1.6 + 2 * .64) * paragraph.FontSize;

    internal static Size MeasurePicture(FrameworkElement picture, double em)
    {
        // Live slots size the message separately from the raster. Only
        // standalone bitmaps still need the thumbnail limit imposed here.
        if (picture is Image)
        {
            picture.MaxWidth = 9 * em;
            picture.MaxHeight = 1.65 * em;
        }
        picture.Measure(new Size(picture.MaxWidth, picture.MaxHeight));
        return picture.DesiredSize;
    }

    internal double Measure(Block paragraph)
    {
        if (_cells != null) return _cells.Measure();
        Array.Clear(_columns);
        var em = paragraph.FontSize;
        foreach (var row in _rows)
        {
            var height = RowHeight(paragraph);
            for (var col = 0; col < row.Length; ++col)
            {
                var cell = row[col];
                var width = 0d;
                foreach (var inline in cell.Content)
                {
                    if (inline is Run run)
                    {
                        var face = new Typeface(run.FontFamily, run.FontStyle, run.FontWeight, run.FontStretch);
                        width += new FormattedText(run.Text, CultureInfo.CurrentUICulture,
                            FlowDirection.LeftToRight, face, run.FontSize, Brushes.Black, 1).WidthIncludingTrailingWhitespace;
                    }
                    else if (inline is InlineUIContainer { Child: FrameworkElement image, Tag: ReadingMark { IsAttachment: true } })
                    {
                        var size = MeasurePicture(image, em);
                        width += size.Width;
                        height = Math.Max(height, size.Height + 1.28 * em);
                        inline.BaselineAlignment = BaselineAlignment.Baseline;
                        TextBlock.SetBaselineOffset(image, size.Height / 2 + .36 * em);
                    }
                }
                cell.Width = width;
                _columns[col] = Math.Max(_columns[col], Math.Ceiling(width) + 1);
            }
            if (row.Length > 0)
            {
                row[0].Gap.Height = height;
                TextBlock.SetBaselineOffset(row[0].Gap, height / 2 + .36 * em);
            }
        }
        _natural = Math.Ceiling(_columns.Sum() + (1.8 * _columns.Length + .19) * em + 3);
        _width = 0;
        _firstWidth = 0;
        _plain = !ReadingDocumentView.ValidPage(_natural);
        if (_plain)
        {
            // Several extremely wide cells on different rows can exceed
            // a WPF page even when each source line fits. Keep every Run
            // and its logical separator, allowing WPF to wrap natively.
            foreach (var row in _rows)
                foreach (var cell in row)
                    cell.Gap.Width = .9 * em;
            paragraph.ClearValue(TextElement.BackgroundProperty);
            return ReadingTheme.MaxColumnWidth;
        }
        Arrange(paragraph, _natural);
        return _natural;
    }

    internal void Arrange(Block paragraph, double column)
    {
        if (_cells != null)
        {
            _cells.Arrange(column);
            return;
        }
        var width = Math.Max(_natural, column);
        if (_plain || !double.IsFinite(width) || Math.Abs(width - _width) < .1 || _columns.Length == 0)
            return;
        _width = width;
        var em = paragraph.FontSize;
        var slack = (width - _natural) / _columns.Length;
        _firstWidth = _columns[0] + slack + 1.99 * em;
        foreach (var row in _rows)
        {
            double pen = 0, x = 1.09 * em;
            for (var col = 0; col < row.Length; ++col)
            {
                var cell = row[col];
                var available = _columns[col] + slack;
                var spare = Math.Max(0, available - cell.Width);
                var left = x + (cell.Source.Alignment switch
                {
                    CellAlignment.Right => spare,
                    CellAlignment.Center => spare / 2,
                    _ => 0,
                });
                cell.Gap.Width = Math.Max(.01, left - pen);
                pen = left + cell.Width;
                x += available + 1.8 * em;
            }
        }
        Paint(paragraph);
    }

    private void Paint(Block paragraph)
    {
        if (_width < 2 || paragraph.GetValue(HeaderProperty) is not Brush soft ||
            paragraph.GetValue(LineProperty) is not Brush line)
            return;
        if (_rows.Count == 0) return;
        double Height(Cell[] row) => row.Length > 0 ? row[0].Gap.Height : RowHeight(paragraph);
        var height = _rows.Sum(Height);
        if (!double.IsFinite(height) || height <= 1)
            return;
        var bounds = new Rect(.5, .5, _width - 1, height - 1);
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var pen = new Pen(line, 1);
            if (_header)
            {
                dc.PushClip(new RectangleGeometry(bounds, 7, 7));
                dc.DrawRectangle(soft, null, new Rect(0, 0, _width, Height(_rows[0])));
                dc.Pop();
            }
            if (paragraph.GetValue(Palette) is HtmlPaint palette)
            {
                dc.PushClip(new RectangleGeometry(bounds, 7, 7));
                var slack = (_width - _natural) / _columns.Length;
                var em = paragraph.FontSize;
                double top = 0;
                for (var r = 0; r < _rows.Count; ++r)
                {
                    double x = 0, h = Height(_rows[r]);
                    for (var c = 0; c < _rows[r].Length; ++c)
                    {
                        double next = c == _columns.Length - 1 ? _width
                            : x + _columns[c] + slack + 1.8 * em + (c == 0 ? .19 * em : 0);
                        if (_rows[r][c].Source.Background is { } rgb)
                            dc.DrawRectangle(palette.Background(rgb), null, new Rect(x, top, next - x, h));
                        x = next;
                    }
                    top += h;
                }
                dc.Pop();
            }
            dc.DrawRoundedRectangle(null, pen, bounds, 7, 7);
            double bottom = 0;
            for (var r = 1; r < _rows.Count; ++r)
            {
                bottom += Height(_rows[r - 1]);
                var y = Math.Round(bottom) + .5;
                dc.DrawLine(pen, new Point(0, y), new Point(_width, y));
            }
        }
        var background = new DrawingBrush(drawing) { Stretch = Stretch.Fill };
        if (background.CanFreeze)
            background.Freeze();
        paragraph.Background = background;
    }
}
