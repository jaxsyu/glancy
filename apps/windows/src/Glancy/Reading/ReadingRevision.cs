namespace Glancy.Reading;

internal readonly record struct RevisionTarget(ReadingAnchor? Anchor, bool Approximate)
{
    public bool Section { get; init; }
    public double? Progress { get; init; }
}

// Prepared on the parsing worker. Keep no revision history after swapping
// the view. Identical text alone is not proof when several sections repeat.
internal sealed class ReadingRevision
{
    private readonly record struct Line(ReadingBlockKind Kind, string Text, int Path, int Section);
    private readonly ReadingDocument _previous;
    private readonly ReadingDocument _current;
    private readonly Line[] _old;
    private readonly Line[] _next;
    private readonly Dictionary<(ReadingBlockKind, string), int> _starts = [];
    private readonly int[] _more;
    private readonly Dictionary<(ReadingBlockKind, string), int> _owners = [];
    private readonly int[] _otherOwners;
    private readonly bool _unchanged;

    internal ReadingRevision(ReadingDocument previous, ReadingDocument current, CancellationToken token = default)
    {
        _previous = previous;
        _current = current;
        var paths = new Dictionary<(int Parent, int Level, string Title), int>();
        _old = Index(previous);
        _next = Index(current);
        _unchanged = _old.AsSpan().SequenceEqual(_next);
        _otherOwners = new int[_old.Length];
        for (int i = _old.Length - 1; i >= 0 && !_unchanged; --i)
        {
            token.ThrowIfCancellationRequested();
            var key = (_old[i].Kind, _old[i].Text);
            _otherOwners[i] = _owners.GetValueOrDefault(key, -1);
            _owners[key] = i;
        }
        _more = new int[_next.Length];
        for (int i = _next.Length - 1; i >= 0 && !_unchanged; --i)
        {
            token.ThrowIfCancellationRequested();
            var key = (_next[i].Kind, _next[i].Text);
            _more[i] = _starts.GetValueOrDefault(key, -1);
            _starts[key] = i;
        }

        Line[] Index(ReadingDocument document)
        {
            var lines = new Line[document.Blocks.Count];
            var stack = new Stack<(int Level, int Path)>();
            int section = -1;
            for (int i = 0; i < lines.Length; ++i)
            {
                token.ThrowIfCancellationRequested();
                var block = document.Blocks[i];
                var text = ReadingPlain.BlockText(block);
                if (block.Kind == ReadingBlockKind.Heading)
                {
                    while (stack.Count > 0 && stack.Peek().Level >= block.HeadingLevel)
                        stack.Pop();
                    var key = (stack.Count == 0 ? 0 : stack.Peek().Path, block.HeadingLevel, text);
                    if (!paths.TryGetValue(key, out int path))
                        paths[key] = path = paths.Count + 1;
                    stack.Push((block.HeadingLevel, path));
                    section = i;
                }
                lines[i] = new(block.Kind, text, stack.Count > 0 ? stack.Peek().Path : 0, section);
            }
            return lines;
        }
    }

    private int Score(int before, int after)
    {
        var samePath = _old[before].Path == _next[after].Path;
        int score = samePath ? 6 : 0;
        if (!samePath && _old[before].Section >= 0 && _next[after].Section >= 0 &&
            _old[_old[before].Section].Text == _next[_next[after].Section].Text)
            score = 3;
        for (int delta = -1; delta <= 1; delta += 2)
        {
            if ((uint)(before + delta) >= (uint)_old.Length || (uint)(after + delta) >= (uint)_next.Length)
                continue;
            var a = _old[before + delta];
            var b = _next[after + delta];
            if (a.Kind == b.Kind && a.Text == b.Text)
                score++;
        }
        return score;
    }

    internal int ExactBlock(int index)
    {
        if ((uint)index >= (uint)_old.Length)
            return -1;
        if (_unchanged)
            return index;
        var original = _old[index];
        int best = -1, rank = 0;
        for (var i = _starts.GetValueOrDefault((original.Kind, original.Text), -1); i >= 0; i = _more[i])
        {
            int score = Score(index, i);
            if (score < rank)
                continue;
            best = score > rank ? i : -1;
            rank = score;
        }
        if (best < 0)
            return -1;
        // A surviving duplicate can be the best match for a deleted
        // paragraph while belonging more strongly to its old section.
        for (var i = _owners[(original.Kind, original.Text)]; i >= 0; i = _otherOwners[i])
            if (i != index && Score(i, best) >= rank)
                return -1;
        return best;
    }

    private int EditedBlock(int index)
    {
        // Only the gap between two known boundaries can stand in for
        // the same edited paragraph. Never assume a shifted neighbor.
        int left = index == 0 ? -1 : ExactBlock(index - 1);
        int right = index + 1 == _old.Length ? _next.Length : ExactBlock(index + 1);
        int i = left + 1;
        return (index == 0 || left >= 0) && right == i + 1 && (uint)i < (uint)_next.Length &&
            _old[index].Kind == _next[i].Kind && _old[index].Path == _next[i].Path ? i : -1;
    }

    internal int WideBlock(int index)
    {
        int mapped = ExactBlock(index);
        if (mapped < 0 && (uint)index < (uint)_old.Length)
            mapped = EditedBlock(index);
        return mapped;
    }

    // Explicit selections have a stricter boundary than a single reading
    // point. A changed table retains only the reading line and find hit.
    internal ReadingRange? Manual(ReadingRange? selected)
    {
        if (selected is { Start.Block: var index } && (uint)index < (uint)_old.Length &&
            _old[index].Kind == ReadingBlockKind.Table && ExactBlock(index) < 0)
            return null;
        return Selection(selected);
    }

    internal ReadingRange? Selection(ReadingRange? selected)
    {
        if (selected is not { IsEmpty: false } range || range.Start.Block < 0 || range.End.Block >= _old.Length)
            return null;
        var a = range.Start;
        var b = range.End;
        int first = ExactBlock(a.Block);
        if (first < 0 && a.Block == b.Block && TableChange.Remap(_previous, _current, a, b.Offset - a.Offset) is int start)
            return new(new(a.Block, start), new(a.Block, start + b.Offset - a.Offset));
        if (first < 0)
            return null;
        int last = first + b.Block - a.Block;
        if (last >= _next.Length || ExactBlock(b.Block) != last)
            return null;
        for (int i = a.Block + 1; i < b.Block; ++i)
        {
            var line = _next[first + i - a.Block];
            if (line.Kind != _old[i].Kind || line.Text != _old[i].Text)
                return null;
        }
        return new(new(first, a.Offset), new(last, b.Offset));
    }

    internal RevisionTarget Restore(ReadingAnchor? old, int version, double fraction)
    {
        if (_next.Length == 0)
            return default;
        if (old != null && (uint)old.BlockIndex < (uint)_old.Length)
        {
            int block = old.BlockIndex;
            int exact = ExactBlock(block);
            if (exact >= 0)
                return At(exact, old.CharOffset, false);
            if (TableChange.Remap(_previous, _current, new(block, old.CharOffset), 1) is { } mapped)
                return At(block, mapped, false);
            int edited = EditedBlock(block);
            if (edited >= 0)
            {
                var a = _old[block].Text;
                var b = _next[edited].Text;
                var offset = Math.Clamp(old.CharOffset, 0, a.Length);
                int before = Math.Min(offset, 12);
                int after = Math.Min(13, a.Length - offset);
                var sample = a.AsSpan(offset - before, before + after);
                var match = b.AsSpan().IndexOf(sample, StringComparison.Ordinal);
                if (sample.Length > 0 && match >= 0 &&
                    b.AsSpan(match + 1).IndexOf(sample, StringComparison.Ordinal) < 0)
                    return At(edited, match + before, false);
                if (_old.Length > 1 && b.Length != 0 && _old[block].Kind is not ReadingBlockKind.Heading)
                    return At(edited, offset, true);
            }
            if (_old[block].Section >= 0 && ExactBlock(_old[block].Section) is var section && section >= 0)
                return At(section, 0, true) with { Section = true };
        }

        if (old == null && fraction <= .000001)
            return default;
        // The estimated block is only a mounting hint. The actual target
        // uses the new vertical extent, including within a single long block.
        fraction = Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1);
        int estimated = (int)Math.Round(fraction * (_next.Length - 1));
        for (int distance = 0; distance < _next.Length; ++distance)
        {
            if (estimated + distance < _next.Length && _next[estimated + distance].Text.Length != 0)
                return At(estimated + distance, 0, true) with { Progress = fraction };
            if (estimated >= distance && _next[estimated - distance].Text.Length != 0)
                return At(estimated - distance, 0, true) with { Progress = fraction };
        }
        return new(null, true) { Progress = fraction };

        RevisionTarget At(int block, int offset, bool approximate)
        {
            var text = _next[block].Text;
            int i = Math.Clamp(offset, 0, Math.Max(0, text.Length - 1));
            if (i > 0 && char.IsLowSurrogate(text[i]))
                --i;
            return new(LocationMatcher.Capture(_current, version, block, i,
                approximate ? 24 : old!.ViewportY, old?.LineHeight ?? double.NaN), approximate);
        }
    }
}
