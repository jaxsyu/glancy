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
    Fallback,
}

[Flags]
internal enum InlineStyle
{
    None = 0,
    Emphasis = 1,
    Strong = 2,
    Code = 4,
    Strikethrough = 8,
}

internal readonly record struct SourceRange(int Start, int End)
{
    public int Length => Math.Max(0, End - Start + 1);
}

internal sealed record InlineSpan(
    string Text,
    InlineStyle Style,
    SourceRange Source);

internal sealed record ReadingBlock(
    ReadingBlockKind Kind,
    IReadOnlyList<InlineSpan> Inlines,
    SourceRange Source,
    int HeadingLevel = 0,
    string? Language = null,
    string? Literal = null,
    int QuoteDepth = 0,
    int ListLevel = 0);

internal sealed record ReadingDocument(
    string SourceText,
    IReadOnlyList<ReadingBlock> Blocks);
