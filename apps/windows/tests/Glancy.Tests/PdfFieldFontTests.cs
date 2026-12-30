using Glancy.Pdf;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfFieldFontTests
{
    [Theory]
    [InlineData("6400", true)]
    [InlineData("研发部 Q4 预算 6400 元", false)]
    public async Task ValidatedSystemGlyphsCanBeDrawnWithoutClipping(string text, bool supplied)
    {
        var fonts = new PdfFieldFonts();
        await using var book = await PdfBook.Open(PdfFieldTests.Simple(text, supplied: supplied), default, fonts.Measure);
        var page = await book.Render(0, 612, 792, default);
        var field = Assert.Single(page.Fields);
        var drawing = fonts.Draw(field);
        Assert.True(drawing.IsFrozen);
        Assert.False(drawing.Bounds.IsEmpty);
        Assert.True(field.Area.Contains(drawing.Bounds.Left, drawing.Bounds.Top));
        Assert.True(field.Area.Contains(drawing.Bounds.Right, drawing.Bounds.Bottom));
        Assert.InRange(drawing.Bounds.Width, 16, 198);
    }
}
