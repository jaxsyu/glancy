using System.Windows.Documents;
using System.Windows.Media.Imaging;
using Glancy.Reading;
using static Glancy.View.ReadingDocumentView;

namespace Glancy.View;

internal static class SegmentBlocks
{
    public static BoundReadingView CreateRange(ReadingDocument document,
        InlineResources? images, int first, int limit)
    {
        var bound = CreateEmpty();
        SetRange(bound, document, images, first, limit);
        return bound;
    }

    // The caller includes selection/capture dependencies in [first, limit). Overlapping
    // roots stay attached to the same TextContainer with their original global marks.
    public static void SetRange(BoundReadingView bound, ReadingDocument document,
        InlineResources? images, int first, int limit)
    {
        if (first < 0 || first > limit || limit > document.Blocks.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(first));
        }

        var blocks = bound.Document.Blocks;
        var roots = bound.BlockRoots;
        var left = Math.Clamp(first - bound.First, 0, roots.Count);
        var right = Math.Clamp(limit - bound.First, 0, roots.Count);
        for (var i = roots.Count - 1; i >= right; i--)
        {
            if (i == 0 || roots[i - 1] != roots[i]) blocks.Remove(roots[i]);
        }
        roots.RemoveRange(right, roots.Count - right);
        for (var i = 0; i < left; i++)
        {
            if (i == roots.Count - 1 || roots[i + 1] != roots[i]) blocks.Remove(roots[i]);
        }
        roots.RemoveRange(0, left);
        bound.SizedBlocks.RemoveAll(item => item.Index < first || item.Index >= limit);

        if (roots.Count > 0 && first < bound.First)
        {
            var prefix = new Block[bound.First - first];
            var next = roots[0];
            for (var i = prefix.Length - 1; i >= 0; --i)
            {
                prefix[i] = BuildRoot(bound, document, images, first + i, next);
                if (prefix[i] != next) blocks.InsertBefore(next, prefix[i]);
                next = prefix[i];
            }
            roots.InsertRange(0, prefix);
        }
        bound.First = first;
        AppendTo(bound, document, images, limit);
    }
}
