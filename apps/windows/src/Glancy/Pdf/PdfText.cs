using System.Runtime.InteropServices;
using System.Text;
using static Glancy.Pdf.Pdfium;

namespace Glancy.Pdf;

internal static partial class Pdfium
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct NativeBox(float Left, float Top, float Right, float Bottom);

    [DllImport(Library)] internal static extern nint FPDFText_LoadPage(nint page);
    [DllImport(Library)] internal static extern void FPDFText_ClosePage(nint text);
    [DllImport(Library)] internal static extern int FPDFText_CountChars(nint text);
    [DllImport(Library)] internal static extern uint FPDFText_GetUnicode(nint text, int index);
    [DllImport(Library)] internal static extern int FPDFText_HasUnicodeMapError(nint text, int index);
    [DllImport(Library)] internal static extern int FPDFPage_GetRotation(nint page);
    [DllImport(Library)] internal static extern int FPDFText_GetCharOrigin(nint text, int index, out double x, out double y);
    [DllImport(Library)] internal static extern float FPDFText_GetCharAngle(nint text, int index);
    [DllImport(Library)] internal static extern int FPDFText_GetLooseCharBox(nint text, int index, out NativeBox box);
    [DllImport(Library)] internal static extern int FPDFText_GetCharBox(nint text, int index,
        out double left, out double right, out double bottom, out double top);
}

internal enum TextAccess { Available, Empty, Unreadable, Restricted }

// UTF-16 insertion offsets are shared by the text index, copy, find and mouse
// selection. A surrogate pair has one glyph box. Synthetic line breaks have none.
internal readonly record struct PdfGlyph(int Start, int Length, PdfRect Box, byte Direction = 0)
{
    internal int End => Start + Length;
}

internal sealed record PdfText(TextAccess Access, string Value, IReadOnlyList<PdfGlyph> Glyphs)
{
    internal static readonly PdfText Restricted = new(TextAccess.Restricted, "", []);
    internal static readonly PdfText Empty = new(TextAccess.Empty, "", []);
    internal static readonly PdfText Unreadable = new(TextAccess.Unreadable, "", []);

    internal int First(int offset)
    {
        int lo = 0, hi = Glyphs.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (Glyphs[mid].End <= offset)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }
}

internal sealed partial class PdfBook
{
    internal Task<PdfText> Text(int index, bool geometry, CancellationToken token,
        PdfPriority priority = PdfPriority.Index)
    {
        if (!CanCopy)
            return Task.FromResult(PdfText.Restricted);
        return WithPage(index, priority, token, page => _overlays.WithFields(index, Extract(page), geometry));

        PdfText Extract(nint page)
        {
            var text = FPDFText_LoadPage(page);
            if (text == 0)
                return PdfText.Unreadable;
            try
            {
                var count = FPDFText_CountChars(text);
                if (count is < 0 or > 500_000)
                    return PdfText.Unreadable;
                if (count == 0)
                    return PdfText.Empty;
                var map = geometry ? PageTransform.From(page, _sizes[index]) : default;
                var value = new StringBuilder(count);
                var glyphs = new List<PdfGlyph>(geometry ? count : 0);
                bool bad = false, readable = false;
                // PDFium may sort clockwise-rotated horizontal lines by screen X.
                // Reverse only a complete, strictly bottom-to-top series in page
                // space. Keep vertical, mixed and multi-column order untouched.
                bool reversed = FPDFPage_GetRotation(page) == 1, lineStart = true;
                double lastY = double.NegativeInfinity;
                for (int i = 0; i < count; ++i)
                {
                    if ((i & 127) == 0)
                        token.ThrowIfCancellationRequested();
                    var code = FPDFText_GetUnicode(text, i);
                    if (code == '\r')
                        code = '\n';
                    else if (code == '\n' && i > 0 && FPDFText_GetUnicode(text, i - 1) == '\r')
                        continue;
                    if (code is 0 or 0xfffd || !Rune.TryCreate(code, out var rune) ||
                        FPDFText_HasUnicodeMapError(text, i) == 1)
                    {
                        bad = true;
                        value.Append('\ufffd');
                        continue;
                    }
                    if (Rune.IsControl(rune) && code is not ('\t' or '\n'))
                        continue;
                    readable |= !Rune.IsWhiteSpace(rune);
                    if (reversed)
                    {
                        if (code == '\n') lineStart = true;
                        else if (lineStart && !Rune.IsWhiteSpace(rune))
                        {
                            lineStart = false;
                            var angle = FPDFText_GetCharAngle(text, i);
                            if (angle is < 0 or > .001f ||
                                FPDFText_GetCharOrigin(text, i, out _, out var y) == 0 || !(y > lastY))
                                reversed = false;
                            else lastY = y;
                        }
                    }
                    var start = value.Length;
                    if (rune.IsBmp)
                        value.Append((char)code);
                    else
                        value.Append(rune.ToString());
                    if (!geometry || code == '\n')
                        continue;
                    var box = FPDFText_GetLooseCharBox(text, i, out var bounds) != 0
                        ? map.Bounds(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom) : default;
                    if (!box.Valid && FPDFText_GetCharBox(text, i, out var l, out var r, out var b, out var t) != 0)
                        box = map.Bounds(l, t, r, b);
                    if (box.Valid)
                    {
                        double angle = FPDFText_GetCharAngle(text, i);
                        var (sin, cos) = Math.SinCos(angle < 0 || !double.IsFinite(angle) ? 0 : angle);
                        double dx = map.XAxis.X * cos + map.YAxis.X * sin;
                        double dy = map.XAxis.Y * cos + map.YAxis.Y * sin;
                        byte direction = (byte)(Math.Abs(dx) >= Math.Abs(dy) ? (dx >= 0 ? 0 : 2) : (dy >= 0 ? 1 : 3));
                        glyphs.Add(new PdfGlyph(start, value.Length - start, box, direction));
                    }
                }
                if (reversed && readable) return OrderLines(value.ToString(), glyphs, token);
                return readable ? new PdfText(TextAccess.Available, value.ToString(), glyphs)
                    : bad ? PdfText.Unreadable : PdfText.Empty;
            }
            finally { FPDFText_ClosePage(text); }
        }
    }

    private static PdfText OrderLines(string value, List<PdfGlyph> glyphs, CancellationToken token)
    {
        if (!value.Contains('\n')) return new(TextAccess.Available, value, glyphs);
        var ordered = new StringBuilder(value.Length);
        var boxes = new List<PdfGlyph>(glyphs.Count);
        int end = value.Length, last = glyphs.Count;
        while (end >= 0)
        {
            token.ThrowIfCancellationRequested();
            int start = value.AsSpan(0, end).LastIndexOf('\n') + 1;
            int first = last;
            while (first > 0 && glyphs[first - 1].Start >= start) first--;
            for (int i = first; i < last; ++i)
                boxes.Add(glyphs[i] with { Start = ordered.Length + glyphs[i].Start - start });
            ordered.Append(value, start, end - start);
            if (start > 0) ordered.Append('\n');
            end = start - 1;
            last = first;
        }
        return new(TextAccess.Available, ordered.ToString(), boxes);
    }
}
