using System.Windows.Documents;
using Glancy.Reading;

namespace Glancy.View;

internal static class SelectionCopy
{
    public static string FromSelection(ReadingDocument document, TextSelection selection)
    {
        if (selection.IsEmpty)
        {
            return string.Empty;
        }

        if (!TryMap(selection.Start, out var start) || !TryMap(selection.End, out var end))
        {
            return Normalize(selection.Text);
        }

        var text = ReadingPlain.Slice(document, start.BlockIndex, start.Offset, end.BlockIndex, end.Offset);
        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    public static bool TryMap(TextPointer pointer, out ReadingMark mark)
    {
        mark = null!;
        var current = pointer.Parent as TextElement ?? pointer.Paragraph as TextElement;
        while (current is not null)
        {
            if (current.Tag is ReadingMark tagged)
            {
                var extra = 0;
                if (current is Run run)
                {
                    extra = Math.Clamp(run.ContentStart.GetOffsetToPosition(pointer), 0, run.Text.Length);
                }

                mark = tagged with { Offset = tagged.Offset + extra, Length = Math.Max(0, tagged.Length - extra) };
                return true;
            }

            current = current.Parent as TextElement;
        }

        return false;
    }

    public static TextPointer? PointerAt(TextElement root, int offset)
    {
        foreach (var run in EnumerateRuns(root))
        {
            if (run.Tag is not ReadingMark mark)
            {
                continue;
            }

            if (offset < mark.Offset)
            {
                return run.ContentStart;
            }

            if (offset <= mark.Offset + mark.Length)
            {
                return run.ContentStart.GetPositionAtOffset(offset - mark.Offset, LogicalDirection.Forward)
                    ?? run.ContentStart;
            }
        }

        if (root is Paragraph paragraph)
        {
            return paragraph.ContentEnd;
        }

        return root.ContentStart;
    }

    private static IEnumerable<Run> EnumerateRuns(TextElement root)
    {
        if (root is Run run)
        {
            yield return run;
            yield break;
        }

        if (root is Paragraph paragraph)
        {
            foreach (var inline in paragraph.Inlines)
            {
                if (inline is Run child)
                {
                    yield return child;
                }
            }
        }
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n');
}
