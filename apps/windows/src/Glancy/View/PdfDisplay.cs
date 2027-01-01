using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Pdf;

namespace Glancy.View;

// One display owns a single immutable edition. An incoming display prepares
// independently so cancellation and failed reloads never blank the active one.
internal sealed class PdfDisplay : IAsyncDisposable
{
    private sealed record Image(BitmapSource Source, Drawing Ink, long Order);
    private sealed record PageLayer(PdfText Text, Drawing? Overlay);
    private readonly Dictionary<PdfTile, Image> _images = [];
    private readonly Dictionary<int, PageLayer> _layers = [];
    private readonly HashSet<PdfTile> _failed = [];
    private readonly PdfFieldFonts _fonts;
    private ReadOnlyMemory<byte> _source;
    internal bool SameContent(byte[] data) => _source.Span.SequenceEqual(data);
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _request;
    private PdfTile? _loading;
    private PdfTile[] _plan = [];
    private int _visible;
    private double _dpi = 1;
    private long _order;
    private long _memory;
    private bool _disposed;
    internal PdfBook Book { get; }
    internal PdfLayout Pages { get; }
#if GLANCY_DIAG
    internal int DiagTiles => _images.Count;
    internal int DiagLayers => _layers.Count;
    internal long DiagTileBytes => _memory;
    internal bool DiagLoading => _loading != null;
#endif
    internal CancellationToken Lifetime => _lifetime.Token;
    internal Action? Changed { get; set; }
    internal Action<PdfException>? Failed { get; set; }

    private PdfDisplay(PdfBook book, PdfFieldFonts fonts)
    {
        Book = book;
        Pages = new(book.Pages);
        _fonts = fonts;
    }

    internal static async Task<PdfDisplay> Open(byte[] bytes, CancellationToken token)
    {
        var fonts = new PdfFieldFonts();
        var book = await PdfBook.Open(bytes, token, fonts.Measure).ConfigureAwait(false);
        return new(book, fonts) { _source = bytes };
    }

    internal PdfText? Text(int page) => _layers.GetValueOrDefault(page)?.Text;

    internal async Task Prepare(PdfLocation location, Size viewport, double dpi, CancellationToken token)
    {
        Pages.Place(location, viewport.Width, viewport.Height);
        BuildPlan(dpi);
        for (int i = 0; i < _visible; i++)
        {
            var tile = _plan[i];
            if (tile.Page != Pages.Current || _images.ContainsKey(tile)) continue;
            await Fetch(tile, PdfPriority.Visible, token);
        }
        token.ThrowIfCancellationRequested();
        Trim();
    }

    internal PdfRect Sheet(int page) => Pages.RasterSheet(page, _dpi);

    private void BuildPlan(double dpi)
    {
        _dpi = dpi;
        var view = Pages.Viewport;
        int first = Pages.At(view.Top), last = Pages.At(view.Bottom);
        var plan = new List<PdfTile>();
        void Add(int page, PdfRect region)
        {
            if ((uint)page < (uint)Pages.Count)
                plan.AddRange(PdfTile.Visible(page, Sheet(page), region, dpi));
        }
        Add(Pages.Current, view);
        for (int page = first; page <= last; page++)
            if (page != Pages.Current) Add(page, view);
        _visible = plan.Count;
        // Only the edges of the two adjoining pages. Never rasterise an
        // off-screen book, or schedule a task per document page.
        if (_visible <= 8)
        {
            Add(last + 1, view with { Bottom = view.Bottom + Pages.Height });
            Add(first - 1, view with { Top = view.Top - Pages.Height });
        }
        _plan = plan.ToArray();
    }

    internal void Refresh(double dpi)
    {
        if (_disposed) return;
        BuildPlan(dpi);
        if (_loading is { } loading)
        {
            if (Array.IndexOf(_plan, loading) < 0)
                _request?.Cancel();
            return;
        }
        Trim();
        Pump();
    }

    private async void Pump()
    {
        while (!_disposed)
        {
            int i = Array.FindIndex(_plan, t => !_images.ContainsKey(t) && !_failed.Contains(t));
            if (i < 0) return;
            var tile = _plan[i];
            _loading = tile;
            using var job = _request = CancellationTokenSource.CreateLinkedTokenSource(Lifetime);
            try
            {
                await Fetch(tile, i < _visible ? PdfPriority.Visible : PdfPriority.Nearby, job.Token);
                if (!_disposed) Changed?.Invoke();
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is PdfException or ArgumentException or InvalidOperationException or NotSupportedException)
            {
                if (!job.IsCancellationRequested && _failed.Add(tile))
                    Failed?.Invoke(e as PdfException ?? new PdfException(PdfIssue.Render));
            }
            finally
            {
                _loading = null;
                _request = null;
            }
            Trim();
        }
    }

    private async Task Fetch(PdfTile tile, PdfPriority priority, CancellationToken token)
    {
        bool needLayer = !_layers.ContainsKey(tile.Page);
        var result = await Task.Run(async () =>
        {
            var pixels = await Book.Render(tile, token, priority, needLayer).ConfigureAwait(false);
            var source = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Bgr32,
                null, pixels.Bgr32, pixels.Width * 4);
            // PDFium already antialiases text at the final pixel size. WPF's
            // linear sampler otherwise blends neighbouring pixels when a
            // fractional DPI transform is rounded to single precision.
            var ink = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(ink, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetEdgeMode(ink, EdgeMode.Aliased);
            ink.Children.Add(new ImageDrawing(source, new Rect(tile.Left, tile.Top, pixels.Width, pixels.Height)));
            ink.Freeze();
            PageLayer? layer = null;
            if (needLayer)
            {
                var text = await Book.Text(tile.Page, true, token, priority).ConfigureAwait(false);
                layer = new(text, Overlay(pixels));
            }
            return (source, ink, layer);
        }, token);
        token.ThrowIfCancellationRequested();
        if (_disposed) return;
        if (result.layer != null) _layers[tile.Page] = result.layer;
        _images.Add(tile, new(result.source, result.ink, ++_order));
        _memory += tile.Bytes;
    }

    private Drawing? Overlay(PagePixels pixels)
    {
        if (pixels.Marks.Count == 0 && pixels.Fields.Count == 0) return null;
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            foreach (var mark in pixels.Marks)
            {
                var c = mark.Color;
                var brush = new SolidColorBrush(Color.FromArgb((byte)(mark.Opacity * 102), c.Red, c.Green, c.Blue));
                var shape = new StreamGeometry();
                using (var path = shape.Open())
                {
                    for (int i = 0; i < mark.Points.Length; i += 4)
                    {
                        var p = mark.Points.AsSpan(i, 4);
                        var x = (p[0].X + p[1].X + p[2].X + p[3].X) / 4;
                        var y = (p[0].Y + p[1].Y + p[2].Y + p[3].Y) / 4;
                        var corners = p.ToArray().OrderBy(q => Math.Atan2(q.Y - y, q.X - x)).ToArray();
                        path.BeginFigure(new(corners[0].X, corners[0].Y), true, true);
                        for (int j = 1; j < 4; j++) path.LineTo(new(corners[j].X, corners[j].Y), false, false);
                    }
                }
                context.DrawGeometry(brush, null, shape);
            }
            foreach (var field in pixels.Fields) context.DrawDrawing(_fonts.Draw(field));
        }
        drawing.Freeze();
        return drawing;
    }

    private void Trim()
    {
        if (_disposed) return;
        // Retain a small back-scroll buffer, preferentially shedding old scales.
        // Always allow all visible tiles to coexist, including large DPI displays.
        var wanted = _plan.ToHashSet();
        _failed.RemoveWhere(t => !wanted.Contains(t));
        var expired = _images.Where(e => !wanted.Contains(e.Key)).OrderBy(e => e.Value.Order).ToArray();
        foreach (var (tile, _) in expired)
        {
            if (_memory <= (56L << 20) && _images.Count <= 16 && Math.Abs(tile.Page - Pages.Current) <= 2)
                continue;
            _images.Remove(tile);
            _memory -= tile.Bytes;
        }
        foreach (var key in _layers.Keys.ToArray())
            if (!_images.Keys.Any(t => t.Page == key)) _layers.Remove(key);
    }

    internal void Draw(DrawingContext context, int page, PdfRect sheet)
    {
        // Reuse the previous resolution during resize until the new one arrives.
        bool pending = false;
        for (int i = 0; i < _visible; ++i)
            if (_plan[i].Page == page && !_images.ContainsKey(_plan[i])) pending = true;
        if (pending)
            foreach (var (tile, image) in _images)
                if (tile.Page == page)
                {
                    var box = tile.Destination(sheet);
                    context.DrawImage(image.Source, new Rect(box.Left - Pages.X, box.Top - Pages.Y, box.Width, box.Height));
                }

        // Adjacent tiles share one transform. Stale previews above and
        // vector marks below retain their normal interpolation.
        bool drawing = false;
        for (int i = 0; i < _visible; ++i)
        {
            var tile = _plan[i];
            if (tile.Page != page || !_images.TryGetValue(tile, out var current)) continue;
            if (!drawing)
            {
                context.PushTransform(new MatrixTransform(sheet.Width / tile.Width, 0, 0, sheet.Height / tile.Height,
                    sheet.Left - Pages.X, sheet.Top - Pages.Y));
                drawing = true;
            }
            context.DrawDrawing(current.Ink);
        }
        if (drawing) context.Pop();
        if (_layers.GetValueOrDefault(page)?.Overlay is { } overlay)
        {
            var scale = Pages.ScaleFor(page, sheet);
            context.PushTransform(new MatrixTransform(scale.X, 0, 0, scale.Y,
                sheet.Left - Pages.X, sheet.Top - Pages.Y));
            context.DrawDrawing(overlay);
            context.Pop();
        }
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            Changed = null;
            Failed = null;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _source = default;
            _images.Clear();
            _layers.Clear();
            _plan = [];
            _visible = 0;
        }
        return Book.DisposeAsync();
    }
}
