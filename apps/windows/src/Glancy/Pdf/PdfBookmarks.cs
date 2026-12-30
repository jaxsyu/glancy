using System.Runtime.InteropServices;
using System.Text;
using static Glancy.Pdf.Pdfium;

namespace Glancy.Pdf;

internal static partial class Pdfium
{
    [DllImport(Library)] internal static extern nint FPDFBookmark_GetFirstChild(nint doc, nint node);
    [DllImport(Library)] internal static extern nint FPDFBookmark_GetNextSibling(nint doc, nint node);
    [DllImport(Library)] internal static extern CULong FPDFBookmark_GetTitle(nint node, [Out] byte[]? data, CULong count);
    [DllImport(Library)] internal static extern nint FPDFBookmark_GetDest(nint doc, nint node);
    [DllImport(Library)] internal static extern nint FPDFBookmark_GetAction(nint node);
    [DllImport(Library)] internal static extern CULong FPDFAction_GetType(nint action);
    [DllImport(Library)] internal static extern nint FPDFAction_GetDest(nint doc, nint action);
    [DllImport(Library)] internal static extern int FPDFDest_GetDestPageIndex(nint doc, nint dest);
    [DllImport(Library)] internal static extern CULong FPDFDest_GetView(nint dest, out CULong count, [Out] float[] args);
    [DllImport(Library)] internal static extern int FPDFDest_GetLocationInPage(nint dest, out int hasX,
        out int hasY, out int hasZoom, out float x, out float y, out float zoom);
    [DllImport(Library)] internal static extern int FPDF_GetPageBoundingBox(nint page, out NativeBox box);
}

internal sealed record PdfTarget(object Edition, int Page, double? X, double? Y,
    double? Right = null, double? Bottom = null);
internal sealed record PdfBookmark(string Title, int Depth, PdfTarget? Target);

internal sealed class BookmarkPages(IReadOnlyList<PdfBookmark> bookmarks)
{
    private readonly (int Page, int Index)[] _pages = bookmarks
        .Select((item, i) => (Page: item.Target?.Page ?? -1, Index: i))
        .Where(pair => pair.Page >= 0).DistinctBy(pair => pair.Page).OrderBy(pair => pair.Page).ToArray();
    private int _chosen = -1;

    internal void Choose(int index) => _chosen = index;

    internal int MoveTo(int page)
    {
        if (_chosen >= 0 && bookmarks[_chosen].Target?.Page == page) return _chosen;
        _chosen = -1;
        int lo = 0, hi = _pages.Length;
        while (lo < hi)
        {
            int mid = (hi + lo) / 2;
            if (_pages[mid].Page <= page) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? -1 : _pages[lo - 1].Index;
    }
}

internal sealed partial class PdfBook
{
    private readonly object _edition = new();

    internal async Task<IReadOnlyList<PdfBookmark>> Bookmarks(CancellationToken token)
    {
        var result = new List<PdfBookmark>();
        var visited = new HashSet<nint>();
        var pending = new Stack<(nint Node, int Depth)>();
        var started = false;
        while (await Use(PdfPriority.Index, token, () =>
        {
            if (!started)
            {
                started = true;
                pending.Push((FPDFBookmark_GetFirstChild(_doc, 0), 0));
            }
            for (var i = 0; i < 32 && pending.TryPop(out var item); ++i)
            {
                token.ThrowIfCancellationRequested();
                var (node, depth) = item;
                if (node == 0 || !visited.Add(node))
                    continue;
                if (visited.Count > 16384 || depth > 64)
                    throw new PdfException(PdfIssue.Unsupported);
                var length = FPDFBookmark_GetTitle(node, null, default);
                var title = "";
                if (length.Value is > 2 and <= 4096 && (length.Value & 1) == 0)
                {
                    var data = new byte[(int)length.Value];
                    if (FPDFBookmark_GetTitle(node, data, length).Value == length.Value)
                        title = Encoding.Unicode.GetString(data, 0, data.Length - 2).Trim();
                }
                result.Add(new(title.Length > 0 ? title : "…", depth, ReadTarget(node)));
                pending.Push((FPDFBookmark_GetNextSibling(_doc, node), depth));
                pending.Push((FPDFBookmark_GetFirstChild(_doc, node), depth + 1));
            }
            return pending.Count > 0;
        }).ConfigureAwait(false)) { }
        return result;
    }

    // Extract coordinates only. In particular, never follow Next, URI or GoToR,
    // or let a bookmark override the user's zoom.
    private PdfTarget? ReadTarget(nint node)
    {
        // GetDest may also return the numeric page of a remote GoToR.
        var action = FPDFBookmark_GetAction(node);
        if (action != 0 && FPDFAction_GetType(action).Value != 1)
            return null;
        var dest = action == 0 ? FPDFBookmark_GetDest(_doc, node) : FPDFAction_GetDest(_doc, action);
        if (dest == 0)
            return null;
        int page = FPDFDest_GetDestPageIndex(_doc, dest);
        if ((uint)page >= (uint)_sizes.Length)
            return null;
        var values = new float[4];
        var mode = FPDFDest_GetView(dest, out var count, values).Value;
        if (mode == 1 && FPDFDest_GetLocationInPage(dest, out var hasX, out var hasY, out _,
            out var x, out var y, out _) != 0)
            return new(_edition, page, hasX != 0 ? x : null, hasY != 0 ? y : null);
        return (mode, count.Value) switch
        {
            (2 or 6, _) => new(_edition, page, null, null),
            (3 or 7, 1) => new(_edition, page, null, values[0]),
            (4 or 8, 1) => new(_edition, page, values[0], null),
            (5, 4) when values[0] < values[2] && values[1] < values[3] =>
                new(_edition, page, values[0], values[3], values[2], values[1]),
            _ => null,
        };
    }

    internal Task<PdfPoint?> Resolve(PdfTarget target, CancellationToken token)
    {
        if (target.Edition != _edition || (uint)target.Page >= (uint)_sizes.Length)
            return Task.FromResult<PdfPoint?>(null);
        return WithPage<PdfPoint?>(target.Page, PdfPriority.Visible, token, page =>
        {
            if (target.X == null && target.Y == null)
                return new(0, 0);
            if (FPDF_GetPageBoundingBox(page, out var box) == 0)
                return null;
            double x = target.X ?? box.Left, y = target.Y ?? box.Top;
            if (!(box.Left <= x && x <= box.Right && box.Bottom <= y && y <= box.Top))
                return null;
            var map = PageTransform.From(page, _sizes[target.Page]);
            if (target.Right is not { } r || target.Bottom is not { } b)
                return map.Map(x, y);
            if (!(x < r && r <= box.Right && box.Bottom <= b && b < y))
                return null;
            var bounds = map.Bounds(x, y, r, b);
            return new(bounds.Left, bounds.Top);
        });
    }
}
