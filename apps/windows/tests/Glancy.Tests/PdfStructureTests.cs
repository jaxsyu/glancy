using System.IO;
using System.IO.Compression;
using System.Text;
using Glancy.Pdf;
using Xunit;

namespace Glancy.Tests;

public sealed class PdfStructureTests
{
    // Compressed object 1 (catalog), with the remaining objects outside its
    // object stream. The cross-reference stream itself uses PNG Up + Flate.
    internal static byte[] Compressed(string additional, bool explicitNull = false)
    {
        static byte[] Flate(byte[] bytes)
        {
            using var output = new MemoryStream();
            using (var encoder = new ZLibStream(output, CompressionLevel.Optimal, true))
                encoder.Write(bytes);
            return output.ToArray();
        }
        var pdf = new MemoryStream();
        void Put(string value) => pdf.Write(Encoding.ASCII.GetBytes(value));
        Put("%PDF-1.7\n");
        int pages = (int)pdf.Length;
        Put("2 0 obj\n<< /Type /Pages /Count 1 /Kids [3 0 R] >>\nendobj\n");
        int page = (int)pdf.Length;
        Put("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] >>\nendobj\n");
        int container = (int)pdf.Length;
        var body = Flate(Encoding.ASCII.GetBytes("1 0 << /Type /Catalog /Pages 2 0 R " + additional + " >>"));
        string filter = explicitNull ? "/Filter [/FlateDecode] /DecodeParms [null]" : "/Filter /FlateDecode";
        Put($"4 0 obj\n<< /Type /ObjStm /N 1 /First 4 /Length {body.Length} {filter} >>\nstream\n");
        pdf.Write(body);
        Put("\nendstream\nendobj\n");
        int xref = (int)pdf.Length;
        var rows = new List<byte>();
        byte[] previous = new byte[5];
        void Add(byte type, int offset, ushort generation = 0)
        {
            byte[] now = [type, (byte)(offset >> 8), (byte)offset, (byte)(generation >> 8), (byte)generation];
            rows.Add(2);
            for (int i = 0; i < 5; i++) rows.Add((byte)(now[i] - previous[i]));
            previous = now;
        }
        Add(0, 0, 65535);
        Add(2, 4);
        Add(1, pages);
        Add(1, page);
        Add(1, container);
        Add(1, xref);
        var table = Flate(rows.ToArray());
        Put($"5 0 obj\n<< /Type /XRef /W [1 2 2] /Size 6 /Length {table.Length} /Root 1 0 R " +
            "/Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 5 >> >>\nstream\n");
        pdf.Write(table);
        Put($"\nendstream\nendobj\nstartxref\n{xref}\n%%EOF\n");
        return pdf.ToArray();
    }

    [Fact]
    public async Task SupportsNullEntryInFilterParameterArray()
    {
        await using var book = await PdfBook.Open(Compressed("", true), default);
        Assert.Equal(new PageSize(300, 400), Assert.Single(book.Pages));
    }

    [Fact]
    public async Task ComparesFractionalPageDimensionsAtNativePrecisionWithoutIgnoringCrop()
    {
        static byte[] A4(string crop) => PdfBookTests.Assemble(
            "<< /Type /Catalog /Pages 2 0 R /OpenAction [3 0 R /Fit] >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] /MediaBox [0 0 595.28 841.89] >>",
            $"<< /Type /Page /Parent 2 0 R /CropBox [0 0 {crop}] >>");
        await using var book = await PdfBook.Open(A4("595.28 841.89"), default);
        Assert.Equal(new PageSize(595.28f, 841.89f), Assert.Single(book.Pages));
        var error = await Assert.ThrowsAsync<PdfException>(() => PdfBook.Open(A4("590 800"), default));
        Assert.Equal(PdfIssue.Actions, error.Issue);
    }

    [Fact]
    public async Task ResolvesLiveCatalogInsideCompressedObjectStreams()
    {
        await using var safe = await PdfBook.Open(Compressed(""), default);
        Assert.Equal(new PageSize(300, 400), Assert.Single(safe.Pages));
        var active = Compressed("/OpenAction << /S /JavaScript /JS (test) >>");
        var error = await Assert.ThrowsAsync<PdfException>(() => PdfBook.Open(active, default));
        Assert.Equal(PdfIssue.Actions, error.Issue);
    }

    [Theory]
    [InlineData("/OpenAction << /S /Named /N /FirstPage >>")]
    [InlineData("/OpenAction << /Type /Action /S /GoTo /D [3 0 R /Fit] >>")]
    [InlineData("/OpenAction [3 0 R /Fit]")]
    [InlineData("/OpenAction 6 0 R")]
    public async Task OnlyInertInitialPageIsAccepted(string entry)
    {
        var bytes = PdfBookTests.Single("BT (/AA /AcroForm) Tj ET", catalog: entry,
            extra: ["<< /S /Named /N /FirstPage >>"]);
        var original = bytes.ToArray();
        await using var book = await PdfBook.Open(bytes, default);
        Assert.Single(book.Pages);
        Assert.Equal(original, bytes);
    }

    [Theory]
    [InlineData("/AA << >>", "")]
    [InlineData("/Ope#6eAction << /S /Named /N /FirstPage /Next << /S /Launch >> >>", "")]
    [InlineData("/OpenAction [2 0 R /Fit]", "")]
    [InlineData("/OpenAction << /S /GoToR /D [0 /Fit] >>", "")]
    [InlineData("/Names 6 0 R", "")]
    [InlineData("", "/A#41 << /O << /S /JavaScript /JS () >> >>")]
    [InlineData("", "/Annots [<< /Subtype /FileAttachment /FS << >> >>]")]
    [InlineData("", "/Annots [<< /Subtype /Widget /FT /Tx >>]")]
    public async Task BlocksUnverifiedActionsWidgetsOrAttachments(string catalog, string page)
    {
        var data = PdfBookTests.Single("", catalog: catalog, page: page, extra: ["<< /Java#53cript << >> >>"]);
        var issue = await Assert.ThrowsAsync<PdfException>(() => PdfBook.Open(data, default));
        Assert.Contains(issue.Issue, new[] { PdfIssue.Attachments, PdfIssue.Actions, PdfIssue.Forms });
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("/A << /S /Named /N /FirstPage >>", 0)]
    [InlineData("/AA << >>", 0)]
    [InlineData("/F 2", 0)]
    [InlineData("/OC << /Type /OCG /Name (Layer) >>", 0)]
    public async Task OnlyStaticHighlightsSurvive(string attributes, int expected)
    {
        var data = PdfBookTests.Single("", 90, page: "/Annots [6 0 R]", extra: [
            "<< /Subtype /Highlight /Rect [50 610 220 640] /C [1 1 0] " +
            "/QuadPoints [50 640 220 640 50 610 220 610] " + attributes + " >>"]);
        await using var book = await PdfBook.Open(data, default);
        var page = await book.Render(0, 792, 612, default);
        Assert.Equal(expected, page.Marks.Count);
        if (expected > 0)
        {
            var mark = Assert.Single(page.Marks);
            Assert.Equal(new PdfPoint(640, 50), mark.Points[0]);
            Assert.Equal(new PdfInk(255, 255, 0), mark.Color);
        }
    }
}
