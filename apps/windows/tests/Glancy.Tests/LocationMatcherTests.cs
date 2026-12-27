using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class LocationMatcherTests
{
    [Fact]
    public void SameVersionKeepsOriginalBlockWhenTextUnchanged()
    {
        var document = MarkdownReader.Parse("甲\n\n重复句会再次出现。\n\n乙\n\n重复句会再次出现。\n\n丙\n");
        var repeats = Enumerable.Range(0, document.Blocks.Count)
            .Where(i => ReadingPlain.BlockText(document.Blocks[i]) == "重复句会再次出现。")
            .ToArray();
        Assert.Equal(2, repeats.Length);

        var anchor = LocationMatcher.Capture(document, contentVersion: 4, repeats[1], charOffset: 2, viewportY: 40, lineHeight: 29);
        var match = LocationMatcher.Match(document, anchor, contentVersion: 4);
        Assert.Equal(LocationMatchKind.ExactSameVersion, match.Kind);
        Assert.Equal(repeats[1], match.BlockIndex);
        Assert.Equal(2, match.CharOffset);
    }

    [Fact]
    public void NeighborsDisambiguateDuplicateParagraphsAfterPrepend()
    {
        var original = MarkdownReader.Parse("北窗短笺。\n\n石桥西望见渔灯。\n\n南阶残叶。\n");
        var target = Enumerable.Range(0, original.Blocks.Count)
            .Single(i => ReadingPlain.BlockText(original.Blocks[i]).Contains("石桥西望见渔灯"));
        var anchor = LocationMatcher.Capture(original, contentVersion: 1, target, charOffset: 3, viewportY: 80, lineHeight: 29);

        var prepended = MarkdownReader.Parse(
            "序\n\n石桥西望见渔灯。\n\n无关邻句。\n\n北窗短笺。\n\n石桥西望见渔灯。\n\n南阶残叶。\n");
        var match = LocationMatcher.Match(prepended, anchor, contentVersion: 2);
        Assert.Equal(LocationMatchKind.UniqueContext, match.Kind);
        Assert.Equal("石桥西望见渔灯。", ReadingPlain.BlockText(prepended.Blocks[match.BlockIndex]));
        Assert.Equal("北窗短笺。", LocationMatcher.Neighbors(prepended, match.BlockIndex).Prefix);
        Assert.Equal("南阶残叶。", LocationMatcher.Neighbors(prepended, match.BlockIndex).Suffix);
    }

    [Fact]
    public void AmbiguousDuplicatesRecordFallback()
    {
        var document = MarkdownReader.Parse("邻。\n\n石桥西望见渔灯。\n\n邻。\n\n石桥西望见渔灯。\n\n邻。\n");
        var firstDup = Enumerable.Range(0, document.Blocks.Count)
            .First(i => ReadingPlain.BlockText(document.Blocks[i]).Contains("石桥西望见渔灯"));
        var anchor = LocationMatcher.Capture(document, 1, firstDup, 0, 10, 29);
        var shifted = MarkdownReader.Parse("邻。\n\n石桥西望见渔灯。\n\n邻。\n\n石桥西望见渔灯。\n\n邻。\n\n石桥西望见渔灯。\n\n邻。\n");
        var match = LocationMatcher.Match(shifted, anchor, 2);
        Assert.Equal(LocationMatchKind.FallbackAmbiguous, match.Kind);
        Assert.Equal("ambiguous-identical-blocks", match.Reason);
    }

    [Fact]
    public void IdenticalGroupsInOneSectionHaveNoScrollTarget()
    {
        const string source = "# 同节\n\n甲\n\n反复内容\n\n乙\n\n甲\n\n反复内容\n\n乙";
        var anchor = LocationMatcher.Capture(MarkdownReader.Parse(source), 1, 5, 2, 53, 29);
        var match = LocationMatcher.Match(MarkdownReader.Parse("前插\n\n" + source), anchor, 2);

        Assert.Equal(LocationMatchKind.FallbackAmbiguous, match.Kind);
        Assert.Equal(-1, match.BlockIndex);
    }

    [Fact]
    public void LongRewrappedParagraphRetainsReadableUtf16PositionAcrossVersions()
    {
        var prefix = new string('甲', 512) + "e\u0301 🌿 ";
        var source = "邻段\n\n" + prefix + "**春**风\n\n后段";
        var anchor = LocationMatcher.Capture(MarkdownReader.Parse(source), 3, 1, prefix.Length, 96, 28.75);
        var after = MarkdownReader.Parse("标题\n\n" + source);
        var match = LocationMatcher.Match(after, anchor, 4);

        Assert.Equal(LocationMatchKind.UniqueContext, match.Kind);
        Assert.Equal(2, match.BlockIndex);
        Assert.Equal(prefix.Length, match.CharOffset);
        Assert.Equal('春', ReadingPlain.BlockText(after.Blocks[match.BlockIndex])[match.CharOffset]);
        Assert.Equal(("邻段", "后段"), (anchor.Prefix, anchor.Suffix));
    }
}
