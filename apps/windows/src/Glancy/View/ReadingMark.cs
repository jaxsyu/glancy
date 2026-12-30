using Glancy.Reading;

namespace Glancy.View;

internal sealed record ReadingMark(int BlockIndex, int Offset, int Length, ReadingBlockKind Kind, bool IsImage,
    string? Link = null);