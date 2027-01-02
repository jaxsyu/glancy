using Glancy.Files;

namespace Glancy.Reading;

internal enum PictureRange { Distant, Nearby, Visible }

internal readonly record struct PictureSize(double Width, double Height)
{
    // One viewport of slack on either side, after visible requests.
    internal static PictureRange Range(double top, double height, double viewport)
    {
        if (viewport <= 0 || height <= 0 || top + height < -viewport || top > 2 * viewport)
            return PictureRange.Distant;
        return top < viewport && top + height > 0 ? PictureRange.Visible : PictureRange.Nearby;
    }

    internal static PictureSize Fit(InlineSpan span, ReadingBlockKind kind, double column,
        double em, RasterInfo? source)
    {
        var table = kind == ReadingBlockKind.Table;
        var block = kind == ReadingBlockKind.Image;
        double limit = Math.Max(1, table ? Math.Min(9 * em, column) : column);
        if (source == null && block)
        {
            var reserved = Math.Min(limit, span.Width ?? limit);
            return new(reserved, Math.Min(limit, span.Height ?? Math.Min(212, reserved / 2)));
        }
        if (source == null && (table || span.Height == null))
            return new(Math.Min(limit, span.Width ?? 8 * em), 42);

        double height = table ? 1.65 * em : 720;
        double w, h;
        if (source is { } info)
        {
            // A single supplied side defines the other. Two sides define a box.
            var (width, naturalHeight) = info.DisplaySize;
            double ratio = span.Width.HasValue ? (double)span.Width.Value / width :
                span.Height.HasValue ? (double)span.Height.Value / naturalHeight : 1;
            if (span.Height.HasValue) ratio = Math.Min(ratio, (double)span.Height.Value / naturalHeight);
            w = width * ratio;
            h = naturalHeight * ratio;
        }
        else
        {
            w = span.Width ?? Math.Min(limit, 8 * em);
            h = span.Height.GetValueOrDefault(42);
        }
        double fit = Math.Min(1, Math.Min(limit / Math.Max(1, w), height / Math.Max(1, h)));
        return new(Math.Max(1, w * fit), Math.Max(1, h * fit));
    }

    internal int Needed(RasterInfo source, double scale) =>
        (int)Math.Clamp(Math.Ceiling(Math.Max(Width, Height) * scale),
            1, Math.Min(RasterInfo.DecodeEdge, Math.Max(source.Width, source.Height)));
}
