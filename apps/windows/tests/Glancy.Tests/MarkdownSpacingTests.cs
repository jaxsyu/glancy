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
    public void ThumbCanLandInsideAnUnmeasuredGapAndStayThereAfterLayout()
    {
        var plain = string.Join("\n\n", Enumerable.Repeat("line", 400));
        var model = MarkdownReader.Parse(plain.Insert(200 * 6, new string('\n', 160)));
        var heights = Assert.IsType<SegmentHeights>(SegmentHeights.Prepare(model, default));
        const double line = 17 * 1.79, gap = 160 * line;
        var start = heights.Top(200);
        var middle = start + gap / 2;
        var target = SegmentTarget.At(heights, middle);
        Assert.Equal(200, target.Block);
        var mounted = SegmentRange.Around(heights, 400, target.Block, 640);
        Assert.True(mounted.Contains(199) && mounted.Contains(201));
        double step = line + 17 * .83;
        double top = heights.LayoutTop(200, start + gap, line);
        double next = heights.LayoutTop(201, start + gap + step, line);
        Assert.Equal(start, top, 6);
        Assert.Equal(middle, top + (next - top) * target.Fraction, 6);
        heights.Measure(199, top - heights.Top(199));
        heights.Measure(200, next - top);
        Assert.Equal(start, heights.Top(200), 6);
        Assert.Equal(start + gap + step, heights.Top(201), 6);
        Assert.Equal(target.Fraction, SegmentTarget.At(heights, middle).Fraction, 6);
    }

    [Fact]
    public void AFragmentStartingWithEmbeddedMarkdownKeepsItsOuterGapOnce()
    {
        var model = MarkdownReader.Parse("A\n\n\n<div>\n\nB\n\nC\n\n</div>\n\n\n\nD");
        Assert.Equal(["A", "B", "C", "D"], model.Blocks.Select(ReadingPlain.BlockText));
        Assert.Equal([0, 1, 0, 2], model.Blocks.Select(b => b.ExtraLinesBefore));
        var inside = MarkdownReader.Parse("A\n\n\n<div>\n\nB\n\n\n\nC\n\n</div>\n\nD");
        Assert.Equal([0, 1, 2, 0], inside.Blocks.Select(b => b.ExtraLinesBefore));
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
