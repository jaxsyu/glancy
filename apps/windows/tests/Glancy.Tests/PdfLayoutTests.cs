using Glancy.Pdf;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfLayoutTests
{
    private static readonly PageSize[] Mixed = [new(560, 790), new(790, 560), new(612, 792)];

    [Theory]
    [InlineData(560, 853)]
    [InlineData(2400, 390)]
    [InlineData(120, 930)]
    public void PinningTheActualFitNeverRoundsOrMovesThePage(double width, double window)
    {
        var layout = new PdfLayout([new((float)width, 5000)]);
        layout.Place(PdfLocation.Start(0, new(PageMode.Width)), window, 610);
        layout.Scroll(0, 121);
        double exact = layout.Scale;
        var top = layout.Y;
        layout.Place(layout.Capture() with { Zoom = layout.FixedZoom }, window, 610);
        Assert.Equal(PageMode.Custom, layout.Zoom.Mode);
        Assert.Equal(exact, layout.Scale);
        Assert.Equal(top, layout.Y, 6);
        layout.Place(layout.Capture(), window + 100, 610);
        Assert.Equal(exact, layout.Scale);
        Assert.True(layout.Capture().Save(@"C:\sample.pdf").Valid());
        layout.Place(layout.Capture() with { Zoom = new(PageMode.Width) }, window + 100, 610);
        Assert.NotEqual(exact, layout.Scale);
    }

    [Fact]
    public void UpperMatchAvoidsTheFloatingSearchBarEvenAtMinimumSize()
    {
        var pages = new PdfLayout(Mixed);
        pages.Place(PdfLocation.Start(0, new(PageMode.Page)), 360, 272);
        var hit = new PdfRect(40, 47, 130, 66);
        pages.Reveal(0, hit);
        Assert.True(pages.UnderFinder(0, hit, 350));
        pages.Place(PdfLocation.Start(0, new(PageMode.Width)), 920, 658);
        Assert.False(pages.UnderFinder(0, hit, 350));
        Assert.True(pages.UnderFinder(0, new(460, 8, 510, 24), 350));
    }

    [Fact]
    public void WidthPageAndCustomRespectRotatedSizesAndTheOriginalLocation()
    {
        var pages = new PdfLayout(Mixed);
        pages.Place(PdfLocation.Start(0, new(PageMode.Width)), 920, 658);
        Assert.Equal(158, pages.Percent);
        Assert.Equal(19d, pages.Sheet(0).Left - pages.X, 4);
        Assert.Equal(19d, pages.Sheet(0).Top - pages.Y, 4);
        pages.Scroll(pages.X, 332);
        var at = pages.Capture();
        pages.Place(at, 580, 630);
        Assert.Equal(at.Y, pages.Capture().Y, 5);
        pages.GoTo(1);
        Assert.Equal(1, pages.Current);
        Assert.Equal(542d, pages.Sheet(1).Width, 4);
        pages.Place(pages.Capture() with { Zoom = new(PageMode.Page) }, 920, 498);
        Assert.Equal(460d, pages.Sheet(1).Height, 5);
        pages.Place(at with { Zoom = PdfZoom.ManualScale(2) }, 920, 710);
        pages.Place(pages.Capture(), 450, 480);
        Assert.Equal(200, pages.Percent);
        Assert.Equal(at.Y, pages.Capture().Y, 5);
        pages.GoTo(2, new(560, 200));
        Assert.True(pages.Viewport.Contains(pages.Sheet(2).Left + 1120, pages.Sheet(2).Top + 400));
        Assert.Equal(.25, PdfZoom.ManualScale(.05).Manual);
        Assert.Equal(4, PdfZoom.ManualScale(10).Manual);
    }

    [Fact]
    public void DropMissingTargetToLastPageAndPersistOnlyValidCoordinates()
    {
        var pages = new PdfLayout(Enumerable.Repeat(Mixed[0], 40).ToArray());
        var target = new PdfLocation(41, 365, .4, new(PageMode.Custom, 1.5));
        var saved = target.Save("fiction.pdf");
        Assert.True(saved.Valid());
        Assert.Equal(target, PdfLocation.From(saved));
        Assert.Null(PdfLocation.From(saved with { Scale = 6 }));
        Assert.Null(PdfLocation.From(saved with { Y = double.NaN }));
        pages.Place(target, 580, 565);
        Assert.Equal(39, pages.Current);
        Assert.Equal(0, pages.Capture().Y);
        Assert.Equal(150, pages.Percent);
        pages.Scroll(0, double.PositiveInfinity);
        Assert.Equal(pages.MaxY, pages.Y);
        pages.Scroll(0, double.NegativeInfinity);
        Assert.Equal(0, pages.Current);
        Assert.Equal(0, pages.Y);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ManualZoomCannotScrollOffTheSideOfANarrowerPage(int edge)
    {
        var pages = new PdfLayout([new(1200, 800), new(600, 800)]);
        pages.Place(PdfLocation.Start(0, PdfZoom.ManualScale(4)), 800, 600);
        pages.GoTo(0);
        pages.Scroll(edge * pages.MaxX, 0);
        pages.Scroll(pages.X, pages.Sheet(1).Top);
        Assert.Equal(1, pages.Current);
        Assert.NotEmpty(PdfTile.Visible(1, pages.Sheet(1), pages.Viewport, 1));
        Assert.Equal(edge == 0 ? 19 : 800 - 19,
            (edge == 0 ? pages.Sheet(1).Left : pages.Sheet(1).Right) - pages.X, 4);
    }

    [Fact]
    public void HorizontalBarTracksCurrentPageEvenWhenOtherPagesAreWider()
    {
        var pages = new PdfLayout([new(1200, 800), new(600, 800)]);
        pages.Place(PdfLocation.Start(1, PdfZoom.ManualScale(4)), 800, 600);
        foreach (var x in new[] { 0, pages.MaxX })
        {
            pages.Scroll(x, pages.Y);
            Assert.NotEmpty(PdfTile.Visible(1, pages.Sheet(1), pages.Viewport, 1));
        }
        pages.Place(PdfLocation.Start(1, new(PageMode.Width)), 800, 600);
        Assert.Equal(0d, pages.MaxX, 5);
    }

    [Fact]
    public void RevealsFullRotatedFindRangeWhenItFits()
    {
        var pages = new PdfLayout(Mixed);
        pages.Place(PdfLocation.Start(1, PdfZoom.ManualScale(4)), 800, 600);
        pages.Reveal(1, new(180, 220, 208, 345));
        Assert.True(pages.Viewport.Contains(pages.Sheet(1).Left + 180 * 4, pages.Sheet(1).Top + 220 * 4));
        Assert.True(pages.Viewport.Contains(pages.Sheet(1).Left + 208 * 4, pages.Sheet(1).Top + 345 * 4));
    }

    [Fact]
    public void AtBoundsAndIncomingLandscapePageStayStable()
    {
        var pages = new PdfLayout(Mixed);
        pages.Place(PdfLocation.Start(0, new(PageMode.Width)), 850, 620);
        var start = pages.Sheet(1).Top;
        double scale = pages.Scale;
        pages.Scroll(0, start - 150);
        Assert.Equal(1, pages.Current);
        Assert.Equal((620 * .35 - 150) / scale, pages.Local(1, 0, 620 * .35).Y, 4);
        Assert.Equal(812, pages.Sheet(1).Width, 4);
        pages.Scroll(pages.X, pages.MaxY);
        Assert.Equal(2, pages.Current);
        Assert.Equal(pages.MaxY, pages.Y);
        pages.Scroll(pages.X, 0);
        Assert.Equal(0, pages.Current);
        Assert.Equal(0, pages.Y);
    }

    [Theory]
    [InlineData(1, 1.68)]
    [InlineData(1.25, 1.68)]
    [InlineData(1.5, 1.68)]
    [InlineData(1.75, 3.75)]
    [InlineData(2, 4)]
    public void EveryVisibleTileMapsOneToOneAfterFractionalScroll(double dpi, double zoom)
    {
        var pages = new PdfLayout(Enumerable.Repeat(new PageSize(560, 790), 44).ToArray());
        pages.Place(PdfLocation.Start(41, PdfZoom.ManualScale(zoom)), 920, 658);
        pages.Scroll(pages.X, pages.Y + 273.24);
        var at = pages.Capture();
        var sheet = pages.RasterSheet(41, dpi);
        var visible = PdfTile.Visible(41, sheet, pages.Viewport, dpi).ToArray();
        Assert.NotEmpty(visible);
        foreach (var tile in visible)
        {
            var box = tile.Destination(sheet);
            double x = (box.Left - pages.X) * dpi, y = (box.Top - pages.Y) * dpi;
            Assert.Equal(Math.Round(x), x, 6);
            Assert.Equal(Math.Round(y), y, 6);
            Assert.Equal(tile.PixelWidth, box.Width * dpi, 6);
            Assert.Equal(tile.PixelHeight, box.Height * dpi, 6);
        }
        var local = pages.Local(41, sheet.Left - pages.X + sheet.Width * .75, sheet.Top - pages.Y + sheet.Height * .4, sheet);
        Assert.Equal(420, local.X, 6);
        Assert.Equal(316, local.Y, 6);
        Assert.Equal(at, pages.Capture());
    }

    [Fact]
    public void HighDpiRasterIsBoundedByVisibleArea()
    {
        var sheet = new PdfRect(0, 0, 12000, 16000);
        var visible = new PdfRect(5200, 3000, 6120, 3658);
        var tiles = PdfTile.Visible(0, sheet, visible, 2).ToArray();
        Assert.InRange(tiles.Length, 2, 9);
        Assert.All(tiles, tile => Assert.InRange(tile.Bytes, 1L, 4L << 20));
        Assert.Contains(tiles, tile => tile.Destination(sheet).Contains(visible.Left, visible.Top));
        Assert.Contains(tiles, tile => tile.Destination(sheet).Contains(visible.Right, visible.Bottom));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task CroppedRasterEqualsWholePagePixels(int rotation)
    {
        var bytes = PdfSamples.Single(".3 .55 .15 rg 81 100 320 440 re f", rotation);
        await using var book = await PdfBook.Open(bytes, default);
        var full = await book.Render(0, 1224, 1584, default);
        var region = new PdfTile(0, 1224, 1584, 314, 517, 620, 768);
        var clip = await book.Render(region, default);
        Assert.Contains(clip.Bgr32, b => b < 120);
        for (int i = 0; i < clip.Height; ++i)
            Assert.True(clip.Bgr32.AsSpan(i * clip.Width * 4, clip.Width * 4).SequenceEqual(
                full.Bgr32.AsSpan(((region.Top + i) * full.Width + region.Left) * 4, clip.Width * 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => book.Render(region with { Top = 1200 }, default));
    }
}
