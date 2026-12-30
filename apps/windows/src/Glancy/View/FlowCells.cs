using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

// Keep a native text container. Each long or multi-line cell gets its own
// WPF paragraph, so wrapping a description never breaks the next column.
// Short, single-line tables keep the cheaper measured paragraph layout.
internal sealed class FlowCells
{
    private static readonly DependencyProperty Fill = DependencyProperty.RegisterAttached(
        "Fill", typeof(int), typeof(FlowCells));
    private static readonly DependencyProperty Palette = DependencyProperty.RegisterAttached(
        "Palette", typeof(HtmlPaint), typeof(FlowCells), new PropertyMetadata(null, (target, e) =>
        {
            if (target is TableCell cell && e.NewValue is HtmlPaint paint)
                cell.Background = paint.Background((int)cell.GetValue(Fill));
        }));

    private readonly Table _table;
    private readonly string _text;
    private readonly TableColumns _metrics;
    private readonly double[] _widths;
    private double _minimum;
    private double _width;
    private double Padding => _table.FontSize * .9;
    private double Insets => 2 * Padding * _widths.Length + 3;
    internal double FirstWidth => _widths[0] + 2 * Padding + 1;

    public static bool Needed(ReadingBlock block)
    {
        if (block.Rows is not { Count: > 0 } rows || rows.Any(row => row.Cells.Count > 256))
            return false;
        foreach (var row in rows)
        {
            foreach (var cell in row.Cells)
            {
                if (cell.Length > 14 || cell.Background.HasValue) return true;
                var text = block.Literal.AsSpan(cell.Offset, cell.Length);
                if (text.Contains('\n') || text.Length > 7 && text.IndexOfAnyInRange('\u2e80', '\uffff') >= 0)
                    return true;
                for (int i = 0; i < cell.SpanCount; i++)
                    if (block.Inlines[cell.FirstSpan + i].ImageUrl != null) return true;
            }
        }
        return false;
    }

    internal FlowCells(Table table, ReadingBlock block, int index, InlineResources? images)
    {
        _table = table;
        _text = block.Literal!;
        var rows = block.Rows!;
        int count = rows.Max(row => row.Cells.Count);
        _metrics = new TableColumns(count);
        _widths = new double[count];
        table.CellSpacing = 0;
        table.BorderThickness = new(1);
        ReadingTheme.Rule.Apply(table, Block.BorderBrushProperty);
        for (int i = 0; i < count; i++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup { Tag = table.Tag };
        table.RowGroups.Add(group);
        for (int r = 0; r < rows.Count; ++r)
        {
            var source = rows[r];
            var row = new TableRow();
            if (source.Cells.Count > 0)
            {
                var last = source.Cells[^1];
                int first = source.Cells[0].Offset;
                row.Tag = new ReadingMark(index, first, last.Offset + last.Length - first, block.Kind, false);
            }
            group.Rows.Add(row);
            if (source.Header) ReadingTheme.Soft.Apply(row, TextElement.BackgroundProperty);
            foreach (var cell in source.Cells)
            {
                var mark = new ReadingMark(index, cell.Offset, cell.Length, ReadingBlockKind.Table, false);
                var paragraph = new Paragraph
                {
                    Tag = mark, Margin = new(0), Padding = new(0),
                    TextAlignment = cell.Alignment switch
                    {
                        CellAlignment.Right => TextAlignment.Right,
                        CellAlignment.Center => TextAlignment.Center,
                        _ => TextAlignment.Left
                    }
                };
                var slot = new TableCell(paragraph) { Tag = mark };
                if (r != 0)
                {
                    slot.BorderThickness = new(0, 1, 0, 0);
                    ReadingTheme.Rule.Apply(slot, TableCell.BorderBrushProperty);
                }
                if (cell.Background is { } color)
                {
                    slot.SetValue(Fill, color);
                    slot.SetResourceReference(Palette, HtmlPaint.Key);
                }
                int offset = cell.Offset;
                for (int n = 0; n < cell.SpanCount; ++n)
                {
                    var span = block.Inlines[cell.FirstSpan + n];
                    var item = ReadingDocumentView.CreateInline(span, index, offset, block.Kind, images);
                    if (source.Header && item is Run run) run.FontWeight = FontWeights.SemiBold;
                    paragraph.Inlines.Add(item);
                    offset += span.Text.Length;
                }
                if (cell.Length == 0 && paragraph.Inlines.Count == 0)
                    paragraph.Inlines.Add(new Run("") { Tag = mark });
                row.Cells.Add(slot);
            }
        }
    }

    // Use an actual insertion position in the first cell. The table
    // element itself has no line box in some parts of WPF pagination.
    internal static TextPointer Start(Block block) =>
        block is Table grid && grid.RowGroups[0].Rows.Count > 0 &&
        grid.RowGroups[0].Rows[0].Cells.Count > 0
            ? grid.RowGroups[0].Rows[0].Cells[0].Blocks.FirstBlock!.ContentStart : block.ContentStart;

    internal static IEnumerable<Inline> Near(Block block, double y)
    {
        if (block is not Table grid) return TableLayout.Content(block).OfType<Run>();
        var rows = grid.RowGroups[0].Rows;
        int first = 0, end = rows.Count;
        while (first < end)
        {
            int m = first + (end - first) / 2;
            var cells = rows[m].Cells;
            var start = cells.Count == 0 ? rows[m].ContentStart : cells[0].Blocks.FirstBlock!.ContentStart;
            if (start.HasValidLayout && start.GetCharacterRect(LogicalDirection.Forward).Top <= y)
                first = m + 1;
            else end = m;
        }
        return Candidates();
        IEnumerable<Inline> Candidates()
        {
            for (int i = Math.Max(0, first - 2); i < Math.Min(rows.Count, first + 1); i++)
                foreach (var cell in rows[i].Cells)
                    foreach (var inline in ((Paragraph)cell.Blocks.FirstBlock!).Inlines)
                        if (inline is Run or InlineUIContainer) yield return inline;
        }
    }

    internal double Measure()
    {
        var em = _table.FontSize;
        _metrics.Reset();
        foreach (var row in _table.RowGroups[0].Rows)
        {
            int column = 0;
            foreach (var slot in row.Cells)
            {
                slot.Padding = new(Padding, .6 * em, Padding, .6 * em);
                var paragraph = (Paragraph)slot.Blocks.FirstBlock!;
                var mark = (ReadingMark)slot.Tag;
                int first = mark.Offset;
                double width = 0, image = 0;
                foreach (var item in paragraph.Inlines)
                {
                    if (item is LineBreak { Tag: ReadingMark br })
                    {
                        Finish(br.Offset);
                        first = br.Offset + br.Length;
                    }
                    else if (item is Run run)
                    {
                        var face = new Typeface(run.FontFamily, run.FontStyle, run.FontWeight, run.FontStretch);
                        width += new FormattedText(run.Text, CultureInfo.CurrentUICulture,
                            FlowDirection.LeftToRight, face, run.FontSize, Brushes.Black, 1).WidthIncludingTrailingWhitespace;
                    }
                    else if (item is InlineUIContainer { Child: FrameworkElement picture })
                    {
                        // Live slots already fit their raster inside the cell.
                        // Loading and failure messages need their full height.
                        if (picture is System.Windows.Controls.Image)
                        {
                            picture.MaxWidth = 9 * em;
                            picture.MaxHeight = 1.65 * em;
                        }
                        picture.Measure(new Size(picture.MaxWidth, picture.MaxHeight));
                        image = Math.Max(image, picture.DesiredSize.Width);
                        width += picture.DesiredSize.Width;
                    }
                }
                Finish(mark.Offset + mark.Length);
                ++column;
                void Finish(int end)
                {
                    _metrics.Add(column, width, em, _text.AsSpan(first, end - first), image);
                    image = width = 0;
                }
            }
        }
        _width = 0;
        // The combined minimum of hundreds of identifiers can exceed
        // WPF's safe page budget at the largest type size. Let them wrap.
        _metrics.LimitMinimum(100000 - Insets);
        _minimum = Math.Ceiling(_metrics.Minimum + Insets);
        Arrange(_minimum);
        return _minimum;
    }

    internal void Arrange(double available)
    {
        var width = Math.Max(available, _minimum);
        if (!double.IsFinite(width) || Math.Abs(_width - width) < .1) return;
        _width = width;
        _metrics.Fit(width - Insets, _widths);
        for (int i = 0; i < _widths.Length; ++i)
            _table.Columns[i].Width = new GridLength(_widths[i] + 2 * Padding);
    }
}
