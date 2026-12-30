using System.ComponentModel;
using Glancy.Files;
using Glancy.Pdf;

namespace Glancy;

public partial class ReaderWindow
{
    // Weak samples are optional. Keep the timing build and normal Diag
    // observations free of induced collections. All commands are read-only.
    private sealed class ClosingSample
    {
        private readonly List<(string Kind, WeakReference Reference)> _objects = [];

        internal void Observe(string kind, object? item)
        {
            if (item != null) _objects.Add((kind, new WeakReference(item)));
        }

        internal IEnumerable<(string Kind, WeakReference Reference)> Objects => _objects;
    }

    private ClosingSample? _closingSample;
    private static readonly Queue<ClosingSample> ClosedSamples = new();
    private static int _closedCount, _collectedThrough, _imageJobs;

    private void CaptureClosing(object? sender, CancelEventArgs args)
    {
        var sample = _closingSample = new();
        sample.Observe("reader", this);
        sample.Observe("model", _reading);
        sample.Observe("flow", _bound?.Document);
        sample.Observe("display", PdfShown);
        sample.Observe("book", PdfShown?.Book);
        foreach (var image in _pictures.Values.Where(p => p.Frame != null).Take(16))
            sample.Observe("bitmap", image.Frame);
    }

    private void TrackClosed()
    {
        if (_closingSample == null) return;
        ClosedSamples.Enqueue(_closingSample);
        _closingSample = null;
        if (ClosedSamples.Count > 64) ClosedSamples.Dequeue();
        _ = CheckAfterClose(Interlocked.Increment(ref _closedCount));
    }

    private static async Task CheckAfterClose(int ordinal)
    {
        // Never wait for WPF finalizers on the dispatcher. The static work
        // cannot keep a closed window or its content alive.
        await Task.Delay(1600).ConfigureAwait(false);
        if (ordinal != Volatile.Read(ref _closedCount)) return;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        if (ordinal == Volatile.Read(ref _closedCount))
            Volatile.Write(ref _collectedThrough, ordinal);
    }

    private string DiagResources()
    {
        var readers = Host.Readers.ToArray();
        var images = readers.SelectMany(r => r._pictures.Values).ToArray();
        var pdf = readers.Select(r => r.PdfShown).OfType<View.PdfDisplay>().ToArray();
        var queue = PdfWorker.DiagQueue;
        var weak = ClosedSamples.SelectMany(s => s.Objects).GroupBy(o => o.Kind)
            .Select(g => $"{g.Key}Alive={g.Count(o => o.Reference.IsAlive)}/{g.Count()}");
        return $"ok readers={readers.Length} watches={DocumentMonitor.DiagWatches}" +
            $" images={images.Length} attachedJobs={images.Count(p => p.Work != null)} imageJobs={Volatile.Read(ref _imageJobs)}" +
            $" bitmaps={images.Count(p => p.Frame != null)} heldBytes={images.Sum(p => (long)(p.Held?.Bytes.Length ?? 0))}" +
            $" pdf={pdf.Length} snapshots={PdfBook.DiagSnapshots} pdfWaiting={queue.Waiting} pdfWorker={queue.Running}" +
            $" loading={pdf.Count(p => p.DiagLoading)} tiles={pdf.Sum(p => p.DiagTiles)}" +
            $" tileBytes={pdf.Sum(p => p.DiagTileBytes)} layers={pdf.Sum(p => p.DiagLayers)}" +
            $" closed={_closedCount} collectedThrough={Volatile.Read(ref _collectedThrough)} samples={ClosedSamples.Count} " +
            string.Join(" ", weak);
    }
}
