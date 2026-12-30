using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;

namespace Glancy.View;

// The surrounding FlowDocument sees exactly one marked block. Its source
// view uses the same native runs, scroll host and logical range as code.
internal class SourcePanel : DockPanel
{
    internal ReadingBlock Block { get; }
    internal int Index { get; }
    internal ScrollViewer? Source { get; private set; }
    private double _column = ReadingTheme.MaxColumnWidth;
    private double _size = ReadingTheme.BodyFontSize;
    private double _required;

    internal SourcePanel(ReadingBlock block, int index)
    {
        Block = block;
        Index = index;
        Tag = new ReadingMark(index, 0, ReadingPlain.BlockText(block).Length, block.Kind, false);
        ClipToBounds = true;
    }

    internal static ScrollViewer? Horizontal(Block root) => (root as BlockUIContainer)?.Child switch
    {
        ScrollViewer host => host,
        SourcePanel panel => panel.ScrollSurface,
        _ => null
    };

    internal virtual ScrollViewer? ScrollSurface => Source;

    internal virtual void Fit(double column, double em)
    {
        if (column > 0 && double.IsFinite(column) && column != Width)
            Width = _column = column;
        if (_size != em)
        {
            _size = em;
            _required = 0;
        }
        if (Source?.Content is not FlowDocumentScrollViewer viewer ||
            viewer.Document?.Blocks.FirstBlock is not Paragraph code) return;
        if (_required == 0) _required = MeasureSource(code);
        var width = Math.Max(_column, _required);
        if (width != viewer.Width)
            viewer.Width = viewer.Document.PageWidth = viewer.Document.ColumnWidth = width;
    }

    private double MeasureSource(Paragraph code)
    {
        code.FontSize = _size * .88;
        code.LineHeight = code.FontSize * 1.64;
        return ReadingDocumentView.RequiredWidth(code, Block.Literal ?? "");
    }

    internal void UseSource(bool show)
    {
        if (show == (Source != null)) return;
        if (!show)
        {
            Children.Remove(Source!);
            Source = null;
            return;
        }
        var paragraph = ReadingDocumentView.Code(Block, Index, embedded: true);
        _required = MeasureSource(paragraph);
        Source = ReadingDocumentView.OverflowViewer(paragraph, Math.Max(_required, _column));
        Children.Add(Source);
    }
}
