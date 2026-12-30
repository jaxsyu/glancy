using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class TableColumnsTests
{
    [Fact]
    public void KeepDatesAndShortIdentifiersWholeWhileSharingRoomForLongExplanations()
    {
        var columns = new TableColumns(4);
        columns.Add(0, 115, 16, "2026-10-08");
        columns.Add(0, 122, 16, "W-2026-11.02");
        columns.Add(1, 768, 16, "atlas/coast/west/channel/spring-tide/current.json");
        columns.Add(2, 164, 16, "清晨薄雾散开");
        columns.Add(3, 133, 16, "图例与附件", 120);
        double[] widths = new double[4];
        columns.Fit(300, widths);
        Assert.Equal([123d, 104, 104, 121], widths);
        Assert.Equal(452, columns.Minimum);
        columns.Fit(603, widths);
        Assert.Equal(123, widths[0]);
        Assert.True(widths[1] > widths[2]);
        Assert.InRange(widths[3], 121, 134);
        Assert.Equal(603, widths.Sum(), 5);
        var previous = (double[])widths.Clone();
        for (var width = 604; width < 1600; width++)
        {
            columns.Fit(width, widths);
            Assert.Equal(width, widths.Sum(), 4);
            for (var i = 0; i < widths.Length; i++)
                Assert.True(widths[i] >= previous[i] - .0001);
            widths.CopyTo(previous, 0);
        }
    }

    [Fact]
    public void NewMetricsReplaceEarlierPictureDemand()
    {
        var columns = new TableColumns(2);
        columns.Add(0, 135, 15, "图", 135);
        columns.Add(1, 1200, 15, new string('w', 128));
        Assert.Equal(376, columns.Minimum);
        columns.Reset();
        columns.Add(0, 14, 15, "图", 14);
        columns.Add(1, 1200, 15, new string('w', 128));
        Assert.Equal(255, columns.Minimum);
    }

    [Fact]
    public void HugeIdentifierRowsCannotOutgrowThePageBudget()
    {
        var columns = new TableColumns(256);
        for (int i = 0; i < 256; i++) columns.Add(i, 2640, 28.16, new string('W', 96));
        Assert.True(columns.Minimum > 100000);
        columns.LimitMinimum(86000);
        var widths = new double[256];
        columns.Fit(86000, widths);
        Assert.Equal(86000, widths.Sum(), 4);
        Assert.True(columns.Minimum <= 86000);
        Assert.All(widths, x => Assert.True(x >= 9 * 28.16));
    }

    [Theory]
    [InlineData(116, 60, 0, 0)]
    [InlineData(345, 60, 0, 215)]
    [InlineData(345, 56, 0, 100)]
    [InlineData(32, 48, 72, 100)]
    [InlineData(188, 60, 72, 22)]
    [InlineData(125, 310, 0, 120)]
    [InlineData(170, 330, 0, 151)]
    [InlineData(806, 60, 0, 550)]
    public void RevealAccountsForFadesPinsAndNearlyFullWidthHits(double start, double width,
        double pin, double expected) =>
        Assert.Equal(expected, TableColumns.Reveal(start, width, 100, 320, 550, pin, TableColumns.FadeWidth));

    [Theory]
    [InlineData(0, 200, 0, false, true)]
    [InlineData(89, 200, 0, true, true)]
    [InlineData(89, 200, 108, false, true)]
    [InlineData(200, 200, 108, false, false)]
    [InlineData(199.2, 200, 0, true, false)]
    [InlineData(.3, 1, 0, false, false)]
    public void IndicateOnlyClippedTableEdges(double offset, double maximum, double pin, bool left, bool right) =>
        Assert.Equal((left, right), TableColumns.HiddenEdges(offset, maximum, pin));

    [Theory]
    [InlineData(160, 482, 480, 160)]
    [InlineData(160.01, 482, 480, 0)]
    [InlineData(60, 920, 479.9, 0)]
    [InlineData(80, 481, 480, 0)]
    [InlineData(80, 700, 704, 0)]
    public void OnlyPinSmallFirstColumnsWhenOverflowing(double first, double total, double viewport, double pinned) =>
        Assert.Equal(pinned, TableColumns.Pinned(first, total, viewport));
}
