using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public sealed class MarkdownPathTests
{
    [Theory]
    [InlineData(@"\\fileserver\share\方案.md")]
    [InlineData(@"\\FILES\夜读\a.markdown")]
    [InlineData("//fileserver/share/方案.md")]
    [InlineData(@"\\?\UNC\fileserver\share\方案.md")]
    [InlineData(@"\\?\unc\fileserver\share\方案.md")]
    [InlineData("//?/UNC/fileserver/share/方案.md")]
    [InlineData(@"\\.\UNC\server\share\方案.md")]
    [InlineData(@"\\.\unc\server\share\方案.md")]
    [InlineData("//./UNC/server/share/方案.md")]
    public void RejectsExplicitNetworkSharePaths(string path)
    {
        Assert.True(MarkdownPath.IsNetworkSharePath(path));
        Assert.True(MarkdownPath.IsMarkdownFile(path));
    }

    [Theory]
    [InlineData(@"C:\阅读 计划\方案.md")]
    [InlineData(@"D:\资料\笔记.Markdown")]
    [InlineData(@"方案.md")]
    [InlineData(@".\本地 文件.md")]
    [InlineData(@"..\docs\samples\方案.md")]
    [InlineData(@"\\?\C:\阅读 计划\方案.md")]
    [InlineData(@"\\.\C:\阅读 计划\方案.md")]
    [InlineData("C:/阅读 计划/方案.md")]
    public void AllowsOrdinaryLocalPaths(string path)
    {
        Assert.False(MarkdownPath.IsNetworkSharePath(path));
    }
}
