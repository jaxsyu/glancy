using System.IO;
using System.Windows;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.Reading;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly DispatcherTimer _rememberDelay = new() { Interval = TimeSpan.FromMilliseconds(430) };
    private (string Path, long Order, long Generation)? _registration;
    private long _readingGeneration = -1;
    private long _recentAction;
    private bool _locationChanged;

    private void HookHistory()
    {
        _rememberDelay.Tick += (_, _) => CommitPosition();
        Host.PrivacyChanged += PrivateDataChanged;
        Closing += (_, _) => CommitPosition();
        Closed += (_, _) =>
        {
            Host.PrivacyChanged -= PrivateDataChanged;
            _rememberDelay.Stop();
            _registration = null;
        };
    }

    internal void RequestRecent(string path, long order, long generation) =>
        _registration = (path, order, generation);

    private void RegisterShown(string path)
    {
        if (_registration is not { } request || !DocumentPaths.Comparer.Equals(path, request.Path))
            return;
        _registration = null;
        Dispatcher.InvokeAsync(() =>
        {
            if (Alive && IsVisible && DocumentPaths.Comparer.Equals(_documentPath, path))
                Host.KeepRecent(path, request.Order, request.Generation);
        }, DispatcherPriority.Loaded);
    }

    private async Task OpenRecent(RecentEntry entry)
    {
        var path = entry.Path;
        var action = ++_recentAction;
        var generation = Host.Recents.Generation;
        var missing = await Task.Run(() =>
        {
            try
            {
                using var file = LocalFile.Open(path, out var status);
                return file == null && status == DocumentReadStatus.Missing;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        });
        if (!Alive || action != _recentAction || generation != Host.Recents.Generation)
            return;
        if (missing)
            await Host.Recents.Edit(list => list.RemoveMissing(entry));
        else
            Host.OpenDocuments([path], this);
    }

    private bool DiscardExpiredHistory()
    {
        if (_pending?.HistoryGeneration is not { } generation || generation == Host.Positions.Generation)
            return false;
        StopRestore();
        _position.Intervene();
        RequestCapture();
        return true;
    }

    private void PrivateDataChanged()
    {
        DiscardExpiredHistory();
        if (_readingGeneration != Host.Positions.Generation)
        {
            _locationChanged = false;
            _readingGeneration = -1;
            _rememberDelay.Stop();
        }
    }

    private void ReadingAction()
    {
        var records = Host.Positions;
        if (records.Fault == DataFault.None && records.Value.Enabled)
        {
            _readingGeneration = records.Generation;
            _rememberDelay.Stop();
            _rememberDelay.Start();
        }
    }

    private void PositionMoved()
    {
        if (_readingGeneration != Host.Positions.Generation || !_hasDocument)
            return;
        _locationChanged = true;
        _rememberDelay.Stop();
        _rememberDelay.Start();
    }

    private void CommitPosition()
    {
        _rememberDelay.Stop();
        if (_pending is { Destination: Destination.Progress } pending && pending.IsCurrent(_position))
            return; // Keep the previous durable location until the new view settles.
        var generation = _readingGeneration;
        _readingGeneration = -1;
        if (!_locationChanged)
            return;
        _locationChanged = false;
        if (_documentPath is not { } path || generation != Host.Positions.Generation ||
            !Host.Positions.Value.Enabled || Host.Positions.Fault != DataFault.None)
            return;
        if (PdfShown is { } pdf)
        {
            var saved = pdf.Pages.Capture().Save(path);
            _ = Host.Positions.Record(generation, state => state.Enabled ? state.Remember(saved) : state);
            return;
        }
        if (_reading == null) return;
        var anchor = _pending?.Anchor ?? CaptureVisible() ?? _position.Cached;
        if (anchor == null || anchor.ContentVersion != _position.Version)
            return;
        var ratio = (double)anchor.BlockIndex / Math.Max(1, _reading.Blocks.Count - 1);
        _ = Host.Positions.Record(generation, state => state.Enabled ?
            state.Remember(SavedPlace.Capture(path, anchor, ratio)) : state);
    }

    private async Task<(ReadingAnchor? Anchor, bool Approximate)> SavedLocation(string path,
        ReadingDocument document, int nextVersion, CancellationToken token)
    {
        var positions = Host.Positions;
        await positions.Pending.WaitAsync(token);
        if (positions.Fault != DataFault.None || positions.Value.Find(path) is not { } place)
            return default;
        return await Task.Run(() => place.Resolve(document, nextVersion, token), token);
    }
}
