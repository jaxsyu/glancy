using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class TextSearchTests
{
    [Fact]
    public void FullReadableTextIncludesInlineStylesCodeTablesAndAltTextOnce()
    {
        var model = MarkdownReader.Parse("## Header\n\nAb**Cd**\n\n```xml\nAbcd\n```\n\n| H | Last |\n|---|---|\n| A | aBcD |\n\n![ABCD](abCD.png)");
        var results = TextSearch.Find(model, "  abcd  ");
        Assert.Equal(new[] { "AbCd", "Abcd", "aBcD", "ABCD" }, results.Select(x => x.Text(model)));
        Assert.Equal([1, 2, 3, 4], results.Select(x => x.Start.Block));
        Assert.Empty(TextSearch.Find(model, "***"));
        Assert.Empty(TextSearch.Find(model, " "));
        Assert.Empty(TextSearch.Find(model, "abcd.png"));
    }

    [Fact]
    public void DenseResultsRemainOrderedAndCancelable()
    {
        var model = MarkdownReader.Parse(new string('a', 10001) + "\n\n👋e\u0301甲👋");
        var matches = TextSearch.Find(model, "aa");
        Assert.Equal(5000, matches.Count);
        Assert.Equal(9998, matches[^1].Start.Offset);
        Assert.Equal([0, 5], TextSearch.Find(model, "👋").Select(x => x.Start.Offset));
        Assert.Equal("e\u0301", TextSearch.Find(model, "e\u0301")[0].Text(model));
        Assert.Throws<OperationCanceledException>(() => TextSearch.Find(model, "a", new(true)));
        Assert.Throws<OperationCanceledException>(() => matches.Restore(model, matches[0], model, new(true)));
    }

    [Theory]
    [InlineData(0, 0, false, -1)]
    [InlineData(-1, 3, true, 2)]
    [InlineData(-1, 3, false, 0)]
    [InlineData(0, 2, true, 1)]
    [InlineData(1, 2, false, 0)]
    [InlineData(1, 3, true, 0)]
    public void StepWrapsEvenWhenOnlyTheTotalSurvives(int current, int count, bool back, int expected) =>
        Assert.Equal(expected, TextSearch.Step(current, count, back));

    [Fact]
    public void WholeOriginalBeatsNeighboringPartialMatchAndCountOnlyStepsFromViewport()
    {
        const string target = "012345678901XYZabcdefghijkl";
        var old = MarkdownReader.Parse("L\n\n" + target + "\n\nR");
        var current = MarkdownReader.Parse("L\n\n" + target + "!\n\nR\n\n# H\n\n" + target);
        var matches = TextSearch.Find(current, "xyz");
        Assert.Equal(1, matches.Restore(old, TextSearch.Find(old, "xyz")[0], current));
        Assert.Equal(1, TextSearch.FromView(matches, new(2, 0), false));
        Assert.Equal(0, TextSearch.FromView(matches, new(2, 0), true));
        Assert.Equal(0, TextSearch.FromView(matches, matches[1].Start, true));
        Assert.Equal(0, TextSearch.FromView(matches, matches[1].End, false));
        Assert.Equal(1, TextSearch.FromView(matches, default, true));
        Assert.Equal(-1, TextSearch.FromView([], default, false));
    }

    [Fact]
    public void ShortSelectionUsesTrimmedUtf16LimitAndRejectsAcrossParagraphs()
    {
        var model = MarkdownReader.Parse("a " + new string('甲', 49) + "\n\n一段");
        Assert.Equal(new string('甲', 48), TextSearch.ShortTerm(model, new(new(0, 1), new(0, 50))));
        Assert.Null(TextSearch.ShortTerm(model, new(new(0, 1), new(0, 51))));
        Assert.Null(TextSearch.ShortTerm(model, new(new(0, 49), new(1, 2))));
        Assert.Null(TextSearch.ShortTerm(model, default));
    }

    [Fact]
    public void PlanKeepsSecondHitThroughInsertionThenShowsTotalOnlyOnRemoval()
    {
        const string query = "维护成本";
        const string plan = "## 成本估算\n\n核对维护成本的计费周期。\n\n### 核对清单\n\n- [ ] 核对维护成本并填写三个月的合计金额。";
        var original = MarkdownReader.Parse(plan);
        var before = TextSearch.Find(original, query);
        Assert.Equal(2, before.Count);
        var revision = "新增维护成本\n\n" + plan;
        var inserted = MarkdownReader.Parse(revision);
        var middle = TextSearch.Find(inserted, query);
        Assert.Equal(3, middle.Count);
        Assert.Equal(2, middle.Restore(original, before[1], inserted));
        var edited = MarkdownReader.Parse(revision.Replace("核对维护成本并填写", "核对服务费用并填写"));
        var after = TextSearch.Find(edited, query);
        Assert.Equal(2, after.Count);
        Assert.Equal(-1, after.Restore(inserted, middle[2], edited));
        Assert.Empty(TextSearch.Find(MarkdownReader.Parse(revision.Replace(query, "服务费用")), query));
    }

    [Fact]
    public void DuplicateOriginalDoesNotBorrowTheSurvivingOccurrence()
    {
        const string pair = "开头\n\n维护成本\n\n结尾";
        var original = MarkdownReader.Parse(pair + "\n\n" + pair);
        var next = MarkdownReader.Parse(pair);
        var result = TextSearch.Find(next, "维护成本");
        foreach (var old in TextSearch.Find(original, "维护成本"))
            Assert.Equal(-1, result.Restore(original, old, next));
    }

    [Fact]
    public void ContextWithinAnEditedParagraphCanMoveButMustRemainUnique()
    {
        const string value = "0123456789012XYZabcdefghijkl mn";
        var old = MarkdownReader.Parse(value);
        var point = TextSearch.Find(old, "xyz")[0];
        var newSection = MarkdownReader.Parse("# H\n\n" + value + "!");
        Assert.Equal(0, TextSearch.Find(newSection, "xyz").Restore(old, point, newSection));
        var next = MarkdownReader.Parse("长期 " + value);
        Assert.Equal(0, TextSearch.Find(next, "xyz").Restore(old, point, next));
        var duplicate = MarkdownReader.Parse(value + " " + value);
        Assert.Equal(-1, TextSearch.Find(duplicate, "xyz").Restore(old, point, duplicate));
        Assert.Equal(-1, TextSearch.Find(old, "xyz").Restore(duplicate, point, old));
    }

    [Fact]
    public void AdjacentDataEditRemapsAnUnchangedCellButNotHeadersKeysOrEditedCells()
    {
        const string table = "# 费用\n\n| 区域 | 席位 | 操作 |\n|---|---:|---|\n| 北窗 | 24 | 断开桌面电源 |";
        var old = MarkdownReader.Parse(table);
        var hit = Assert.Single(TextSearch.Find(old, "断开桌面电源"));
        var next = MarkdownReader.Parse(table.Replace("24", "3012"));
        var fresh = TextSearch.Find(next, "断开桌面电源");
        Assert.Equal(hit.Start.Offset + 2, fresh[0].Start.Offset);
        Assert.Equal(0, fresh.Restore(old, hit, next));
        Assert.Equal(fresh[0].Start.Offset, TableChange.Remap(old, next, hit.Start, 6));
        Assert.Null(TableChange.Remap(old, next, TextSearch.Find(old, "24")[0].Start, 2));
        foreach (var change in new[] { table.Replace("北窗", "南窗"), table.Replace("席位", "座位"),
                     table.Replace("费用", "成本"), table.Replace("24", "1").Replace("断开", "保留") })
            Assert.Null(TableChange.Remap(old, MarkdownReader.Parse(change), hit.Start, 1));
    }
}
