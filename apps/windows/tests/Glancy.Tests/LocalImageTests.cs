using System.Buffers.Binary;
using System.IO;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public sealed class LocalImageTests
{
    [Fact]
    public void AcceptsSameDirectoryPngAndRejectsUnsafeRelatives()
    {
        var dir = Path.Combine(Path.GetTempPath(), "glancy-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var md = Path.Combine(dir, "note.md");
        var png = Path.Combine(dir, "trail.png");
        File.WriteAllText(md, "# x\n");
        File.WriteAllBytes(png, Pixel());
        try
        {
            Assert.Equal(LocalImageStatus.Ready, LocalImage.TryReadPng(md, "trail.png", default, out var data, out var path));
            Assert.Equal(png, path, ignoreCase: true);
            Assert.Equal(Pixel(), data.Bytes);
            Assert.Equal((1, 1), (data.Width, data.Height));
            using var exclusive = File.Open(png, FileMode.Open, FileAccess.Read, FileShare.None);

            LocalImageStatus Read(string name) => LocalImage.TryReadPng(md, name, default, out _, out _);
            Assert.Equal(LocalImageStatus.Rejected, Read(@"..\trail.png"));
            Assert.Equal(LocalImageStatus.Rejected, Read("sub\\trail.png"));
            Assert.Equal(LocalImageStatus.Rejected, Read("https://example.invalid/a.png"));
            Assert.Equal(LocalImageStatus.Rejected, Read(@"\\server\share\a.png"));
            Assert.Equal(LocalImageStatus.Rejected, Read("CON.png"));
            Assert.Equal(LocalImageStatus.Rejected, Read("photo.jpg"));
            Assert.Equal(LocalImageStatus.Missing, Read("missing.png"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void RejectsMappedVolumesDeviceAliasesAndOfflineFilesWithoutAnyIO()
    {
        Assert.True(LocalImage.IsLocalVolume(@"\Device\HarddiskVolume3"));
        Assert.False(LocalImage.IsLocalVolume(@"\Device\Mup\server\share"));
        Assert.False(LocalImage.IsLocalVolume(@"\Device\LanmanRedirector\share"));
        Assert.False(LocalImage.IsLocalVolume(@"\??\C:\alias"));
        Assert.False(LocalImage.IsLocalVolume(@"\Device\HarddiskVolume3\alias"));
        Assert.False(LocalImage.IsLocalVolume(string.Empty));
        Assert.True(LocalImage.IsRegularFile(FileAttributes.Archive));
        Assert.False(LocalImage.IsRegularFile(FileAttributes.Archive | FileAttributes.ReparsePoint));
        Assert.False(LocalImage.IsRegularFile(FileAttributes.Offline));
        Assert.False(LocalImage.IsRegularFile(FileAttributes.Device));
        Assert.False(LocalImage.IsRegularFile((FileAttributes)0x400000));
        Assert.True(LocalImage.IsSimplePngName("北 窗.PNG"));
        Assert.False(LocalImage.IsSimplePngName(new string('x', 252) + ".png"));
        Assert.False(LocalImage.IsSimplePngName("image:stream.png"));
        Assert.False(LocalImage.IsSimplePngName("NUL.backup.png"));
        Assert.False(LocalImage.IsSimplePngName("COM¹.png"));
        Assert.False(LocalImage.IsSimplePngName("LPT2 .png"));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 8193)]
    [InlineData(8193, 1)]
    [InlineData(4096, 2049)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(-1, 1)]
    public void RejectsExcessiveDimensionsBeforeReadingPixelData(int width, int height)
    {
        var bytes = Pixel();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        using var stream = new MemoryStream(bytes);
        Assert.Equal(LocalImageStatus.Rejected, LocalImage.ReadPng(stream, default, out _));
        Assert.Equal(33, stream.Position);
    }

    [Fact]
    public void PerDocumentBudgetStopsBeforeTheNextPixelPayload()
    {
        var pixels = new PngBudget();
        Assert.True(pixels.TryReserve(100, LocalImage.MaxPixels));
        Assert.True(pixels.TryReserve(100, LocalImage.MaxPixels));
        using var stream = new MemoryStream(Pixel());
        Assert.Equal(LocalImageStatus.Rejected, LocalImage.ReadPng(stream, default, out _, pixels));
        Assert.Equal(33, stream.Position);

        var bytes = new PngBudget();
        for (var i = 0; i < 4; i++)
        {
            Assert.True(bytes.TryReserve(LocalImage.MaxBytes, 1));
        }
        Assert.False(bytes.TryReserve(1, 1));
    }

    [Fact]
    public void BoundsInputAndChecksSignatureAndTruncation()
    {
        using var tooLarge = new MemoryStream(new byte[LocalImage.MaxBytes + 1]);
        Assert.Equal(LocalImageStatus.Rejected, LocalImage.ReadPng(tooLarge, default, out _));
        Assert.Equal(0, tooLarge.Position);

        var invalidDepth = Pixel();
        invalidDepth[24] = 4; // Truecolour requires 8 or 16 bits per channel.
        using var badDepth = new MemoryStream(invalidDepth);
        Assert.Equal(LocalImageStatus.Rejected, LocalImage.ReadPng(badDepth, default, out _));
        Assert.Equal(33, badDepth.Position);

        var invalid = Pixel();
        invalid[5] ^= 1;
        var corrupt = Pixel();
        corrupt[42] ^= 1; // IDAT bytes no longer match the chunk CRC.
        var oversizedChunk = Pixel();
        BinaryPrimitives.WriteInt32BigEndian(oversizedChunk.AsSpan(33), int.MaxValue);
        foreach (var bytes in new[] { invalid, corrupt, oversizedChunk, PngHeader(), Pixel()[..^1] })
        {
            using var stream = new MemoryStream(bytes);
            Assert.Equal(LocalImageStatus.Rejected, LocalImage.ReadPng(stream, default, out _));
        }
        using var valid = new MemoryStream(Pixel());
        Assert.Throws<OperationCanceledException>(() => LocalImage.ReadPng(valid, new CancellationToken(true), out _));
        Assert.Equal(0, valid.Position);
        Assert.Equal(LocalImageStatus.Ready, LocalImage.ReadPng(valid, default, out var data));
        Assert.Equal(Pixel(), data.Bytes);
    }

    // A synthetic 1 x 1 green RGB pixel.
    internal static byte[] Pixel() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNg+M8AAAICAQB7CYF4AAAAAElFTkSuQmCC");

    private static byte[] PngHeader() =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];
}
