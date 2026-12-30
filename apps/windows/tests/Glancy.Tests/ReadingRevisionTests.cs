using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class ReadingRevisionTests
{
    private const string Message = "序言\n\n## 上篇\n\n这里有重复段落\n\n## 下篇\n\n这里有重复段落\n\n当晚的人数和在座率已经填入登记表。值班人检查完毕。\n\n结尾";

    [Fact]
    public void MovingParagraphsRetainExactPositionAndMultiBlockSelections()
    {
        var old = MarkdownReader.Parse(Message);
        var update = MarkdownReader.Parse("## 新增\n\n前文\n\n" + Message);
        var map = new ReadingRevision(old, update);
        var original = LocationMatcher.Capture(old, 7, 4, 3, 115.5, 30.43);
        var (hit, approximate) = map.Restore(original, 8, .7);
        Assert.NotNull(hit);
        Assert.False(approximate);
        Assert.Equal((6, 3, 8, 115.5), (hit.BlockIndex, hit.CharOffset, hit.ContentVersion, hit.ViewportY));
        var range = new ReadingRange(new(5, 8), new(4, 0));
        var kept = map.Selection(range);
        Assert.NotNull(kept);
        Assert.Equal(range.Text(old), kept.Value.Text(update));
        var replaced = MarkdownReader.Parse(Message.Replace("当晚的人数", "其他内容"));
        Assert.Null(new ReadingRevision(old, replaced).Selection(new ReadingRange(new(4, 1), new(6, 2))));
    }

    [Fact]
    public void EditedParagraphPrefersUniqueTextThenSameParagraphThenSection()
    {
        var model = MarkdownReader.Parse(Message);
        var anchor = LocationMatcher.Capture(model, 1, 5, 15, 110, 30.43);
        var prefixed = MarkdownReader.Parse(Message.Replace("当晚", "增补：当晚"));
        var (exact, shifted) = new ReadingRevision(model, prefixed).Restore(anchor, 2, .6);
        Assert.False(shifted);
        Assert.Equal((5, 18, 110d), (exact!.BlockIndex, exact.CharOffset, exact.ViewportY));
        var shorter = MarkdownReader.Parse(Message.Replace(anchor.BlockText, "又一行👋"));
        var (hit, approximate) = new ReadingRevision(model, shorter).Restore(anchor, 2, .6);
        Assert.True(approximate);
        Assert.Equal(5, hit!.BlockIndex);
        Assert.False(char.IsLowSurrogate(hit.BlockText[hit.CharOffset]));
        var removed = MarkdownReader.Parse(Message.Replace(anchor.BlockText, ""));
        var fallback = new ReadingRevision(model, removed).Restore(anchor, 2, .6);
        Assert.True(fallback.Approximate);
        Assert.True(fallback.Section);
        Assert.Null(fallback.Progress);
        Assert.Equal("下篇", fallback.Anchor!.BlockText);
        Assert.Equal(24, fallback.Anchor.ViewportY);
    }

    [Fact]
    public void RetiringAChecklistMatchDoesNotMoveItsEditedLineToTheTop()
    {
        const string text = """
            前文提及维护成本。

            还得核对维护成本的计费周期。

            ### 核对清单

            - [x] 确认开放区域及座位数。
            - [x] 取得服务商的正式报价。
            - [ ] 核对维护成本并填写三个月的合计金额。

            ## 怎样判断试点有效
            """;
        var model = MarkdownReader.Parse(text);
        var revised = MarkdownReader.Parse(text.Replace("核对维护成本并", "核对服务费用并"));
        var original = TextSearch.Find(model, "维护成本")[2];
        var at = original.Start;
        var before = LocationMatcher.Capture(model, 1, at.Block, at.Offset, 224.25, 30.43);
        var edits = new ReadingRevision(model, revised);
        Assert.Null(edits.Selection(original));
        var position = edits.Restore(before, 2, .7);
        Assert.True(position.Approximate);
        Assert.False(position.Section);
        Assert.Null(position.Progress);
        Assert.Equal(at.Block, position.Anchor!.BlockIndex);
        Assert.Equal(at.Offset, position.Anchor.CharOffset);
        Assert.Equal(before.ViewportY, position.Anchor.ViewportY);
    }

    [Fact]
    public void TableKeepsUnchangedCellAndSelectionWhenAdjacentNumberGrows()
    {
        const string table = "# 北窗\n\n| 日期 | 数值 | 检查 |\n|---|---|---|\n| 今天 | 24 | 断开桌面电源 |";
        var old = MarkdownReader.Parse(table);
        var hit = TextSearch.Find(old, "断开桌面电源")[0];
        var next = MarkdownReader.Parse(table.Replace("24", "1024"));
        var map = new ReadingRevision(old, next);
        Assert.Equal("断开桌面电源", map.Selection(hit)!.Value.Text(next));
        Assert.Null(map.Manual(hit));
        Assert.Equal(hit, new ReadingRevision(old, old).Manual(hit));
        var anchor = LocationMatcher.Capture(old, 1, 1, hit.Start.Offset, 120, 43);
        var result = map.Restore(anchor, 2, .9);
        Assert.False(result.Approximate);
        Assert.Equal(anchor.CharOffset + 2, result.Anchor!.CharOffset);
        Assert.Equal(1, map.WideBlock(1));
        Assert.Null(map.Selection(TextSearch.Find(old, "24")[0]));
    }

    [Fact]
    public void DeletedSectionCannotClaimARepeatedParagraphOrTableInAnotherSection()
    {
        foreach (var body in new[] { "重复", "| A | B |\n|---|---|\n| x | y |" })
        {
            var chapter = "\n\nL\n\n" + body + "\n\nR";
            var old = MarkdownReader.Parse("# A" + chapter + "\n\n# B" + chapter);
            var next = MarkdownReader.Parse("# B" + chapter);
            var map = new ReadingRevision(old, next);
            Assert.Equal(-1, map.ExactBlock(2));
            Assert.Null(map.Manual(new ReadingRange(new(2, 0), new(2, 1))));
            Assert.True(map.Restore(LocationMatcher.Capture(old, 1, 2, 1, 100, 30), 2, .1).Approximate);
            Assert.Equal(2, map.ExactBlock(6));
        }
    }

    [Fact]
    public void ProgressUsesFinalScrollDistanceEvenForOneHugeReplacementParagraph()
    {
        var old = MarkdownReader.Parse(Message);
        var target = LocationMatcher.Capture(old, 1, 5, 10, 135, 30);
        var next = MarkdownReader.Parse(new string('长', 12000));
        var moved = new ReadingRevision(old, next).Restore(target, 2, .75);
        Assert.False(moved.Section);
        Assert.Equal(.75, moved.Progress);
        var position = new ReadingPosition();
        var job = new RestoreRequest(position, Destination.Progress) { Fraction = moved.Progress!.Value };
        Assert.Equal(CharacterStep.Wait, job.CheckProgress(600, 0, 300, 600, false, out _));
        Assert.Equal(CharacterStep.Place, job.CheckProgress(600, 0, 12000, 600, true, out var offset));
        Assert.Equal(9000, offset);
        position.Intervene();
        Assert.False(job.IsCurrent(position));
    }

    [Fact]
    public void RemovedSectionFallsBackByProgressAndCannotCopyUnrelatedText()
    {
        var old = MarkdownReader.Parse(Message);
        var next = MarkdownReader.Parse("新开头\n\n甲\n\n乙\n\n丙\n\n尾声");
        var map = new ReadingRevision(old, next);
        var anchor = LocationMatcher.Capture(old, 1, 5, 9, 160, 30);
        var result = map.Restore(anchor, 2, .75);
        Assert.True(result.Approximate);
        Assert.Equal(3, result.Anchor!.BlockIndex);
        Assert.Null(map.Selection(ReadingRange.Entire(old)));
        Assert.Null(new ReadingRevision(old, MarkdownReader.Parse("")).Restore(anchor, 2, .8).Anchor);
        Assert.Throws<OperationCanceledException>(() => new ReadingRevision(old, next, new(true)));
    }
}
