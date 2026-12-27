using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class ReadingPlainTests
{
    [Fact]
    public void FiveBlockCopyKeepsCodeTabsTableAndImageAlt()
    {
        var source = "中文开始 Alpha e\u0301 🌿\n\n```\r\nif (ok) {\n\treturn 42;\n}\r\n```\n\n| 项目 | 状态 |\r\n| --- | --- |\r\n| NB-2049 | 已读 |\n\n![山间小路](trail.png)\n\nBeta 中文结束\n";
        var document = MarkdownReader.Parse(source);
        var start = IndexOf(document, "中文开始");
        var end = IndexOf(document, "Beta 中文结束");
        Assert.True(end > start);
        var text = ReadingPlain.Slice(
            document,
            start,
            0,
            end,
            ReadingPlain.BlockText(document.Blocks[end]).Length);
        var expected = "中文开始 Alpha e\u0301 🌿\n"
            + "if (ok) {\n\treturn 42;\n}\n"
            + "项目\t状态\nNB-2049\t已读\n"
            + "山间小路\n"
            + "Beta 中文结束";
        Assert.Equal(expected, text);
        Assert.DoesNotContain(" \nBeta", text);
        Assert.Contains('\t', text);
        Assert.Contains("e\u0301", text);
        Assert.DoesNotContain("trail.png", text);
        Assert.Equal(ReadingBlockKind.Image, document.Blocks.Single(block => ReadingPlain.BlockText(block) == "山间小路").Kind);
    }

    [Fact]
    public void EmptyRangeIsEmpty()
    {
        var document = MarkdownReader.Parse("甲\n\n乙\n");
        Assert.Equal(string.Empty, ReadingPlain.Slice(document, 0, 0, 0, 0));
    }

    [Fact]
    public void RealOffsetsDistinguishBeforeInsideAndAcrossWideBlocks()
    {
        var table = new string('字', 215) + "NB-2049";
        var csv = "  列一,列二\n\t第1行,e\u0301 🌿 NIGHT-ROW-END";
        var blocks = Enumerable.Repeat(new ReadingBlock(ReadingBlockKind.Paragraph,
            Array.Empty<InlineSpan>(), default, Literal: "间隔"), 41).ToArray();
        blocks[34] = blocks[34] with { Kind = ReadingBlockKind.Table, Literal = table };
        blocks[39] = blocks[39] with { Kind = ReadingBlockKind.FencedCode, Literal = csv };
        var document = new ReadingDocument("", blocks);

        const string before = "NB-2049\n间隔\n间隔\n间隔\n间隔\n";
        Assert.Equal(before, ReadingPlain.Slice(document, 34, 215, 39, 0));
        Assert.Equal(before + "  列一,列二\n\t", ReadingPlain.Slice(document, 34, 215, 39, 9));
        Assert.Equal(before + csv, ReadingPlain.Slice(document, 34, 215, 39, csv.Length));
        Assert.Equal(before + csv + "\n间", ReadingPlain.Slice(document, 34, 215, 40, 1));
        Assert.Equal("\n间", ReadingPlain.Slice(document, 34, table.Length, 35, 1));
    }

    [Fact]
    public void PartialSelectionIncludesOnlyTheCrossedImageAndLiteralWhitespace()
    {
        var document = MarkdownReader.Parse("前文![山间小路](trail.png) 后文\n\n```\n\t a  \n  b\n```\n");
        Assert.Equal("文", ReadingPlain.Slice(document, 0, 1, 0, 2));
        Assert.Equal("山间小路", ReadingPlain.Slice(document, 0, 2, 0, 6));
        Assert.Equal("文山间小路 后文\n\t a  \n  ", ReadingPlain.Slice(document, 0, 1, 1, 8));
    }

    private static int IndexOf(ReadingDocument document, string fragment)
    {
        for (var i = 0; i < document.Blocks.Count; i++)
        {
            if (ReadingPlain.BlockText(document.Blocks[i]).Contains(fragment, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new InvalidOperationException(fragment);
    }
}
