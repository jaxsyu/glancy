using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;
using Microsoft.Win32;
using static Glancy.View.Ui;

namespace Glancy.Preview;

// One short-lived instance per selection. Only mounted, nearby pictures
// are requested. No document sessions, history or persistent image cache.
internal sealed class PreviewImages(FlowDocumentScrollViewer reader, Snapshot snapshot,
    CancellationToken lifetime, Action fit)
{
    private readonly RemoteImages _remote = new(new ImageNetwork()) { Paused = Preferences.PreviewPaused };
    private static bool Allowed() => !Preferences.PreviewPaused() && new Preferences().Current.RemoteImages;
    private readonly Dictionary<ImageSite, CancellationTokenSource> _jobs = [];
    private readonly HashSet<ImageSite> _sites = [];
    private Snapshot _source = snapshot;
    private bool? _enabled;
    private bool _watching, _scheduled, _mounted;
    private long _pixels;
    private int _requests;

    internal FrameworkElement Create(InlineSpan span, ReadingMark mark)
    {
        var document = _source.Selection;
        var site = new ImageSite(span, mark, document ?? "", Retry);
        if (site.Address.Origin == ImageOrigin.Invalid)
            Show(site, document == null ? PictureState.NoFolder : PictureState.Blocked);
        else if (site.Address.Origin == ImageOrigin.Local &&
            !ImageAddress.WithinPreviewFolder(document, span.ImageUrl, site.Address))
            Show(site, PictureState.Permission);
        site.Loaded += (_, _) =>
        {
            if (lifetime.IsCancellationRequested) return;
            _sites.Add(site);
            _mounted = true;
            if (site.State == PictureState.NoFolder) Resolve(site);
            if (!_watching && site.Address.Origin == ImageOrigin.Remote) Watch();
            Schedule();
        };
        site.Unloaded += (_, _) =>
        {
            _sites.Remove(site);
            // A remounted slot outside the selected directory requires fresh consent.
            bool outside = site.Address.Origin == ImageOrigin.Local &&
                !ImageAddress.WithinPreviewFolder(_source.Selection, span.ImageUrl, site.Address);
            if (_jobs.TryGetValue(site, out var job)) job.Cancel();
            if (site.Pixels is { } frame)
            {
                _pixels -= (long)frame.PixelWidth * frame.PixelHeight;
                Show(site, PictureState.Waiting);
            }
            if (outside) Show(site, PictureState.Permission);
        };
        return site;
    }

    internal void Authorize(Snapshot file)
    {
        _source = file;
        foreach (var site in _sites.Where(s => s.State == PictureState.NoFolder))
            Resolve(site);
        fit();
    }

    private void Resolve(ImageSite site)
    {
        if (_source.Selection is not { } path) return;
        site.Resolve(path);
        Show(site, site.Address.Origin != ImageOrigin.Local ? PictureState.Blocked :
            ImageAddress.WithinPreviewFolder(path, site.SourceUrl, site.Address) ?
                PictureState.Waiting : PictureState.Permission);
    }

    private void Retry(ImageSite site)
    {
        if (site.State == PictureState.Permission)
        {
            var pick = new OpenFileDialog { AddToRecent = false, DereferenceLinks = false,
                CheckFileExists = false, Title = T("请选择同一张原图", "Select the original image") };
            try
            {
                if (pick.ShowDialog() != true || !DocumentPaths.Comparer.Equals(site.Address.Value, pick.FileName))
                    return;
            }
            catch (Exception) { return; }
        }
        if (!_sites.Contains(site)) return;
        Show(site, PictureState.Waiting);
        Schedule();
    }

    private async void Watch()
    {
        _watching = true;
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                bool on = await Task.Run(Allowed, lifetime);
                lifetime.ThrowIfCancellationRequested();
                if (on != _enabled)
                {
                    _enabled = on;
                    _remote.Enable(on);
                    foreach (var site in _sites.ToArray())
                    {
                        if (site.Address.Origin != ImageOrigin.Remote || site.Pixels != null) continue;
                        if (_jobs.TryGetValue(site, out var job)) job.Cancel();
                        Show(site, on ? PictureState.Waiting : PictureState.Off);
                    }
                    fit();
                    Schedule();
                }
                await Task.Delay(400, lifetime);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { _remote.Enable(false); }
    }

    internal void Fit(BoundReadingView view)
    {
        foreach (var site in _sites)
        {
            if (!view.Contains(site.Block)) continue;
            bool table = site.Tag is ReadingMark { Kind: ReadingBlockKind.Table };
            if (!site.SizeFor(view.InnerWidth(site.Block, view.Document.ColumnWidth),
                    ReadingTheme.BodyFontSize * (table ? .88 : 1)) || !table) continue;
            var n = view.SizedBlocks.FindIndex(row => row.Index == site.Block);
            if (n >= 0 && view.SizedBlocks[n].Text is { } block && TableLayout.For(block) is { } layout)
                view.SizedBlocks[n] = (site.Block, block, layout.Measure(block));
        }
        Schedule();
    }

    internal void Schedule()
    {
        if (_scheduled || lifetime.IsCancellationRequested) return;
        _scheduled = true;
        reader.Dispatcher.InvokeAsync(() =>
        {
            _scheduled = false;
            if (lifetime.IsCancellationRequested) return;
            // The first page fit can run before its inline objects are loaded.
            // Size all new slots together, including blocked and stream-only ones.
            if (_mounted)
            {
                _mounted = false;
                fit();
                return;
            }
            foreach (var site in _sites.ToArray())
            {
                if (!site.IsVisible || !site.IsArrangeValid || !reader.IsAncestorOf(site)) continue;
                var y = site.TranslatePoint(default, reader).Y;
                if (y + site.ActualHeight < -reader.ActualHeight || y > reader.ActualHeight * 2) continue;
                if (site.Address.Origin == ImageOrigin.Remote && _enabled != true)
                {
                    if (_enabled == false && site.Pixels == null && site.State != PictureState.Off) Show(site, PictureState.Off);
                    continue;
                }
                if (_jobs.Count != 0 || site.State != PictureState.Waiting) continue;
                if (_requests >= 64 || _pixels >= 8 * 1024 * 1024) Show(site, PictureState.Limit);
                else Load(site);
            }
        }, DispatcherPriority.Background);
    }

    private static void Show(ImageSite site, PictureState state, RasterInfo? info = null, BitmapSource? image = null)
    {
        site.SizeFor(ReadingTheme.MaxColumnWidth, ReadingTheme.BodyFontSize, info, state);
        site.Show(image, state);
    }

    private async void Load(ImageSite site)
    {
        using var job = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        _jobs.Add(site, job);
        ++_requests;
        var token = job.Token;
        try
        {
            if (!await Task.Run(_source.Current, token))
            {
                if (!token.IsCancellationRequested) Show(site, PictureState.Changed);
                return;
            }
            token.ThrowIfCancellationRequested();
            bool remote = site.Address.Origin == ImageOrigin.Remote;
            if (remote && !await Task.Run(Allowed, token))
            {
                if (!token.IsCancellationRequested) Show(site, PictureState.Off);
                return;
            }
            var data = remote ? await _remote.Fetch(site.Address.Value, token) :
                await Task.Run(() => ImageFile.Read(site.Address.Value, token, allowLinks: false), token);
            token.ThrowIfCancellationRequested();
            var info = data.Status == DocumentReadStatus.Read ?
                await Task.Run(() => RasterInfo.Read(data.Bytes, token), token) : null;
            token.ThrowIfCancellationRequested();
            var frame = info == null ? null :
                await RasterDecoder.Decode(data.Bytes, info, Math.Min(1024, site.Needed(info)), token);
            token.ThrowIfCancellationRequested();
            if (remote && !await Task.Run(Allowed, token))
            {
                if (!token.IsCancellationRequested) Show(site, PictureState.Off);
                return;
            }
            bool current = await Task.Run(_source.Current, token);
            token.ThrowIfCancellationRequested();
            if (!_sites.Contains(site)) return;
            if (!current) { Show(site, PictureState.Changed); return; }
            if (frame != null)
            {
                _pixels += (long)frame.PixelWidth * frame.PixelHeight;
                Show(site, PictureState.Ready, info, frame);
            }
            else Show(site, data.Status switch
            {
                DocumentReadStatus.Missing => PictureState.Missing,
                DocumentReadStatus.NotLocal => PictureState.Blocked,
                DocumentReadStatus.Read => PictureState.Invalid,
                _ => PictureState.Failed
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested) Show(site, PictureState.Failed);
        }
        finally
        {
            _jobs.Remove(site);
            if (!lifetime.IsCancellationRequested) fit();
        }
    }
}
