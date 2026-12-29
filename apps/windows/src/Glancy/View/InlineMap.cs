using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Documents;

namespace Glancy.View;

// A paragraph keeps its inline sequence across wrap and overflow changes.
// The weak key also covers moves between the main and local TextContainers.
internal sealed class InlineMap
{
    private static readonly ConditionalWeakTable<Paragraph, InlineMap> Index = new();
    private readonly List<(Inline Inline, ReadingMark Mark)> _items = [];

    private InlineMap(Paragraph paragraph)
    {
        foreach (var inline in paragraph.Inlines)
        {
            if (inline is Run or InlineUIContainer && inline.Tag is ReadingMark { Length: > 0 } mark &&
                (inline is Run || mark.IsImage))
                _items.Add((inline, mark));
        }
    }

    internal static InlineMap Of(Paragraph paragraph) => Index.GetValue(paragraph, static p => new(p));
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

    internal int FirstVisible(double top)
    {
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
