using System.IO;
using Glancy.Pdf;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfTextTests
{
    [Fact]
    public async Task ActualQuoteRetainsChineseAndPriceWithPageGeometry()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "报告.pdf"));
        await using var book = await PdfBook.Open(bytes, default);
        var sheet = await book.Text(41, true, default);
        var index = await book.Text(41, false, default);
        Assert.Equal(TextAccess.Available, sheet.Access);
        Assert.Equal(sheet.Value, index.Value);
        Assert.Empty(index.Glyphs);
        Assert.Contains("维护成本", sheet.Value);
        Assert.Contains("3,200", sheet.Value);
        var start = sheet.Value.IndexOf("维护成本", StringComparison.Ordinal);
        var first = sheet.Glyphs[sheet.First(start)];
        Assert.Equal(start, first.Start);
        Assert.True(first.Box.Valid);
        Assert.InRange(first.Box.Bottom, 1, book.Pages[41].Height);
    }

    [Theory]
    [InlineData(0, 60, 152)]
    [InlineData(90, 620, 60)]
    [InlineData(180, 538, 615)]
    [InlineData(270, 155, 538)]
    public async Task GlyphPositionsMatchInkAfterRotation(int turn, double x, double y)
    {
        var data = PdfBookTests.Single("BT /F1 20 Tf 60 620 Td (Budget 72846) Tj ET", turn);
        await using var book = await PdfBook.Open(data, default);
        var sheet = await book.Text(0, true, default);
        Assert.Equal("Budget 72846", sheet.Value);
        var first = sheet.Glyphs[0].Box;
        Assert.True(first.Valid);
        Assert.InRange(Math.Abs(first.Left - x), 0, 8);
        Assert.InRange(Math.Abs(first.Top - y), 0, 8);
        Assert.Equal(0, sheet.First(0));
        Assert.Equal(7, sheet.Glyphs[sheet.First(7)].Start);
        Assert.Equal(sheet.Glyphs.Count, sheet.First(sheet.Value.Length));
    }

    [Fact]
    public async Task DrawingWithoutTextDoesNotProduceSelectableText()
    {
        await using var art = await PdfBook.Open(PdfBookTests.Single("10 10 100 100 re f"), default);
        Assert.Equal(PdfText.Empty, await art.Text(0, true, default));
    }
}
