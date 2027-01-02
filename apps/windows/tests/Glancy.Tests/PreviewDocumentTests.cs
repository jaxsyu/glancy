using System.IO;
using System.Text;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class PreviewDocumentTests
{
    private static PreviewDocument Read(string source) => PreviewDocument.Read(Encoding.UTF8.GetBytes(source), default);

    [Fact]
    public void ReusesReadingStructureWithoutResolvingPicturesOrLinks()
    {
        var input = Read("\uFEFF# 夜读\n\n- [x] 清单\n\n> 引用\n\n~~~cs\nx\n~~~\n\n" +
            "| A | B |\n| --- | --- |\n| 中 | 文 |\n\n![alt](../file.png)\n\n$y=2$");
        Assert.False(input.Partial);
        Assert.Null(input.Raw);
        Assert.Equal([ReadingBlockKind.Heading, ReadingBlockKind.ListItem, ReadingBlockKind.Quote,
            ReadingBlockKind.FencedCode, ReadingBlockKind.Table, ReadingBlockKind.Image, ReadingBlockKind.Paragraph],
            input.Model.Blocks.Select(b => b.Kind));
        Assert.Equal("alt", Assert.Single(input.Model.Blocks[^2].Inlines).Text);
        Assert.Equal("y=2", FormulaMarkup.Source(Assert.Single(input.Model.Blocks[^1].Inlines)));
        Assert.Empty(Read("").Model.Blocks);
    }

    [Theory]
    [InlineData("~~~cpp\nnot done")]
    [InlineData("- first\n- second\n- third")]
    [InlineData("|A|B|\n|---|---|\n|x|y|\n|z|")]
    [InlineData("> first\n> quote")]
    [InlineData("$$\nx\n\ny\n\nz")]
    [InlineData("<details>\n<summary>Title</summary>\n\nfirst\n\nsecond")]
    public void APartialSubtreeIsNeverPublished(string tail)
    {
        var input = MarkdownReader.Parse("# first\n\n" + tail, incompleteTail: true);
        Assert.Equal("first", ReadingPlain.BlockText(Assert.Single(input.Blocks)));
        Assert.True(MarkdownReader.Parse("# first\n\n" + tail).Blocks.Count > 1);
    }

    [Fact]
    public void BoundsStreamBytesLinesAndObjectCostsIndependently()
    {
        string header = "# hello\n\n";
        var input = Read(header + new string('a', PreviewDocument.ByteLimit - header.Length - 2) + "📖");
        Assert.True(input.Partial);
        Assert.Equal("hello", ReadingPlain.BlockText(Assert.Single(input.Model.Blocks)));
        var lines = Read(header + "~~~\r\n" + new string('\r', 32770) + "~~~");
        Assert.True(lines.Partial);
        Assert.Single(lines.Model.Blocks);
        var dense = Read(string.Concat(Enumerable.Repeat("one\n\ntwo\n\n", 1200)));
        Assert.True(dense.Partial);
        Assert.InRange(dense.Model.Blocks.Count, 1, 1200);
        var raw = Read(new string('a', 16383) + "📖" + new string('x', 300000));
        Assert.True(raw.Partial);
        Assert.Equal(16383, raw.Raw!.Length);
        Assert.Empty(raw.Model.Blocks);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    public void StopsBeforeLine32769EvenWithoutATrailingLineBreak(string newline)
    {
        var first = "# Start" + string.Concat(Enumerable.Repeat(newline, 32767)) + "# Last" + newline;
        Assert.False(Read(first).Partial);
        var extra = Read(first + "![over](https://example.org/over.png)");
        Assert.True(extra.Partial);
        Assert.DoesNotContain(extra.Model.Blocks.SelectMany(b => b.Inlines), i => i.ImageUrl != null);
    }

    [Fact]
    public void AShortImageAddressDoesNotHideAnOversizedAlternative()
    {
        var input = Read("![" + new string('a', 300000) + "](x)");
        Assert.True(input.Partial);
        Assert.InRange(input.Raw!.Length, 1, 16384);
        Assert.Empty(input.Model.Blocks);
    }

    [Fact]
    public void InvalidTailOnlyExposesLiteralTextAndDensePicturesAreBounded()
    {
        const string text = "# 中文\n\n![a](https://example.org/a.png)\n";
        var bad = PreviewDocument.Read([.. Encoding.UTF8.GetBytes(text), 0xff], default);
        Assert.True(bad.Partial);
        Assert.Equal(text, bad.Raw);
        Assert.Empty(bad.Model.Blocks);
        var dense = Read("# Heading\n\n" + string.Concat(Enumerable.Repeat("![a](a.png)\n\n", 500)));
        Assert.True(dense.Partial);
        Assert.InRange(dense.Model.Blocks.SelectMany(b => b.Inlines).Count(s => s.ImageUrl != null), 1, 128);
    }

    [Fact]
    public void RejectsBinaryInvalidUtf8AndCancellation()
    {
        Assert.Throws<InvalidDataException>(() => Read("text\0more"));
        Assert.Throws<DecoderFallbackException>(() => PreviewDocument.Read([0xE4, 0xB8], default));
        Assert.Throws<OperationCanceledException>(() =>
            PreviewDocument.Read([], new CancellationToken(canceled: true)));
    }
}
