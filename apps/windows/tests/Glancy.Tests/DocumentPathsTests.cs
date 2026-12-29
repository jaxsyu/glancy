using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class DocumentPathsTests
{
    [Fact]
    public void DispatchKeepsAllArgumentsAndLeavesSharesUnresolved()
    {
        var args = DocumentPaths.Arguments(["--ignored", " ", "(北岸 1).MD", "e\u0301.markdown", "unreadable.txt", "//host/plan.md"]);
        Assert.Equal(4, args.Length);
        Assert.EndsWith("(北岸 1).MD", args[0]);
        Assert.EndsWith("e\u0301.markdown", args[1]);
        Assert.EndsWith("unreadable.txt", args[2]);
        Assert.Equal("//host/plan.md", args[3]);
        Assert.Equal(@"\\?\UNC\share\a.md", DocumentPaths.Absolute(@"\\?\UNC\share\a.md"));
    }

    [Fact]
    public void FinalRequestWinsWithoutEquatingDifferentUnicodePaths()
    {
        Assert.Equal(["e\u0301.md", "é.md", "PLAN.md"],
            DocumentPaths.Ordered(["plan.md", "e\u0301.md", "é.md", "PLAN.md"]));
    }

    [Theory]
    [InlineData(@"Z:\FOO~1\北窗.md", @"Z:\FOO~1\北窗.md")]
    [InlineData(@"Z:\甲\..\FOO~1\.\北窗.md", @"Z:\FOO~1\北窗.md")]
    [InlineData(@"..\甲/北窗.md", @"C:\甲\北窗.md")]
    [InlineData(@"\甲\北窗.md", @"C:\甲\北窗.md")]
    [InlineData(@"\\host\FOO~1\北窗.md", @"\\host\FOO~1\北窗.md")]
    [InlineData(@"C:relative.md", @"C:\起点\relative.md")]
    [InlineData(@"Z:relative.md", @"Z:relative.md")]
    [InlineData(@"Z:\con\..\文档.md", @"Z:\con\..\文档.md")]
    public void WindowsResolutionIsLexicalAndPreservesShortNames(string path, string expected)
    {
        Assert.Equal(expected, DocumentPaths.ResolveWindows(path, @"C:\起点"));
    }

    [Fact]
    public void DuplicateNamesUseASufficientParentSuffix()
    {
        var first = System.IO.Path.GetFullPath("winter/reports/方案.md");
        var other = System.IO.Path.GetFullPath("spring/reports/方案.MD");
        Assert.Equal("方案.md", DocumentPaths.Label(first, [first]));
        Assert.Equal("方案.md — " + System.IO.Path.Combine("winter", "reports"),
            DocumentPaths.Label(first, [first, other]));
    }
}
