using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Documents;

namespace Glancy.View;

// A paragraph keeps its inline sequence across wrap and overflow changes.
// The weak key also covers moves between the main and local TextContainers.
internal sealed class InlineMap
{
    private static readonly ConditionalWeakTable<Block, InlineMap> Index = new();
    private readonly List<(Inline Inline, ReadingMark Mark)> _items = [];

    private readonly List<int>? _rowStarts;

    private InlineMap(Block paragraph)
    {
        if (paragraph is Table) _rowStarts = [];
        TableRow? last = null;
        foreach (var inline in TableLayout.Content(paragraph))
        {
            if (inline is Run or InlineUIContainer && inline.Tag is ReadingMark { Length: > 0 } mark &&
                (inline is Run || mark.IsAttachment))
            {
                if (_rowStarts != null && inline.Parent is Paragraph { Parent: TableCell { Parent: TableRow row } }
                    && row != last)
                {
                    _rowStarts.Add(_items.Count);
                    last = row;
                }
                _items.Add((inline, mark));
            }
        }
    }

    internal static InlineMap Of(Block paragraph) => Index.GetValue(paragraph, static p => new(p));
    internal static void Invalidate(Paragraph paragraph) => Index.Remove(paragraph);
    internal int Count => _items.Count;
    internal (Inline Inline, ReadingMark Mark) this[int index] => _items[index];

    internal Inline? At(int offset)
    {
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            var mark = _items[mid].Mark;
            if (mark.Offset + mark.Length <= offset)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo < Count && _items[lo].Mark.Offset <= offset ? _items[lo].Inline : null;
    }

    // Row starts point at the first *readable* inline, which may be in
    // a later cell. The first physical cell is not necessarily indexed.
    private int RowAfter(List<int> rows, double y)
    {
        int lo = 0, hi = rows.Count;
        while (lo < hi)
        {
            int middle = (lo + hi) / 2;
            var edge = _items[rows[middle]].Inline.ContentStart;
            if (edge.HasValidLayout && edge.GetCharacterRect(LogicalDirection.Forward).Top <= y)
                lo = middle + 1;
            else hi = middle;
        }
        return lo;
    }

    // Include the adjacent row on each side. In a tall row the first
    // indexed baseline may sit below text in another column.
    internal int VisibleLimit(double bottom)
    {
        if (_rowStarts is not { Count: > 0 } rows) return Count;
        int limit = RowAfter(rows, bottom) + 1;
        return limit < rows.Count ? rows[limit] : Count;
    }

    internal int FirstVisible(double top)
    {
        if (_rowStarts is { Count: > 0 } rows)
            return rows[Math.Max(0, RowAfter(rows, top) - 1)];
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            var end = _items[mid].Inline.ContentEnd;
            var rect = end.HasValidLayout ? end.GetCharacterRect(LogicalDirection.Backward) : Rect.Empty;
            if (!rect.IsEmpty && rect.Bottom < top)
                lo = mid + 1;
            else
                hi = mid;
        }
        return Math.Max(0, lo - 1);
    }
}
