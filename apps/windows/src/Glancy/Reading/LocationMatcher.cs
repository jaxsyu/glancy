namespace Glancy.Reading;

internal enum LocationMatchKind
{
    ExactSameVersion,
    UniqueContext,
    FallbackAmbiguous,
    FallbackNotFound,
}

internal sealed record ReadingAnchor(
    int ContentVersion,
    int BlockIndex,
    int CharOffset,
    ReadingBlockKind Kind,
    string BlockText,
    string Prefix,
    string Suffix,
    string? Heading,
    double ViewportY,
    double LineHeight);

internal sealed record LocationMatch(
    LocationMatchKind Kind,
    int BlockIndex,
    int CharOffset,
    string Reason);

internal static class LocationMatcher
{
    public static LocationMatch Match(ReadingDocument document, ReadingAnchor anchor, int contentVersion)
    {
        if (document.Blocks.Count == 0)
        {
            return new LocationMatch(LocationMatchKind.FallbackNotFound, 0, 0, "empty-document");
        }

        if (contentVersion == anchor.ContentVersion
            && anchor.BlockIndex >= 0
            && anchor.BlockIndex < document.Blocks.Count)
        {
            var current = document.Blocks[anchor.BlockIndex];
            if (current.Kind == anchor.Kind && ReadingPlain.BlockText(current) == anchor.BlockText)
            {
                return new LocationMatch(
                    LocationMatchKind.ExactSameVersion,
                    anchor.BlockIndex,
                    ClampOffset(anchor.BlockText, anchor.CharOffset),
                    "same-block-same-version");
            }
        }

        var matches = new List<int>();
        for (var i = 0; i < document.Blocks.Count; i++)
        {
            var block = document.Blocks[i];
            if (block.Kind != anchor.Kind)
            {
                continue;
            }

            if (ReadingPlain.BlockText(block) != anchor.BlockText)
            {
                continue;
            }

            matches.Add(i);
        }

        if (matches.Count == 0)
        {
            return new LocationMatch(LocationMatchKind.FallbackNotFound, 0, 0, "no-block-text-match");
        }

        if (matches.Count == 1)
        {
            return Hit(matches[0], anchor, LocationMatchKind.UniqueContext, "unique-block-text");
        }

        var withNeighbors = matches
            .Where(i => Neighbors(document, i).Prefix == anchor.Prefix
                        && Neighbors(document, i).Suffix == anchor.Suffix)
            .ToList();
        if (withNeighbors.Count == 1)
        {
            return Hit(withNeighbors[0], anchor, LocationMatchKind.UniqueContext, "unique-neighbors");
        }

        var pool = withNeighbors.Count > 0 ? withNeighbors : matches;
        var withHeading = pool
            .Where(i => HeadingBefore(document, i) == anchor.Heading)
            .ToList();
        if (withHeading.Count == 1)
        {
            return Hit(withHeading[0], anchor, LocationMatchKind.UniqueContext, "unique-heading-context");
        }

        var chosen = (withHeading.Count > 0 ? withHeading : pool)[0];
        return Hit(chosen, anchor, LocationMatchKind.FallbackAmbiguous, "ambiguous-identical-blocks");
    }

    public static ReadingAnchor Capture(
        ReadingDocument document,
        int contentVersion,
        int blockIndex,
        int charOffset,
        double viewportY,
        double lineHeight)
    {
        blockIndex = Math.Clamp(blockIndex, 0, Math.Max(0, document.Blocks.Count - 1));
        var block = document.Blocks[blockIndex];
        var text = ReadingPlain.BlockText(block);
        var neighbors = Neighbors(document, blockIndex);
        return new ReadingAnchor(
            contentVersion,
            blockIndex,
            ClampOffset(text, charOffset),
            block.Kind,
            text,
            neighbors.Prefix,
            neighbors.Suffix,
            HeadingBefore(document, blockIndex),
            viewportY,
            lineHeight);
    }

    internal static string? HeadingBefore(ReadingDocument document, int blockIndex)
    {
        for (var i = blockIndex - 1; i >= 0; i--)
        {
            if (document.Blocks[i].Kind == ReadingBlockKind.Heading)
            {
                return ReadingPlain.BlockText(document.Blocks[i]);
            }
        }

        return null;
    }

    internal static (string Prefix, string Suffix) Neighbors(ReadingDocument document, int blockIndex)
    {
        var prefix = blockIndex > 0 ? ReadingPlain.BlockText(document.Blocks[blockIndex - 1]) : string.Empty;
        var suffix = blockIndex + 1 < document.Blocks.Count
            ? ReadingPlain.BlockText(document.Blocks[blockIndex + 1])
            : string.Empty;
        return (prefix, suffix);
    }

    private static LocationMatch Hit(int blockIndex, ReadingAnchor anchor, LocationMatchKind kind, string reason) =>
        new(kind, blockIndex, ClampOffset(anchor.BlockText, anchor.CharOffset), reason);

    private static int ClampOffset(string text, int offset) =>
        Math.Clamp(offset, 0, text.Length);
}
