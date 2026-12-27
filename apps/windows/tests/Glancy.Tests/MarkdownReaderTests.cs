using Glancy.Files;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class MarkdownReaderTests
{
    [Fact]
    public void ParsesRequiredInlinesAndDoesNotDropFallbackBlocks()
    {
        var source = """
            # 北岸图书馆夜读计划

            我们想把一楼靠窗的阅览区留到**晚上九点**。先试 `三个月`。

            - 列表仍应可见
            - [链接文字](https://example.invalid)

            ![缺图](missing.png)

            | 区域 | 座位 |
            | --- | ---: |
            | 北窗 | 24 |

            """ + "```csv\ndate\ttime\n2026-09-02\t19:30\n```\n";

        var document = MarkdownReader.Parse(source);
        var kinds = document.Blocks.Select(block => block.Kind).ToArray();

        Assert.Contains(ReadingBlockKind.Heading, kinds);
        Assert.Contains(ReadingBlockKind.Paragraph, kinds);
        Assert.Contains(ReadingBlockKind.ListItem, kinds);
        Assert.Contains(ReadingBlockKind.Table, kinds);
        Assert.Contains(ReadingBlockKind.FencedCode, kinds);

        var heading = document.Blocks.First(block => block.Kind == ReadingBlockKind.Heading);
        Assert.Contains("北岸图书馆夜读计划", Concat(heading));

        var paragraph = document.Blocks.First(block => block.Kind == ReadingBlockKind.Paragraph);
        Assert.Contains(paragraph.Inlines, span => span.Text == "晚上九点" && span.Style.HasFlag(InlineStyle.Strong));
        Assert.Contains(paragraph.Inlines, span => span.Text == "三个月" && span.Style.HasFlag(InlineStyle.Code));

        Assert.Contains(document.Blocks, block => Concat(block).Contains("列表仍应可见"));
        Assert.Contains(document.Blocks, block => Concat(block).Contains("链接文字"));
        Assert.Contains(document.Blocks, block => Concat(block).Contains("缺图"));
        Assert.Contains(document.Blocks, block => Concat(block).Contains("北窗") && Concat(block).Contains("24"));

        var code = document.Blocks.First(block => block.Kind == ReadingBlockKind.FencedCode);
        Assert.Equal("csv", code.Language);
        Assert.Contains('\t', code.Literal ?? string.Empty);
        Assert.Contains("19:30", code.Literal);
    }

    [Fact]
    public void OrderedListsKeepDocumentStartNumbers()
    {
        var fromSeven = MarkdownReader.Parse("7. 晚班\n8. 巡查\n");
        var sevenItems = fromSeven.Blocks.Where(block => block.Kind == ReadingBlockKind.ListItem).Select(Concat).ToArray();
        Assert.Equal(2, sevenItems.Length);
        Assert.StartsWith("7. ", sevenItems[0]);
        Assert.Contains("晚班", sevenItems[0]);
        Assert.StartsWith("8. ", sevenItems[1]);
        Assert.Contains("巡查", sevenItems[1]);

        var fromZero = MarkdownReader.Parse("0. 起点\n");
        var zeroItem = Assert.Single(
            fromZero.Blocks.Where(block => block.Kind == ReadingBlockKind.ListItem).Select(Concat));
        Assert.StartsWith("0. ", zeroItem);
        Assert.Contains("起点", zeroItem);
    }

    [Fact]
    public void ImageAltUsesReadableInlineTextOnce()
    {
        const string source = "![北岸**夜读**与 `CSV`](missing.png)\n";
        var document = MarkdownReader.Parse(source);
        var readable = string.Concat(document.Blocks.Select(Concat));
        Assert.Equal("北岸夜读与 CSV", readable);
        Assert.Equal(1, CountOccurrences(readable, "北岸夜读与 CSV"));
        Assert.DoesNotContain("Inline", readable);
        Assert.DoesNotContain("missing.png", readable);
    }

    [Fact]
    public void EmphasisKeepsStrikeAndLeavesSuperscriptSource()
    {
        const string source = "**加粗** *斜体* ~~删除~~ 与 x^2^\n";
        var document = MarkdownReader.Parse(source);
        var paragraph = Assert.Single(document.Blocks);
        Assert.Contains(paragraph.Inlines, span => span.Text == "加粗" && span.Style.HasFlag(InlineStyle.Strong));
        Assert.Contains(paragraph.Inlines, span => span.Text == "斜体" && span.Style.HasFlag(InlineStyle.Emphasis));
        Assert.Contains(paragraph.Inlines, span => span.Text == "删除" && span.Style.HasFlag(InlineStyle.Strikethrough));
        var readable = Concat(paragraph);
        Assert.Contains("x^2^", readable);
        Assert.DoesNotContain("x2", readable.Replace("x^2^", string.Empty));
    }

    [Fact]
    public void MarkdownPathIgnoresExtensionCase()
    {
        Assert.True(MarkdownPath.IsMarkdownFile(@"C:\阅读 计划\方案.MD"));
        Assert.True(MarkdownPath.IsMarkdownFile(@"C:\阅读 计划\笔记.Markdown"));
        Assert.False(MarkdownPath.IsMarkdownFile(@"C:\阅读 计划\方案.txt"));
        Assert.Equal("方案.md", MarkdownPath.DisplayName(@"D:\资料\方案.md"));
    }

    [Fact]
    public void StartupPathUsesFirstMarkdownArgument()
    {
        var path = App.StartupDocumentPath(["-something", @"D:\北岸 图书馆\方案.MD"]);
        Assert.Equal(@"D:\北岸 图书馆\方案.MD", path);
        Assert.Null(App.StartupDocumentPath(["--help", @"D:\资料\报告.pdf"]));
    }

    private static string Concat(ReadingBlock block) =>
        string.Concat(block.Inlines.Select(span => span.Text));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var start = 0;
        while (true)
        {
            var index = text.IndexOf(value, start, StringComparison.Ordinal);
            if (index < 0)
            {
                return count;
            }

            count++;
            start = index + value.Length;
        }
    }
}
