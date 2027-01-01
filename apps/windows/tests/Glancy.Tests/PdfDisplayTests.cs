using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Pdf;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfDisplayTests
{
    [Fact]
    public void FindEditorAcceptsDocumentZoomWithoutTakingOverNumericEditors()
    {
        StaTest.RunSta(() =>
        {
            var query = new TextBox { Text = "Budget" };
            query.Select(3, 1);
            Assert.Equal(0, ReaderWindow.DocumentZoom(Key.D0, ModifierKeys.Control, query, query));
            Assert.Equal(0, ReaderWindow.DocumentZoom(Key.NumPad0, ModifierKeys.Control, query, query));
            Assert.Equal(1, ReaderWindow.DocumentZoom(Key.OemPlus, ModifierKeys.Control | ModifierKeys.Shift, query, query));
            Assert.Equal(-1, ReaderWindow.DocumentZoom(Key.Subtract, ModifierKeys.Control, query, query));
            Assert.Null(ReaderWindow.DocumentZoom(Key.D0, ModifierKeys.None, query, query));
            Assert.Null(ReaderWindow.DocumentZoom(Key.D0, ModifierKeys.Control, new TextBox(), query));
            Assert.Null(ReaderWindow.DocumentZoom(Key.ImeProcessed, ModifierKeys.Control, query, query));
            Assert.Equal("g", query.SelectedText);
        });
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task FieldInkAtVisibleScaleIsInsideTheValidatedRectangle(bool blue, int scale)
    {
        await using var display = await PdfDisplay.Open(PdfSamples.Simple("6400", supplied: blue), default);
        var target = PdfLocation.Start(0, PdfZoom.ManualScale(scale));
        int width = 612 * scale + 38, height = 792 * scale + 38;
        await display.Prepare(target, new Size(width, height), 1, default);
        var text = Assert.IsType<PdfText>(display.Text(0));
        Assert.EndsWith("6400", text.Value);
        var pixels = new byte[width * height * 4];
        StaTest.RunSta(() =>
        {
            var visual = new DrawingVisual();
            using (var canvas = visual.RenderOpen()) display.Draw(canvas, 0, display.Pages.Sheet(0));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.CopyPixels(pixels, width * 4, 0);
        });
        int ink = 0, first = width;
        for (int y = 19 + 260 * scale; y < 19 + 312 * scale; ++y)
        for (int x = 19 + 40 * scale; x < 19 + 300 * scale; ++x)
        {
            int offset = (y * width + x) * 4;
            if (pixels[offset + 2] > 160) continue;
            Assert.InRange(x, 19 + 60 * scale, 19 + 260 * scale);
            Assert.InRange(y, 19 + 272 * scale, 19 + 302 * scale);
            if (blue) Assert.True(pixels[offset] > pixels[offset + 2]);
            first = Math.Min(first, x);
            ink++;
        }
        int left = 19 + scale * (blue ? 144 : 62);
        Assert.InRange(first, left - 1, left + 3 * scale);
        Assert.True(ink > 15);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public async Task FractionalZoomDoesNotResamplePageInk(double dpi)
    {
        // At 150% the last two bands cross the vertical and horizontal tile seams.
        var bytes = PdfSamples.Single("0 g 72 545 2 96 re f 79 545 2 96 re f 398 545 16 96 re f 240 370 60 28 re f");
        await using var display = await PdfDisplay.Open(bytes, default);
        var location = new PdfLocation(0, 62.7, .5, PdfZoom.ManualScale(1.68));
        await display.Prepare(location, new Size(920, 658), dpi, default);
        var pages = display.Pages;
        var sheet = display.Sheet(0);
        int width = (int)(920 * dpi), height = (int)(658 * dpi);
        int sourceWidth = (int)Math.Round(sheet.Width * dpi);
        int sourceHeight = (int)Math.Round(sheet.Height * dpi);
        var source = await display.Book.Render(0, sourceWidth, sourceHeight, default);
        var pixels = new byte[width * height * 4];
        StaTest.RunSta(() =>
        {
            var visual = new DrawingVisual();
            using (var canvas = visual.RenderOpen()) display.Draw(canvas, 0, sheet);
            var bitmap = new RenderTargetBitmap(width, height, dpi * 96, dpi * 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.CopyPixels(pixels, width * 4, 0);
        });
        int left = (int)Math.Round((sheet.Left - pages.X) * dpi);
        int top = (int)Math.Round((sheet.Top - pages.Y) * dpi);
        int y = sourceHeight / 4, dark = 0, light = 0;
        for (int x = sourceWidth / 10; x < sourceWidth * 7 / 10; x++)
        {
            int offset = 4 * ((top + y) * width + left + x);
            Assert.Equal(255, pixels[offset + 3]);
            var actual = pixels[offset];
            int index = 4 * (y * sourceWidth + x);
            Assert.Equal(source.Bgr32[index], actual);
            Assert.Equal(source.Bgr32[index + 1], pixels[offset + 1]);
            Assert.Equal(source.Bgr32[index + 2], pixels[offset + 2]);
            if (x < sourceWidth / 7)
            {
                if (actual == 0) dark++;
                if (actual == 255) light++;
            }
            if (dpi == 1.5 && x is 1023 or 1024) Assert.Equal(0, actual);
        }
        Assert.True(dark >= 4 && light >= 20);

        int column = sourceWidth * 4 / 9;
        for (int row = sourceHeight * 47 / 100; row < sourceHeight * 55 / 100; row++)
        {
            int offset = 4 * ((top + row) * width + left + column);
            Assert.Equal(255, pixels[offset + 3]);
            int index = 4 * (row * sourceWidth + column);
            for (int channel = 0; channel < 3; channel++)
                Assert.Equal(source.Bgr32[index + channel], pixels[offset + channel]);
            if (dpi == 1.5 && row is 1023 or 1024) Assert.Equal(0, pixels[offset]);
        }
    }

    [Fact]
    public async Task CancelledReplacementKeepsPreviousDisplayAndItsTextAlive()
    {
        await using var original = await PdfDisplay.Open(PdfSamples.Booklet(false), default);
        var size = new Size(920, 658);
        var where = PdfLocation.Start(1, new(PageMode.Width));
        await original.Prepare(where, size, 1, default);
        var prior = original.Text(1);
        Assert.NotNull(prior);
        await using var incoming = await PdfDisplay.Open(PdfSamples.Booklet(true), default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            incoming.Prepare(where, size, 1, new CancellationToken(true)));
        Assert.Null(incoming.Text(1));
        Assert.Same(prior, original.Text(1));
        Assert.Equal(1, original.Pages.Current);
    }
}
