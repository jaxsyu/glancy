using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class HtmlFoldTests
{
    private const string Details = "<details><summary>outer</summary><p>first</p>" +
        "<details><summary>inner</summary><p>content</p></details></details>";
    private const string Text = "# Section\n\n" + Details + "\n\nlast";
    private static Disclosure Group(ReadingDocument model, int at) => model.Blocks[at].Html!.Summary!;

    [Fact]
    public void FindAndManualChangesRemainIndependentInEachWindow()
    {
        var model = MarkdownReader.Parse(Text);
        var group = Group(model, 1);
        var child = Group(model, 3);
        var folds = new HtmlFolds();
        string Visible() => ReadingRange.Entire(model).Text(model, folds);
        Assert.Equal("Section\nouter\nlast", Visible());
        Assert.True(folds.Reveal(child));
        Assert.False(folds.Reveal(child));
        Assert.Equal("Section\nouter\nfirst\ninner\ncontent\nlast", Visible());
        Assert.True(new HtmlFolds().Hidden(child));
        folds.Set(group, true);
        Assert.True(folds.Finish());
        Assert.False(folds.Hidden(group));
        Assert.True(folds.Hidden(child));
        Assert.Equal("Section\nouter\nfirst\ninner\nlast", Visible());
        Assert.True(folds.Reveal(child));
        folds.Set(child, false);
        Assert.False(folds.Finish());
        Assert.True(folds.Hidden(child));
    }

    [Fact]
    public void CopySkipsTheEntireHiddenSuffixWithoutAnExtraLine()
    {
        var model = MarkdownReader.Parse(Details);
        Assert.Equal("outer", ReadingRange.Entire(model).Text(model, new()));
        Assert.Equal("content", new ReadingRange(new(3, 0), new(3, 7)).Text(model));
        Assert.Equal("", new ReadingRange(new(3, 0), new(3, 7)).Text(model, new()));
    }

    [Fact]
    public void SpeculationRechecksManualFoldsOnReenableAndAfterReload()
    {
        const string text = "<details open><summary>first</summary><img src='https://example.com/a'></details>" +
            "\n\n![later](https://example.com/b)";
        var model = MarkdownReader.Parse(text);
        var first = FirstPicture.Find(model)!;
        var folds = new HtmlFolds();
        Assert.True(first.Eligible(model, folds));
        folds.Set(Group(model, 0), false);
        Assert.False(first.Eligible(model, folds));
        var next = MarkdownReader.Parse("intro\n\n" + text);
        var candidate = FirstPicture.Find(next)!;
        Assert.Equal(first.Address, candidate.Address);
        var changed = folds.Next(model, next);
        Assert.False(candidate.Eligible(next, changed));
        changed.Set(Group(next, 1), true);
        Assert.True(candidate.Eligible(next, changed));
    }

    [Fact]
    public void HiddenSelectionCannotBecomeTheNextQuery()
    {
        var model = MarkdownReader.Parse(Text);
        var folds = new HtmlFolds();
        var hidden = new ReadingRange(new(2, 0), new(4, 3));
        Assert.True(hidden.Visible(model, folds).IsEmpty);
        Assert.Null(TextSearch.ShortTerm(model, hidden, folds));
        var partial = new ReadingRange(new(1, 1), new(4, 4));
        Assert.Equal("uter", TextSearch.ShortTerm(model, partial, folds));
        Assert.Equal("uter", partial.Text(model, folds));
        folds.Reveal(Group(model, 3));
        Assert.False(hidden.Visible(model, folds).IsEmpty);
        Assert.Equal("content", TextSearch.ShortTerm(model, new(new(4, 0), new(4, 7)), folds));
    }

    [Fact]
    public void ChangedSummaryCanRevealTheRestoredHitWithoutInheritingOpenState()
    {
        var model = MarkdownReader.Parse(Text);
        var folds = new HtmlFolds();
        folds.Reveal(Group(model, 3));
        var previous = Assert.Single(TextSearch.Find(model, "content"));
        var next = MarkdownReader.Parse(Text.Replace("outer", "changed"));
        var current = folds.Next(model, next);
        var hits = TextSearch.Find(next, "content");
        var index = hits.Restore(model, previous, next, default);
        Assert.Equal(0, index);
        var owner = next.Blocks[hits[index].Start.Block].Html!.Owner;
        Assert.True(current.Hidden(owner));
        Assert.True(current.Reveal(owner));
        Assert.False(current.Hidden(owner));
        Assert.True(current.Finish());
        Assert.True(current.Hidden(owner));
    }

    [Fact]
    public void OpenAttributeIsADefaultAndChangesNeverBleedIntoAnotherRevision()
    {
        var model = MarkdownReader.Parse(Details.Replace("<details>", "<details open>"));
        var folds = new HtmlFolds();
        var group = Group(model, 0);
        Assert.True(folds.Expanded(group));
        folds.Set(group, false);
        Assert.True(folds.Hidden(Group(model, 2)));
        Assert.True(folds.Reveal(group));
        Assert.True(folds.Finish());
        Assert.False(folds.Expanded(group));
    }

    [Fact]
    public void OnlyUnambiguousUnchangedGroupsKeepTheirChoicesOnReload()
    {
        var model = MarkdownReader.Parse(Text);
        var folds = new HtmlFolds();
        folds.Set(Group(model, 1), true);
        folds.Reveal(Group(model, 3));
        var moved = MarkdownReader.Parse("Intro\n\n" + Text);
        var next = folds.Next(model, moved);
        Assert.False(next.Hidden(Group(moved, 4)));
        Assert.True(next.Finish());
        Assert.True(next.Hidden(Group(moved, 4)));
        Assert.True(next.Expanded(Group(moved, 2)));
        foreach (var text in new[] { Text + "\n\n" + Details, Text.Replace("Section", "Other"),
            Text.Replace("content", "changed") })
        {
            var revised = MarkdownReader.Parse(text);
            Assert.False(folds.Next(model, revised).Expanded(Group(revised, 1)));
        }
    }
}
