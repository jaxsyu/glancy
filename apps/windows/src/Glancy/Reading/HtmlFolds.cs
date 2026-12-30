namespace Glancy.Reading;

// Selection sees what is visible. Search still sees the full, immutable
// document and may open ancestors until that search ends.
internal sealed class HtmlFolds
{
    private readonly Dictionary<Disclosure, bool> _manual = [];
    private readonly HashSet<Disclosure> _temporary = [];

    internal bool Expanded(Disclosure group) =>
        _temporary.Contains(group) || _manual.GetValueOrDefault(group, group.Open);

    internal bool Hidden(Disclosure? group)
    {
        for (; group != null; group = group.Parent)
            if (!Expanded(group)) return true;
        return false;
    }

    internal void Set(Disclosure group, bool open)
    {
        _temporary.Remove(group);
        if (group.Open == open) _manual.Remove(group);
        else _manual[group] = open;
    }

    internal bool Reveal(Disclosure? group)
    {
        bool changed = false;
        for (; group != null; group = group.Parent)
            if (!Expanded(group)) changed |= _temporary.Add(group);
        return changed;
    }

    internal bool Finish()
    {
        if (_temporary.Count == 0) return false;
        _temporary.Clear();
        return true;
    }

    // Restore only an unchanged, unique fragment in the same section.
    // Never carry a revision's tree or attachment targets into the next.
    internal HtmlFolds Next(ReadingDocument old, ReadingDocument next)
    {
        var result = new HtmlFolds();
        if (_manual.Count == 0 && _temporary.Count == 0) return result;
        var past = Unique(old);
        foreach (var (key, current) in Unique(next))
        {
            if (current == null || past.GetValueOrDefault(key) is not { } before ||
                current.Count != before.Count) continue;
            for (int i = 0; i < current.Count; i++)
            {
                if (_manual.TryGetValue(before[i], out bool open)) result.Set(current[i], open);
                if (_temporary.Contains(before[i])) result._temporary.Add(current[i]);
            }
        }
        return result;
    }

    private static Dictionary<(string Section, string Fragment), List<Disclosure>?> Unique(ReadingDocument model)
    {
        Dictionary<(string, string), List<Disclosure>?> map = [];
        string heading = "";
        SourceRange previous = new(0, -1);
        List<Disclosure>? groups = null;
        foreach (var block in model.Blocks)
        {
            if (block.Kind == ReadingBlockKind.Heading && block.Html?.LocalHeading != true)
                heading = ReadingPlain.BlockText(block);
            if (block.Html is not { Summary: { } group, Original: var source }) continue;
            if (source != previous)
            {
                var key = (heading, model.SourceText.Substring(source.Start, source.Length));
                previous = source;
                if (!map.TryAdd(key, groups = [])) map[key] = groups = null;
            }
            groups?.Add(group);
        }
        return map;
    }
}
