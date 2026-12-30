using Glancy.Pdf;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfSelectionTests
{
    [Fact]
    public async Task PrioritisesCurrentPageWithoutReorderingOrRecasingTheMatches()
    {
        await using var book = await PdfBook.Open(PdfSamples.Booklet(false), default);
        ReadingRange? first = null;
        var hits = await book.Find("budget", 1, default, range => first = range);
        Assert.Equal(TextAccess.Available, hits.Access);
        Assert.Equal(6, hits.Matches.Count);
        Assert.Equal(2, hits.Current);
        Assert.Equal(hits.Matches[2], first);
        Assert.Equal("Budget", await book.SelectedText(hits.Matches[2], default));
        Assert.Equal("BUDGET", await book.SelectedText(hits.Matches[3], default));
        var rotated = await book.Text(1, true, default);
        Assert.Equal((await book.Text(1, false, default)).Value, rotated.Value);
        var lower = rotated.Glyphs[rotated.First(hits.Matches[3].Start.Offset)];
        var upper = rotated.Glyphs[rotated.First(hits.Matches[2].Start.Offset)];
        Assert.True(upper.Box.Left > lower.Box.Left);
        Assert.Equal('B', rotated.Value[upper.Start]);
        var reverse = new ReadingRange(hits.Matches[4].End, hits.Matches[1].Start);
        string selected = Assert.IsType<string>(await book.SelectedText(reverse, default));
        Assert.StartsWith("BUDGET", selected);
        Assert.Contains("Section 2", selected);
        Assert.EndsWith("Budget", selected);
        Assert.EndsWith("Last line of page 3", await book.SelectedText(book.AllText, default));
    }

    [Fact]
    public async Task ContinuesAfterScansAndHonoursCancellationBetweenPages()
    {
        await using var scan = await PdfBook.Open(PdfSamples.Booklet(true), default);
        Assert.Equal(TextAccess.Empty, (await scan.Find("SCAN", 0, default)).Access);
        Assert.Null(await scan.SelectedText(scan.AllText, default));
        await using var mixed = await PdfBook.Open(PdfSamples.Booklet(true, true), default);
        var first = new List<ReadingRange>();
        var hits = await mixed.Find("budget", 0, default, first.Add);
        Assert.Equal(hits.Matches[0], Assert.Single(first));
        using var abandon = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mixed.Find("budget", 0, abandon.Token, _ => abandon.Cancel()));
        Assert.Equal(4, hits.Matches.Count);
        Assert.Equal(1, hits.Matches[hits.Current].Start.Block);
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            mixed.Find("Budget", 1, stop.Token, _ => stop.Cancel()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mixed.SelectedText(mixed.AllText, stop.Token));
        Assert.Equal(TextAccess.Available, (await mixed.Find("absent", 1, default)).Access);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task HitTestingFollowsTheRotatedReadingDirection(int turn)
    {
        await using var book = await PdfBook.Open(PdfSamples.Single("BT /F1 20 Tf 50 600 Td (Alpha) Tj ET", turn), default);
        var text = await book.Text(0, true, default);
        var first = text.Glyphs[0];
        Assert.Equal(turn / 90, first.Direction);
        var b = first.Box;
        PdfPoint At(double t) => new(b.Left + b.Width * t, b.Top + b.Height * t);
        Assert.Equal(0, PdfSelection.Offset(text, At(turn < 180 ? .25 : .75), false));
        Assert.Equal(1, PdfSelection.Offset(text, At(turn < 180 ? .75 : .25), false));
        Assert.Equal(0, PdfSelection.Offset(text, At(turn < 180 ? .75 : .25), false, insertion: false));
        Assert.Null(PdfSelection.Offset(text, default, false));
        Assert.Equal("Alpha", PdfSelection.ShortTerm(text, new(default, new(0, 5))));
        Assert.Single(PdfSelection.Lines(text, 0, 5));
    }
}
