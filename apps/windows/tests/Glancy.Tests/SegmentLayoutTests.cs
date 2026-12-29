using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class SegmentLayoutTests
{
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
