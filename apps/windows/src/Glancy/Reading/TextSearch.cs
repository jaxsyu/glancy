using System.Collections;

namespace Glancy.Reading;

// Search the readable model once, independently of mounted WPF blocks.
// Store just the starting offset per occurrence, plus one record for each
// matching block. Orders and offsets are always in UTF-16.
internal sealed class TextSearch : IReadOnlyList<ReadingRange>
{
    private readonly List<(int First, int Block)> _groups = [];
    private readonly List<int> _offsets = [];
    private readonly int _length;
    public int Count => _offsets.Count;
    internal TextSearch(int length) => _length = length;

    public ReadingRange this[int index]
    {
        get
        {
            var offset = _offsets[index];
            int lo = 0, hi = _groups.Count;
            while (lo + 1 < hi)
            {
                var mid = lo + (hi - lo) / 2;
                if (_groups[mid].First <= index)
                    lo = mid;
                else
                    hi = mid;
            }
            int block = _groups[lo].Block;
            return new(new(block, offset), new(block, offset + _length));
        }
    }

    public IEnumerator<ReadingRange> GetEnumerator()
    {
        for (int i = 0; i < Count; ++i)
            yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal static TextSearch Find(ReadingDocument model, string query, CancellationToken token = default)
    {
        var term = query.Trim();
        var results = new TextSearch(term.Length);
        token.ThrowIfCancellationRequested();
        if (term.Length == 0)
            return results;
        for (int block = 0; block < model.Blocks.Count; ++block)
        {
            token.ThrowIfCancellationRequested();
            var text = ReadingPlain.BlockText(model.Blocks[block]);
            results.Append(block, text, term, token);
        }
        return results;
    }

    internal bool Append(int block, string text, string term, CancellationToken token, int limit = int.MaxValue)
    {
        if (term.Length == 0 || term.Length != _length)
            throw new ArgumentException(nameof(term));
        int offset = 0;
        while ((offset = text.IndexOf(term, offset, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if ((Count & 1023) == 0)
                token.ThrowIfCancellationRequested();
            if (Count >= limit)
                return false;
            if (_groups.Count == 0 || _groups[^1].Block != block)
                _groups.Add((Count, block));
            _offsets.Add(offset);
            offset += term.Length;
        }
        return true;
    }

    internal static int Step(int index, int count, bool backwards)
    {
        if (count <= 0)
            return -1;
        if (backwards)
            return index <= 0 || index >= count ? count - 1 : index - 1;
        return index < 0 || index >= count - 1 ? 0 : index + 1;
    }

    internal static int FromView(IReadOnlyList<ReadingRange> matches, ReadingPoint top, bool backwards)
    {
        if (matches.Count == 0)
            return -1;
        int lo = 0, hi = matches.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (matches[mid].Start.CompareTo(top) < 0)
                lo = mid + 1;
            else
                hi = mid;
        }
        return backwards ? Step(lo, matches.Count, true) : lo == matches.Count ? 0 : lo;
    }

    internal static string? ShortTerm(ReadingDocument model, ReadingRange selection, HtmlFolds? folds = null)
    {
        selection = selection.Visible(model, folds);
        if (selection.IsEmpty || selection.Start.Block < 0 || selection.End.Block >= model.Blocks.Count)
            return null;
        // Never join an entire long selection just to reject it as a query.
        var term = "";
        for (var i = selection.Start.Block; i <= selection.End.Block; ++i)
        {
            if (folds?.Hidden(model.Blocks[i].Html?.Owner) == true) continue;
            var span = ReadingPlain.BlockText(model.Blocks[i]).AsSpan();
            int a = i == selection.Start.Block ? selection.Start.Offset : 0;
            int b = i == selection.End.Block ? selection.End.Offset : span.Length;
            if (a < 0 || b > span.Length || b < a)
                return null;
            span = span[a..b];
            if (term.Length == 0)
                span = span.TrimStart();
            if (i == selection.End.Block)
                span = span.TrimEnd();
            if (span.Length + term.Length > 48 || term.Length != 0 && !span.IsWhiteSpace())
                return null;
            if (!span.IsWhiteSpace())
                term = span.ToString();
        }
        return term.Length == 0 ? null : term;
    }

    // A lost search result has no approximate fallback. Use both directions
    // of the mapping so one deleted duplicate cannot borrow its sibling.
    internal int Restore(ReadingDocument old, ReadingRange hit, ReadingDocument model, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var at = hit.Start;
        if (Count == 0 || (uint)at.Block >= (uint)old.Blocks.Count || hit.End.Block != at.Block ||
            at.Offset < 0 || hit.End.Offset - at.Offset != _length)
            return -1;
        var original = old.Blocks[at.Block];
        var source = ReadingPlain.BlockText(original);
        if (hit.End.Offset > source.Length)
            return -1;
        int left = Math.Min(12, at.Offset);
        int right = Math.Min(12, source.Length - hit.End.Offset);
        bool Context(string text, int index) => left + right > 0 && index >= left &&
            text.Length - index - _length >= right &&
            text.AsSpan(index - left, left).SequenceEqual(source.AsSpan(at.Offset - left, left)) &&
            text.AsSpan(index + _length, right).SequenceEqual(source.AsSpan(hit.End.Offset, right));

        var path = HeadingPath(old, at.Block);
        var scan = new SectionScan(model);
        int best = -1;
        (bool Equal, bool Path, int Neighbors) rank = (false, false, -1);
        for (int k = 0; k < _groups.Count; k++)
        {
            token.ThrowIfCancellationRequested();
            var (first, block) = _groups[k];
            if (original.Kind != model.Blocks[block].Kind)
                continue;
            var samePath = scan.At(block).SequenceEqual(path);
            if (!samePath && path.Any(x => x != null))
                continue;
            var text = ReadingPlain.BlockText(model.Blocks[block]);
            bool equal = text == source;
            var score = (equal, samePath, Neighbors(old, at.Block, model, block));
            if (score.CompareTo(rank) < 0)
                continue;
            var shifted = equal || block != at.Block ? null : TableChange.Remap(old, model, at, _length);
            var end = k + 1 < _groups.Count ? _groups[k + 1].First : Count;
            for (int i = first; i < end; ++i)
            {
                if ((i & 1023) == 0)
                    token.ThrowIfCancellationRequested();
                int offset = _offsets[i];
                if (equal ? offset != at.Offset : shifted != offset && !Context(text, offset))
                    continue;
                best = score == rank ? -1 : i;
                rank = score;
            }
        }
        if (best < 0)
            return -1;

        var selected = this[best].Start.Block;
        var candidate = ReadingPlain.BlockText(model.Blocks[selected]);
        if (candidate != source)
        {
            var word = source.Substring(at.Offset, _length);
            for (int n = 0; (n = source.IndexOf(word, n, StringComparison.OrdinalIgnoreCase)) >= 0; n += _length)
            {
                token.ThrowIfCancellationRequested();
                if (n != at.Offset && Context(source, n))
                    return -1;
            }
        }
        var newPath = HeadingPath(model, selected);
        bool edited = candidate != source || !newPath.SequenceEqual(path);
        int neighbors = Neighbors(old, at.Block, model, selected);
        var oldScan = new SectionScan(old);
        for (int i = 0; i < old.Blocks.Count; ++i)
        {
            token.ThrowIfCancellationRequested();
            if (i == at.Block || original.Kind != old.Blocks[i].Kind)
                continue;
            var text = ReadingPlain.BlockText(old.Blocks[i]);
            if (text != source && text != candidate)
                continue;
            var other = oldScan.At(i);
            if (other.Any(x => x != null) && !other.SequenceEqual(newPath))
                continue;
            if (other.SequenceEqual(path) && text == source)
            {
                if (Neighbors(old, i, model, selected) >= neighbors)
                    return -1;
            }
            else if (edited && text == candidate)
                return -1;
        }
        return best;
    }

    private static int Neighbors(ReadingDocument old, int a, ReadingDocument model, int b)
    {
        int score = 0;
        for (int delta = -1; delta <= 1; delta += 2)
        {
            if ((uint)(a + delta) >= (uint)old.Blocks.Count || (uint)(b + delta) >= (uint)model.Blocks.Count)
                continue;
            var left = old.Blocks[a + delta];
            var right = model.Blocks[b + delta];
            if (left.Kind == right.Kind && ReadingPlain.BlockText(left) == ReadingPlain.BlockText(right))
                ++score;
        }
        return score;
    }

    internal static string?[] HeadingPath(ReadingDocument model, int index) => new SectionScan(model).At(index);

    private sealed class SectionScan(ReadingDocument model)
    {
        private int _block;
        private readonly string?[] _path = new string?[6];

        internal string?[] At(int index)
        {
            while (_block < index)
            {
                var heading = model.Blocks[_block++];
                if (heading.Kind != ReadingBlockKind.Heading || heading.HeadingLevel is < 1 or > 6)
                    continue;
                int level = heading.HeadingLevel - 1;
                Array.Clear(_path, level, _path.Length - level);
                _path[level] = ReadingPlain.BlockText(heading);
            }
            return _path;
        }
    }
}
