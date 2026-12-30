using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Glancy.Reading;

internal static class MarkdownReader
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UsePipeTables()
        .UseTaskLists()
        .UsePreciseSourceLocation()
        .Build();

    public static ReadingDocument Parse(string source)
    {
        var ast = Markdown.Parse(source, Pipeline);
        var blocks = new List<ReadingBlock>();
        CollectBlocks(ast, blocks, quoteDepth: 0, listLevel: 0);
        return new ReadingDocument(source, HtmlBoundaries.Group(source, blocks));
    }

    private static void CollectBlocks(
        ContainerBlock container,
        List<ReadingBlock> blocks,
        int quoteDepth,
        int listLevel)
    {
        foreach (var block in container)
        {
            AddBlock(block, blocks, quoteDepth, listLevel);
        }
    }

    private static void AddBlock(
        Block block,
        List<ReadingBlock> blocks,
        int quoteDepth,
        int listLevel)
    {
        switch (block)
        {
            case HeadingBlock heading:
                blocks.Add(new ReadingBlock(
                    ReadingBlockKind.Heading,
                    CollectInlines(heading.Inline),
                    RangeOf(heading),
                    HeadingLevel: heading.Level));
                break;
            case ParagraphBlock paragraph:
                var inlines = CollectInlines(paragraph.Inline);
                if (quoteDepth == 0 && TrySoleImage(inlines, out var imageUrl))
                {
                    blocks.Add(new ReadingBlock(
                        ReadingBlockKind.Image,
                        inlines,
                        RangeOf(paragraph),
                        Literal: imageUrl));
                    break;
                }

                blocks.Add(new ReadingBlock(
                    quoteDepth > 0 ? ReadingBlockKind.Quote : ReadingBlockKind.Paragraph,
                    inlines,
                    RangeOf(paragraph),
                    QuoteDepth: quoteDepth));
                break;
            case FencedCodeBlock fenced:
                blocks.Add(new ReadingBlock(
                    ReadingBlockKind.FencedCode,
                    [],
                    RangeOf(fenced),
                    Language: fenced.Info?.Trim(),
                    Literal: CodeLiteral(fenced)));
                break;
            case CodeBlock indented:
                blocks.Add(new ReadingBlock(
                    ReadingBlockKind.IndentedCode,
                    [],
                    RangeOf(indented),
                    Literal: CodeLiteral(indented)));
                break;
            case QuoteBlock quote:
                CollectBlocks(quote, blocks, quoteDepth + 1, listLevel);
                break;
            case ListBlock list:
                CollectList(list, blocks, quoteDepth, listLevel + 1);
                break;
            case Table table:
                blocks.Add(ConvertTable(table));
                break;
            case ThematicBreakBlock rule:
                blocks.Add(new ReadingBlock(ReadingBlockKind.Rule, [], RangeOf(rule)));
                break;
            case HtmlBlock html:
                blocks.Add(new ReadingBlock(
                    ReadingBlockKind.Html,
                    [],
                    RangeOf(html),
                    Literal: CodeLiteral(html)));
                break;
            case ContainerBlock nested:
                CollectBlocks(nested, blocks, quoteDepth, listLevel);
                break;
            case LeafBlock leaf:
                var fallback = leaf.Lines.ToString();
                if (!string.IsNullOrWhiteSpace(fallback))
                {
                    blocks.Add(new ReadingBlock(
                        ReadingBlockKind.Fallback,
                        [new InlineSpan(fallback.TrimEnd(), InlineStyle.None, RangeOf(leaf))],
                        RangeOf(leaf),
                        Literal: fallback));
                }

                break;
        }
    }

    private static void CollectList(
        ListBlock list,
        List<ReadingBlock> blocks,
        int quoteDepth,
        int listLevel)
    {
        var index = OrderedStart(list);
        foreach (var item in list)
        {
            if (item is not ListItemBlock listItem)
            {
                continue;
            }

            var marker = list.IsOrdered ? $"{index.ToString(CultureInfo.InvariantCulture)}. " : "• ";
            var first = true;
            foreach (var child in listItem)
            {
                if (child is ParagraphBlock paragraph)
                {
                    var inlines = CollectInlines(paragraph.Inline);
                    var continuation = !first;
                    if (first)
                    {
                        if (paragraph.Inline?.FirstChild is TaskList && inlines.Count > 0)
                            marker = inlines[0].Text + " ";
                        else
                            inlines.Insert(0, new InlineSpan(marker, InlineStyle.None, RangeOf(listItem)));
                        first = false;
                    }

                    blocks.Add(new ReadingBlock(
                        ReadingBlockKind.ListItem,
                        inlines,
                        RangeOf(paragraph),
                        QuoteDepth: quoteDepth,
                        ListLevel: listLevel, ListPrefix: marker, Continuation: continuation));
                    continue;
                }

                AddBlock(child, blocks, quoteDepth, listLevel);
            }

            index++;
        }
    }

    private static ReadingBlock ConvertTable(Table table)
    {
        var readable = new StringBuilder();
        var inlines = new List<InlineSpan>();
        var rows = new List<TableRowContent>();
        foreach (var rowBlock in table)
        {
            if (rowBlock is not TableRow row)
            {
                continue;
            }

            if (rows.Count > 0)
            {
                readable.Append('\n');
                inlines.Add(new InlineSpan("\n", InlineStyle.None, RangeOf(row)));
            }

            var cells = new List<TableCellContent>(row.Count);
            foreach (var cellBlock in row)
            {
                if (cellBlock is not TableCell cell)
                {
                    continue;
                }

                if (cells.Count > 0)
                {
                    readable.Append('\t');
                    inlines.Add(new InlineSpan("\t", InlineStyle.None, RangeOf(cell)));
                }

                var start = readable.Length;
                var first = inlines.Count;
                var cellInlines = CollectCellInlines(cell);
                var style = row.IsHeader ? InlineStyle.Strong : InlineStyle.None;
                foreach (var span in cellInlines)
                {
                    readable.Append(span.Text);
                    inlines.Add(span with { Style = span.Style | style });
                }

                var align = cells.Count >= table.ColumnDefinitions.Count ? CellAlignment.Auto :
                    table.ColumnDefinitions[cells.Count].Alignment switch
                    {
                        TableColumnAlign.Left => CellAlignment.Left,
                        TableColumnAlign.Center => CellAlignment.Center,
                        TableColumnAlign.Right => CellAlignment.Right,
                        _ => CellAlignment.Auto,
                    };
                cells.Add(new(start, readable.Length - start, first, inlines.Count - first, align));
            }
            rows.Add(new(row.IsHeader, cells));
        }

        return new ReadingBlock(
            ReadingBlockKind.Table,
            inlines,
            RangeOf(table),
            Literal: readable.ToString(),
            Rows: rows);
    }

    private static List<InlineSpan> CollectCellInlines(TableCell cell)
    {
        var inlines = new List<InlineSpan>();
        foreach (var child in cell)
        {
            if (child is ParagraphBlock paragraph)
            {
                inlines.AddRange(CollectInlines(paragraph.Inline));
            }
            else if (child is LeafBlock leaf)
            {
                var text = leaf.Lines.ToString();
                if (!string.IsNullOrEmpty(text))
                {
                    inlines.Add(new InlineSpan(text.TrimEnd(), InlineStyle.None, RangeOf(leaf)));
                }
            }
        }

        return inlines;
    }

    private static List<InlineSpan> CollectInlines(ContainerInline? root)
    {
        var spans = new List<InlineSpan>();
        if (root is null)
        {
            return spans;
        }

        Walk(root, InlineStyle.None, spans);
        if (spans.Any(s => (s.Style & InlineStyle.Markup) != 0))
            for (int i = 0; i < spans.Count; ++i)
                if (spans[i].ImageUrl != null || spans[i].Link != null)
                    spans[i] = spans[i] with { ImageUrl = null, Link = null };
        return spans;
    }

    private static void Walk(Inline inline, InlineStyle style, List<InlineSpan> spans)
    {
        switch (inline)
        {
            case LiteralInline literal:
                spans.Add(new InlineSpan(literal.Content.ToString(), style, RangeOf(literal)));
                break;
            case CodeInline code:
                spans.Add(new InlineSpan(code.Content, style | InlineStyle.Code, RangeOf(code)));
                break;
            case LineBreakInline breakInline:
                spans.Add(new InlineSpan(breakInline.IsHard ? "\n" : " ", style, RangeOf(breakInline)));
                break;
            case HtmlInline html:
                var tag = html.Tag;
                if (tag.Equals("<br>", StringComparison.OrdinalIgnoreCase) ||
                    tag.Equals("<br/>", StringComparison.OrdinalIgnoreCase) ||
                    tag.Equals("<br />", StringComparison.OrdinalIgnoreCase))
                    tag = "\n";
                spans.Add(new InlineSpan(tag, tag == "\n" ? style : style | InlineStyle.Markup, RangeOf(html)));
                break;
            case HtmlEntityInline entity:
                spans.Add(new InlineSpan(entity.Transcoded.ToString(), style, RangeOf(entity)));
                break;
            case AutolinkInline autolink:
                spans.Add(new InlineSpan(autolink.Url, style, RangeOf(autolink), Link: autolink.Url));
                break;
            case TaskList task:
                spans.Add(new InlineSpan(task.Checked ? "☑" : "☐", style, RangeOf(task)));
                break;
            case LinkInline link when link.IsImage:
                var altSpans = new List<InlineSpan>();
                var imageChild = link.FirstChild;
                while (imageChild is not null)
                {
                    Walk(imageChild, style, altSpans);
                    imageChild = imageChild.NextSibling;
                }

                var alt = altSpans.Count == 0
                    ? (string.IsNullOrWhiteSpace(link.Title) ? "[图片]" : link.Title)
                    : string.Concat(altSpans.Select(span => span.Text));
                spans.Add(new InlineSpan(alt, style, RangeOf(link), ImageUrl: link.Url, Title: link.Title));
                break;
            case LinkInline link:
                int start = spans.Count;
                var hadChild = false;
                var child = link.FirstChild;
                while (child is not null)
                {
                    hadChild = true;
                    Walk(child, style, spans);
                    child = child.NextSibling;
                }

                if (!hadChild)
                {
                    spans.Add(new InlineSpan(link.Url ?? string.Empty, style, RangeOf(link)));
                }

                for (var i = start; i < spans.Count; i++)
                    spans[i] = spans[i] with { Link = link.Url };
                break;
            case EmphasisInline emphasis:
                var nextStyle = style | EmphasisStyle(emphasis);
                var emphasisChild = emphasis.FirstChild;
                while (emphasisChild is not null)
                {
                    Walk(emphasisChild, nextStyle, spans);
                    emphasisChild = emphasisChild.NextSibling;
                }

                break;
            case ContainerInline container:
                var nested = container.FirstChild;
                while (nested is not null)
                {
                    Walk(nested, style, spans);
                    nested = nested.NextSibling;
                }

                break;
            default:
                var leftover = inline.ToString();
                if (!string.IsNullOrEmpty(leftover))
                {
                    spans.Add(new InlineSpan(leftover, style, RangeOf(inline)));
                }

                break;
        }
    }

    private static bool TrySoleImage(IReadOnlyList<InlineSpan> inlines, out string? imageUrl)
    {
        imageUrl = null;
        if (inlines.Count != 1)
        {
            return false;
        }

        var span = inlines[0];
        if (string.IsNullOrWhiteSpace(span.ImageUrl))
        {
            return false;
        }

        imageUrl = span.ImageUrl;
        return true;
    }

    private static InlineStyle EmphasisStyle(EmphasisInline emphasis)
    {
        if (emphasis.DelimiterChar is '~' && emphasis.DelimiterCount >= 2)
        {
            return InlineStyle.Strikethrough;
        }

        return emphasis.DelimiterCount >= 2 ? InlineStyle.Strong : InlineStyle.Emphasis;
    }

    private static int OrderedStart(ListBlock list)
    {
        if (!list.IsOrdered)
        {
            return 1;
        }

        if (int.TryParse(list.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
        {
            return start;
        }

        return 1;
    }

    private static string CodeLiteral(LeafBlock block)
    {
        var text = block.Lines.ToString();
        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static SourceRange RangeOf(MarkdownObject node)
    {
        var span = node.Span;
        if (span.IsEmpty)
        {
            return new SourceRange(0, -1);
        }

        return new SourceRange(span.Start, span.End);
    }
}
