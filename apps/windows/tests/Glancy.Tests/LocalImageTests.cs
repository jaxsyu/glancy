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
        File.WriteAllBytes(png, PngHeader());
        try
        {
            Assert.Equal(LocalImageStatus.Ready, LocalImage.TryResolve(md, "trail.png", out var ready));
            Assert.Equal(png, ready.FullPath, ignoreCase: true);
            Assert.Equal(LocalImageStatus.Ready, LocalImage.TryReadPng(ready, out var bytes));
            Assert.True(bytes.Length >= 8);

            Assert.Equal(LocalImageStatus.Rejected, LocalImage.TryResolve(md, @"..\trail.png", out _));
            Assert.Equal(LocalImageStatus.Rejected, LocalImage.TryResolve(md, "sub\\trail.png", out _));
            Assert.Equal(LocalImageStatus.Rejected, LocalImage.TryResolve(md, "https://example.invalid/a.png", out _));
            Assert.Equal(LocalImageStatus.Rejected, LocalImage.TryResolve(md, @"\\server\share\a.png", out _));
            Assert.Equal(LocalImageStatus.Rejected, LocalImage.TryResolve(md, "CON.png", out _));
            Assert.Equal(LocalImageStatus.Rejected, LocalImage.TryResolve(md, "photo.jpg", out _));
            Assert.Equal(LocalImageStatus.Missing, LocalImage.TryResolve(md, "missing.png", out _));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static byte[] PngHeader() =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
    ];
}
