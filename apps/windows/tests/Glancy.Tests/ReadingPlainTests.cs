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
        Assert.Equal(expected, text.TrimEnd('\n'));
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
