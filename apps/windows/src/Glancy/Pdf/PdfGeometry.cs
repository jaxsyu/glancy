using System.Runtime.InteropServices;
using static Glancy.Pdf.Pdfium;

namespace Glancy.Pdf;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PageSize(float Width, float Height)
{
    internal bool Valid => Width is >= 1 and <= 14400 && Height is >= 1 and <= 14400;
}

internal readonly record struct PdfPoint(double X, double Y);

internal readonly record struct PdfRect(double Left, double Top, double Right, double Bottom)
{
    internal double Width => Right - Left;
    internal double Height => Bottom - Top;
    internal bool Valid => Width > 0 && Height > 0 && double.IsFinite(Width) && double.IsFinite(Height);
    internal bool Contains(double x, double y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
    internal PdfRect Union(PdfRect other) => !Valid ? other : !other.Valid ? this :
        new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
}

// Convert native page coordinates (including crop and intrinsic rotation) to
// the top-left coordinate space of the displayed sheet, in PDF points.
internal readonly record struct PageTransform(PdfPoint Origin, PdfPoint XAxis, PdfPoint YAxis)
{
    internal static PageTransform From(nint page, PageSize size)
    {
        const int precision = 256;
        var w = (int)Math.Round(size.Width * precision);
        var h = (int)Math.Round(size.Height * precision);
        PdfPoint Map(double x, double y)
        {
            if (FPDF_PageToDevice(page, 0, 0, w, h, 0, x, y, out var u, out var v) == 0)
                throw new PdfException(PdfIssue.Damaged);
            return new((double)u * size.Width / w, (double)v * size.Height / h);
        }
        var origin = Map(0, 0);
        var dx = Map(1024, 0);
        var dy = Map(0, 1024);
        return new(origin, new((dx.X - origin.X) / 1024, (dx.Y - origin.Y) / 1024),
            new((dy.X - origin.X) / 1024, (dy.Y - origin.Y) / 1024));
    }

    internal PdfPoint Map(double x, double y) =>
        new(Origin.X + XAxis.X * x + YAxis.X * y, Origin.Y + XAxis.Y * x + YAxis.Y * y);

    internal PdfRect Bounds(double x0, double y0, double x1, double y1)
    {
        var start = Map(x0, y0);
        var end = Map(x1, y1);
        return new(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            Math.Max(start.X, end.X), Math.Max(start.Y, end.Y));
    }
}
