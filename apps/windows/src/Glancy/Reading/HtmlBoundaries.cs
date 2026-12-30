namespace Glancy.Reading;

// CommonMark ends some HTML blocks on a blank line. Join the whole pair
// before publishing any of its Markdown links, images or nested headings.
internal static class HtmlBoundaries
{
    internal static bool Void(string name) => name is "br" or "hr" or "img" or "wbr" or "source"
        or "track" or "input" or "area" or "base" or "col" or "embed" or "link" or "meta" or "param";

    internal static IReadOnlyList<ReadingBlock> Group(string source, List<ReadingBlock> blocks, bool incompleteTail = false)
    {
        if (source.IndexOf('<') < 0) return blocks;
        Dictionary<string, Stack<int>> opened = new(StringComparer.Ordinal);
        Dictionary<int, int> pairs = [];
        bool hasHtml = false;
        string? opaqueEnd = null;
        int opaqueStart = 0, nested = 0;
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
        int limit = blocks.Count;
        if (incompleteTail)
        {
            if (opaqueEnd != null) limit = opaqueStart;
            if (incomplete.Count != 0) limit = Math.Min(limit, incomplete.Min());
        }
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
            if (last >= limit) break;
            HtmlContent.Append(source, blocks, i, last, result);
            i = last;
        }
        return result;

        int AfterOpaque(ReadOnlySpan<char> text, string end)
        {
            if (end[0] != '<')
            {
                int at = text.IndexOf(end, StringComparison.Ordinal);
                return at < 0 ? -1 : at + end.Length;
            }
            // A matching start inside literal code extends the boundary.
            // Do not release a later paragraph on the inner closing tag.
            var name = end.AsSpan(2, end.Length - 3);
            bool literal = end is "</pre>" or "</code>";
            int cursor = 0;
            while (cursor < text.Length)
            {
                int next = text[cursor..].IndexOf('<');
                if (next < 0) break;
                cursor += next + 1;
                bool close = cursor < text.Length && text[cursor] == '/';
                if (close) cursor++;
                if ((!literal && !close) || !text[cursor..].StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    continue;
                cursor += name.Length;
                if (cursor >= text.Length || text[cursor] != '>' && !char.IsWhiteSpace(text[cursor])) continue;
                if (!close) { ++nested; continue; }
                while (cursor < text.Length && char.IsWhiteSpace(text[cursor])) cursor++;
                if (cursor >= text.Length || text[cursor] != '>') continue;
                if (nested == 0) return cursor + 1;
                --nested;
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
                if (n == cursor || !char.IsAsciiLetter(raw[n])) continue;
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
                if (!close && name is ("style" or "script" or "textarea" or "title" or "xmp" or "iframe" or "code" or "pre"))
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
