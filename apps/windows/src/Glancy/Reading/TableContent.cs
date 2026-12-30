using System.Text;

namespace Glancy.Reading;

// A cell's logical start is independent of line breaks inside it. Markdown,
// HTML and the native table all use the same tab and row boundaries.
internal sealed class TableContent(SourceRange range)
{
    private readonly StringBuilder _text = new();
    private readonly List<InlineSpan> _spans = [];
    private readonly List<TableRowContent> _rows = [];
    private List<TableCellContent> _cells = [];

    internal void Row(bool header, SourceRange? separator = null)
    {
        if (_rows.Count != 0) Append(new("\n", InlineStyle.None, separator ?? range));
        _cells = [];
        _rows.Add(new(header, _cells));
    }

    internal void Cell(IEnumerable<InlineSpan> content, CellAlignment alignment, int? background = null, SourceRange? separator = null)
    {
        if (_cells.Count != 0) Append(new("\t", InlineStyle.None, separator ?? range));
        int start = _text.Length, first = _spans.Count;
        foreach (var item in content)
            Append(_rows[^1].Header ? item with { Style = item.Style | InlineStyle.Strong } : item);
        _cells.Add(new(start, _text.Length - start, first, _spans.Count - first, alignment, background));
    }

    private void Append(InlineSpan span)
    {
        _text.Append(span.Text);
        _spans.Add(span);
    }

    internal ReadingBlock Build() => new(ReadingBlockKind.Table, _spans, range, Literal: _text.ToString(), Rows: _rows);
}
