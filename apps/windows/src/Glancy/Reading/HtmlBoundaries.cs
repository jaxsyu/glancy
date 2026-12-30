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
        string? opaqueEnd = null;
        int opaqueStart = 0;
        for (int i = 0; i < blocks.Count; ++i)
        {
            var block = blocks[i];
            if (opaqueEnd != null && block.Kind != ReadingBlockKind.Html)
            {
                // A blank line can make the Markdown parser emit the end of
                // a comment as an ordinary paragraph. Interpret the source
                // until it ends, then only accept actual inline HTML tokens.
                var rest = source.AsSpan(block.Source.Start, block.Source.Length);
                int cursor = AfterOpaque(rest, opaqueEnd);
                if (cursor < 0) continue;
                pairs[opaqueStart] = Math.Max(i, pairs.GetValueOrDefault(opaqueStart));
                opaqueEnd = null;
                foreach (var span in block.Inlines)
                    if (span.Source.Start >= block.Source.Start + cursor && (span.Style & InlineStyle.Markup) != 0)
                        CountTags(span.Text, i);
                continue;
            }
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
        if (opaqueEnd != null) pairs[opaqueStart] = blocks.Count - 1;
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

        static int AfterOpaque(ReadOnlySpan<char> text, string end)
        {
            int start = 0;
            bool tag = end[0] == '<';
            var prefix = tag ? end.AsSpan(0, end.Length - 1) : end.AsSpan();
            while (start < text.Length)
            {
                var i = text[start..].IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                start += i + prefix.Length;
                if (!tag) return start;
                while (start < text.Length && char.IsWhiteSpace(text[start])) start++;
                if (start < text.Length && text[start] == '>') return start + 1;
            }
            return -1;
        }

        void CountTags(string raw, int index)
        {
            for (int cursor = 0; cursor < raw.Length;)
            {
                if (opaqueEnd != null)
                {
                    int consumed = AfterOpaque(raw.AsSpan(cursor), opaqueEnd);
                    if (consumed < 0) return;
                    cursor += consumed;
                    pairs[opaqueStart] = Math.Max(index, pairs.GetValueOrDefault(opaqueStart));
                    opaqueEnd = null;
                    continue;
                }
                var start = raw.IndexOf('<', cursor);
                if (start < 0) break;
                // A delimiter quoted in a comment or a raw text element
                // cannot close the surrounding resource boundary.
                var rest = raw.AsSpan(start);
                opaqueEnd = rest.StartsWith("<!--") ? "-->" :
                    rest.StartsWith("<![CDATA[") ? "]]>" :
                    rest.StartsWith("<?") ? "?>" : null;
                cursor = start + 1;
                if (opaqueEnd != null)
                {
                    opaqueStart = index;
                    cursor += opaqueEnd == "-->" ? 3 : opaqueEnd == "]]>" ? 8 : 1;
                    continue;
                }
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
                if (!close && name is ("style" or "script" or "textarea" or "title" or "xmp" or "iframe"))
                {
                    opaqueStart = index;
                    opaqueEnd = $"</{name}>";
                    continue;
                }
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
