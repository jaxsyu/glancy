using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class SegmentLayoutTests
{
    [Fact]
    public void EachRetryOwnsItsHeightIndexEvenAcrossTheShortDocumentBoundary()
    {
        var longDraft = MarkdownReader.Parse(string.Concat(Enumerable.Repeat("一段\n\n", 200)));
        var replacement = MarkdownReader.Parse("新文\n\n尾段");
        var first = SegmentHeights.Prepare(longDraft, default)!;
        Assert.NotNull(first);
        Assert.True(first.Find(first.Total * .75) >= replacement.Blocks.Count);
        Assert.Null(SegmentHeights.Prepare(replacement, default));
        Assert.NotSame(first, SegmentHeights.Prepare(longDraft, default));
        Assert.Throws<OperationCanceledException>(() => SegmentHeights.Prepare(longDraft, new(true)));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(17)]
    [InlineData(32)]
    public void CodePaddingAndReservedPanelsAreFixedAtEveryZoom(int size)
    {
        var model = MarkdownReader.Parse("~~~csharp\na\nb\n~~~\n\n~~~mermaid\ngraph LR\nA --> B\n~~~\n\n$$a$$\n\n~~~math\nb\n~~~");
        var heights = new SegmentHeights(model);
        heights.SetWidth(530, size, size * 1.79);
        var gap = size * .83;
        Assert.Equal(39 + 15 + 2 * size * .88 * 1.64 + gap, heights.Height(0), 5);
        Assert.Equal(212 + gap, heights.Height(1), 5);
        Assert.Equal(72 + gap, heights.Height(2), 5);
        Assert.Equal(72 + gap, heights.Height(3), 5);
    }

    [Fact]
    public void SearchFromEitherEndHasRoomToPlaceTheHitAtTheSameY()
    {
        const int count = 300;
        const double viewport = 658;
        var document = MarkdownReader.Parse(string.Concat(Enumerable.Range(1, count)
            .Select(i => $"Coast-{i:D3} 早潮\n\n")));
        var heights = new SegmentHeights(document);
        var start = SegmentRange.Around(heights, count, 0, viewport);
        var end = SegmentRange.Around(heights, count, count - 1, viewport);
        Assert.Equal(251, end.First);
        Assert.Equal(49, start.Limit);
        const double y = .34 * viewport;
        const double padding = 24;
        foreach (int index in new[] { 47, 252 })
        {
            double Place(SegmentRange range)
            {
                var next = range.ForNavigation(heights, count, index, viewport);
                double top = heights.Top(next.First);
                double at = heights.Top(index) - top + padding;
                double max = heights.Top(next.Limit) - top + 2 * padding - viewport;
                return at - (ReadingPosition.NextOffset(0, 0, max, viewport, at - y) ?? 0);
            }
            Assert.Equal(y, Place(start), 5);
            Assert.Equal(y, Place(end), 5);
        }
        // A nearby hit with enough context reuses the existing document.
        Assert.Equal(start, start.ForNavigation(heights, count, 4, viewport));
        Assert.Equal(end, end.ForNavigation(heights, count, count - 4, viewport));
    }

    [Fact]
    public void FrozenDragAppliesOnlyLatestReadingTypeOnRelease()
    {
        var heights = new SegmentHeights(MarkdownReader.Parse(new string('黄', 100) + "\n\n乙"));
        var initial = heights.Total;
        heights.Measure(1, 200);
        var measured = heights.Total;
        heights.Freeze();
        Assert.False(heights.SetWidth(400, 30, 60, BodyFace.Song));
        Assert.False(heights.SetWidth(704, 19, 38));
        Assert.Equal(measured, heights.Total);
        Assert.Equal(1, heights.MeasuredCount);
        heights.Thaw();
        Assert.Equal(0, heights.MeasuredCount);
        Assert.True(heights.Total > initial);
        var expected = (3 + 1) * 38 + 2 * .83 * 19;
        Assert.Equal(expected, heights.Total, 6);
        heights.Measure(0, 500);
        Assert.False(heights.SetWidth(704, 19, 38));
        Assert.Equal(1, heights.MeasuredCount);
        Assert.True(heights.SetWidth(704, 19, 38, BodyFace.Kai));
        Assert.Equal(0, heights.MeasuredCount);
        Assert.True(heights.SetWidth(704, 19, 33, BodyFace.Kai));
        Assert.True(heights.Total < expected);
    }

    [Fact]
    public void FoldedPagesDoNotConsumeScrollDistanceOrHideTheFollowingSection()
    {
        var model = MarkdownReader.Parse("<details><summary>Start</summary>\n\n" +
            string.Concat(Enumerable.Repeat("hidden\n\n", 200)) + "</details>\n\n## Next\n\nEnd");
        var heights = new SegmentHeights(model);
        var folds = new HtmlFolds();
        var group = model.Blocks.First().Html!.Summary!;
        Assert.Equal(201, group.Limit);
        Assert.Equal(heights.Top(1), heights.Top(group.Limit));
        Assert.Equal(group.Limit, heights.Find(heights.Top(1)));
        Assert.False(heights.Measure(3, 49));
        Assert.True(SegmentRange.Around(heights, model.Blocks.Count, 0, 600).Contains(group.Limit));
        var initial = heights.Total;
        folds.Set(group, true);
        heights.ApplyFolds(folds);
        Assert.False(SegmentRange.Around(heights, model.Blocks.Count, 0, 600).Contains(group.Limit));
        Assert.True(heights.Measure(3, 49));
        Assert.True(heights.Total > initial);
        folds.Set(group, false);
        heights.ApplyFolds(folds);
        Assert.Equal(0, heights.MeasuredCount);
        Assert.Equal(initial, heights.Total);
        heights.SetWidth(280);
        Assert.Equal(heights.Top(1), heights.Top(group.Limit));
        var suffix = new SegmentHeights(MarkdownReader.Parse("<details><summary>A</summary><p>B</p></details>"));
        Assert.Equal(0, suffix.Find(suffix.Total));
        Assert.Equal(1, SegmentTarget.At(suffix, suffix.Total).Fraction);
    }

    [Fact]
    public void CollapsingDuringThumbDragDoesNotMoveTheDistancesUntilRelease()
    {
        var model = MarkdownReader.Parse("<details open><summary>A</summary><p>B</p></details>\n\nC");
        var heights = new SegmentHeights(model);
        var initial = heights.Total;
        heights.Freeze();
        var folds = new HtmlFolds();
        folds.Set(model.Blocks[0].Html!.Summary!, false);
        heights.ApplyFolds(folds);
        Assert.Equal(initial, heights.Total);
        Assert.True(heights.Height(1) > 0);
        heights.Thaw();
        Assert.True(heights.Total < initial);
        Assert.Equal(0, heights.Height(1));
    }

    [Fact]
    public void InvalidSizesDoNotCorruptCumulativeDistances()
    {
        var heights = new SegmentHeights(MarkdownReader.Parse("甲\n\n乙"));
        var before = heights.Total;
        Assert.False(heights.SetWidth(double.PositiveInfinity));
        Assert.False(heights.SetWidth(465, double.NaN));
        Assert.False(heights.SetWidth(465, 17, -1));
        heights.Thaw();
        Assert.Equal(before, heights.Total);
        Assert.Equal(1, heights.Find(heights.Top(1)));
    }
}
