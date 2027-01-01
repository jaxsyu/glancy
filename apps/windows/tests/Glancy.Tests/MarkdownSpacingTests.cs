using System.Text;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class MarkdownSpacingTests
{
    [Fact]
    public void OnlyBlankLinesBetweenBlocksAddSpace()
    {
        var mixed = MarkdownReader.Parse("\n\n# A\r\n \t\r\n\r\n\r\n> B\r\n\r\nC\nD  \nE");
        Assert.Equal([0, 2, 0], mixed.Blocks.Select(b => b.ExtraLinesBefore));
        Assert.Equal("C D\nE", ReadingPlain.BlockText(mixed.Blocks[^1]));
        var fenced = MarkdownReader.Parse("~~~\na\n\n\nb\n~~~\n\n\n- item\n\n\n- next\n\nend");
        Assert.Equal([0, 1, 1, 0], fenced.Blocks.Select(b => b.ExtraLinesBefore));
        Assert.Equal("a\n\n\nb", ReadingPlain.BlockText(fenced.Blocks[0]));
        var rich = MarkdownReader.Parse("Text\n\n\n<div>HTML</div>\n\n\n\n$$\nx\n$$\n\n\nEnd");
        Assert.Equal([0, 1, 2, 1], rich.Blocks.Select(b => b.ExtraLinesBefore));
        Assert.Equal(ReadingBlockKind.Formula, rich.Blocks[2].Kind);
    }

    [Fact]
    public void AListGapAddsOnlyVisualHeightToBothReaders()
    {
        const string list = "1. one\n2. two🙂";
        var normal = MarkdownReader.Parse(list + "\n\nNext");
        var source = list + new string('\n', 8) + "Next\n\n\n";
        var preview = PreviewDocument.Read(Encoding.UTF8.GetBytes(source), default).Model;
        foreach (var model in new[] { MarkdownReader.Parse(source), preview })
        {
            Assert.Equal(ReadingPlain.Slice(normal, 0, 0, 2, 4), ReadingPlain.Slice(model, 0, 0, 2, 4));
            Assert.Equal(Assert.Single(TextSearch.Find(normal, "Next")), Assert.Single(TextSearch.Find(model, "Next")));
            var before = new SegmentHeights(normal);
            var after = new SegmentHeights(model);
            Assert.Equal(6 * 17 * 1.79, after.Total - before.Total, 6);
            before.SetWidth(630, 16, 16 * 2.02);
            after.SetWidth(630, 16, 16 * 2.02);
            Assert.Equal(6 * 16 * 2.02, after.Total - before.Total, 6);
        }
    }
}
