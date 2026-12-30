using System.IO;

namespace Glancy.Reading;

internal static class HtmlInlines
{
    private static bool Tag(InlineSpan span) => (span.Style & InlineStyle.Markup) != 0;

    internal static ReadingBlock Expand(string source, ReadingBlock block, bool strict = false)
    {
        if (!block.Inlines.Any(Tag)) return block;
        if (block.Rows == null)
            return block with { Inlines = Expand(source, block.Inlines, false, strict) };

        var table = new TableContent(block.Source);
        foreach (var row in block.Rows)
        {
            table.Row(row.Header);
            foreach (var cell in row.Cells)
            {
                var spans = Copy(cell);
                table.Cell(Expand(source, spans, true, strict), cell.Alignment, cell.Background);
            }
        }
        return table.Build();

        InlineSpan[] Copy(TableCellContent cell)
        {
            var copy = new InlineSpan[cell.SpanCount];
            for (int i = 0; i < copy.Length; ++i) copy[i] = block.Inlines[cell.FirstSpan + i];
            return copy;
        }
    }

    // Pair only tokens emitted by the Markdown parser. Literal '<' from
    // an escape, entity or code span cannot introduce a tag. A chain of
    // adjacent tags is validated as a unit before any resources escape.
    private static List<InlineSpan> Expand(string source, IReadOnlyList<InlineSpan> spans, bool cell, bool strict)
    {
        Dictionary<string, Stack<int>> opened = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, int> pairs = [];
        bool inCode = false;
        for (int i = 0; i < spans.Count; ++i)
        {
            if (!Tag(spans[i])) continue;
            var token = spans[i].Text;
            bool closing = token.StartsWith("</", StringComparison.Ordinal);
            int start = closing ? 2 : 1;
            int end = start;
            while (end < token.Length && (char.IsAsciiLetterOrDigit(token[end]) || token[end] == '-')) ++end;
            if (end == start || end - start > 64) continue;
            var name = token[start..end].ToLowerInvariant();
            if (inCode && (!closing || name != "code")) continue;
            if (closing)
            {
                if (opened.TryGetValue(name, out var stack) && stack.TryPop(out var first))
                    pairs[first] = i;
                if (name == "code") inCode = false;
            }
            else if (!HtmlBoundaries.Void(name))
            {
                if (!opened.TryGetValue(name, out var stack)) opened[name] = stack = new();
                stack.Push(i);
                if (name == "code") inCode = true;
            }
        }
        foreach (var pending in opened.Values)
            foreach (int first in pending) pairs[first] = spans.Count - 1;

        List<InlineSpan> result = [];
        for (int i = 0; i < spans.Count; ++i)
        {
            if (!Tag(spans[i]))
            {
                result.Add(spans[i]);
                continue;
            }
            int last = i;
            for (int j = i; j < spans.Count; ++j)
            {
                if (Tag(spans[j]))
                {
                    if (j > last)
                    {
                        int from = spans[last].Source.End + 1, to = spans[j].Source.Start;
                        if (to < from || !source.AsSpan(from, to - from).IsWhiteSpace()) break;
                    }
                    last = Math.Max(last, pairs.GetValueOrDefault(j, j));
                }
                else if (j > last && (!string.IsNullOrWhiteSpace(spans[j].Text) || spans[j].ImageUrl != null)) break;
            }
            var range = new SourceRange(spans[i].Source.Start, spans[last].Source.End);
            if (range.Start < 0 || range.End >= source.Length || range.Length <= 0)
                throw new InvalidDataException();
            try
            {
                HtmlFragment.CheckSize(source.AsSpan(range.Start, range.Length));
                var parser = new HtmlFragment(range, inline: true, cell);
                for (int j = i; j <= last; ++j)
                {
                    var span = spans[j];
                    if (!Tag(span)) parser.Append(HtmlNode.FromInline(span));
                    else if (span.Text.StartsWith("<code", StringComparison.OrdinalIgnoreCase) &&
                        span.Text.Length > 5 && (span.Text[5] == '>' || char.IsWhiteSpace(span.Text[5])))
                    {
                        if (!pairs.TryGetValue(j, out int end) || end <= j ||
                            !spans[end].Text.Equals("</code>", StringComparison.OrdinalIgnoreCase) ||
                            spans[end].Source.Start <= span.Source.End) throw new InvalidDataException();
                        parser.Read(span.Text, span, source[(span.Source.End + 1)..spans[end].Source.Start]);
                        j = end;
                    }
                    else parser.Read(span.Text, span);
                }
                result.AddRange(new HtmlFlow().Flatten(parser.Finish(), range));
            }
            catch (InvalidDataException) when (!strict)
            {
                result.Add(new(source.Substring(range.Start, range.Length), InlineStyle.None, range, Html: new(range)));
            }
            i = last;
        }
        return result;
    }
}
