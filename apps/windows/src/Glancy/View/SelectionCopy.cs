using System.Windows.Documents;
using Glancy.Reading;

namespace Glancy.View;

internal static class SelectionCopy
{
    public static string FromSelection(ReadingDocument document, TextRange selection)
    {
        // TextRange orders the endpoints even for a reverse drag. They must
        // belong to this one selection, never to two nested document viewers.
        if (selection.IsEmpty
            || !TryMap(selection.Start, out var start)
            || !TryMap(selection.End, out var end, isEnd: true))
        {
            return string.Empty;
        }

        return ReadingPlain.Slice(document, start.BlockIndex, start.Offset, end.BlockIndex, end.Offset)
            .Replace("\r\n", "\n").Replace('\r', '\n');
    }

    public static bool TryMap(TextPointer pointer, out ReadingMark mark, bool isEnd = false)
    {
        mark = null!;
        if (pointer.Parent is Run { Tag: ReadingMark runMark } run)
        {
            var delta = run.ContentStart.GetOffsetToPosition(pointer);
            if (delta < 0 || delta > runMark.Length)
            {
                return false;
            }
            mark = runMark with { Offset = runMark.Offset + delta, Length = runMark.Length - delta };
            return true;
        }

        // Containers have one embedded symbol. Its two boundaries represent
        // zero and the full readable length, including multi-character alt.
        if (pointer.Parent is TextElement { Tag: ReadingMark tag } element)
        {
            if (pointer.CompareTo(element.ContentStart) == 0)
            {
                mark = tag;
                return true;
            }
            if (pointer.CompareTo(element.ContentEnd) == 0)
            {
                mark = After(tag);
                return true;
            }
        }

        // A pointer may sit between two siblings instead of inside a Run.
        // At a document gap, use the element on the selected side.
        var before = pointer.GetAdjacentElement(LogicalDirection.Backward) as TextElement;
        var after = pointer.GetAdjacentElement(LogicalDirection.Forward) as TextElement;
        if (isEnd && before?.Tag is ReadingMark previous)
        {
            mark = After(previous);
            return true;
        }
        if (after?.Tag is ReadingMark next)
        {
            mark = next;
            return true;
        }
        if (before?.Tag is ReadingMark last)
        {
            mark = After(last);
            return true;
        }
        return false;
    }

    private static ReadingMark After(ReadingMark mark) =>
        mark with { Offset = mark.Offset + mark.Length, Length = 0 };

    // Character lookups are strict. A position in an attachment, a line
    // separator or beyond a run is not a character in a neighbouring run.
    public static TextPointer? PointerAt(TextElement root, int offset)
    {
        if (root is not Paragraph paragraph || offset < 0)
        {
            return null;
        }

        foreach (var inline in paragraph.Inlines)
        {
            if (inline is Run { Tag: ReadingMark mark } run
                && offset >= mark.Offset && offset < mark.Offset + mark.Length)
            {
                return run.ContentStart.GetPositionAtOffset(offset - mark.Offset, LogicalDirection.Forward);
            }
        }
        return null;
    }
}
