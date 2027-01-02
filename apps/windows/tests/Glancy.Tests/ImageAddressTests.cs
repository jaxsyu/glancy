using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public sealed class ImageAddressTests
{
    private const string Source = @"D:\notes\draft\main.md";

    [Theory]
    [InlineData("a.png", true)]
    [InlineData("sub/hello%20there.png", true)]
    [InlineData("../draft2/a.png", false)]
    [InlineData("%2e%2e/a.png", false)]
    [InlineData("file:///D:/notes/draft/a.png", false)]
    [InlineData(@"D:\notes\draft\a.png", false)]
    [InlineData("//example.com/a.png", false)]
    public void PreviewRequiresAnExplicitDocumentAndAContainedRelativeImage(string source, bool expected)
    {
        var address = ImageAddress.Parse(Source, source);
        Assert.False(ImageAddress.WithinPreviewFolder(null, source, address));
        Assert.Equal(expected, ImageAddress.WithinPreviewFolder(Source, source, address));
    }

    [Theory]
    [InlineData(@"..\img", true, @"D:\notes\img\map.png")]
    [InlineData(@"\??\E:\bands", false, @"E:\bands\map.png")]
    [InlineData(@"\??\UNC\share\name", false, null)]
    [InlineData(@"\Device\HarddiskVolume2", false, null)]
    [InlineData(@"..\CON.png", true, null)]
    [InlineData(@"\\remote\share", true, null)]
    [InlineData(@"C:\absolute", true, null)]
    public void ChecksTheSubstituteNameWithoutFollowingTheLink(string value, bool relative, string? expected)
    {
        var path = @"D:\notes\draft\link\map.png";
        var name = System.Text.Encoding.Unicode.GetBytes(value);
        var buffer = new byte[20 + name.Length];
        BitConverter.GetBytes(0xA000000Cu).CopyTo(buffer, 0);
        BitConverter.GetBytes((ushort)(buffer.Length - 8)).CopyTo(buffer, 4);
        BitConverter.GetBytes((ushort)name.Length).CopyTo(buffer, 10);
        buffer[16] = relative ? (byte)1 : (byte)0;
        name.CopyTo(buffer, 20);
        var limit = path.LastIndexOf('\\');
        Assert.Equal(expected, ImageFile.Substitute(path, limit, buffer));
        buffer[8] = 1;
        Assert.Null(ImageFile.Substitute(path, limit, buffer));
        buffer[8] = 0;
        buffer[0] = 3;
        Assert.Null(ImageFile.Substitute(path, limit, buffer));
    }

    [Theory]
    [InlineData("../other/图%20片%23c", @"D:\notes\other\图 片#c")]
    [InlineData("sub/f.jpg", @"D:\notes\draft\sub\f.jpg")]
    [InlineData(@"..\images\图.png", @"D:\notes\images\图.png")]
    [InlineData(@"images\smile.jpg", @"D:\notes\draft\images\smile.jpg")]
    [InlineData("../p%2520.png", @"D:\notes\p%20.png")]
    [InlineData("C:/Shared/test.JPEG", @"C:\Shared\test.JPEG")]
    [InlineData(@"C:\Shared\test.JPEG", @"C:\Shared\test.JPEG")]
    [InlineData("file:///C:/Shared/f.gif", @"C:\Shared\f.gif")]
    [InlineData("file://localhost/C:/Shared/f.webp", @"C:\Shared\f.webp")]
    public void InterpretsLocalPathsWithoutApplyingInteractiveLinkRestrictions(string input, string expected) =>
        Assert.Equal(new(ImageOrigin.Local, expected), ImageAddress.Parse(Source, input));

    [Theory]
    [InlineData("//example.invalid/a.png?sig=a%2fb")]
    [InlineData("HTTP://example.invalid/a.png?sig=a%2fb")]
    [InlineData("https://example.invalid/a.png?sig=a%2fb")]
    public void UpgradesButDoesNotDecodeRemoteSignatures(string input) =>
        Assert.Equal(new(ImageOrigin.Remote, "https://example.invalid/a.png?sig=a%2fb"), ImageAddress.Parse(Source, input));

    [Theory]
    [InlineData("file://share/c:/pic.jpg")]
    [InlineData("file://localhost:80/C:/pic.jpg")]
    [InlineData("file:///a.png")]
    [InlineData("C:relative.png")]
    [InlineData("C%3A/pic.png")]
    [InlineData("file:///D:/pic.png#x")]
    [InlineData(@"\\server\share\pic.png")]
    [InlineData(@"\\?\D:\a.jpg")]
    [InlineData("https://user@example.invalid/a.png")]
    [InlineData("http:///localhost/")]
    [InlineData("file:////host/a.jpg")]
    [InlineData("%2F%2Fhost/x.gif")]
    [InlineData("sub/%5cserver/x")]
    [InlineData("sub/..")]
    [InlineData(@"\private\mail.jpg")]
    [InlineData(@"images\\server\p.png")]
    [InlineData("COM1.png")]
    [InlineData("a.png:extra")]
    [InlineData("data:image/png;base64,A")]
    public void RejectsAmbiguousOrUnsafeSources(string input) =>
        Assert.Equal(ImageOrigin.Invalid, ImageAddress.Parse(Source, input).Origin);
}