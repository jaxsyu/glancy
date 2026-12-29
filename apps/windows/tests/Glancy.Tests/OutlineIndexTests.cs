using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class OutlineIndexTests
{
    [Fact]
    public void SkippedLevelsDuplicatesAndCollapsedAncestorsAreIndependentOfReading()
    {
        var model = MarkdownReader.Parse("导言\n\n# A\n\n#### B\n\n###### B\n\n```md\n# hidden\n```\n\n## C\n\n# D");
        var outline = OutlineIndex.Create(model);
        Assert.Equal(["A", "B", "B", "C", "D"], outline.Entries.Select(e => e.Title));
        Assert.Equal([-1, 0, 1, 0, -1], outline.Entries.Select(e => e.Parent));
        Assert.Equal([0, 1, 2, 1, 0], outline.Entries.Select(e => e.Depth));
        Assert.Equal(-1, outline.Current(0));
        Assert.Equal(2, outline.Current(4));
        Assert.Equal(4, outline.Current(6));
        Assert.Equal(-1, outline.Current(7));
        Assert.Equal(2, outline.Entries[2].Occurrence);
        var folds = new HashSet<string> { "a", "b" };
        Assert.Equal([0, 4], outline.Visible(folds).Select(e => e.Index));
        Assert.Equal(0, outline.VisibleAncestor(2, folds, false));
        Assert.Equal(2, folds.Count);
        Assert.Equal(2, outline.VisibleAncestor(2, folds, true));
        Assert.Empty(folds);
        Assert.Equal(5, outline.Visible(folds).Count);
    }

    [Fact]
    public void FragmentKeysFollowNormalizedAndLiteralCollisions()
    {
        var index = OutlineIndex.Create(MarkdownReader.Parse(
            "# Cost\n# cost-1\n# COST\n# Caf\u0065\u0301 北岸？\n# **费用** #1\n# !!!"));
        Assert.Equal(0, index.Find("COST")!.Block);
        Assert.Equal(1, index.Find("cost-1")!.Block);
        Assert.Equal(2, index.Find("cost-2")!.Block);
        Assert.Equal(3, index.Find("café-北岸")!.Block);
        Assert.Equal(4, index.Find("费用-1")!.Block);
        Assert.Equal(5, index.Find("!!!")!.Block);
        Assert.Same(index.Entries[5], index.ByAnchor(""));
        Assert.Same(index.Entries[2], index.ByAnchor("cost-2"));
        Assert.Null(index.ByAnchor("cost!"));
        Assert.Null(index.Find("?"));
        Assert.Null(index.Find(""));
        Assert.Null(index.Find("missing"));
    }

    [Fact]
    public void EmptyAndCancelledBuildsDoNotProducePhantomChapters()
    {
        var model = MarkdownReader.Parse("normal\n\n~~~\n## code\n~~~");
        var tree = OutlineIndex.Create(model);
        Assert.Empty(tree.Entries);
        Assert.Equal(-1, tree.Current(0));
        Assert.Equal(-1, tree.VisibleAncestor(0, new HashSet<string>(), true));
        Assert.Throws<OperationCanceledException>(() => OutlineIndex.Create(model, new(true)));
    }
}
