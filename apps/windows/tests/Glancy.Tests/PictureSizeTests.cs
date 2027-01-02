using Glancy.Files;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class PictureSizeTests
{
    private static readonly RasterInfo Photo = new(RasterFormat.Jpeg, 4000, 2000, 0, 0, 4000, 2000);
    private static readonly InlineSpan Image = new("alt", InlineStyle.None, default, "photo.jpg");

    [Fact]
    public void VisibleImagesTakePriorityOverBothAdjacentScreens()
    {
        Assert.Equal(PictureRange.Visible, PictureSize.Range(-59, 60, 100));
        Assert.Equal(PictureRange.Visible, PictureSize.Range(99, 60, 100));
        Assert.Equal(PictureRange.Nearby, PictureSize.Range(-60, 60, 100));
        Assert.Equal(PictureRange.Nearby, PictureSize.Range(100, 60, 100));
        Assert.Equal(PictureRange.Distant, PictureSize.Range(-161, 60, 100));
        Assert.Equal(PictureRange.Distant, PictureSize.Range(201, 60, 100));
        Assert.Equal(PictureRange.Distant, PictureSize.Range(0, 60, 0));
    }

    [Fact]
    public void DisplayingTheFirstRemotePictureConsumesItsPrefetchForThisEdition()
    {
        var model = MarkdownReader.Parse("![A](//img.example.com/a)\n\n![B](//img.example.com/b)");
        var first = Assert.IsType<FirstPicture>(FirstPicture.Find(model));
        var second = ImageAddress.Parse("", "//img.example.com/b");
        Assert.Same(first, first.AfterDisplay(second));
        Assert.Null(first.AfterDisplay(ImageAddress.Parse("", "https://img.example.com/a")));
        Assert.Equal(first, FirstPicture.Find(model));
    }

    [Fact]
    public void SameSourceCanUpgradeFromTableThumbnailToLargeHighDpiFigure()
    {
        var first = PictureSize.Fit(Image, ReadingBlockKind.Table, 704, 16, Photo);
        Assert.Equal(52.8, first.Width, 5);
        Assert.Equal(53, first.Needed(Photo, 1));
        var later = PictureSize.Fit(Image, ReadingBlockKind.Image, 704, 17, Photo);
        Assert.Equal(new PictureSize(704, 352), later);
        Assert.Equal(1056, later.Needed(Photo, 1.5));
        Assert.Equal(1800, later.Needed(Photo, 3));
        Assert.Equal(new PictureSize(360, 720), PictureSize.Fit(Image, ReadingBlockKind.Image,
            704, 17, Photo with { Orientation = 6 }));
    }

    [Theory]
    [InlineData(160, null, 160, 80)]
    [InlineData(null, 95, 190, 95)]
    [InlineData(160, 95, 160, 80)]
    [InlineData(160, 50, 100, 50)]
    [InlineData(640, 1000, 320, 160)]
    public void SuppliedDimensionsAndColumnRespectIntrinsicAspect(int? w, int? h, double width, double height)
    {
        var box = PictureSize.Fit(Image with { Width = w, Height = h }, ReadingBlockKind.Image, 320, 17, Photo);
        Assert.Equal(width, box.Width, 5);
        Assert.Equal(height, box.Height, 5);
    }

    [Fact]
    public void WaitingPicturesReserveTheColumnWithoutCreatingATallInlineRow()
    {
        Assert.Equal(new PictureSize(704, 212), PictureSize.Fit(Image, ReadingBlockKind.Image, 704, 17, null));
        Assert.Equal(new PictureSize(320, 160), PictureSize.Fit(Image, ReadingBlockKind.Image, 320, 17, null));
        Assert.Equal(new PictureSize(140, 70), PictureSize.Fit(Image with { Width = 140 },
            ReadingBlockKind.Image, 704, 17, null));
        Assert.Equal(new PictureSize(220, 320), PictureSize.Fit(Image with { Width = 220, Height = 450 },
            ReadingBlockKind.Image, 320, 17, null));
        Assert.Equal(42, PictureSize.Fit(Image, ReadingBlockKind.Table, 704, 17, null).Height);
        Assert.Equal(42, PictureSize.Fit(Image, ReadingBlockKind.Paragraph, 320, 17, null).Height);
    }

    [Fact]
    public void ReservesSpaceWithNoPixelsAndNeverRequestsInventedDetail()
    {
        var small = Photo with { Width = 64, Height = 32 };
        var fixedSize = Image with { Width = 208, Height = 104 };
        var box = PictureSize.Fit(fixedSize, ReadingBlockKind.Paragraph, 704, 17, null);
        Assert.Equal(new PictureSize(208, 104), box);
        Assert.Equal(box, PictureSize.Fit(fixedSize, ReadingBlockKind.Paragraph, 704, 17, small));
        Assert.Equal(64, box.Needed(small, 2));
    }
}
