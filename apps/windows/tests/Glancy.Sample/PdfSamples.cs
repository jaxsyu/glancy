using System.IO;
using System.Text;

namespace Glancy.Tests;

internal static class PdfSamples
{
    internal static byte[] Assemble(params string[] objects)
    {
        var pdf = new StringBuilder("%PDF-1.4\n");
        var table = new StringBuilder($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        for (var i = 0; i < objects.Length; i++)
        {
            table.Append($"{pdf.Length:D10} 00000 n \n");
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var offset = pdf.Length;
        pdf.Append(table).Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{offset}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    internal static byte[] Single(string content, int rotation = 0, string catalog = "",
        string page = "", params string[] extra) => Assemble([
        $"<< /Type /Catalog /Pages 2 0 R {catalog} >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        $"<< /Type /Page /MediaBox [0 0 612 792] /Rotate {rotation} /Parent 2 0 R /Contents 4 0 R " +
            $"/Resources << /Font << /F1 5 0 R >> >> {page} >>",
        $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>", .. extra]);

    internal static byte[] Simple(string value, string attributes = "", bool supplied = false,
        string appearance = "0.1 0.3 0.6 rg 1 0 0 1 84 10 Tm (6400) Tj", string placement = "/P 3 0 R")
    {
        var text = "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";
        var ink = "/Tx BMC q 0 0 200 30 re W n BT /Helv 14 Tf " + appearance + " ET Q EMC";
        var generate = supplied ? "" : "/NeedAppearances true";
        var ap = supplied ? "/AP << /N 7 0 R >>" : "";
        return Single("BT /F1 20 Tf 40 700 Td (Budget) Tj ET",
            catalog: "/AcroForm << /Fields [6 0 R] /DR << /Font << /F1 5 0 R >> >> /DA (/F1 12 Tf 0 g) " + generate + " >>",
            page: "/Annots [6 0 R]", extra: [
                "<< /Type /Annot /Subtype /Widget /FT /Tx /T (Amount) /V " + text +
                    $" /Rect [60 490 260 520] {placement} /F 4 {attributes} {ap} >>",
                "<< /Type /XObject /Subtype /Form /BBox [0 0 200 30] /Resources << /Font << /Helv 5 0 R >> >>" +
                    $" /Length {ink.Length} >>\nstream\n{ink}\nendstream"]);
    }

    internal static byte[] Booklet(bool scan, bool coverOnly = false)
    {
        const string image = "q 400 0 0 50 60 520 cm /Scan Do Q";
        string[] pixels = ["1111 0111 0110 1001 0000 1111 0010 1001",
                           "1000 1000 1001 1101 0000 0001 0110 1001",
                           "1111 1000 1111 1011 0000 1111 0010 1111",
                           "0001 1000 1001 1001 0000 0001 0010 0001",
                           "1111 0111 1001 1001 0000 1111 0111 0001"];
        string bits = string.Concat(pixels.SelectMany(row => row + " ").Select(p => p == '1' ? "12" : "F7")) + ">";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /Outlines 11 0 R >>",
            "<< /Type /Pages /Count 3 /Kids [3 0 R 5 0 R 7 0 R] >>"
        };
        for (int i = 0; i < 3; i++)
        {
            int rotation = !scan && i == 1 ? 90 : 0;
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Rotate {rotation} " +
                $"/Contents {4 + 2 * i} 0 R /Resources << /Font << /F1 9 0 R >> /XObject << /Scan 10 0 R >> >> >>");
            string body = scan && (!coverOnly || i == 0) ? image :
                $"BT /F1 26 Tf 60 710 Td (Section {i + 1}) Tj /F1 18 Tf 0 -50 Td (Budget 72846) Tj " +
                $"0 -320 Td (Monthly BUDGET 3,200) Tj 0 -270 Td (Last line of page {i + 1}) Tj ET";
            objects.Add($"<< /Length {body.Length} >>\nstream\n{body}\nendstream");
        }
        return Assemble([.. objects, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /XObject /Subtype /Image /Width 40 /Height 5 /ColorSpace /DeviceGray " +
                $"/BitsPerComponent 8 /Filter /ASCIIHexDecode /Length {bits.Length} >>\nstream\n{bits}\nendstream",
            "<< /Type /Outlines /First 12 0 R /Last 14 0 R /Count 3 >>",
            "<< /Parent 11 0 R /Title (Part I) /Dest [3 0 R /Fit] /First 13 0 R /Last 13 0 R /Next 14 0 R >>",
            "<< /Parent 12 0 R /Title (Detail) /Dest [5 0 R /XYZ 0 660 null] >>",
            "<< /Parent 11 0 R /Title (Appendix) /Prev 12 0 R /A << /S /GoTo /D [7 0 R /FitH 380] >> >>"]);
    }

    internal static byte[] Unreadable()
    {
        const string map = "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
            "/CMapName /BrokenUnicode def\n/CMapType 2 def\n1 begincodespacerange\n<00> <FF>\n" +
            "endcodespacerange\n1 beginbfchar\n<41> <FFFD>\nendbfchar\nendcmap\n" +
            "CMapName currentdict /CMap defineresource pop\nend\nend";
        const string text = "BT /F1 26 Tf 60 710 Td (AAAA) Tj ET";
        return Assemble("<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {text.Length} >>\nstream\n{text}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /ToUnicode 6 0 R >>",
            $"<< /Length {map.Length} >>\nstream\n{map}\nendstream");
    }

    // Every byte on the cold path describes visible content. No padding stream.
    internal static byte[] Journal(int pages, bool withPictures)
    {
        var kids = string.Join(" ", Enumerable.Range(0, pages).Select(i => $"{4 + i * (withPictures ? 3 : 2)} 0 R"));
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {pages} /Kids [{kids}] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };
        for (int i = 1; i <= pages; i++)
        {
            int start = objects.Count + 1;
            var image = withPictures ? $"/XObject << /Photo {start + 2} 0 R >>" : "";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {start + 1} 0 R " +
                $"/Resources << /Font << /F1 3 0 R >> {image} >> >>");
            var body = new StringBuilder();
            body.Append($"BT /F1 24 Tf 56 718 Td (Coastal survey    /    Site-{i:D3}) Tj /F1 12 Tf 0 -36 Td ");
            for (int j = 0; j < (withPictures ? 12 : 26); j++)
                body.Append($"(Station {j + 1:D2}     Tide gauge {100 + (i * 31 + j * 7) % 109} cm      Wind {(i + j) % 8} knots      Survey {(j + i) % 27 + 1:D2}) Tj 0 -22 Td ");
            body.Append($"ET BT /F1 12 Tf 56 42 Td (Page {i} of {pages}) Tj ET");
            if (withPictures) body.Append(" q 288 0 0 304 56 92 cm /Photo Do Q");
            objects.Add($"<< /Length {body.Length} >>\nstream\n{body}\nendstream");
            if (!withPictures) continue;
            var pixels = new byte[256 * 270 * 3];
            for (int y = 0; y < 270; y++)
            for (int x = 0; x < 256; x++)
            {
                int p = (y * 256 + x) * 3;
                int wave = (x * x / 360 + 3 * i + y) % 36;
                bool water = y > 115 + (x + 7 * i) % 121 / 6;
                pixels[p] = (byte)(water ? 25 + wave : 130 + y / 2);
                pixels[p + 1] = (byte)(water ? 94 + wave : 182 + y / 3);
                pixels[p + 2] = (byte)(water ? 110 + wave : 204 + y / 4);
            }
            objects.Add("<< /Type /XObject /Subtype /Image /Width 256 /Height 270 /ColorSpace /DeviceRGB " +
                $"/BitsPerComponent 8 /Length {pixels.Length} >>\nstream\n{Encoding.Latin1.GetString(pixels)}\nendstream");
        }
        return Assemble([.. objects]);
    }

    private const string BudgetText = "BT /F1 24 Tf 60 620 Td (Budget 72846) Tj ET";

    internal static byte[] Highlight() => Single(BudgetText, page: "/Annots [6 0 R]", extra:
        ["<< /Subtype /Highlight /Rect [57 614 219 642] /QuadPoints [57 642 219 642 57 614 219 614] /C [1 1 0] >>"]);

    internal static void Write(string folder)
    {
        var samples = new Dictionary<string, byte[]>
        {
            ["pages"] = Booklet(false),
            ["unreadable"] = Unreadable(),
            ["survey-50"] = Journal(50, true),
            ["survey-500"] = Journal(500, false),
            ["scan"] = Booklet(true),
            ["scan-first"] = Booklet(true, true),
            ["form"] = Simple("6400"),
            ["form-cjk"] = Simple("预算金额"),
            ["form-mixed"] = Simple("研发部 Q4 预算 6400 元"),
            ["form-blue"] = Simple("6400", supplied: true),
            ["form-mismatch"] = Simple("9400", supplied: true),
            ["first-page"] = Single(BudgetText, catalog: "/OpenAction [3 0 R /Fit]"),
            ["active"] = Single(BudgetText, catalog: "/OpenAction << /S /Named /N /FirstPage /Next << /S /Named /N /LastPage >> >>"),
            ["highlight"] = Highlight(),
            ["damaged"] = Single(BudgetText)[..48],
            ["invalid"] = "Plain text"u8.ToArray()
        };
        foreach (var (name, bytes) in samples)
        {
            using var stream = new FileStream(Path.Combine(folder, name + ".pdf"), FileMode.CreateNew, FileAccess.Write);
            stream.Write(bytes);
            Console.WriteLine($"{name} {bytes.Length} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}");
        }
    }
}
