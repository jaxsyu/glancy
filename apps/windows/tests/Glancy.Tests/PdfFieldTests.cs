using System.Text;
using Glancy.Pdf;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfFieldTests
{
    internal static byte[] Simple(string value, string attributes = "", bool supplied = false,
        string appearance = "0.1 0.3 0.6 rg 1 0 0 1 84 10 Tm (6400) Tj", string placement = "/P 3 0 R")
    {
        var text = "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";
        var ink = "/Tx BMC q 0 0 200 30 re W n BT /Helv 14 Tf " + appearance + " ET Q EMC";
        var generate = supplied ? "" : "/NeedAppearances true";
        var ap = supplied ? "/AP << /N 7 0 R >>" : "";
        return PdfBookTests.Single("BT /F1 20 Tf 40 700 Td (Budget) Tj ET",
            catalog: "/AcroForm << /Fields [6 0 R] /DR << /Font << /F1 5 0 R >> >> /DA (/F1 12 Tf 0 g) " + generate + " >>",
            page: "/Annots [6 0 R]", extra: [
                "<< /Type /Annot /Subtype /Widget /FT /Tx /T (Amount) /V " + text +
                    $" /Rect [60 490 260 520] {placement} /F 4 {attributes} {ap} >>",
                "<< /Type /XObject /Subtype /Form /BBox [0 0 200 30] /Resources << /Font << /Helv 5 0 R >> >>" +
                    $" /Length {ink.Length} >>\nstream\n{ink}\nendstream"]);
    }

    private static PdfMetric? Metric(char c) =>
        new(c > 255 ? 1 : .56, .8, .2, c == ' ' ? default : new(0, -.7, c > 255 ? .95 : .53, .12));

    [Theory]
    [InlineData("6400", true, 144)]
    [InlineData("6400", false, 62)]
    [InlineData("研发部 Q4 预算 6400 元", false, 62)]
    public async Task StaticValueHasOneTextRangeWithMatchingGeometry(string value, bool supplied, int left)
    {
        var bytes = Simple(value, supplied: supplied);
        var copy = bytes.ToArray();
        await using var book = await PdfBook.Open(bytes, default, Metric);
        var field = Assert.Single((await book.Render(0, 612, 792, default)).Fields);
        Assert.Equal(value, field.Value);
        Assert.Equal(supplied ? new PdfInk(26, 76, 153) : default, field.Color);
        var page = await book.Text(0, true, default);
        Assert.Equal("Budget\n" + value, page.Value);
        Assert.Equal(page.Value, (await book.Text(0, false, default)).Value);
        var glyphs = page.Glyphs.Skip(page.First(7)).ToArray();
        Assert.Equal(value.Length, glyphs.Length);
        Assert.Equal(left, glyphs[0].Box.Left);
        Assert.All(glyphs, glyph => Assert.True(field.Clip.Contains(glyph.Box.Left, glyph.Box.Top)));
        Assert.Equal(copy, bytes);
    }

    [Theory]
    [InlineData("6400", "/AA << >>", false)]
    [InlineData("6400", "/A << /S /Launch >>", true)]
    [InlineData("文本\u202e123", "", false)]
    [InlineData("预算\n金额", "", false)]
    [InlineData("6412", "", true)]
    [InlineData("不允许超过原字段边界以免造成金额缺位和误读", "", false)]
    public async Task RejectsActiveClippedOrMismatchedFields(string text, string flags, bool supplied)
    {
        var error = await Assert.ThrowsAsync<PdfException>(() =>
            PdfBook.Open(Simple(text, flags, supplied), default, Metric));
        Assert.Equal(PdfIssue.Forms, error.Issue);
    }

    [Fact]
    public async Task MissingGlyphUnrelatedPageAndExtraOperatorsFailClosed()
    {
        foreach (var data in new[]
        {
            Simple("6400", placement: "/P 2 0 R"),
            Simple("6400", supplied: true, appearance: "0 g 3 11 Td (6400) Tj /X1 Do"),
            Simple("6400", supplied: true, appearance: "0 g 195 11 Td (6400) Tj")
        })
            Assert.Equal(PdfIssue.Forms, (await Assert.ThrowsAsync<PdfException>(() =>
                PdfBook.Open(data, default, Metric))).Issue);
        var missing = await Assert.ThrowsAsync<PdfException>(() =>
            PdfBook.Open(Simple("预算"), default, c => c == '算' ? null : Metric(c)));
        Assert.Equal(PdfIssue.Forms, missing.Issue);
    }
}
