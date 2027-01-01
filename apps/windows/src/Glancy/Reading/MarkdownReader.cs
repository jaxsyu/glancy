using System.Globalization;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Glancy.Reading;

internal static class MarkdownReader
{
    private static readonly MarkdownPipeline Pipeline = BuildPipeline();

    private static MarkdownPipeline BuildPipeline()
    {
        var builder = new MarkdownPipelineBuilder()
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
            .UsePipeTables()
            .UseTaskLists()
            .UsePreciseSourceLocation();
        builder.InlineParsers.Insert(0, new FormulaParser());
        return builder.Build();
    }

    public static ReadingDocument Parse(string source) => Parse(source, incompleteTail: false);

    internal static ReadingDocument Parse(string source, bool incompleteTail)
    {
        var ast = Markdown.Parse(source, Pipeline);
        var blocks = new List<ReadingBlock>();
        // A preview cap may intersect a list, quote, table or fence.
        // Exclude the entire final top-level node before flattening it.
        int limit = ast.Count - (incompleteTail ? 1 : 0);
        for (int i = 0; i < limit; i++)
        {
            if (ast[i] is ParagraphBlock && FormulaMarkup.Display(source, ast, ref i) is { } formula)
            {
                if (i >= limit) break;
                blocks.Add(formula);
            }
            else
            {
                if (incompleteTail && ast[i] is ParagraphBlock p && !p.Span.IsEmpty)
                {
                    var line = source.AsSpan(p.Span.Start, p.Span.Length);
                    int eol = line.IndexOfAny('\r', '\n');
                    if (eol >= 0) line = line[..eol];
                    if (line.TrimEnd() is "$$" or @"\[") break;
                }
                AddBlock(ast[i], blocks, quoteDepth: 0, listLevel: 0);
            }
        }
        var reading = HtmlBoundaries.Group(source, blocks, incompleteTail);
        PreserveGaps(source, reading);
        return new ReadingDocument(source, reading);
    }

    // A list can absorb trailing whitespace in its range. Count back from
    // the next block's source line instead, once per distinct start.
    private static void PreserveGaps(string source, List<ReadingBlock> blocks)
    {
        if (blocks.Count < 2) return;
        // An HTML fragment can start with an embedded Markdown block
        // whose own span begins after the opening tag.
        // Inside the same group, keep distinct Markdown paragraph starts.
        var floor = blocks[0].Html?.Original.Start ?? blocks[0].Source.Start;
        for (int i = 1; i < blocks.Count; ++i)
        {
            var block = blocks[i];
            int start = block.Html is { } html && blocks[i - 1].Html?.Original != html.Original
                ? html.Original.Start : block.Source.Start;
            if (start <= floor || start > source.Length) continue;
            var before = source.AsSpan(floor, start - floor);
            int breaks = 0;
            for (int at = before.LastIndexOfAny('\r', '\n'); at >= 0; --at)
            {
                char c = before[at];
                if (c is ' ' or '\t') continue;
                if (c is not ('\r' or '\n')) break;
                if (c == '\n' && at > 0 && before[at - 1] == '\r') --at;
                ++breaks;
            }
            if (breaks > 2) blocks[i] = blocks[i] with { ExtraLinesBefore = breaks - 2 };
            floor = start;
        }
    }

    private static void CollectBlocks(
        ContainerBlock container,
        List<ReadingBlock> blocks,
        int quoteDepth,
        int listLevel)
    {
        bool followsQuoteParagraph = false;
        foreach (var block in container)
        {
            AddBlock(block, blocks, quoteDepth, listLevel, followsQuoteParagraph);
            followsQuoteParagraph = container is QuoteBlock && block is ParagraphBlock;
        }
    }

    private static void AddBlock(
        Block block,
        List<ReadingBlock> blocks,
        int quoteDepth,
        int listLevel,
        bool followsQuoteParagraph = false)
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
                    QuoteDepth: quoteDepth, Continuation: followsQuoteParagraph));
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
        var content = new TableContent(RangeOf(table));
        foreach (var row in table.OfType<TableRow>())
        {
            content.Row(row.IsHeader, RangeOf(row));
            int column = 0;
            foreach (var cell in row.OfType<TableCell>())
            {
                var align = column >= table.ColumnDefinitions.Count ? CellAlignment.Auto :
                    table.ColumnDefinitions[column].Alignment switch
                    {
                        TableColumnAlign.Left => CellAlignment.Left,
                        TableColumnAlign.Center => CellAlignment.Center,
                        TableColumnAlign.Right => CellAlignment.Right,
                        _ => CellAlignment.Auto,
                    };
                content.Cell(CollectCellInlines(cell), align, separator: RangeOf(cell));
                ++column;
            }
        }
        return content.Build();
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

        for (int i = 0; i < inlines.Count; ++i)
            if ((inlines[i].Style & InlineStyle.Formula) != 0)
                inlines[i] = inlines[i] with { Style = inlines[i].Style & ~InlineStyle.Formula };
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
        return spans;
    }

    private static void Walk(Inline inline, InlineStyle style, List<InlineSpan> spans)
    {
        switch (inline)
        {
            case FormulaInline formula:
                spans.Add(new InlineSpan(formula.Text, formula.Typeset ? style | InlineStyle.Formula : style,
                    RangeOf(formula)));
                break;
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
                spans.Add(new InlineSpan(html.Tag, style | InlineStyle.Markup, RangeOf(html)));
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
                    spans[i] = spans[i] with { Link = link.Url, Style = spans[i].Style & ~InlineStyle.Formula };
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
        // StringLineGroup omits the last line separator. For math the
        // literal between the fences is also the dedicated source payload.
        if (block is FencedCodeBlock { Info: { } language } &&
            language.Trim().Equals("math", StringComparison.OrdinalIgnoreCase) && block.Lines.Count > 0 &&
            block.Lines.Lines[block.Lines.Count - 1].NewLine != Markdig.Helpers.NewLine.None)
            text += "\n";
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
