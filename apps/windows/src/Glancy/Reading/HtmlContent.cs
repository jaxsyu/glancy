using System.Globalization;
using System.IO;

namespace Glancy.Reading;

// A document fragment is atomic. Keep the source range for inspection
// and emit the same reading blocks as a Markdown paragraph, list or table.
internal sealed class HtmlContent(SourceRange range, int offset)
{
    private readonly List<ReadingBlock> _result = [];

    internal static SourceRange? Original(ReadingBlock block, int offset)
    {
        if (block.Html is { } html) return html.Original;
        if (offset < 0) return null;
        foreach (var span in block.Inlines)
        {
            if (offset < span.Text.Length) return span.Html?.Original;
            offset -= span.Text.Length;
        }
        return null;
    }

    internal static void Append(string source, List<ReadingBlock> blocks, int first, int last, List<ReadingBlock> result)
    {
        var range = new SourceRange(blocks[first].Source.Start, blocks[last].Source.End);
        try
        {
            if (first == last && blocks[first].Kind != ReadingBlockKind.Html)
            {
                result.Add(HtmlInlines.Expand(source, blocks[first]));
                return;
            }
            HtmlFragment.CheckSize(source.AsSpan(range.Start, range.Length));
            if (blocks[first].Kind != ReadingBlockKind.Html || blocks[last].Kind != ReadingBlockKind.Html)
                throw new InvalidDataException();
            var parser = new HtmlFragment(range);
            for (int i = first; i <= last; ++i)
            {
                var block = blocks[i];
                if (block.Kind == ReadingBlockKind.Html) parser.Read(block.Literal!);
                else parser.Append(HtmlNode.FromMarkdown(HtmlInlines.Expand(source, block, strict: true)));
            }
            var content = new HtmlContent(range, result.Count);
            content.Children(parser.Finish(), default);
            if (content._result.Count == 0) throw new InvalidDataException();
            result.AddRange(content._result);
        }
        catch (InvalidDataException)
        {
            var raw = source.Substring(range.Start, range.Length).Replace("\r\n", "\n").Replace('\r', '\n');
            result.Add(new(ReadingBlockKind.Html, [], range, Literal: raw, Html: new(range)));
        }
    }

    private readonly record struct Context(HtmlFlow Flow, Disclosure? Owner, int Level, int Quote, bool Local,
        int QuoteStart = 0);

    private void Children(IEnumerable<HtmlNode> children, Context context)
    {
        List<HtmlNode>? pending = null;
        foreach (var node in children)
        {
            if (!node.Block)
            {
                if (pending != null || !node.Blank) (pending ??= []).Add(node);
                continue;
            }
            Flush();
            Block(node, context);
        }
        Flush();

        void Flush()
        {
            if (pending != null) Paragraph(pending, context);
            pending = null;
        }
    }

    private void Paragraph(IEnumerable<HtmlNode> nodes, Context context, int heading = 0, Disclosure? summary = null)
    {
        var text = context.Flow.Flatten(nodes, range);
        if (text.Count == 0) return;
        var kind = heading > 0 ? ReadingBlockKind.Heading :
            context.Quote > 0 ? ReadingBlockKind.Quote : ReadingBlockKind.Paragraph;
        bool continuation = kind == ReadingBlockKind.Quote && _result.Count > context.QuoteStart &&
            _result[^1] is { Kind: ReadingBlockKind.Quote, Html.Summary: null } previous &&
            previous.QuoteDepth == context.Quote && previous.Html.Owner == context.Owner && summary == null;
        Add(new(kind, text, range, HeadingLevel: heading, QuoteDepth: context.Quote, Continuation: continuation),
            context, summary);
    }

    private void Add(ReadingBlock block, Context context, Disclosure? summary = null) =>
        _result.Add(block with { Html = new(range, context.Local, context.Flow.Align, context.Owner, summary) });

    private void Block(HtmlNode node, Context outer)
    {
        var context = outer with { Flow = outer.Flow.Enter(node) };
        int start = _result.Count;
        switch (node.Name)
        {
            case "#markdown":
                var original = node.Markdown!;
                if (context.Flow != default)
                    original = original with { Inlines = original.Inlines.Select(s => context.Flow.Format(s, range)).ToArray() };
                Add(original, context);
                break;
            case "hr": Add(new(ReadingBlockKind.Rule, [], range), context); break;
            case "table": Add(Table(node, context.Flow), context); break;
            case "pre": Add(new(ReadingBlockKind.IndentedCode, [], range, Literal: node.Text), context); break;
            case "details":
                var summary = node.Content.First();
                var group = new Disclosure(offset + start, node.Open, outer.Owner);
                Paragraph(summary.Children, context with { Flow = context.Flow.Enter(summary) }, summary: group);
                if (start == _result.Count) throw new InvalidDataException();
                Children(node.Content.Skip(1), context with { Owner = group, Local = true });
                group.Limit = offset + _result.Count;
                break;
            case "ol":
            case "ul":
                int number = 1;
                foreach (var item in node.Content)
                {
                    var marker = node.Name == "ol" ? (number++).ToString(CultureInfo.InvariantCulture) + ". " : "• ";
                    Item(item, marker, context with { Local = true, Level = context.Level + 1 });
                }
                break;
            case "blockquote":
                Children(node.Children, context with { Local = true, Quote = context.Quote + 1, QuoteStart = start });
                break;
            case "p": Paragraph(node.Children, context); break;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                Paragraph(node.Children, context, node.Name[1] - '0');
                break;
            default: Children(node.Children, context with { Local = true }); break;
        }

        if (node.Style is not { HasBox: true } box) return;
        for (int i = start; i < _result.Count; ++i)
        {
            var block = _result[i];
            _result[i] = block with
            {
                Html = block.Html! with { Box = box, First = i == start, Last = i == _result.Count - 1 }
            };
        }
    }

    private void Item(HtmlNode item, string marker, Context context)
    {
        int first = _result.Count;
        Block(item, context);
        for (int i = first; i < _result.Count; ++i)
        {
            var block = _result[i];
            if (block.Kind is not (ReadingBlockKind.Paragraph or ReadingBlockKind.Quote)) continue;
            _result[i] = block with
            {
                Kind = ReadingBlockKind.ListItem, ListPrefix = marker, ListLevel = context.Level, Continuation = i != first,
                Inlines = i == first ? [new(marker, InlineStyle.None, range), .. block.Inlines] : block.Inlines
            };
        }
    }

    private ReadingBlock Table(HtmlNode node, HtmlFlow table)
    {
        var content = new TableContent(range);
        CellAlignment[]? columns = null;
        foreach (var row in node.Rows)
        {
            var cells = row.Content.ToArray();
            content.Row(cells.All(c => c.Name == "th"));
            var flow = table.Enter(row);
            columns ??= cells.Select(c => flow.Enter(c).Align).ToArray();
            for (int i = 0; i < cells.Length; ++i)
            {
                var cell = cells[i];
                var style = flow.Enter(cell);
                if (cell.Name == "th") style = style with { Flags = style.Flags | InlineStyle.Strong };
                var align = cell.Style!.Align == CellAlignment.Auto && columns[i] != CellAlignment.Auto
                    ? columns[i] : style.Align;
                content.Cell(style.Flatten(cell.Children, range), align, style.Background);
            }
        }
        return content.Build();
    }
}
