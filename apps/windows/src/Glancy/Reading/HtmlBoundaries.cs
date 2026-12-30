namespace Glancy.Reading;

// CommonMark ends some HTML blocks on a blank line. Join the whole pair
// before publishing any of its Markdown links, images or nested headings.
internal static class HtmlBoundaries
{
    internal static bool Void(string name) => name is "br" or "hr" or "img" or "wbr" or "source"
        or "track" or "input" or "area" or "base" or "col" or "embed" or "link" or "meta" or "param";

    internal static IReadOnlyList<ReadingBlock> Group(string source, List<ReadingBlock> blocks)
    {
        if (source.IndexOf('<') < 0) return blocks;
        Dictionary<string, Stack<int>> opened = new(StringComparer.Ordinal);
        Dictionary<int, int> pairs = [];
        bool hasHtml = false;
        for (int i = 0; i < blocks.Count; ++i)
        {
            var block = blocks[i];
            if (block.Kind == ReadingBlockKind.Html)
            {
                hasHtml = true;
                CountTags(block.Literal!, i);
            }
            else
            {
                foreach (var span in block.Inlines)
                    if ((span.Style & InlineStyle.Markup) != 0)
                    {
                        hasHtml = true;
                        CountTags(span.Text, i);
                    }
            }
        }
        if (!hasHtml) return blocks;
        // A damaged container cannot turn its remaining Markdown into
        // actionable controls. Resume at a new independent section.
        var incomplete = opened.Values.SelectMany(s => s).ToHashSet();
        int next = blocks.Count;
        for (int i = blocks.Count - 1; i >= 0; --i)
        {
            if (blocks[i].Kind == ReadingBlockKind.Heading) next = i;
            if (incomplete.Contains(i))
                pairs[i] = Math.Max(pairs.GetValueOrDefault(i, i), next - 1);
        }
        List<ReadingBlock> result = new(blocks.Count);
        for (int i = 0; i < blocks.Count; ++i)
        {
            int last = pairs.GetValueOrDefault(i, i);
            for (int j = i + 1; j <= last; j++)
                last = Math.Max(last, pairs.GetValueOrDefault(j, j));
            if (last == i)
            {
                result.Add(blocks[i]);
                continue;
            }
            var range = new SourceRange(blocks[i].Source.Start, blocks[last].Source.End);
            var raw = source.Substring(range.Start, range.Length);
            result.Add(new(ReadingBlockKind.Html, [], range,
                Literal: raw.Replace("\r\n", "\n").Replace('\r', '\n')));
            i = last;
        }
        return result;

        void CountTags(string raw, int index)
        {
            for (int cursor = 0; cursor < raw.Length;)
            {
                var start = raw.IndexOf('<', cursor);
                if (start < 0) break;
                cursor = start + 1;
                bool close = cursor < raw.Length && raw[cursor] == '/';
                if (close) cursor++;
                int n = cursor;
                while (cursor < raw.Length && (char.IsAsciiLetterOrDigit(raw[cursor]) || raw[cursor] == '-')) cursor++;
                if (n == cursor || cursor - n > 64 || !char.IsAsciiLetter(raw[n])) continue;
                var name = raw[n..cursor].ToLowerInvariant();
                // Delimiters inside quoted attributes cannot close a wrapper.
                char quote = '\0';
                while (cursor < raw.Length)
                {
                    var c = raw[cursor++];
                    if (quote != '\0')
                    {
                        if (quote == c) quote = '\0';
                    }
                    else if (c is '\'' or '"') quote = c;
                    else if (c == '>') break;
                }
                if (Void(name)) continue;
                if (close)
                {
                    if (opened.TryGetValue(name, out var group) && group.TryPop(out var first))
                        pairs[first] = Math.Max(index, pairs.GetValueOrDefault(first));
                }
                else if (cursor < 2 || raw[cursor - 2] != '/')
                {
                    if (!opened.TryGetValue(name, out var group)) opened[name] = group = new();
                    group.Push(index);
                }
            }
        }
    }
}
