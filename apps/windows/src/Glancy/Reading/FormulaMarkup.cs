using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Glancy.Reading;

// Keep a single, unmodified literal for search and ordinary copy. Only
// the typesetter and the explicit Copy source command remove delimiters.
internal static class FormulaMarkup
{
    internal static string? Source(ReadingBlock block) => block switch
    {
        { Kind: ReadingBlockKind.Formula, Literal: { Length: > 4 } raw } => raw[2..^2],
        { Kind: ReadingBlockKind.FencedCode, Language: { } label } when
            label.Equals("math", StringComparison.OrdinalIgnoreCase) => block.Literal,
        _ => null
    };

    internal static string? Source(InlineSpan span)
    {
        if ((span.Style & InlineStyle.Formula) == 0 || span.Link != null) return null;
        int count = span.Text.StartsWith('$') ? 1 : 2;
        return span.Text.Length > count * 2 ? span.Text[count..^count] : null;
    }

    // A Markdown list or blank line in cases/aligned can split the
    // expression. Delimiters must belong to top-level paragraphs.
    internal static ReadingBlock? Display(string text, MarkdownDocument document, ref int index)
    {
        var first = document[index].Span;
        if (first.IsEmpty || first.Length < 2 || text[first.Start] is not ('$' or '\\')) return null;
        var raw = text.AsSpan(first.Start, first.Length).TrimEnd();
        bool dollars = raw.StartsWith("$$");
        if (dollars ? raw.StartsWith("$$$") : !raw.StartsWith(@"\[")) return null;
        var close = dollars ? "$$" : @"\]";
        int last = index;
        if (!Complete(raw, close))
        {
            int newline = raw.IndexOfAny('\r', '\n');
            if ((newline < 0 ? raw : raw[..newline]).TrimEnd().Length != 2) return null;
            for (++last; last < document.Count; ++last)
            {
                var span = document[last].Span;
                if (span.End - first.Start > 16384) return null;
                if (document[last] is not ParagraphBlock || span.IsEmpty) continue;
                var part = text.AsSpan(span.Start, span.Length).TrimEnd();
                if (part.StartsWith("$$") && Complete(part, "$$") ||
                    part.StartsWith(@"\[") && Complete(part, @"\]")) return null;
                var tail = part[(part.LastIndexOfAny('\r', '\n') + 1)..].TrimStart();
                if (!tail.SequenceEqual(close)) continue;
                raw = text.AsSpan(first.Start, span.End - first.Start + 1).TrimEnd();
                break;
            }
            if (last == document.Count || !Complete(raw, close)) return null;
        }
        if (raw[2..^2].Trim().IsEmpty) return null;
        // Preserve real tag boundaries for HtmlBoundaries.Group, even
        // across blank lines, list items and quotes inside the range.
        if (raw.Contains('<'))
            for (int k = index; k <= last; ++k)
                if (HasHtml(document[k])) return null;
        index = last;
        return new(ReadingBlockKind.Formula, [], new(first.Start, first.Start + raw.Length - 1),
            Literal: raw.ToString().Replace("\r\n", "\n").Replace('\r', '\n'));

        static bool HasHtml(Block block) => block switch
        {
            HtmlBlock => true,
            LeafBlock { Inline: { } nodes } => nodes.FindDescendants<HtmlInline>().Any(),
            ContainerBlock container => container.Any(HasHtml),
            _ => false
        };

        static bool Complete(ReadOnlySpan<char> value, string end) =>
            value.Length > 4 && value.EndsWith(end) && !value.EndsWith("$$$") &&
            !value[2..^2].Contains(end, StringComparison.Ordinal);
    }
}

internal sealed class FormulaInline(string text, bool typeset) : LeafInline
{
    internal string Text { get; } = text;
    internal bool Typeset { get; } = typeset;
}

// Match before Markdown escape/emphasis handling. The normal parsers
// consume code, link destinations and tag attributes as complete tokens.
internal sealed class FormulaParser : InlineParser
{
    internal FormulaParser() => OpeningCharacters = ['$', '\\'];

    public override bool Match(InlineProcessor processor, ref StringSlice slice)
    {
        bool dollar = slice.CurrentChar == '$';
        int start = slice.Start;
        var text = slice.Text;
        char prior = start > 0 ? text[start - 1] : '\0';
        int body = start + (dollar ? 1 : 2);
        if (body > slice.End || (dollar ? char.IsWhiteSpace(text[body]) || text[body] == '$' :
            slice.PeekChar() != '(')) return false;
        if (dollar && prior == '$' && processor.Inline is not FormulaInline) return false;
        if (prior == '/' || !dollar && prior == ':' && start >= 2 && char.IsAsciiLetter(text[start - 2])) return false;
        if (!dollar && start > 0)
        {
            for (int j = start - 1; j >= Math.Max(start - 260, 0); --j)
            {
                if (text[j] is '\\' or '/') return false;
                if (!char.IsLetterOrDigit(text[j]) && text[j] is not ('.' or '-' or '_')) break;
            }
        }

        int limit = start + Math.Min(16384, slice.End - start);
        for (int i = body; i <= limit; ++i)
        {
            char c = text[i], next = i == slice.End ? '\0' : text[i + 1];
            if (c is '\r' or '\n' or '`' || c == ']' && next == '(') return false;
            if (c == '<' && (next is '/' or '!' or '?' || char.IsAsciiLetter(next)))
            {
                var tag = slice;
                tag.Start = i;
                if (HtmlHelper.TryParseHtmlTag(ref tag, out _)) return false;
            }
            if (c == '\\' && next is '\\' or '$') { ++i; continue; }
            if (!dollar && c == '\\' && next == '(') return false;
            if (dollar ? c != '$' : c != '\\' || next != ')') continue;
            if (i == body || dollar && (char.IsWhiteSpace(text[i - 1]) || char.IsDigit(next) ||
                next == '/' || next == '$' && i + 2 <= slice.End && text[i + 2] == '$')) return false;
            int end = dollar ? i : i + 1;
            if (text.AsSpan(body, i - body).Trim().IsEmpty) return false;
            var span = processor.GetSourcePositionFromLocalSpan(new SourceSpan(start, end));
            processor.Inline = new FormulaInline(text[start..(end + 1)], processor.Block is ParagraphBlock)
            {
                Span = span
            };
            slice.Start = end + 1;
            return true;
        }
        return false;
    }
}
