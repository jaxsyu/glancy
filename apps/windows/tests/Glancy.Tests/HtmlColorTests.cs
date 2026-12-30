using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class HtmlColorTests
{
    [Theory]
    [InlineData(0xfee2b0, 0xaf8545)]
    [InlineData(0x777777, 0x888888)]
    [InlineData(0xafe9b4, 0x659f58)]
    [InlineData(0x091a40, 0xfefefe)]
    [InlineData(0x8b2547, 0x99ccff)]
    [InlineData(0x202225, 0x111111)]
    public void SampleInkStaysReadableWithoutChangingColorsThatAlreadyContrast(int fill, int text)
    {
        foreach (var dark in new[] { false, true })
        {
            var background = HtmlColors.Fill(fill, dark);
            if (!dark) Assert.Equal(fill, background);
            var ink = HtmlColors.Ink(text, background);
            Assert.True(HtmlColors.Contrast(ink, background) >= 4.5);
            if (HtmlColors.Contrast(text, background) >= 4.6) Assert.Equal(text, ink);
        }
    }

    [Fact]
    public void GrayAndSaturatedBackgroundsNeverInvertTheirHueInDarkMode()
    {
        Assert.Equal(21, HtmlColors.Contrast(0, 0xffffff), 10);
        for (int i = 0; i <= 255; i++)
        {
            var color = i * 0x010101;
            var fill = HtmlColors.Fill(color, true);
            Assert.Equal(fill & 255, fill >> 16);
            Assert.True(HtmlColors.Contrast(HtmlColors.Ink(color, color), color) >= 4.5);
        }
        var green = HtmlColors.Fill(0x00ff00, true);
        Assert.True((green >> 8 & 255) > (green & 255));
        Assert.Equal(green & 255, green >> 16);
    }
}
