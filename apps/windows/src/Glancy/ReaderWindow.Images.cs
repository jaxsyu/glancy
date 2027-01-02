using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;
using Microsoft.Win32;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private sealed class Picture(ImageAddress address)
    {
        internal readonly ImageAddress Address = address;
        internal readonly HashSet<ImageSite> Sites = [];
        internal RasterInfo? Info;
        internal bool Ahead, OnScreen;
        // All mutations are on the application dispatcher. Even with many
        // open readers, retain at most one image budget across their first
        // payloads. A cache miss is harmless when its slot becomes visible.
        private static int _retained;
        internal static bool HasBudget => _retained < RasterInfo.MaxBytes;
        internal DocumentBytes? Held
        {
            get;
            set
            {
                _retained -= field?.Bytes.Length ?? 0;
                field = value != null && value.Bytes.Length <= RasterInfo.MaxBytes - _retained ? value : null;
                _retained += field?.Bytes.Length ?? 0;
            }
        }
        internal FileRevision? Revision;
        internal BitmapSource? Frame;
        internal PictureState State;
        internal CancellationTokenSource? Work;
        internal int Detail;
    }

    private readonly Dictionary<ImageAddress, Picture> _pictures = [];
    // Keep recently displayed frames only for this document edition. Never
    // retain prefetch payloads, undelivered decodes or unbounded scroll history.
    private readonly LinkedList<Picture> _retiredRemote = new();
    private static long FrameBytes(Picture p) => (long)p.Frame!.PixelWidth * p.Frame.PixelHeight * 4;
    private long _retiredBytes;
    private readonly Dictionary<int, HashSet<ImageSite>> _sites = [];
    private readonly HashSet<ImageSite> _nearby = [];
    private DispatcherOperation? _visibilityCheck, _pictureUpdate;
    private readonly HashSet<Picture> _imageArrivals = [];
    private int _pictureEdition;
    private bool _allowRemote;
    private FirstPicture? _firstPicture;
    private bool _aheadStarted;
    private bool CanReadAhead => _allowRemote && !_aheadStarted &&
        _firstPicture?.Eligible(_reading, _resources?.Folds) == true;

    private void RetireHiddenPictures(HtmlFolds folds)
    {
        if (_reading == null) return;
        foreach (var site in _nearby.ToArray())
        {
            if (!folds.Hidden(_reading.Blocks[site.Block].Html?.Owner)) continue;
            _nearby.Remove(site);
            RetireSite(site);
        }
        if (_firstPicture is not { } first || first.Eligible(_reading, folds) ||
            !_pictures.TryGetValue(first.Address, out var picture) || !picture.Ahead) return;
        picture.Work?.Cancel();
        picture.Held = null;
        _imageArrivals.Remove(picture);
        _pictures.Remove(first.Address);
    }

    private void HookImages()
    {
        Closed += (_, _) => EndImages();
        DpiChanged += (_, _) => QueueImages();
        ReaderView.IsVisibleChanged += (_, _) => { if (ReaderView.IsVisible) QueueImages(); };
    }

    private InlineResources BeginImages(SessionDocument document, HtmlFolds folds)
    {
        EndImages();
        _firstPicture = document.Ahead;
        var edition = _pictureEdition;
        var path = document.Path;
        return _resources = new InlineResources(null, (span, mark) =>
        {
            var site = new ImageSite(span, mark, path, RetryPicture);
            site.Loaded += (_, _) =>
            {
                if (edition != _pictureEdition) return;
                if (!_sites.TryGetValue(site.Block, out var group))
                    _sites[site.Block] = group = [];
                group.Add(site);
                QueueImages();
            };
            site.Unloaded += (_, _) =>
            {
                if (edition != _pictureEdition) return;
                if (_sites.TryGetValue(site.Block, out var group) && group.Remove(site) && group.Count == 0)
                    _sites.Remove(site.Block);
                if (_nearby.Remove(site)) RetireSite(site);
            };
            return site;
        }, folds, (group, label) =>
        {
            var button = new DisclosureButton(group, label, folds.Expanded(group));
            button.Click += (_, _) =>
            {
                if (edition == _pictureEdition) ToggleSummary(group);
            };
            return button;
        }, CreatePanel, RegisterEquation);
    }

    private void EndImages()
    {
        _pictureEdition++;
        _resources = null;
        _firstPicture = null;
        _aheadStarted = false;
        _visibilityCheck?.Abort();
        _pictureUpdate?.Abort();
        _visibilityCheck = _pictureUpdate = null;
        _imageArrivals.Clear();
        foreach (var picture in _pictures.Values)
        {
            picture.Work?.Cancel();
            picture.Held = null;
        }
        _pictures.Clear();
        _retiredRemote.Clear();
        _retiredBytes = 0;
        _sites.Clear();
        _nearby.Clear();
    }

    private void ImagePreferences(Options options)
    {
        bool changed = _allowRemote != options.RemoteImages;
        _allowRemote = options.RemoteImages;
        if (changed)
        {
            _aheadStarted = false;
            foreach (var remote in _pictures.Values.Where(p => p.Address.Origin == ImageOrigin.Remote).ToArray())
            {
                remote.Work?.Cancel();
                _imageArrivals.Remove(remote);
                remote.Held = null;
                if (remote.Sites.Count == 0)
                {
                    _pictures.Remove(remote.Address);
                    continue;
                }
                if (remote.Sites.FirstOrDefault(s => s.Pixels != null)?.Pixels is { } visible)
                {
                    remote.Frame = visible;
                    remote.State = PictureState.Ready;
                }
                else
                {
                    remote.Frame = null;
                    remote.Detail = 0;
                    remote.State = _allowRemote ? PictureState.Waiting : PictureState.Off;
                }
                Arrived(remote);
            }
        }
        foreach (var site in _nearby)
        {
            if (!_allowRemote && site.Address.Origin == ImageOrigin.Remote && site.Pixels == null)
            {
                site.Show(null, PictureState.Off);
            }
            else site.Show(site.Pixels, site.State);
        }
        QueueImages();
    }

    private void QueueImages()
    {
        if (_visibilityCheck != null || _sites.Count == 0 && !CanReadAhead) return;
        _visibilityCheck = Dispatcher.InvokeAsync(() =>
        {
            _visibilityCheck = null;
            if (!Alive || _bound == null || !ReaderView.IsVisible || _sites.Count == 0 && !CanReadAhead) return;
            int top = _bound.First + SelectionHit.BlockAt(_bound, -ReaderView.ActualHeight);
            int end = _bound.First + SelectionHit.BlockAt(_bound, ReaderView.ActualHeight * 2);
            var wanted = new Dictionary<ImageSite, PictureRange>();
            for (int block = top; block <= end; block++)
                if (_sites.TryGetValue(block, out var sites) && _reading != null &&
                    _resources?.Folds?.Hidden(_reading.Blocks[block].Html?.Owner) != true)
                    foreach (var site in sites)
                    {
                        var range = site.RangeIn(ReaderView);
                        if (range != PictureRange.Distant) wanted[site] = range;
                    }
            foreach (var old in _nearby)
                if (!wanted.ContainsKey(old)) RetireSite(old);
            _nearby.Clear();
            foreach (var picture in _pictures.Values) picture.OnScreen = false;
            foreach (var (site, range) in wanted)
            {
                _nearby.Add(site);
                if (!_pictures.TryGetValue(site.Address, out var picture))
                {
                    var saved = _retiredRemote.LastOrDefault(p => p.Address == site.Address);
                    picture = new Picture(site.Address);
                    if (saved != null)
                    {
                        _retiredRemote.Remove(saved);
                        _retiredBytes -= FrameBytes(saved);
                        picture.Frame = saved.Frame;
                        picture.Info = saved.Info;
                        picture.Detail = saved.Detail;
                        picture.State = PictureState.Ready;
                    }
                    _pictures.Add(site.Address, picture);
                }
                picture.Ahead = false;
                picture.OnScreen |= range == PictureRange.Visible;
                // Changes to a disabled or blocked slot must use the same
                // viewport anchor and table sizing as completed downloads.
                if (site.Address.Origin == ImageOrigin.Invalid) picture.State = PictureState.Blocked;
                else if (!_allowRemote && site.Address.Origin == ImageOrigin.Remote && picture.Frame == null) picture.State = PictureState.Off;
                if (picture.Sites.Add(site)) Arrived(picture);
            }
            foreach (var picture in _pictures.Values)
                if (picture.OnScreen) RequestPicture(picture);
            foreach (var picture in _pictures.Values)
                if (!picture.OnScreen) RequestPicture(picture);
            if (CanReadAhead && _firstPicture is { } first)
            {
                if (_pictures.ContainsKey(first.Address)) _aheadStarted = true;
                else if (Picture.HasBudget && RemoteReads.CurrentCount > 0 && Host.Images.HasRoom)
                {
                    _aheadStarted = true;
                    var extra = new Picture(first.Address) { Ahead = true };
                    _pictures.Add(first.Address, extra);
                    RequestPicture(extra);
                }
            }
        }, DispatcherPriority.Background);
    }

    private void RetireSite(ImageSite site)
    {
        if (!_pictures.TryGetValue(site.Address, out var picture) || !picture.Sites.Remove(site)) return;
        if (picture.Sites.Count == 0 && site.Address.Origin == ImageOrigin.Remote &&
            site.Pixels is { } shown && shown == picture.Frame)
        {
            _retiredRemote.AddLast(picture);
            _retiredBytes += FrameBytes(picture);
            while (_retiredRemote.Count > 32 || _retiredBytes > 32 * 1024 * 1024)
            {
                _retiredBytes -= FrameBytes(_retiredRemote.First!.Value);
                _retiredRemote.RemoveFirst();
            }
        }
        site.Show(null, PictureState.Waiting);
        if (picture.Sites.Count != 0) return;
        picture.Work?.Cancel();
        picture.Held = null;
        _pictures.Remove(site.Address);
        _imageArrivals.Remove(picture);
    }

    private void RetryPicture(ImageSite site)
    {
        if (!_pictures.TryGetValue(site.Address, out var picture) || !picture.Sites.Contains(site)) return;
        if (site.State == PictureState.Permission && site.Address.Origin == ImageOrigin.Local)
        {
            var dialog = new OpenFileDialog
            {
                Title = T("请选择同一张原图", "Select the original image"),
                AddToRecent = false, DereferenceLinks = false, CheckFileExists = false,
                FileName = MarkdownPath.DisplayName(site.Address.Value)
            };
            if (dialog.ShowDialog(this) != true || !Alive || !picture.Sites.Contains(site) ||
                _pictures.GetValueOrDefault(site.Address) != picture) return;
            if (!DocumentPaths.Comparer.Equals(dialog.FileName, site.Address.Value))
            {
                ShowFeedback("请选择同一张原图。", "Please choose the same image.");
                return;
            }
        }
        picture.State = PictureState.Waiting;
        Arrived(picture);
        RequestPicture(picture);
    }

    private static readonly SemaphoreSlim LocalReads = new(2);
    // Bound compressed buffers waiting for WPF or native decoding too.
    private static readonly SemaphoreSlim RemoteReads = new(3);

    private static int DetailFor(Picture picture, RasterInfo info)
    {
        int pixels = picture.Sites.Count == 0 ? 1 : picture.Sites.Max(site => site.Needed(info));
        // Avoid a new decode at every device pixel while dragging an edge.
        return Math.Min(Math.Min(RasterInfo.DecodeEdge, Math.Max(info.Width, info.Height)), ((pixels + 127) / 128) * 128);
    }

    private async void RequestPicture(Picture picture)
    {
        var remote = picture.Address.Origin == ImageOrigin.Remote;
        if (picture.Address.Origin == ImageOrigin.Invalid || remote && !_allowRemote || picture.Work != null ||
            picture.Sites.Count == 0 && (!picture.Ahead || picture.Held != null) ||
            picture.State is not (PictureState.Waiting or PictureState.Ready) ||
            picture.Frame != null && picture.Info != null && picture.Detail >= DetailFor(picture, picture.Info))
            return;
        using var job = picture.Work = new();
        var token = job.Token;
#if GLANCY_DIAG
        Interlocked.Increment(ref _imageJobs);
#endif
        try
        {
            var slots = remote ? RemoteReads : LocalReads;
            await slots.WaitAsync(token);
            try
            {
                var data = picture.Held ?? (remote
                    ? await Host.Images.Fetch(picture.Address.Value, token, spareOnly: picture.Ahead)
                    : await Task.Run(() => ImageFile.Read(picture.Address.Value, token), token));
                picture.Held = null;
                if (token.IsCancellationRequested) return;
                RasterInfo? info = null;
                if (data.Status == DocumentReadStatus.Read)
                    info = await Task.Run(() => RasterInfo.Read(data.Bytes, token), token);
                if (token.IsCancellationRequested) return;
                if (info == null)
                {
                    picture.State = data.Status switch
                    {
                        DocumentReadStatus.Missing => PictureState.Missing,
                        DocumentReadStatus.AccessDenied => PictureState.Permission,
                        DocumentReadStatus.NotLocal => PictureState.Blocked,
                        DocumentReadStatus.Changed => PictureState.Changed,
                        DocumentReadStatus.Read or DocumentReadStatus.DecodeFailed => PictureState.Invalid,
                        _ => PictureState.Failed
                    };
                }
                else
                {
                    if (picture.Ahead && picture.Sites.Count == 0)
                    {
                        // Keep only the first compressed payload until an
                        // actual slot supplies the display and DPI bounds.
                        picture.Held = data;
                        if (picture.Held == null) picture.Ahead = false;
                        return;
                    }
                    // Detail comparisons are meaningful within one edition only.
                    if (picture.Revision != data.Revision || picture.Info != info)
                    {
                        picture.Frame = null;
                        picture.Detail = 0;
                        picture.State = PictureState.Waiting;
                    }
                    picture.Revision = data.Revision;
                    picture.Info = info;
                    // Reserve the actual rectangle before decoding. A later
                    // size/DPI change asks for a larger frame after this one.
                    Arrived(picture);
                    var detail = DetailFor(picture, info);
                    var frame = await RasterDecoder.Decode(data.Bytes, info, detail, token);
                    if (token.IsCancellationRequested) return;
                    if (frame == null)
                        picture.State = PictureState.Invalid;
                    else if (detail >= picture.Detail)
                    {
                        picture.Frame = frame;
                        picture.Detail = detail;
                        picture.State = PictureState.Ready;
                    }
                }
                if (picture.State != PictureState.Ready)
                {
                    picture.Frame = null;
                    picture.Detail = 0;
                }
                Arrived(picture);
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
#if GLANCY_DIAG
            Interlocked.Decrement(ref _imageJobs);
#endif
            picture.Work = null;
            if (remote && (CanReadAhead && !token.IsCancellationRequested ||
                token.IsCancellationRequested && _allowRemote && picture.Sites.Count != 0)) QueueImages();
            if (!token.IsCancellationRequested && picture.State == PictureState.Ready &&
                picture.Info is { } loaded && picture.Detail < DetailFor(picture, loaded))
                RequestPicture(picture);
        }
    }

    private void Arrived(Picture picture)
    {
        _imageArrivals.Add(picture);
        FlushPictures();
    }

    private ReadingAnchor? BeforePictureResize(Picture[] arrivals)
    {
        if (_bound == null || _reading == null || _pending != null || _position.FollowEnd ||
            Viewport() is not { } view || _bound.First == 0 && view.Offset <= .5)
            return null;
        var live = _position.HeadingTarget ?? FindAnchor(view) ?? view.Capture(_bound, _reading, _position.Version);
        if (live != null) return live;
        foreach (var picture in arrivals)
        {
            foreach (var site in picture.Sites)
            {
                if (!_bound.Contains(site.Block) || !view.TryAttachment(site, out var box)) continue;
                if (ReadingPosition.BelowPicture(view.Height, box.Top, box.Bottom, _type.LineHeight) is { } below)
                    return view.Capture(_bound, _reading, _position.Version, below);
            }
        }
        return null;
    }

    private void FlushPictures()
    {
        if (_pictureUpdate != null || _imageArrivals.Count == 0) return;
        _pictureUpdate = Dispatcher.InvokeAsync(() =>
        {
            _pictureUpdate = null;
            if (!Alive || _bound == null) return;
            if (_dragStart != null) return;
            var arrivals = _imageArrivals.ToArray();
            _imageArrivals.Clear();
            var anchor = BeforePictureResize(arrivals);
            bool resized = false;
            var tables = new HashSet<int>();
            foreach (var item in arrivals)
            {
                foreach (var site in item.Sites)
                {
                    if (!_bound.Contains(site.Block)) continue;
                    if (site.SizeFor(_bound.InnerWidth(site.Block, _bound.Document.ColumnWidth),
                        ImageEm(site), item.Info, item.State))
                    {
                        resized = true;
                        if (site.Tag is ReadingMark { Kind: ReadingBlockKind.Table }) tables.Add(site.Block);
                    }
                    site.Show(item.Frame, item.State);
                    if (item.Frame != null) _firstPicture = _firstPicture?.AfterDisplay(item.Address);
                }
                RequestPicture(item);
            }
            if (resized)
            {
                RemeasureTables(tables);
                if (tables.Count != 0)
                    _bound.FitBlocks(_bound.Document.ColumnWidth, _joined == null ? _selectionOwner : null);
                RefreshPanels();
                if (anchor != null) RestoreCharacter(anchor);
                else if (_pending != null || _position.FollowEnd) RestoreAfterResize();
                else RequestCapture();
                QueueImages();
            }
        }, DispatcherPriority.Loaded);
    }

    private double ImageEm(ImageSite site) =>
        site.Tag is ReadingMark { Kind: ReadingBlockKind.Table } ? _type.Size * .88 : _type.Size;

    private void RemeasureTables(HashSet<int> tables)
    {
        if (_bound == null) return;
        foreach (var index in tables)
        {
            int n = _bound.SizedBlocks.FindIndex(row => row.Index == index);
            if (n < 0) continue;
            var row = _bound.SizedBlocks[n];
            if (TableLayout.For(row.Text) is { } table)
                _bound.SizedBlocks[n] = (index, row.Text, table.Measure(row.Text));
        }
    }

    private void FitImages()
    {
        if (_bound == null) return;
        if (_sites.Count == 0)
        {
            if (CanReadAhead) QueueImages();
            return;
        }
        HashSet<int>? tables = null;
        foreach (var site in _nearby)
            if (_bound.Contains(site.Block) &&
                site.SizeFor(_bound.InnerWidth(site.Block, _bound.Document.ColumnWidth), ImageEm(site)) &&
                site.Tag is ReadingMark { Kind: ReadingBlockKind.Table })
                (tables ??= []).Add(site.Block);
        if (tables != null) RemeasureTables(tables);
        QueueImages();
    }
}
