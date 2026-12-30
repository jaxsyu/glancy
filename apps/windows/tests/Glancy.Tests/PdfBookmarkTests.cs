using Glancy.Pdf;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfBookmarkTests
{
    [Fact]
    public void RemembersExplicitChoiceAmongSamePageBookmarksUntilLeavingThatPage()
    {
        var edition = new object();
        var index = new BookmarkPages([
            new("Late", 0, new(edition, 8, null, null)),
            new("No action", 0, null),
            new("First", 0, new(edition, 1, null, null)),
            new("Second", 1, new(edition, 1, null, 170))]);
        Assert.Equal(-1, index.MoveTo(0));
        Assert.Equal(2, index.MoveTo(1));
        index.Choose(3);
        Assert.Equal(3, index.MoveTo(1));
        Assert.Equal(0, index.MoveTo(9));
        Assert.Equal(2, index.MoveTo(1));
    }

    [Theory]
    [InlineData(0, 60, 492)]
    [InlineData(90, 100, 60)]
    [InlineData(180, 432, 100)]
    [InlineData(270, 492, 432)]
    public async Task FitRectangleUsesTheDisplayedTopLeft(int rotation, double x, double y)
    {
        var bytes = PdfSamples.Single("", rotation, "/Outlines 6 0 R", extra: [
            "<< /Type /Outlines /First 7 0 R /Last 7 0 R /Count 1 >>",
            "<< /Parent 6 0 R /Title (Region) /Dest [3 0 R /FitR 60 100 180 300] >>"]);
        await using var book = await PdfBook.Open(bytes, default);
        var mark = Assert.Single(await book.Bookmarks(default));
        Assert.Equal(new PdfPoint(x, y), await book.Resolve(mark.Target!, default));
    }

    [Fact]
    public async Task OnlyLocalDestinationsOfThisEditionCanNavigate()
    {
        var data = PdfSamples.Single("", catalog: "/Outlines 6 0 R", extra: [
            "<< /Type /Outlines /First 7 0 R /Last 12 0 R /Count 6 >>",
            "<< /Parent 6 0 R /Title (Part) /Dest [3 0 R /Fit] /First 8 0 R /Last 8 0 R /Next 9 0 R >>",
            "<< /Parent 7 0 R /Title <FEFF7AE08282> /Dest [3 0 R /XYZ null 540 2] >>",
            "<< /Parent 6 0 R /Title (Web) /A << /S /URI /URI (https://example.invalid/) >> /Next 10 0 R >>",
            "<< /Parent 6 0 R /Title (Bottom) /A << /S /GoTo /D [3 0 R /FitH 32] " +
                "/Next << /S /Named /N /FirstPage >> >> /Next 11 0 R >>",
            "<< /Parent 6 0 R /Title (Invalid) /Dest [3 0 R /XYZ 0 -50 null] /Next 12 0 R >>",
            "<< /Parent 6 0 R /Title (Remote) /A << /S /GoToR /F (other.pdf) /D [0 /Fit] >> /Next 7 0 R >>"]);
        await using var book = await PdfBook.Open(data, default);
        var nodes = await book.Bookmarks(default);
        Assert.Equal(new[] { "Part", "章节", "Web", "Bottom", "Invalid", "Remote" }, nodes.Select(n => n.Title));
        Assert.Equal(new[] { 0, 1, 0, 0, 0, 0 }, nodes.Select(n => n.Depth));
        Assert.Equal(new PdfPoint(0, 0), await book.Resolve(nodes[0].Target!, default));
        Assert.Equal(new PdfPoint(0, 252), await book.Resolve(nodes[1].Target!, default));
        Assert.Null(nodes[2].Target);
        Assert.Equal(new PdfPoint(0, 760), await book.Resolve(nodes[3].Target!, default));
        Assert.Null(await book.Resolve(nodes[4].Target!, default));
        Assert.Null(nodes[5].Target);
        await using var revised = await PdfBook.Open(PdfSamples.Single(""), default);
        Assert.Empty(await revised.Bookmarks(default));
        Assert.Null(await revised.Resolve(nodes[1].Target!, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => book.Bookmarks(new CancellationToken(true)));
    }
}
