using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Glancy.Files;

namespace Glancy.Reading;

internal sealed record RecentEntry(string Path, [property: JsonIgnore] long Rank = 0, bool HiddenOnTaskbar = false);

internal sealed record RecentList(bool Enabled, RecentEntry[] Items, bool ClearTaskbar = false)
{
    internal const int Maximum = 10;
    internal static readonly RecentList Default = new(true, []);
    internal bool Valid() => Items is { Length: <= Maximum } &&
        Items.All(item => item?.Path is { } path && LocalFile.ValidPath(path) &&
            (MarkdownPath.IsMarkdownFile(path) || path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))) &&
        Items.Select(item => item.Path).Distinct(DocumentPaths.Comparer).Count() == Items.Length;

    internal RecentList Opened(string path, long rank)
    {
        if (!Enabled || Items.Any(i => DocumentPaths.Comparer.Equals(i.Path, path) && i.Rank >= rank))
            return this;
        var items = Items.Where(i => !DocumentPaths.Comparer.Equals(i.Path, path))
            .Append(new(path, rank)).OrderByDescending(i => i.Rank).Take(Maximum).ToArray();
        return Items.SequenceEqual(items) ? this : this with { Items = items };
    }

    // WPF reads shell link arguments into INFOTIPSIZE (1,024 including
    // the terminator). Never give it a partial path or an ambiguous prefix.
    internal IEnumerable<RecentEntry> Destinations() => Enabled
        ? Items.Where(i => !i.HiddenOnTaskbar && i.Path.Length <= 1021 && LocalFile.ValidPath(i.Path))
        : [];

    internal RecentList Clear() => this with { Items = [], ClearTaskbar = true };

    // Removing a destination in Windows hides just that destination until
    // a new explicit open. A delayed acknowledgment cannot hide a later open.
    internal RecentList Acknowledge(RecentList published, IReadOnlySet<string> removed, bool cleared)
    {
        var next = cleared && published.ClearTaskbar ? this with { ClearTaskbar = false } : this;
        if (removed.Count == 0) return next;
        RecentEntry[]? updated = null;
        for (int i = 0; i < Items.Length; ++i)
        {
            var entry = Items[i];
            if (entry.HiddenOnTaskbar || !removed.Contains(entry.Path) || !published.Items.Contains(entry)) continue;
            updated ??= Items.ToArray();
            updated[i] = entry with { HiddenOnTaskbar = true };
        }
        return updated == null ? next : next with { Items = updated };
    }

    // A slow missing-file check is about the exact entry the reader clicked.
    // A later successful open at the same path must survive it.
    internal RecentList RemoveMissing(RecentEntry clicked) =>
        Items.Any(item => ReferenceEquals(item, clicked)) ? Remove(clicked.Path) : this;

    internal RecentList Remove(string path) => this with
    {
        Items = Items.Where(i => !DocumentPaths.Comparer.Equals(i.Path, path)).ToArray()
    };
}

internal enum PageMode { Width, Page, Custom }

// Only fixed-size digests and numeric locations enter the protected
// position file. File names, text, selections and queries never enter it.
internal sealed record SavedPlace(
    string Id, int Index, int Offset, double Y, double Proportion,
    ReadingBlockKind? Kind = null, string? Text = null, string? Before = null, string? After = null,
    string? Heading = null, PageMode? Mode = null, double Scale = 1)
{
    internal static string Key(string path) => Digest(path.ToUpperInvariant());
    private static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static bool Hash(string? text) => text is { Length: 64 } && text.All(char.IsAsciiHexDigit);

    internal bool Valid() =>
        Hash(Id) && Index >= 0 && Offset >= 0 && double.IsFinite(Y) && Math.Abs(Y) <= 32768 &&
        Proportion is >= 0 and <= 1 && (Mode is { } mode ?
            Enum.IsDefined(mode) && Scale is >= .05 and <= 20 && Kind == null && Text == null &&
            Before == null && After == null && Heading == null :
            Kind is { } kind && Enum.IsDefined(kind) && Hash(Text) && Hash(Before) && Hash(After) &&
            (Heading == null || Hash(Heading)));

    internal static SavedPlace Capture(string path, ReadingAnchor anchor, double proportion) =>
        new(Key(path), anchor.BlockIndex, anchor.CharOffset, anchor.ViewportY, Math.Clamp(proportion, 0, 1),
            anchor.Kind, Digest(anchor.BlockText), Digest(anchor.Prefix), Digest(anchor.Suffix),
            anchor.Heading == null ? null : Digest(anchor.Heading));

    // Resolve off the UI thread. Ordinary reopens only hash a few neighbours.
    internal (ReadingAnchor? Anchor, bool Approximate) Resolve(ReadingDocument document, int version,
        CancellationToken cancellation)
    {
        var blocks = document.Blocks;
        if (Mode != null || blocks.Count == 0)
            return default;
        bool Matches(int i) => blocks[i].Kind == Kind && Digest(ReadingPlain.BlockText(blocks[i])) == Text;
        int Score(int i, string? heading)
        {
            var (left, right) = LocationMatcher.Neighbors(document, i);
            return (Digest(left) == Before ? 2 : 0) + (Digest(right) == After ? 2 : 0) +
                (heading == Heading ? 1 : 0);
        }
        ReadingAnchor? At(int i, int offset)
        {
            var text = ReadingPlain.BlockText(blocks[i]);
            if (text.Length == 0)
                return null;
            var actual = Math.Clamp(offset, 0, text.Length - 1);
            if (char.IsLowSurrogate(text[actual]) && actual > 0)
                --actual;
            return LocationMatcher.Capture(document, version, i, actual, Y, 0);
        }
        if (Index < blocks.Count && Matches(Index))
        {
            var label = LocationMatcher.HeadingBefore(document, Index);
            if (Score(Index, label == null ? null : Digest(label)) == 5)
                return (At(Index, Offset), false);
        }

        var best = -1;
        var score = -1;
        var ambiguous = false;
        var section = -1;
        string? current = null;
        for (var i = 0; i < blocks.Count; ++i)
        {
            cancellation.ThrowIfCancellationRequested();
            if (Matches(i))
            {
                var value = Score(i, current);
                if (value > score || value == score && Math.Abs(i - Index) < Math.Abs(best - Index))
                    best = i;
                if (value >= score)
                {
                    ambiguous = value == score;
                    score = value;
                }
            }
            if (blocks[i].Kind == ReadingBlockKind.Heading)
            {
                current = Digest(ReadingPlain.BlockText(blocks[i]));
                if (Heading == current && (section < 0 || Math.Abs(i - Index) < Math.Abs(section - Index)))
                    section = i;
            }
        }
        if (best >= 0)
            return (At(best, Offset), ambiguous);
        if (section >= 0 && At(section, 0) is { } title)
            return (title, true);
        var around = (int)Math.Round(Proportion * (blocks.Count - 1));
        for (int distance = 0; distance < blocks.Count; ++distance)
        {
            cancellation.ThrowIfCancellationRequested();
            if (around + distance < blocks.Count && At(around + distance, 0) is { } next)
                return (next, true);
            if (distance > 0 && around >= distance && At(around - distance, 0) is { } previous)
                return (previous, true);
        }
        return default;
    }
}

internal sealed record PositionList(bool Enabled, SavedPlace[] Items)
{
    internal const int Maximum = 1024;
    internal static readonly PositionList Default = new(false, []);
    internal bool Valid() => Items is { Length: <= Maximum } && (Enabled || Items.Length == 0) &&
        Items.All(item => item != null && item.Valid()) &&
        Items.Select(item => item.Id).Distinct().Count() == Items.Length;

    internal SavedPlace? Find(string path)
    {
        if (!Enabled || Items.Length == 0)
            return null;
        var key = SavedPlace.Key(path);
        return Items.FirstOrDefault(i => i.Id == key);
    }

    internal PositionList Remember(SavedPlace place) => !Enabled || Items.FirstOrDefault() == place ? this :
        this with { Items = Items.Where(i => i.Id != place.Id).Prepend(place).Take(Maximum).ToArray() };
}
