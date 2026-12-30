using Glancy.Files;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class DocumentLinkTests
{
    private const string Source = @"D:\notes\main.md";

    [Theory]
    [InlineData("./资料/报告.pdf#page=42", @"D:\notes\资料\报告.pdf", null, 42)]
    [InlineData("../2026/a%20b%23c.PDF#page%3D02", @"D:\2026\a b#c.PDF", null, 2)]
    [InlineData("../资料/报告.pdf", @"D:\资料\报告.pdf", null, null)]
    [InlineData("./%E9%9B%AA.md#夜%20读", @"D:\notes\雪.md", "夜 读", null)]
    [InlineData("a%2523.markdown#cafe%CC%81", @"D:\notes\a%23.markdown", "cafe\u0301", null)]
    [InlineData("a%23page=2.pdf", @"D:\notes\a#page=2.pdf", null, null)]
    public void SeparatesFragmentBeforeSingleDecode(string input, string expected, string? heading, int? page) =>
        Assert.Equal(new(LinkKind.Document, expected, heading, page), DocumentLink.Parse(Source, input));

    [Theory]
    [InlineData("page=")]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("page=４２")]
    [InlineData("page=+42")]
    [InlineData("page=%2042")]
    [InlineData("page=2147483648")]
    [InlineData("page=42?foo")]
    [InlineData("page=1&zoom=200")]
    public void BadPagesCannotSilentlyReuseThePreviousTarget(string value) =>
        Assert.Equal(LinkKind.InvalidPage, DocumentLink.Parse(Source, "a.pdf#" + value).Kind);

    [Theory]
    [InlineData("https://user@example.invalid")]
    [InlineData("https://@example.invalid")]
    [InlineData("http://local%2f:80")]
    [InlineData("mailto:user@example.invalid")]
    [InlineData("file:///D:/notes/a.pdf")]
    [InlineData("D:/a.pdf")]
    [InlineData("%2f%2foutside/a.pdf")]
    [InlineData("a%5Cb.pdf")]
    [InlineData("../../a.md")]
    [InlineData("a/../aux.md")]
    [InlineData("a%3ab.md")]
    [InlineData("a%00.md")]
    [InlineData("a%ff.md")]
    [InlineData("a%2z.md")]
    [InlineData("a%E2%80%AE.md")]
    [InlineData("a.md#")]
    [InlineData("a.md#a#b")]
    [InlineData("a.pdf#zoom=2")]
    [InlineData("a.md?arg")]
    [InlineData("a//b.md")]
    [InlineData("a/..")]
    [InlineData("a.png#page=2")]
    public void RejectsAmbiguousAndNonLocalDocuments(string input) =>
        Assert.Equal(LinkKind.Blocked, DocumentLink.Parse(Source, input).Kind);

    [Fact]
    public void KeepsStructuredLinksAndTextWithoutInvokingTheTarget()
    {
        var doc = MarkdownReader.Parse("[**查看**报告](./资料/报告.pdf#page=42) [![示意图](a.png)](#回到开头)\n\n" +
            "|链接|\n|---|\n|[查看](../b.md#文)|");
        var spans = doc.Blocks.SelectMany(b => b.Inlines).Where(s => s.Link != null).ToArray();
        Assert.Equal(["查看", "报告", "示意图", "查看"], spans.Select(s => s.Text));
        Assert.All(spans[..2], s => Assert.Equal(42, DocumentLink.Parse(Source, s.Link).Page));
        Assert.Equal("a.png", spans[2].ImageUrl);
        Assert.Equal(new(LinkKind.Heading, Source, "回到开头"), DocumentLink.Parse(Source, spans[2].Link));
        Assert.Equal(new(LinkKind.Document, @"D:\b.md", "文"), DocumentLink.Parse(Source, spans[3].Link));
    }

    [Fact]
    public void ExposesCanonicalWebAddressAndKeepsAttachmentsOutOfReader()
    {
        Assert.Equal(new(LinkKind.Web, "https://xn--fsq.invalid/a%20b"),
            DocumentLink.Parse(Source, "https://例.invalid:443/a b"));
        Assert.Equal(new(LinkKind.Attachment, @"D:\src\file.cs"), DocumentLink.Parse(Source, "../src/file.cs"));
        Assert.Equal(LinkKind.Attachment, DocumentLink.Parse(Source, "x.exe").Kind);
    }
}