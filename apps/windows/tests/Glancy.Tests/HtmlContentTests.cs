using System.IO;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class HtmlContentTests
{
    private static ReadingDocument Sample(string filename = "HTML 综合测试.md") =>
        MarkdownReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, filename)));

    private static IEnumerable<InlineSpan> Spans(ReadingDocument doc) => doc.Blocks.SelectMany(b => b.Inlines);

    private static ReadingBlock Containing(ReadingDocument doc, string value) =>
        Assert.Single(doc.Blocks, b => ReadingPlain.BlockText(b).Contains(value, StringComparison.Ordinal));

    [Theory]
    [InlineData("> A\n>\n> **B**\n\n> C")]
    [InlineData("<blockquote><p>A</p><p>B</p></blockquote><blockquote>C</blockquote>")]
    [InlineData("<details><summary>Title</summary><blockquote><p>A</p><p>B</p></blockquote><blockquote>C</blockquote></details>")]
    public void QuoteContinuationStopsAtIndependentContainers(string source)
    {
        var quotes = MarkdownReader.Parse(source).Blocks.Where(b => b.Kind == ReadingBlockKind.Quote).ToArray();
        Assert.Equal(["A", "B", "C"], quotes.Select(ReadingPlain.BlockText));
        Assert.Equal([false, true, false], quotes.Select(b => b.Continuation));
    }

    [Theory]
    [InlineData("> A\n>\n> > B\n> >\n> > C\n>\n> D")]
    [InlineData("<blockquote>A<blockquote><p>B</p><p>C</p></blockquote>D</blockquote>")]
    public void NestedQuoteOnlyConnectsItsOwnParagraphs(string source)
    {
        var blocks = MarkdownReader.Parse(source).Blocks;
        Assert.Equal([1, 2, 2, 1], blocks.Select(b => b.QuoteDepth));
        Assert.Equal([false, false, true, false], blocks.Select(b => b.Continuation));
    }

    [Fact]
    public void SampleDistinguishesLocalHeadingsAndKeepsMarkdownInTheRightSummary()
    {
        var doc = Sample();
        Assert.Equal(["6. HTML 渲染", "Glancy", "安装说明", "行内与块级排版", "宽表与混排", "兼容性回退", "后续正常标题"],
            OutlineIndex.Create(doc).Entries.Select(e => e.Title));
        var local = Containing(doc, "HTML 容器测试");
        Assert.Equal(3, local.HeadingLevel);
        Assert.True(local.Html!.First);
        Assert.Equal(8, local.Html.Box!.Radius);
        Assert.Equal(16, local.Html.Box.Padding);
        Assert.True(Containing(doc, "普通 span").Html!.Last);
        var details = Containing(doc, "查看安装说明").Html!.Summary!;
        Assert.False(details.Open);
        var strong = Containing(doc, "Markdown 粗体");
        Assert.Same(details, strong.Html!.Owner);
        Assert.True(strong.Inlines.Single(s => s.Text == "Markdown 粗体").Style.HasFlag(InlineStyle.Strong));
        Assert.Equal("• 第二步", ReadingPlain.BlockText(doc.Blocks[details.Limit - 2]));
        Assert.Equal("bash", doc.Blocks[details.Limit - 1].Language);
        Assert.True(doc.Blocks[details.Limit].Html!.Summary!.Open);
        Assert.Equal(details.Summary + 5, details.Limit);
    }

    [Fact]
    public void ReadmeAndTablePublishOnlyValidatedTargetsAndRealCellText()
    {
        var doc = Sample();
        var logo = Containing(doc, "Glancy Logo");
        Assert.Equal(CellAlignment.Center, logo.Html!.Alignment);
        Assert.Equal(120, Assert.Single(logo.Inlines).Width);
        var badges = Containing(doc, "项目主页");
        Assert.Equal("项目主页 版本", ReadingPlain.BlockText(badges));
        Assert.Equal("https://example.com", badges.Inlines[0].Link);
        Assert.Null(badges.Inlines[^1].Link);
        Assert.Equal(4, Spans(doc).Count(s => s.ImageUrl != null));
        var table = Containing(doc, "HTML-COLUMN-END");
        Assert.Equal(ReadingBlockKind.Table, table.Kind);
        var rows = table.Rows!;
        Assert.Equal(3, rows.Count);
        Assert.Equal(CellAlignment.Right, rows[1].Cells[^1].Alignment);
        Assert.Equal(CellAlignment.Center, rows[2].Cells[1].Alignment);
        Assert.Equal("HTML-COLUMN-END", table.Literal!.Substring(rows[1].Cells[4].Offset, rows[1].Cells[4].Length));
        Assert.EndsWith("\n02\t尾行\t备注\t保留制表符与行序\t42", table.Literal);
        Assert.Equal("#安装说明", table.Inlines[rows[1].Cells[2].FirstSpan].Link);
        Assert.Equal(32, table.Inlines[rows[1].Cells[1].FirstSpan].Width);
        Assert.Equal(3, Spans(doc).Count(s => s.Link == "#安装说明" && s.Text == "安装说明"));
    }

    [Fact]
    public void InlineSemanticsRetainOuterActionsAndIgnoreEscapesCodeAndMarkupExamples()
    {
        var doc = Sample();
        var spans = Spans(doc).ToList();
        Assert.Equal(0x2563eb, spans.Single(s => s.Text == "蓝色 span").Html!.Color);
        Assert.Equal(InlineStyle.Mark, spans.Single(s => s.Text == "高亮 mark").Style);
        Assert.Equal(InlineStyle.Sup, spans.Single(s => s.Text == "2" && s.Style.HasFlag(InlineStyle.Sup)).Style);
        Assert.Equal(InlineStyle.Strong | InlineStyle.Emphasis, spans.Single(s => s.Text == "Italic").Style);
        Assert.Equal(InlineStyle.Key, spans.Single(s => s.Text == "Cmd").Style);
        Assert.Contains("可读 & 完整", ReadingPlain.BlockText(Containing(doc, "浅蓝底与强调")));
        Assert.EndsWith("安装说明 混排。\n这里另起一行。", ReadingPlain.BlockText(Containing(doc, "中文🙂")));
        Assert.StartsWith("    if (x < 10) {\n        print(\"<b>保留标签</b>\")",
            Containing(doc, "HTML-PRE-END").Literal);
        Assert.Equal("1. 打开文档", ReadingPlain.BlockText(Containing(doc, "打开文档")));
        Assert.Equal(ReadingBlockKind.Quote, Containing(doc, "一个引用段落").Kind);
        Assert.Equal("只读的影片说明", ReadingPlain.BlockText(Containing(doc, "影片说明")));
        Assert.Equal(4, doc.Blocks.Count(b => b.Kind == ReadingBlockKind.Html));
        Assert.Equal("正文仍应可读，加粗仍应生效。", ReadingPlain.BlockText(doc.Blocks[^1]));
    }

    [Fact]
    public void AuthorColorsPreserveTheirScope()
    {
        var doc = Sample("HTML 颜色.md");
        Assert.DoesNotContain(doc.Blocks, b => b.Kind == ReadingBlockKind.Html);
        var amber = Containing(doc, "琥珀色");
        Assert.Equal(0xfee2b0, amber.Html!.Box!.Background);
        Assert.Equal(0xaf8545, amber.Inlines[0].Html!.Color);
        var cells = Containing(doc, "绿叶与花");
        Assert.Equal(0x8b2547, cells.Rows![1].Cells[0].Background);
        Assert.Equal(0x659f58, cells.Inlines[cells.Rows[1].Cells[1].FirstSpan].Html!.Color);
        Assert.Equal(0x142539, Containing(doc, "海上日出").Html!.Box!.Background);
        Assert.Equal(0x777777, Spans(doc).Single(s => s.Text.Contains("Stone")).Html!.Background);
    }

    [Fact]
    public void OriginalHtmlCanBeCopiedExactlyAcrossMixedLineBreaks()
    {
        const string source = "前文\r\n\r\n<div align='center'>\r\n  <p>A &amp; B</p>\n</div>\r\n\r\n尾 <kbd>A&amp;B</kbd>。";
        var doc = MarkdownReader.Parse(source);
        var range = Containing(doc, "A & B").Html!.Original;
        Assert.Equal("<div align='center'>\r\n  <p>A &amp; B</p>\n</div>", source.Substring(range.Start, range.Length));
        var tag = doc.Blocks[^1].Inlines.Single(s => s.Text == "A&B").Html!.Original!.Value;
        Assert.Equal("<kbd>A&amp;B</kbd>", source.Substring(tag.Start, tag.Length));
    }

    [Fact]
    public void ContextMenuTargetsOneInlineFragmentOrTheCompleteBlock()
    {
        const string raw = "外<kbd>甲</kbd>隔<mark>乙</mark>\r\n\r\n<p title='123'> &amp; </p>";
        var model = MarkdownReader.Parse(raw);
        string? Source(int index, int offset) => HtmlContent.Original(model.Blocks[index], offset)
            is { } range ? raw.Substring(range.Start, range.Length) : null;
        Assert.Null(Source(0, 0));
        Assert.Equal("<kbd>甲</kbd>", Source(0, 1));
        Assert.Null(Source(0, 2));
        Assert.Equal("<mark>乙</mark>", Source(0, 3));
        Assert.Null(Source(0, 4));
        Assert.Equal("<p title='123'> &amp; </p>", Source(1, 0));
    }

    [Fact]
    public void MarkdownInCellKeepsBreakOffsetsAndSurroundingLinks()
    {
        var doc = MarkdownReader.Parse("| A | B |\n|---|---|\n| 1 | <b>X</b><br>Y [Z](test.md) |");
        var block = Assert.Single(doc.Blocks);
        Assert.Equal("A\tB\n1\tX\nY Z", block.Literal);
        Assert.Equal(5, block.Rows![1].Cells[1].Length);
        Assert.Equal("test.md", block.Inlines[^1].Link);
    }

    [Fact]
    public void AdjacentInvalidTagCancelsTheWholeInlineCluster()
    {
        const string raw = "<img src='1.png'> <script>bad</script>";
        var doc = MarkdownReader.Parse("前 " + raw + " 后 [safe](ok.md)");
        Assert.Equal("前 " + raw + " 后 safe", ReadingPlain.BlockText(doc.Blocks[0]));
        Assert.DoesNotContain(Spans(doc), s => s.ImageUrl != null);
        Assert.Equal("ok.md", Spans(doc).Last().Link);
    }

    [Fact]
    public void LiteralCodeNeverInterpretsItsContent()
    {
        var doc = MarkdownReader.Parse("前 <code>**literal** &amp; <img src='no.png'> [missing](no.md)</code> 后");
        Assert.Equal("前 **literal** & <img src='no.png'> [missing](no.md) 后", ReadingPlain.BlockText(doc.Blocks[0]));
        Assert.DoesNotContain(Spans(doc), s => s.ImageUrl != null || s.Link != null);
    }

    [Theory]
    [InlineData("<pre></details></pre>")]
    [InlineData("<code></details></code>")]
    [InlineData("<code><a href='unsafe'>this is not a tag</a></code>")]
    public void RawTextCannotEndAnInvalidContainer(string raw)
    {
        var doc = MarkdownReader.Parse("<details onclick='x'><summary>secret</summary>\n" + raw +
            "\n\n![private](https://img.example.com/a)\n\n</details>\n\n## Normal");
        Assert.Null(FirstPicture.Find(doc));
        Assert.DoesNotContain(Spans(doc), s => s.ImageUrl != null || s.Link != null);
        Assert.Equal("Normal", ReadingPlain.BlockText(doc.Blocks[^1]));
    }

    [Fact]
    public void ALinkAroundAnHtmlImageStillWorksButTwoLinksCannotCompete()
    {
        var doc = MarkdownReader.Parse("前 [<img src='a.png' alt='A'>](read.md) [<a href='a.md'>wrong</a>](b.md)");
        var span = Assert.Single(Spans(doc), s => s.ImageUrl != null);
        Assert.Equal("read.md", span.Link);
        Assert.Equal("A", span.Text);
        Assert.Same(span, Assert.Single(Spans(doc), s => s.Link != null));
    }

    [Fact]
    public void NestedSummaryUsesGlobalIndicesAndDoesNotPrefetch()
    {
        var doc = MarkdownReader.Parse("开头\n\n<details><summary>A</summary>\n\n## Hidden\n\n" +
            "<details open><summary>B</summary>\n\n![图](https://example.com/logo.png)\n\n</details>\n\n</details>\n\n## Visible");
        var outer = doc.Blocks[1].Html!.Summary!;
        var inner = doc.Blocks[3].Html!.Summary!;
        Assert.Equal(1, outer.Summary);
        Assert.Same(outer, inner.Parent);
        Assert.True(inner.InitiallyHidden);
        Assert.Equal(5, outer.Limit);
        Assert.Equal(5, inner.Limit);
        Assert.Equal("Visible", Assert.Single(OutlineIndex.Create(doc).Entries).Title);
        Assert.Null(FirstPicture.Find(doc));
    }
}
