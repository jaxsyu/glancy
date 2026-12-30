namespace Glancy.Reading;

// Mirror the Mac reader's hue-preserving dark fill. Use WCAG relative
// luminance for foreground contrast, including on custom cell backgrounds.
internal static class HtmlColors
{
    private static readonly double[] Linear = Enumerable.Range(0, 256).Select(i =>
    {
        var v = i / 255d;
        return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
    }).ToArray();

    private static double Light(int color) =>
        .2126 * Linear[color >> 16 & 255] + .7152 * Linear[color >> 8 & 255] + .0722 * Linear[color & 255];

    internal static int Fill(int color, bool dark)
    {
        if (!dark) return color;
        int r = color >> 16 & 255, g = color >> 8 & 255, b = color & 255;
        double mid = .5 * (Math.Max(r, Math.Max(g, b)) + Math.Min(r, Math.Min(g, b)));
        double shade = .16 * 255 + .105 * mid;
        double scale = .60 * shade / Math.Max(.06 * 255, Math.Min(mid, 255 - mid));
        int Channel(int n) => (int)Math.Round(shade + (n - mid) * scale);
        return Channel(r) << 16 | Channel(g) << 8 | Channel(b);
    }

    internal static double Contrast(int ink, int fill)
    {
        double a = Light(ink), b = Light(fill);
        return (Math.Max(a, b) + .05) / (Math.Min(a, b) + .05);
    }

    internal static int Ink(int color, int background, double ratio = 4.6)
    {
        if (Contrast(color, background) >= ratio) return color;
        double black = Contrast(0, background);
        double white = Contrast(0xffffff, background);
        int target = white > black ? 255 : 0;
        int low = 0, high = 255;
        while (high - low > 1)
        {
            int mid = (low + high) / 2;
            if (Contrast(Mix(mid), background) >= ratio) high = mid;
            else low = mid;
        }
        return Mix(high);

        int Mix(int n)
        {
            int Channel(int c) => ((c & 255) * (255 - n) + target * n + 127) / 255;
            return Channel(color >> 16) << 16 | Channel(color >> 8) << 8 | Channel(color);
        }
    }
}
