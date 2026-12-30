using Glancy.Files;
using Xunit;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Glancy.Tests;

public sealed class RasterTests
{
    // Original 32x16 lossless RGB bands made with WebPEncodeLosslessRGBA 1.6.0.
    private static byte[] Bands => Convert.FromBase64String(
        "UklGRigAAABXRUJQVlA4TBwAAAAvH8ADAA8wEScxP8Xv/McSBAJJ/tIDLBDR/6Be");

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(32768, 328, true)]
    [InlineData(32769, 328, false)]
    [InlineData(8000, 6000, true)]
    [InlineData(8001, 6000, false)]
    [InlineData(10, 1000, true)]
    [InlineData(10, 1001, false)]
    [InlineData(0, 10, false)]
    public void EnforcesSourceBudgetBeforeDecoding(int w, int h, bool allowed) =>
        Assert.Equal(allowed, RasterInfo.Fits(w, h));

    [Fact]
    public void RejectsInvalidHeaderAndDamagedPngBeforeDecoding()
    {
        var pixel = LocalImageTests.Pixel();
        Assert.Equal(RasterFormat.Png, RasterInfo.Read(pixel)!.Format);
        pixel[42] ^= 1;
        Assert.Null(RasterInfo.Read(pixel));
        Assert.Null(RasterInfo.Read("This is a text file, not an image."u8));
        Assert.Null(RasterInfo.Read(new byte[RasterInfo.MaxBytes + 1]));
        Assert.Throws<OperationCanceledException>(() => RasterInfo.Read(pixel, new(true)));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(12)]
    public void NativeLosslessBandsStayInBgraOrderAndScaleWithinRequestedBounds(int width)
    {
        var bytes = Bands;
        var info = Assert.IsType<RasterInfo>(RasterInfo.Read(bytes));
        Assert.Equal(RasterFormat.Webp, info.Format);
        Assert.Equal((32, 16), (info.Width, info.Height));
        var target = info.Scaled(width);
        Assert.Equal((width, width / 2), target);
        var pixels = Assert.IsType<byte[]>(WebpDecoder.Decode(bytes, 32, 16, target.Width, target.Height));
        Assert.Equal(width * width * 2, pixels.Length);
        Assert.Equal(new byte[] { 20, 17, 230, 255 }, pixels[..4]);
        Assert.Equal(new byte[] { 211, 17, 10, 255 }, pixels[^4..]);
        Assert.Null(WebpDecoder.Decode(bytes, 48, 16, 12, 6));
        Assert.Null(WebpDecoder.Decode(bytes, 32, 16, 1801, 2));
        Assert.Null(RasterInfo.Read(bytes[..^1]));
    }

    [Fact]
    public void AnimationUsesOnlyTheValidatedFirstFrameAndPreservesCanvasCoordinates()
    {
        byte[] frame = Bands[12..];
        var data = new byte[68 + frame.Length];
        "RIFF"u8.CopyTo(data);
        WriteInt32LittleEndian(data.AsSpan(4), data.Length - 8);
        "WEBPVP8X"u8.CopyTo(data.AsSpan(8));
        data[16] = 10;
        data[20] = 2;
        data[24] = 63;
        data[27] = 31;
        "ANIM"u8.CopyTo(data.AsSpan(30));
        data[34] = 6;
        "ANMF"u8.CopyTo(data.AsSpan(44));
        data[48] = (byte)(frame.Length + 16);
        data[52] = 8;
        data[55] = 4;
        data[58] = 31;
        data[61] = 15;
        data[64] = 100;
        frame.CopyTo(data, 68);
        var info = Assert.IsType<RasterInfo>(RasterInfo.Read(data));
        Assert.Equal((64, 32, 16, 8), (info.Width, info.Height, info.Left, info.Top));
        var single = info.FirstFrame(data);
        Assert.Equal((32, 16), RasterInfo.Read(single)!.Scaled(32));
        Assert.Equal(WebpDecoder.Decode(Bands, 32, 16, 32, 16), WebpDecoder.Decode(single, 32, 16, 32, 16));
        data[58] = 35;
        Assert.Null(RasterInfo.Read(data));
    }

    [Fact]
    public void GifStopsAtFirstFrameAndRejectsClipping()
    {
        byte[] block = [0x2c, 3, 0, 6, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        byte[] gif = [.. "GIF89a"u8, 8, 0, 8, 0, 128, 0, 0, 0, 64, 0, 255, 0, 0, .. block, .. block, 0x3b];
        var info = RasterInfo.Read(gif)!;
        Assert.Equal((8, 8, 3, 6), (info.Width, info.Height, info.Left, info.Top));
        var row = info.FirstFrame(gif);
        Assert.Equal(gif.Length - block.Length, row.Length);
        Assert.Equal((1, 1), RasterInfo.Read(row)!.Scaled(16));
        gif[20] = 8;
        Assert.Null(RasterInfo.Read(gif));
    }

    [Theory]
    [InlineData(1, "123456")]
    [InlineData(2, "321654")]
    [InlineData(3, "654321")]
    [InlineData(4, "456123")]
    [InlineData(5, "142536")]
    [InlineData(6, "415263")]
    [InlineData(7, "635241")]
    [InlineData(8, "362514")]
    public void JpegOrientationUsesTheFullColorPixelAndFlipsAspect(byte orientation, string expected)
    {
        byte[] exif = [.. "II"u8, 42, 0, 8, 0, 0, 0, 1, 0, 18, 1, 3, 0, 1, 0, 0, 0, orientation, 0, 0, 0];
        byte[] jpeg = [255, 216, 255, 225, 0, 30, .. "Exif\0\0"u8, .. exif,
            255, 192, 0, 11, 8, 0, 2, 0, 3, 1, 1, 0x11, 0, 255, 218, 0, 8, 1, 1, 0, 0, 63, 0, 1, 255, 217];
        var info = Assert.IsType<RasterInfo>(RasterInfo.Read(jpeg));
        Assert.Equal(orientation, info.Orientation);
        Assert.Equal(orientation >= 5 ? (2, 3) : (3, 2), info.DisplaySize);
        static byte[] Pixel(int color) => [(byte)color, (byte)(6 - color), (byte)(color * 20), 255];
        var frame = Enumerable.Range(1, 6).SelectMany(Pixel).ToArray();
        var actual = PhotoOrientation.Apply(frame, 3, 2, info.Orientation, default);
        Assert.Equal(expected.SelectMany(c => Pixel(c - '0')), actual);
    }

    [Fact]
    public void ExifReadsBigEndianAndIgnoresCorruptedOffsets()
    {
        byte[] exif = [.. "MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 1, 18, 0, 3, 0, 0, 0, 1, 0, 8, 0, 0];
        Assert.Equal(8, PhotoOrientation.Read(exif));
        for (var length = 0; length < exif.Length; length++)
            Assert.Equal(1, PhotoOrientation.Read(exif.AsSpan(0, length)));
        exif[4] = 0x7f;
        Assert.Equal(1, PhotoOrientation.Read(exif));
    }

    [Fact]
    public void DownscaledOffsetFrameKeepsTheLastRowAndColumn()
    {
        var gif = new RasterInfo(RasterFormat.Gif, 16, 16, 3, 3, 13, 13);
        Assert.Equal((1, 1, 7, 7), gif.FrameBox(8, 8));
    }

    [Fact]
    public void InspectsJpegBoundsAndRejectsTruncatedData()
    {
        byte[] jpeg = [255, 216, 255, 192, 0, 11, 8, 0x17, 0x70, 0x1f, 0x40, 1, 1, 0x11, 0,
            255, 218, 0, 8, 1, 1, 0, 0, 63, 0, 1, 255, 0, 2, 255, 217];
        var info = Assert.IsType<RasterInfo>(RasterInfo.Read(jpeg));
        Assert.Equal((1800, 1350), info.Scaled(5000));
        Assert.Null(RasterInfo.Read(jpeg[..^1]));
        jpeg[10]++;
        Assert.Null(RasterInfo.Read(jpeg));
    }
}