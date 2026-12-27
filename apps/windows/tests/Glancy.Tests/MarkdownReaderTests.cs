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
}
