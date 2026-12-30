using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class SegmentTests
{
    [Fact]
    public void ConsecutiveHiddenBlocksShareOneRootOnAppendTrimAndPrepend() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("<details><summary>Start</summary>\n\n" +
            string.Concat(Enumerable.Repeat("hidden\n\n", 200)) + "</details>\n\n## Next\n\nEnd");
        var folds = new HtmlFolds();
        var resources = new InlineResources(null, Folds: folds);
        var bound = SegmentBlocks.CreateRange(model, resources, 0, model.Blocks.Count);
        var group = model.Blocks[0].Html!.Summary!;
        Assert.Equal(4, bound.Document.Blocks.Count);
        Assert.Same(bound.RootAt(1), bound.RootAt(200));
        SegmentBlocks.SetRange(bound, model, resources, 20, 140);
        Assert.Single(bound.Document.Blocks.Cast<System.Windows.Documents.Block>());
        SegmentBlocks.SetRange(bound, model, resources, 0, 202);
        Assert.Equal(3, bound.Document.Blocks.Count);
        Assert.Same(bound.RootAt(1), bound.RootAt(200));
        var title = bound.RootAt(0);
        folds.Set(group, true);
        SegmentBlocks.SetRange(bound, model, resources, 0, 21);
        Assert.True(bound.UpdateVisibility(model, resources));
        Assert.Equal(21, bound.Document.Blocks.Count);
        Assert.Same(title, bound.RootAt(0));
        folds.Set(group, false);
        Assert.True(bound.UpdateVisibility(model, resources));
        Assert.Equal(2, bound.Document.Blocks.Count);
        SegmentBlocks.SetRange(bound, model, resources, 200, 203);
        Assert.Equal(3, bound.Document.Blocks.Count);
        SegmentBlocks.SetRange(bound, model, resources, 202, 203);
        Assert.Single(bound.Document.Blocks.Cast<System.Windows.Documents.Block>());
    });

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(95, 100000, false)]
    [InlineData(96, 65535, false)]
    [InlineData(96, 65536, true)]
    [InlineData(191, 300, false)]
    [InlineData(192, 300, true)]
    public void SmallDocumentsKeepNativeFlow(int blocks, int characters, bool expected) =>
        Assert.Equal(expected, SegmentRange.BenefitsFromWindow(blocks, characters));

    [Fact]
    public void ReopeningOnBothSidesOfTheThresholdUsesTheCurrentTextOnly()
    {
        var section = string.Concat(Enumerable.Range(0, 191).Select(i => $"Block {i}\n\n"));
        Assert.Null(SegmentHeights.Prepare(MarkdownReader.Parse(section), default));
        var next = MarkdownReader.Parse(section + "Last");
        var index = Assert.IsType<SegmentHeights>(SegmentHeights.Prepare(next, default));
        index.SetWidth(704);
        var bottom = SegmentRange.Around(index, next.Blocks.Count, 191, 710);
        Assert.True(bottom.Contains(191));
        Assert.False(bottom.Contains(0));
        Assert.Equal(next.Blocks.Count, bottom.Limit);
        Assert.InRange(bottom.Count, 1, SegmentRange.SideLimit + 1);
        Assert.Null(SegmentHeights.Prepare(MarkdownReader.Parse(section), default));
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.Throws<OperationCanceledException>(() => SegmentHeights.Prepare(next, stopped.Token));
    }

    private static SegmentHeights Heights(int count)
    {
        var blocks = Enumerable.Range(0, count).Select(i => new ReadingBlock(
            ReadingBlockKind.Paragraph, Array.Empty<InlineSpan>(), default,
            Literal: new string('字', 1 + i % 180))).ToArray();
        return new SegmentHeights(new ReadingDocument("", blocks));
    }

    [Fact]
    public void LocalMaximumAndLocalTailCannotProveGlobalEnd()
    {
        var empty = Heights(0);
        Assert.Equal(-1, SegmentTarget.At(empty, 0).Block);
        Assert.False(SegmentRange.Around(empty, 0, 0, 600).ShowsEnd(0, true, true));
        var heights = Heights(1000);
        var start = SegmentRange.Around(heights, 1000, 0, 600);
        Assert.Equal(0, start.First);
        Assert.False(start.ShowsEnd(1000, true, true));
        var end = SegmentRange.Around(heights, 1000, heights.Find(heights.Total), 600);
        Assert.Equal(1000, end.Limit);
        Assert.False(end.ShowsEnd(1000, false, true));
        Assert.False(end.ShowsEnd(1000, true, false));
        Assert.True(end.ShowsEnd(1000, true, true));
    }

    [Fact]
    public void EstimatesNeverRelocateAFrozenDragAndMeasurementsExpireOnReflow()
    {
        var heights = Heights(500);
        heights.SetWidth(750);
        var top = heights.Top(250);
        Assert.True(heights.Measure(1, heights.Height(1) + 88.125));
        Assert.Equal(top + 88.125, heights.Top(250), 6);
        Assert.True(heights.IsMeasured(1));
        heights.SetWidth(750);
        Assert.Equal(1, heights.MeasuredCount);
        var y = heights.Top(250) + heights.Height(250) * .25;
        var target = SegmentTarget.At(heights, y);
        Assert.Equal(250, target.Block);
        Assert.Equal(.25, target.Fraction, 6);
        heights.Freeze();
        heights.SetWidth(380);
        Assert.False(heights.Measure(0, 2000));
        Assert.Equal(target, SegmentTarget.At(heights, y));
        heights.Thaw();
        Assert.Equal(0, heights.MeasuredCount);
        Assert.False(heights.IsMeasured(1));
        Assert.True(heights.Top(250) > top);
        Assert.False(heights.Measure(0, double.NaN));
        for (var i = 0; i < 500; i++)
            Assert.Equal(i, heights.Find(heights.Top(i)));
    }

    [Fact]
    public void ReadingBothWaysRetiresDistantBlocksExceptWhilePinned()
    {
        var heights = Heights(1000);
        var range = SegmentRange.Around(heights, 1000, 0, 600);
        var transitions = 0;
        foreach (var i in Enumerable.Range(0, 1000).Concat(Enumerable.Range(0, 1000).Reverse()))
        {
            Assert.True(range.Contains(i));
            var offset = heights.Top(i) - heights.Top(range.First);
            var maximum = heights.Top(range.Limit) - heights.Top(range.First) - 600;
            if (!range.NearEdge(1000, offset, maximum, 600))
                continue;
            var next = SegmentRange.Around(heights, 1000, i, 600);
            if (next == range)
                continue;
            transitions++;
            var pinned = next.Retain(range, true);
            Assert.True(pinned.Contains(range.First) && pinned.Contains(range.Limit - 1));
            range = next.Retain(pinned, false);
            Assert.InRange(range.Count, 1, 2 * SegmentRange.SideLimit + 1);
            Assert.True(range.Contains(i));
        }
        Assert.True(transitions > 10);
        Assert.Equal(0, range.First);
    }

    [Fact]
    public void InputCancelsQueuedPrependAndTailCorrections()
    {
        var position = new ReadingPosition();
        position.Commit(false, null);
        var pending = new RestoreRequest(position, Destination.Character);
        Assert.True(pending.TryQueue());
        position.Intervene();
        Assert.False(pending.TryEnter(position, true));
        position.BeginVerticalDrag();
        position.TrackVerticalDrag(5000, 5000);
        position.EndVerticalDrag(false);
        var end = position.EndTarget!;
        Assert.True(end.TryQueue());
        position.Intervene();
        Assert.False(end.TryEnter(position, true));
        Assert.False(position.FollowEnd);
    }

    [Fact]
    public void OverlappingWindowsKeepGlobalMarksAndExactSelection() => StaTest.RunSta(() =>
    {
        var doc = MarkdownReader.Parse("零\n\n一\n\n前甲e\u0301🌿\n\n乙后\n\n四\n\n五");
        var view = SegmentBlocks.CreateRange(doc, null, 2, 4);
        var first = view.BlockRoots[0];
        var a = SelectionCopy.PointerAt(first, 1)!;
        var b = SelectionCopy.PointerAt(view.RootAt(3), 1)!;
        var selection = new TextRange(b, a);
        var hit = LocationMatcher.Capture(doc, 7, 2, 1, 80, 28);
        Assert.Equal("一", hit.Prefix);
        Assert.Equal("乙后", hit.Suffix);
        foreach (var (left, right) in new[] { (2, 4), (1, 6), (2, 5), (0, 4) })
        {
            SegmentBlocks.SetRange(view, doc, null, left, right);
            Assert.Same(first, view.RootAt(2));
            Assert.True(ReadingViewport.SameCharacter(a, hit));
            Assert.Equal("甲e\u0301🌿\n乙", SelectionCopy.FromSelection(doc, selection));
            Assert.Equal(Enumerable.Range(left, right - left),
                view.Document.Blocks.Cast<Block>().Select(root => ((ReadingMark)root.Tag).BlockIndex));
        }
    });

    [Fact]
    public void DistantJumpDropsOldOverflowEntries() => StaTest.RunSta(() =>
    {
        var doc = MarkdownReader.Parse("零\n\n```\nwide\n```\n\n二\n\n三\n\n四");
        var view = SegmentBlocks.CreateRange(doc, null, 1, 3);
        view.FitBlocks(1, null);
        Assert.IsType<BlockUIContainer>(view.RootAt(1));
        SegmentBlocks.SetRange(view, doc, null, 3, 5);
        Assert.Empty(view.SizedBlocks);
        Assert.False(view.Contains(1));
        SegmentBlocks.SetRange(view, doc, null, 0, 2);
        Assert.Equal(1, Assert.Single(view.SizedBlocks).Index);
        view.FitBlocks(500, null);
        Assert.IsType<Paragraph>(view.RootAt(1));
    });
}
