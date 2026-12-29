using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class LocalFileTests
{
    [Theory]
    [InlineData(@"C:\资料\普通 # (12).md", true)]
    [InlineData(@"D:\长 路径\组合 é.MARKDOWN", true)]
    [InlineData(@"C:\", false)]
    [InlineData(@"\\.\pipe\doc.md", false)]
    [InlineData(@"\\server\share\doc.md", false)]
    [InlineData(@"\\?\GLOBALROOT\device\x.md", false)]
    [InlineData(@"C:\doc.txt:note.md", false)]
    [InlineData(@"C:\CON .md", false)]
    [InlineData(@"C:\LPT²\doc.md", false)]
    [InlineData(@"C:\..\doc.md", false)]
    [InlineData(@"C:\dir.\file.md", false)]
    [InlineData(@"C:\dir\file.md ", false)]
    public void ValidatesBeforeTouchingFiles(string path, bool valid) =>
        Assert.Equal(valid, LocalFile.ValidPath(path));
}
