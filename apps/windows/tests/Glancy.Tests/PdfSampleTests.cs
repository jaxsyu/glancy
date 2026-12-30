using System.IO;
using Glancy.Pdf;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfSampleTests
{
    private static byte[] Fixture(string file) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", file + ".pdf"));

    [Fact]
    public async Task AUserPasswordIsNeverRequestedOrGuessed()
    {
        var error = await Assert.ThrowsAsync<PdfException>(() => PdfBook.Open(Fixture("needs-password"), default));
        Assert.Equal(PdfIssue.Locked, error.Issue);
    }

    [Fact]
    public async Task AProtectedTextPageHasInkButNoTextOrSelectionRoute()
    {
        var original = Fixture("no-copy");
        await using var book = await PdfBook.Open(original, default);
        Assert.False(book.CanCopy);
        Assert.Same(PdfText.Restricted, await book.Text(0, false, default));
        Assert.Same(PdfText.Restricted, await book.Text(0, true, default));
        var image = await book.Render(0, 612, 792, default);
        Assert.Contains(image.Bgr32, b => b < 64);
        Assert.Equal(original, Fixture("no-copy"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BookletHasMatchingVisibleAndSearchablePages(bool scan, bool coverOnly)
    {
        await using var book = await PdfBook.Open(PdfSamples.Booklet(scan, coverOnly), default);
        Assert.Equal(3, book.Pages.Count);
        Assert.Equal(3, (await book.Bookmarks(default)).Count);
        for (int i = 0; i < book.Pages.Count; i++)
        {
            var ink = await book.Render(i, 300, 450, default);
            Assert.Contains(ink.Bgr32, b => b < 64);
            var text = await book.Text(i, true, default);
            if (scan && (!coverOnly || i == 0)) Assert.Equal(TextAccess.Empty, text.Access);
            else Assert.Contains("Budget 72846", text.Value);
        }
    }
}
