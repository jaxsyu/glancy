using Glancy.Reading;

namespace Glancy.Pdf;

internal readonly record struct PdfZoom(PageMode Mode, double Manual = 1)
{
    internal static PdfZoom ManualScale(double scale) => new(PageMode.Custom, Math.Clamp(scale, .25, 4));
}

internal readonly record struct PdfLocation(int Page, double Y, double Center, PdfZoom Zoom)
{
    internal static PdfLocation Start(int index, PdfZoom zoom) => new(index, 0, .5, zoom);
    internal static PdfLocation? From(SavedPlace? saved) =>
        saved is { Mode: { } mode } && saved.Valid() && saved.Scale is >= .25 and <= 4
            ? new(saved.Index, saved.Y, saved.Proportion, new(mode, saved.Scale)) : null;
    internal SavedPlace Save(string path) =>
        new(SavedPlace.Key(path), Page, 0, Y, Center, Mode: Zoom.Mode, Scale: Math.Clamp(Zoom.Manual, .25, 4));
}

// Intrinsic page sizes are immutable and already include /Rotate. Prefix sums
// stay in points so zoom, sidebar changes and ordinary scrolling are O(log n)
// or better, even for a document with many different page sizes.
internal sealed class PdfLayout
{
    internal const double Margin = 19, Gap = 18;
    private readonly IReadOnlyList<PageSize> _sizes;
    private readonly double[] _prefix;
    internal int Count => _sizes.Count;
    internal PdfZoom Zoom { get; private set; }
    internal double Scale { get; private set; } = 1;
    // Pin the actual fit, including fractions lost in the toolbar label.
    internal PdfZoom FixedZoom => new(PageMode.Custom, Scale);
    internal int Percent => (int)Math.Round(Scale * 100, MidpointRounding.AwayFromZero);
    internal double Width { get; private set; }
    internal double Height { get; private set; }
    internal int Current { get; private set; }
    internal double X { get; private set; }
    internal double Y { get; private set; }
    internal double ExtentWidth => Math.Max(Width, _sizes[Current].Width * Scale + 2 * Margin);
    internal double ExtentHeight => Math.Max(Height, Top(Count) + Margin - Gap);
    internal double MaxX => ExtentWidth - Width;
    internal double MaxY => ExtentHeight - Height;
    internal PdfRect Viewport => new(X, Y, X + Width, Y + Height);

    internal PdfLayout(IReadOnlyList<PageSize> sizes)
    {
        if (sizes.Count == 0) throw new ArgumentException(nameof(sizes));
        _sizes = sizes;
        _prefix = new double[Count + 1];
        for (int i = 0; i < Count; i++)
            _prefix[i + 1] = _prefix[i] + sizes[i].Height;
    }

    private double Top(int index) => Margin + Gap * index + _prefix[index] * Scale;

    internal PdfRect Sheet(int page)
    {
        double width = _sizes[page].Width * Scale, top = Top(page), left = (ExtentWidth - width) * .5;
        return new(left, top, left + width, top + _sizes[page].Height * Scale);
    }

    // Keep navigation in points. Only the page shown in this viewport
    // is fitted to the device grid, once for the raster and its text layer.
    internal PdfRect RasterSheet(int page, double dpi)
    {
        var sheet = Sheet(page);
        double Snap(double value) => Math.Floor(value * dpi + .5) / dpi;
        double left = X + Snap(sheet.Left - X), top = Y + Snap(sheet.Top - Y);
        return new(left, top, left + Math.Max(1, Math.Round(sheet.Width * dpi)) / dpi,
            top + Math.Max(1, Math.Round(sheet.Height * dpi)) / dpi);
    }

    internal PdfPoint ScaleFor(int page, PdfRect sheet) =>
        new(sheet.Width / _sizes[page].Width, sheet.Height / _sizes[page].Height);

    internal int At(double y)
    {
        int lo = 0, hi = Count;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) / 2;
            if (Top(mid) - Gap / 2 <= y) lo = mid;
            else hi = mid;
        }
        return lo;
    }

    internal PdfLocation Capture()
    {
        var sheet = Sheet(Current);
        return new(Current, Math.Clamp((Y + Margin - sheet.Top) / Scale, -32768, _sizes[Current].Height),
            Math.Clamp((X + Width * .5 - sheet.Left) / sheet.Width, 0, 1), Zoom);
    }

    internal void Place(PdfLocation location, double width, double height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        Current = Math.Clamp(location.Page, 0, Count - 1);
        Zoom = location.Zoom;
        var size = _sizes[Current];
        var available = Math.Clamp(Width - 2 * Margin, 1, 1100);
        Scale = Zoom.Mode switch
        {
            PageMode.Custom => Zoom.Manual,
            PageMode.Page => Math.Min(available / size.Width, Math.Max(1, Height - 2 * Margin) / size.Height),
            _ => available / size.Width,
        };
        Scale = Math.Clamp(Scale, .001, 16);
        var sheet = Sheet(Current);
        X = Math.Clamp(sheet.Left + sheet.Width * location.Center - Width / 2, 0, MaxX);
        double intra = location.Page == Current ? Math.Clamp(location.Y * Scale, -Height * .45, Math.Max(0, sheet.Height - 1)) : 0;
        Y = Math.Clamp(sheet.Top - Margin + intra, 0, MaxY);
    }

    internal void GoTo(int page, PdfPoint? target = null)
    {
        Place(PdfLocation.Start(page, Zoom), Width, Height);
        if (target is { } point)
        {
            var sheet = Sheet(Current);
            Y = Math.Clamp(sheet.Top + point.Y * Scale - Margin, 0, MaxY);
            X = Math.Clamp(sheet.Left + point.X * Scale - Margin, 0, MaxX);
        }
        else if (Zoom.Mode == PageMode.Custom && Sheet(Current).Width > Width)
            X = Math.Max(0, Sheet(Current).Left - Margin);
    }

    internal void Scroll(double x, double y)
    {
        X = Math.Clamp(x, 0, MaxX);
        var previous = Y;
        Y = Math.Clamp(y, 0, MaxY);
        if (Y == previous) return;
        int next = Y <= 0 ? 0 : Y >= MaxY ? Count - 1 : At(Y + Height * .35);
        if (next == Current) return;
        var old = Sheet(next);
        var prior = Sheet(Current);
        var sameSize = _sizes[next] == _sizes[Current];
        Current = next;
        if (sameSize) return;
        if (Zoom.Mode == PageMode.Custom)
        {
            double span = prior.Width + 2 * Margin - Width;
            double progress = span > 0 ? Math.Clamp((X - prior.Left + Margin) / span, 0, 1) : .5;
            double nextSpan = old.Width + 2 * Margin - Width;
            X = Math.Clamp(nextSpan > 0 ? nextSpan * progress : 0, 0, MaxX);
            return;
        }
        // Keep the incoming page under the same viewport point while changing
        // the fit factor. A resize uses the same invariant in Place().
        var oldScale = Scale;
        var top = old.Top - Y;
        bool atEnd = Y == MaxY;
        var anchor = Capture();
        Place(anchor with { Center = .5 }, Width, Height);
        var pivot = Math.Clamp(Height * .35, top, top + old.Height);
        Y = y <= 0 ? 0 : atEnd ? MaxY : Math.Clamp(Top(next) + (pivot - top) * Scale / oldScale - pivot, 0, MaxY);
    }

    internal bool UnderFinder(int page, PdfRect hit, double finderWidth, PdfRect? raster = null)
    {
        var sheet = raster ?? Sheet(page);
        var scale = ScaleFor(page, sheet);
        double top = sheet.Top + hit.Top * scale.Y - Y;
        return top < 54 && top + hit.Height * scale.Y > 0 &&
            sheet.Left + hit.Right * scale.X - X >= Width - finderWidth;
    }

    internal void Reveal(int page, PdfRect hit)
    {
        if (page != Current) GoTo(page);
        var sheet = Sheet(page);
        var x = sheet.Left + hit.Left * Scale;
        var y = sheet.Top + hit.Top * Scale;
        if (x < X + 14 || x + hit.Width * Scale > X + Width - 14)
            X = Math.Clamp(x - Math.Max(14, (Width - hit.Width * Scale) / 2), 0, MaxX);
        double lead = Math.Min(Height * .34, Math.Max(12, Height - hit.Height * Scale - 12));
        Y = Math.Clamp(y - lead, 0, MaxY);
    }

    internal PdfPoint Local(int page, double x, double y, PdfRect? raster = null)
    {
        var sheet = raster ?? Sheet(page);
        var scale = ScaleFor(page, sheet);
        return new((x + X - sheet.Left) / scale.X, (y + Y - sheet.Top) / scale.Y);
    }
}
