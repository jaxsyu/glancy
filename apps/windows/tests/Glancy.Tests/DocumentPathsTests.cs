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
