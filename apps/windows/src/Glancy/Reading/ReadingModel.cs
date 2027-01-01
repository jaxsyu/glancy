namespace Glancy.Reading;

internal enum ReadingBlockKind
{
    Paragraph,
    Heading,
    FencedCode,
    IndentedCode,
    Quote,
    ListItem,
    Table,
    Rule,
    Html,
    Image,
    Fallback,
    Formula,
}

[Flags]
internal enum InlineStyle
{
    None = 0,
    Emphasis = 1,
    Strong = 2,
    Code = 4,
    Strikethrough = 8,
    Markup = 16,
    Underline = 32,
    Sub = 64,
    Sup = 128,
    Small = 256,
    Key = 512,
    Mark = 1024,
    Formula = 2048,
}

internal readonly record struct SourceRange(int Start, int End)
{
    public int Length => Math.Max(0, End - Start + 1);
}

internal sealed record InlineSpan(
    string Text,
    InlineStyle Style,
    SourceRange Source,
    string? ImageUrl = null,
    string? Link = null,
    string? Title = null,
    int? Width = null,
    int? Height = null,
    HtmlInk? Html = null);

internal enum CellAlignment { Auto, Left, Center, Right }

internal readonly record struct TableCellContent(int Offset, int Length, int FirstSpan, int SpanCount,
    CellAlignment Alignment, int? Background = null);

internal sealed record TableRowContent(bool Header, IReadOnlyList<TableCellContent> Cells);

internal sealed record ReadingBlock(
    ReadingBlockKind Kind,
    IReadOnlyList<InlineSpan> Inlines,
    SourceRange Source,
    int HeadingLevel = 0,
    string? Language = null,
    string? Literal = null,
    int QuoteDepth = 0,
    int ListLevel = 0,
    string? ListPrefix = null,
    bool Continuation = false,
    IReadOnlyList<TableRowContent>? Rows = null,
    HtmlBlockInfo? Html = null,
    int ExtraLinesBefore = 0)
{
    // Stay within WPF margin limits even for a megabyte of empty lines.
    internal static double ExtraGap(int lines, double lineHeight) => Math.Min(250_000, lines * lineHeight);
}

internal sealed record ReadingDocument(
    string SourceText,
    IReadOnlyList<ReadingBlock> Blocks);

internal static class ReadingPlain
{
    public static string BlockText(ReadingBlock block)
    {
        if (block.Kind is ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html or ReadingBlockKind.Formula)
        {
            return block.Literal ?? string.Empty;
        }

        if (block.Kind == ReadingBlockKind.Table && !string.IsNullOrEmpty(block.Literal))
        {
            return block.Literal;
        }

        if (block.Inlines.Count == 0)
        {
            return block.Literal ?? string.Empty;
        }

        return block.Inlines.Count == 1 ? block.Inlines[0].Text :
            string.Concat(block.Inlines.Select(span => span.Text));
    }

    public static string Slice(ReadingDocument document, int startBlock, int startOffset, int endBlock, int endOffset,
        HtmlFolds? folds = null)
    {
        if (document.Blocks.Count == 0)
        {
            return string.Empty;
        }

        startBlock = Math.Clamp(startBlock, 0, document.Blocks.Count - 1);
        endBlock = Math.Clamp(endBlock, 0, document.Blocks.Count - 1);
        if (endBlock < startBlock || (endBlock == startBlock && endOffset <= startOffset))
        {
            return string.Empty;
        }

        var builder = new System.Text.StringBuilder();
        bool first = true;
        for (var i = startBlock; i <= endBlock; i++)
        {
            if (folds?.Hidden(document.Blocks[i].Html?.Owner) == true) continue;
            var text = BlockText(document.Blocks[i]);
            var from = i == startBlock ? Math.Clamp(startOffset, 0, text.Length) : 0;
            var to = i == endBlock ? Math.Clamp(endOffset, 0, text.Length) : text.Length;
            if (to < from)
            {
                continue;
            }

            if (!first)
            {
                builder.Append('\n');
            }

            first = false;
            builder.Append(text, from, to - from);
        }

        return builder.ToString();
    }
}
