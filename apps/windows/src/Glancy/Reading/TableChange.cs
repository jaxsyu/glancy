namespace Glancy.Reading;

// A single edited data value can move every following UTF-16 offset.
// Headers, row labels, shape, alignment and the surrounding section must
// still identify the same table before translating an untouched range.
internal static class TableChange
{
    internal static int? Remap(ReadingDocument old, ReadingDocument next, ReadingPoint point, int length)
    {
        var (index, offset) = point;
        if ((uint)index >= (uint)old.Blocks.Count || (uint)index >= (uint)next.Blocks.Count ||
            old.Blocks[index] is not { Kind: ReadingBlockKind.Table, Rows: { } before, Literal: { } a } ||
            next.Blocks[index] is not { Kind: ReadingBlockKind.Table, Rows: { } after, Literal: { } b } ||
            a == b || length <= 0 || offset < 0 || offset > a.Length - length ||
            before.Count != after.Count ||
            LocationMatcher.Neighbors(old, index) != LocationMatcher.Neighbors(next, index) ||
            !TextSearch.HeadingPath(old, index).SequenceEqual(TextSearch.HeadingPath(next, index)))
            return null;

        int? mapped = null;
        bool changed = false;
        for (var row = 0; row < before.Count; ++row)
        {
            var left = before[row];
            var right = after[row];
            if (left.Cells.Count != right.Cells.Count || left.Header != right.Header)
                return null;
            for (var col = 0; col < left.Cells.Count; ++col)
            {
                var x = left.Cells[col];
                var y = right.Cells[col];
                if (x.Alignment != y.Alignment)
                    return null;
                if (!a.AsSpan(x.Offset, x.Length).SequenceEqual(b.AsSpan(y.Offset, y.Length)))
                {
                    if (changed || left.Header || col == 0)
                        return null;
                    changed = true;
                }
                else if (x.Offset <= offset && offset + length <= x.Offset + x.Length)
                    mapped = y.Offset + offset - x.Offset;
            }
        }
        return changed ? mapped : null;
    }
}
