namespace Glancy.Pdf;

internal readonly record struct PdfTile(int Page, int Width, int Height, int Left, int Top, int PixelWidth, int PixelHeight)
{
    private const int Side = 1024;
    internal long Bytes => 4L * PixelWidth * PixelHeight;
    internal PdfRect Destination(PdfRect page) => new(
        page.Left + page.Width * Left / Width, page.Top + page.Height * Top / Height,
        page.Left + page.Width * (Left + PixelWidth) / Width,
        page.Top + page.Height * (Top + PixelHeight) / Height);

    // Fit everyday pages into one DIB. At high zoom, rasterise in device pixels
    // directly into small clipped tiles, without allocating the whole page.
    internal static IEnumerable<PdfTile> Visible(int page, PdfRect sheet, PdfRect viewport, double dpi)
    {
        int width = Math.Clamp((int)Math.Ceiling(sheet.Width * dpi), 1, 1_048_576);
        int height = Math.Clamp((int)Math.Ceiling(sheet.Height * dpi), 1, 1_048_576);
        if (sheet.Left >= viewport.Right || sheet.Right <= viewport.Left ||
            sheet.Bottom <= viewport.Top || sheet.Top >= viewport.Bottom)
            yield break;
        if ((long)width * height <= 3_000_000 && width <= 4096 && height <= 4096)
        {
            yield return new(page, width, height, 0, 0, width, height);
            yield break;
        }
        int left = Math.Max(0, (int)((viewport.Left - sheet.Left) * width / sheet.Width)) / Side * Side;
        int top = Math.Max(0, (int)((viewport.Top - sheet.Top) * height / sheet.Height)) / Side * Side;
        double right = Math.Min(width, (viewport.Right - sheet.Left) * width / sheet.Width);
        double bottom = Math.Min(height, (viewport.Bottom - sheet.Top) * height / sheet.Height);
        for (int y = top; y < bottom; y += Side)
            for (int x = left; x < right; x += Side)
                yield return new(page, width, height, x, y, Math.Min(Side, width - x), Math.Min(Side, height - y));
    }
}
