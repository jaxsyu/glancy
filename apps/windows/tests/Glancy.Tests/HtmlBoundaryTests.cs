using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class HtmlBoundaryTests
{
    [Theory]
    [InlineData("<div onclick='x'>", "</div>")]
    [InlineData("<div><script>bad</script>", "</div>")]
    [InlineData("<details open onclick='x'><summary>secret</summary>", "</details>")]
    [InlineData("<div title='</div>' onclick='x'>", "</div>")]
    [InlineData("<div>", "</span>")]
    public void BlankLinesAndCodeCannotExposeActionsFromAnInvalidWrapper(string open, string close)
    {
        string source = open + "\n\n~~~html\n</div>\n~~~\n\n[local](note.md) ![net](https://img.example.com/a)\n\n"
            + close + "\n\n## Outside\n\n[normal](safe.md)";
        var doc = MarkdownReader.Parse(source);
        var first = doc.Blocks[0];
        Assert.Equal(ReadingBlockKind.Html, first.Kind);
        Assert.Contains("![net]", first.Literal);
        Assert.Contains("[local]", first.Literal);
        Assert.Empty(first.Inlines);
        Assert.Null(FirstPicture.Find(doc));
        Assert.Equal("safe.md", doc.Blocks[^1].Inlines.Single().Link);
    }

    [Theory]
    [InlineData("<!-- </details> -->")]
    [InlineData("<!--\n\n</details>\n\n-->")]
    [InlineData("<!-- dangling </details>")]
    [InlineData("<![CDATA[ </details> ]]>")]
    [InlineData("<script>const close = '</details>';</script>")]
    [InlineData("<style>/* </details> */</style>")]
    [InlineData("<style>/* </details> */</style  >")]
    public void OnlyStructuralEndTagsCanReleaseResources(string misleading)
    {
        var doc = MarkdownReader.Parse("<details><summary>摘要</summary>\n" + misleading +
            "\n\n![secret](https://img.example.com/a) [local](unsafe.md)\n\n</details>\n\n## Outside\n\n[normal](outside.md)");
        Assert.Null(FirstPicture.Find(doc));
        Assert.DoesNotContain(doc.Blocks.SelectMany(b => b.Inlines),
            s => s.Link == "unsafe.md" || s.ImageUrl != null);
        if (!misleading.StartsWith("<!-- dangling", StringComparison.Ordinal))
        {
            Assert.Equal("outside.md", doc.Blocks[^1].Inlines.Single().Link);
            Assert.Equal(ReadingBlockKind.Heading, doc.Blocks[^2].Kind);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OversizedTagDoesNotReleaseNestedActions(bool separate)
    {
        string name = new('a', 65);
        string spacer = separate ? "\n\n" : "";
        var doc = MarkdownReader.Parse($"{(separate ? "" : "前 ")}<{name}>{spacer}" +
            $"![图](https://img.example.com/a) [链接](note.md){spacer}</{name}>\n\n## Safe");
        Assert.Null(FirstPicture.Find(doc));
        Assert.DoesNotContain(doc.Blocks.SelectMany(b => b.Inlines), s => s.ImageUrl != null || s.Link != null);
        Assert.Equal("Safe", ReadingPlain.BlockText(doc.Blocks[^1]));
    }

    [Theory]
    [InlineData("code", false)]
    [InlineData("code", true)]
    [InlineData("pre", true)]
    public void NestedLiteralTagDoesNotReleaseNestedActions(string name, bool separate)
    {
        string spacer = separate ? "\n\n" : "";
        var doc = MarkdownReader.Parse($"{(separate ? "" : "前 ")}<{name}>示例 <{name}>x</{name}>{spacer}" +
            $"![图](https://img.example.com/a) [链接](note.md){spacer}</{name}>\n\n## Safe\n\n[正常](ok.md)");
        Assert.Null(FirstPicture.Find(doc));
        Assert.DoesNotContain(doc.Blocks.SelectMany(b => b.Inlines), s => s.ImageUrl != null || s.Link == "note.md");
        Assert.Equal("ok.md", doc.Blocks[^1].Inlines.Single().Link);
    }

    [Fact]
    public void HiddenFirstReferenceDoesNotAdvanceToTheNextNormalImage()
    {
        var doc = MarkdownReader.Parse("<details><summary>摘要</summary>\n\n![图](https://img.example.com/a)" +
            "\n\n</details>\n\n![后](https://img.example.com/b)");
        Assert.Null(FirstPicture.Find(doc));
        Assert.Equal("https://img.example.com/b", doc.Blocks[^1].Inlines.Single().ImageUrl);
    }

    [Fact]
    public void RejectedInlineMarkupCannotKeepAnActiveChild()
    {
        var doc = MarkdownReader.Parse("text <span style='bad'>[![a](https://img.example.com/a)](target.md)</span>");
        Assert.Null(FirstPicture.Find(doc));
        Assert.All(doc.Blocks.SelectMany(b => b.Inlines), span =>
        {
            Assert.Null(span.ImageUrl);
            Assert.Null(span.Link);
        });
    }
}
