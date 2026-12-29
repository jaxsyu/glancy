using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public class TitleLayoutTests
{
    [Theory]
    [InlineData(360, 48, false, false, false)]
    [InlineData(415, 48, false, false, false)]
    [InlineData(416, 48, true, false, false)]
    [InlineData(555, 48, true, false, false)]
    [InlineData(556, 52, true, false, true)]
    [InlineData(740, 52, true, false, true)]
    [InlineData(741, 52, true, true, true)]
    public void MarkdownAlwaysKeepsAa(int width, int height, bool find, bool external, bool arrow)
    {
        var layout = TitleLayout.For(width, false, false);
        Assert.True(layout.Name && layout.Scale && layout.Outline);
        Assert.Equal(height, layout.Height);
        Assert.Equal((find, external, arrow), (layout.Find, layout.External, layout.Arrow));
        Assert.Equal(43, TitleLayout.For(width, false, true).Height);
    }

    [Fact]
    public void PdfYieldsToPageControlFirst()
    {
        foreach (var width in new[] { 360, 430, 431, 575, 576, 685, 686, 850, 851 })
        {
            var layout = TitleLayout.For(width, true, false);
            Assert.Equal(width > 430, layout.Outline);
            Assert.Equal(width > 575, layout.Name && layout.Find);
            Assert.Equal(width > 685, layout.Scale);
            Assert.Equal(width > 850, layout.External);
        }
    }
}
