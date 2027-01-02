using System.Text.Json;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class PrivateRecordTests
{
    [Fact]
    public void MissingCheckCannotRemoveAReopenedFileWithTheSamePath()
    {
        const string path = @"C:\notes\report.md";
        var list = RecentList.Default.Opened(path, 1);
        var clicked = Assert.Single(list.Items);
        var next = list.Opened(@"C:\work\report.md", 2);
        Assert.Equal(@"C:\work\report.md", Assert.Single(next.RemoveMissing(clicked).Items).Path);
        var later = next.Opened(path, 3);
        Assert.Same(later, later.RemoveMissing(clicked));
        Assert.Equal(2, later.Items.Length);
    }

    [Fact]
    public void RequestOrderWinsOverCompletionAndRemovedEntriesStayOut()
    {
        var list = RecentList.Default.Opened(@"C:\B.md", 3).Opened(@"C:\A.md", 2).Opened(@"C:\b.MD", 1);
        Assert.Equal([@"C:\B.md", @"C:\A.md"], list.Items.Select(item => item.Path));
        Assert.True(list.Valid());
        list = list.Remove(@"c:\b.md");
        Assert.Single(list.Items);
        var disabled = list with { Enabled = false };
        Assert.Same(disabled, disabled.Opened(@"C:\new.md", 4));
        for (var i = 10; i < 22; ++i)
            list = list.Opened($@"C:\{i}.md", i);
        Assert.Equal(10, list.Items.Length);
        Assert.Equal(@"C:\21.md", list.Items[0].Path);
        Assert.Equal(@"C:\12.md", list.Items[^1].Path);
        Assert.False((list with { Items = [new(@"\\host\member.md")] }).Valid());
        var roundTrip = JsonSerializer.Deserialize<RecentList>(JsonSerializer.Serialize(list));
        Assert.All(roundTrip!.Items, entry => Assert.Equal(0, entry.Rank));
    }

    [Fact]
    public void TaskbarRemovalSurvivesRestartUntilTheNextExplicitOpen()
    {
        const string path = @"C:\测试 目录 (1)\表.md";
        const string other = @"C:\其他\表.md";
        var list = RecentList.Default.Opened(path, 1).Opened(other, 2);
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path };
        var hidden = list.Acknowledge(list, removed, false);
        Assert.Equal(other, Assert.Single(hidden.Destinations()).Path);
        Assert.Equal(2, hidden.Items.Length);
        var restarted = JsonSerializer.Deserialize<RecentList>(JsonSerializer.Serialize(hidden))!;
        Assert.Equal(other, Assert.Single(restarted.Destinations()).Path);
        var reopened = restarted.Opened(path, 1);
        Assert.Equal(path, reopened.Destinations().First().Path);
        var latest = list.Opened(path, 3);
        Assert.Same(latest, latest.Acknowledge(list, removed, false));
        Assert.Empty((latest with { Enabled = false }).Destinations());
        Assert.Single(latest.Remove(other).Destinations());
        var cleared = latest.Clear();
        Assert.Empty(cleared.Destinations());
        Assert.True(cleared.ClearTaskbar);
        Assert.True(cleared.Acknowledge(cleared, removed, false).ClearTaskbar);
        Assert.False(cleared.Opened(path, 4).Acknowledge(cleared, removed, true).ClearTaskbar);
    }

    [Fact]
    public void TaskbarArgumentsNeverTruncateOrProbeLongPaths()
    {
        static string PathOf(int length)
        {
            var folder = @"C:\" + string.Concat(Enumerable.Repeat(new string('x', 200) + "\\", 5));
            return folder + new string('a', length - folder.Length - 3) + ".md";
        }
        var state = RecentList.Default.Opened(PathOf(1021), 1).Opened(PathOf(1022), 2);
        Assert.True(state.Valid());
        Assert.Equal(2, state.Items.Length);
        Assert.Equal(PathOf(1021), Assert.Single(state.Destinations()).Path);
        var legacy = JsonSerializer.Deserialize<RecentList>("""{"Enabled":true,"Items":[{"Path":"C:\\old.pdf"}]}""");
        Assert.Equal(@"C:\old.pdf", Assert.Single(legacy!.Destinations()).Path);
    }

    [Fact]
    public void DeletedParagraphFallsBackToItsChapterInsteadOfANewShortParagraph()
    {
        var old = MarkdownReader.Parse("# 旧章\n\n旧段\n\n# 原章\n\n北窗今夜安静可读");
        var saved = SavedPlace.Capture(@"C:\稿.md", LocationMatcher.Capture(old, 1, 3, 6, 43, 30), .8);
        var changed = MarkdownReader.Parse("# 前插\n\n内容\n\n# 旧章\n\n短\n\n# 原章\n\n其他内容");
        var (anchor, nearby) = saved.Resolve(changed, 2, default);
        Assert.True(nearby);
        Assert.Equal("原章", anchor!.BlockText);
        Assert.Equal(0, anchor.CharOffset);
    }

    [Fact]
    public void SavedPositionHasNoContentAndSurvivesInsertionBeforeRepeatedPassage()
    {
        const string path = @"C:\unique-passage.md";
        const string source = "# chapter-one\n\nsame text\n\nsouthern neighbour\n\n# chapter-two\n\nsame text\n\nnorthern neighbour";
        var old = MarkdownReader.Parse(source);
        var mark = LocationMatcher.Capture(old, 3, 4, 2, 102, 30);
        var saved = SavedPlace.Capture(path, mark, .75);
        Assert.True(saved.Valid());
        var payload = JsonSerializer.Serialize(saved);
        foreach (var word in new[] { "unique-passage", "same text", "chapter-two", "neighbour" })
            Assert.DoesNotContain(word, payload);
        var reopened = MarkdownReader.Parse("new beginning\n\n" + source);
        var recovered = saved.Resolve(reopened, 6, default);
        Assert.False(recovered.Approximate);
        Assert.Equal(5, recovered.Anchor!.BlockIndex);
        Assert.Equal(102, recovered.Anchor.ViewportY);
        Assert.Equal(2, recovered.Anchor.CharOffset);
        Assert.False((saved with { Y = double.NaN }).Valid());
        Assert.False((saved with { Text = "not-a-digest" }).Valid());
        Assert.Same(PositionList.Default, PositionList.Default.Remember(saved));
        var enabled = new PositionList(true, []).Remember(saved);
        Assert.Equal(saved, enabled.Find(path.ToUpperInvariant()));
        Assert.Null(enabled.Find(@"C:\other.md"));
        Assert.False((enabled with { Enabled = false }).Valid());
        Assert.True(saved.Resolve(MarkdownReader.Parse("replacement"), 7, default).Approximate);
        Assert.Null(saved.Resolve(MarkdownReader.Parse(""), 7, default).Anchor);
    }
}
