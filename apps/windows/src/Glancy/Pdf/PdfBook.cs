using System.Runtime.InteropServices;
using static Glancy.Pdf.Pdfium;

namespace Glancy.Pdf;

internal enum PdfIssue { Invalid, Damaged, Locked, Restricted, Unsupported, Actions, Forms, Attachments, Render, Runtime }

internal sealed class PdfException(PdfIssue issue) : Exception(issue.ToString())
{
    internal PdfIssue Issue => issue;
}

internal sealed record PagePixels(int Width, int Height, byte[] Bgr32, IReadOnlyList<PdfMark> Marks,
    IReadOnlyList<PdfField> Fields);

// Own the exact immutable snapshot until CloseDocument returns. Page numbers
// inside the reader are zero-based. Only the UI and external fragments use 1.
internal sealed partial class PdfBook : IAsyncDisposable
{
    // Only the worker visits the live set. Do not start it on Markdown-only exit.
    private static volatile bool _requested;
    private static bool _stopped;
    private static readonly HashSet<PdfBook> Live = [];
#if GLANCY_DIAG
    private static int _snapshots;
    internal static int DiagSnapshots => Volatile.Read(ref _snapshots);
#endif
    private GCHandle _snapshot;
    private nint _doc;
    private readonly Lock _lifetime = new();
    private Task? _closing;
    private bool _canPrint, _form, _encrypted;
    private PdfOverlays _overlays = new();
    private PageSize[] _sizes = [];
    internal IReadOnlyList<PageSize> Pages => _sizes;
    internal bool CanCopy { get; private set; }
    private PdfBook() { }

    internal static async Task<PdfBook> Open(byte[] bytes, CancellationToken token,
        Func<char, PdfMetric?>? measure = null)
    {
        token.ThrowIfCancellationRequested();
        _requested = true;
        var book = new PdfBook();
        // Cancelling before the worker starts must not queue a no-op release
        // behind a slow page in another window.
        await PdfWorker.Run(PdfPriority.Visible, token, () =>
        {
            try { return book.Load(bytes, token); }
            catch
            {
                book.CloseNative();
                throw;
            }
        }).ConfigureAwait(false);
        try
        {
            for (int first = 0; first < book._sizes.Length; first += 32)
            {
                var start = first;
                await book.Use(PdfPriority.Visible, token, () =>
                {
                    for (var i = start; i < Math.Min(start + 32, book._sizes.Length); ++i)
                    {
                        token.ThrowIfCancellationRequested();
                        if (FPDF_GetPageSizeByIndexF(book._doc, i, out var size) == 0)
                            throw new PdfException(PdfIssue.Damaged);
                        if (!size.Valid)
                            throw new PdfException(PdfIssue.Unsupported);
                        book._sizes[i] = size;
                    }
                    return true;
                }).ConfigureAwait(false);
            }
            book._overlays = await Task.Run(() => new PdfStructure(bytes, token).Inspect(book._sizes,
                book.CanCopy, book._canPrint, book._form, book._encrypted, measure), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return book;
        }
        catch
        {
            await book.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private bool Load(byte[] bytes, CancellationToken token)
    {
        if (_stopped) throw new OperationCanceledException();
        if (bytes.Length < 5 || bytes.AsSpan(0, Math.Min(bytes.Length, 1024)).IndexOf("%PDF-"u8) < 0)
            throw new PdfException(PdfIssue.Invalid);
        if (bytes.AsSpan().LastIndexOf("%%EOF"u8) < 0)
            throw new PdfException(PdfIssue.Damaged);
        try
        {
            EnsureReady();
            _snapshot = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            Live.Add(this);
#if GLANCY_DIAG
            Volatile.Write(ref _snapshots, Live.Count);
#endif
            _doc = FPDF_LoadMemDocument64(_snapshot.AddrOfPinnedObject(), (nuint)bytes.Length, 0);
            if (_doc == 0)
                throw new PdfException((uint)FPDF_GetLastError().Value switch
                {
                    4 => PdfIssue.Locked,
                    5 => PdfIssue.Restricted,
                    3 or 6 => PdfIssue.Damaged,
                    _ => PdfIssue.Unsupported,
                });
            token.ThrowIfCancellationRequested();
            var count = FPDF_GetPageCount(_doc);
            if (count <= 0)
                throw new PdfException(PdfIssue.Damaged);
            if (count > 100_000)
                throw new PdfException(PdfIssue.Unsupported);
            var permissions = FPDF_GetDocUserPermissions(_doc).Value;
            CanCopy = (permissions & 16) != 0;
            _canPrint = (permissions & 4) != 0;
            _encrypted = FPDF_GetSecurityHandlerRevision(_doc) >= 0;
            if (FPDFDoc_GetAttachmentCount(_doc) != 0)
                throw new PdfException(PdfIssue.Attachments);
            _form = FPDF_GetFormType(_doc) != 0;
            _sizes = new PageSize[count];
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new PdfException(PdfIssue.Runtime);
        }
    }

    private Task<T> Use<T>(PdfPriority priority, CancellationToken token, Func<T> action) =>
        PdfWorker.Run(priority, token, () =>
        {
            if (_doc == 0 || Volatile.Read(ref _closing) != null)
                throw new OperationCanceledException();
            return action();
        });

    private Task<T> WithPage<T>(int index, PdfPriority priority, CancellationToken token, Func<nint, T> action)
    {
        if ((uint)index >= (uint)_sizes.Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        return Use(priority, token, () =>
        {
            var page = FPDF_LoadPage(_doc, index);
            if (page == 0)
                throw new PdfException(PdfIssue.Damaged);
            try
            {
                token.ThrowIfCancellationRequested();
                var value = action(page);
                token.ThrowIfCancellationRequested();
                return value;
            }
            finally { FPDF_ClosePage(page); }
        });
    }

    internal Task<PagePixels> Render(int index, int width, int height, CancellationToken token,
        PdfPriority priority = PdfPriority.Visible)
    {
        if (width is < 1 or > 16384 || height is < 1 or > 16384 || (long)width * height > 16_000_000)
            throw new ArgumentOutOfRangeException(nameof(width));
        return Render(new PdfTile(index, width, height, 0, 0, width, height), token, priority);
    }

    internal Task<PagePixels> Render(PdfTile tile, CancellationToken token,
        PdfPriority priority = PdfPriority.Visible, bool overlays = true)
    {
        var (index, fullWidth, fullHeight, x, y, width, height) = tile;
        if (fullWidth is < 1 or > 1048576 || fullHeight is < 1 or > 1048576 ||
            width is < 1 or > 16384 || height is < 1 or > 16384 || (long)width * height > 16_000_000 ||
            x < 0 || y < 0 || x > fullWidth - width || y > fullHeight - height)
            throw new ArgumentOutOfRangeException(nameof(tile));
        return WithPage(index, priority, token, page =>
        {
            var bytes = GC.AllocateUninitializedArray<byte>(width * height * 4);
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var surface = FPDFBitmap_CreateEx(width, height, 3, handle.AddrOfPinnedObject(), 4 * width);
                if (surface == 0)
                    throw new PdfException(PdfIssue.Render);
                try
                {
                    if (FPDFBitmap_FillRect(surface, 0, 0, width, height, new CULong(0xffffffffu)) == 0)
                        throw new PdfException(PdfIssue.Render);
                    // Omit FPDF_ANNOT. Only validated passive overlays may draw.
                    FPDF_RenderPageBitmap(surface, page, -x, -y, fullWidth, fullHeight, 0, 0);
                    return new PagePixels(width, height, bytes,
                        overlays ? _overlays.DisplayMarks(index, page, _sizes[index]) : [],
                        overlays ? _overlays.Fields.GetValueOrDefault(index) ?? [] : []);
                }
                finally { FPDFBitmap_Destroy(surface); }
            }
            finally { handle.Free(); }
        });
    }

    internal static void EndSession()
    {
        if (!_requested) return;
        PdfWorker.Run(PdfPriority.Release, default, () =>
        {
            _stopped = true;
            foreach (var book in Live.ToArray()) book.CloseNative();
            Shutdown();
            return true;
        }).Wait(TimeSpan.FromSeconds(2));
    }

    private bool CloseNative()
    {
        if (_doc != 0)
        {
            FPDF_CloseDocument(_doc);
            _doc = 0;
        }
        if (_snapshot.IsAllocated)
            _snapshot.Free();
        Live.Remove(this);
#if GLANCY_DIAG
        Volatile.Write(ref _snapshots, Live.Count);
#endif
        return true;
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifetime)
        {
            _closing ??= PdfWorker.Run(PdfPriority.Release, default, CloseNative);
            return new ValueTask(_closing);
        }
    }
}
