using System.Text;

namespace Glancy.Reading;

internal sealed record SectionTitle(string Title, int Level, int Block, double? PageY = null);

internal sealed record OutlineEntry(int Index, string Title, int Block, int Depth, int Parent, int Occurrence,
    string Anchor, double? PageY)
{
    internal int Limit { get; set; }
    internal bool HasChildren => Limit > Index + 1;
}

internal sealed class OutlineIndex
{
    private readonly Dictionary<string, int> _anchors = new(StringComparer.Ordinal);
    private readonly List<OutlineEntry> _items = [];
    private readonly int _blocks;
    internal IReadOnlyList<OutlineEntry> Entries => _items;

    internal OutlineIndex(IEnumerable<SectionTitle> titles, int blocks)
    {
        _blocks = blocks;
        var parents = new Stack<(int Level, OutlineEntry Entry)>();
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var suffixes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var heading in titles)
        {
            while (parents.TryPeek(out var top) && top.Level >= heading.Level)
                parents.Pop().Entry.Limit = _items.Count;
            var parent = parents.Count == 0 ? -1 : parents.Peek().Entry.Index;
            var title = heading.Title;
            var stable = Canonical(title);
            var number = occurrences[stable] = occurrences.GetValueOrDefault(stable) + 1;
            var stem = Slug(stable);
            var anchor = stem;
            while (!_anchors.TryAdd(anchor, _items.Count))
            {
                int suffix = suffixes[stem] = suffixes.GetValueOrDefault(stem) + 1;
                anchor = stem + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            var entry = new OutlineEntry(_items.Count, title, heading.Block, parents.Count, parent, number,
                anchor, heading.PageY);
            _items.Add(entry);
            parents.Push((heading.Level, entry));
        }
        foreach (var (_, entry) in parents)
            entry.Limit = _items.Count;
    }

    internal static OutlineIndex Create(ReadingDocument document, CancellationToken token = default)
    {
        IEnumerable<SectionTitle> Titles()
        {
            for (var i = 0; i < document.Blocks.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (document.Blocks[i] is { Kind: ReadingBlockKind.Heading } block && block.Html?.LocalHeading != true)
                    yield return new(ReadingPlain.BlockText(block), block.HeadingLevel, i);
            }
        }
        return new(Titles(), document.Blocks.Count);
    }

    private static string Canonical(string value)
    {
        try { return value.Normalize(); }
        catch (ArgumentException) { return value; }
    }

    private static string Slug(string title)
    {
        var result = new StringBuilder();
        foreach (var rune in title.ToLowerInvariant().EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
                result.Append('-');
            else if (rune.Value is '-' or '_' || Rune.IsLetterOrDigit(rune) ||
                Rune.GetUnicodeCategory(rune) is System.Globalization.UnicodeCategory.NonSpacingMark
                    or System.Globalization.UnicodeCategory.SpacingCombiningMark)
                result.Append(rune);
        }
        return result.ToString();
    }

    internal OutlineEntry? ByAnchor(string anchor) =>
        _anchors.TryGetValue(anchor, out var index) ? _items[index] : null;

    internal OutlineEntry? Find(string fragment)
    {
        if (fragment.Length == 0)
            return null;
        var normalized = Canonical(fragment);
        if (_anchors.TryGetValue(normalized.ToLowerInvariant(), out int found))
            return _items[found];
        var exact = _items.FirstOrDefault(e => Canonical(e.Title) == normalized);
        if (exact != null)
            return exact;
        var slug = Slug(normalized);
        return slug.Length != 0 && _anchors.TryGetValue(slug, out found) ? _items[found] : null;
    }

    internal int Current(int block)
    {
        if ((uint)block >= (uint)_blocks || _items.Count == 0)
            return -1;
        int lo = 0, hi = _items.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (_items[mid].Block <= block)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo - 1;
    }

    internal List<OutlineEntry> Visible(ISet<string> folded)
    {
        var result = new List<OutlineEntry>();
        for (int i = 0; i < _items.Count;)
        {
            var entry = _items[i];
            result.Add(entry);
            i = folded.Contains(entry.Anchor) ? entry.Limit : i + 1;
        }
        return result;
    }

    internal int VisibleAncestor(int index, ISet<string> folded, bool reveal)
    {
        if ((uint)index >= (uint)_items.Count)
            return -1;
        int visible = index;
        while ((index = _items[index].Parent) >= 0)
        {
            if (reveal)
                folded.Remove(_items[index].Anchor);
            else if (folded.Contains(_items[index].Anchor))
                visible = index;
        }
        return visible;
    }
}
