namespace Glancy.Reading;

// Offsets here count UTF-16 units in the readable model, not source bytes,
// WPF symbols or glyph indices. Endpoints are insertion positions.
internal readonly record struct ReadingPoint(int Block, int Offset) : IComparable<ReadingPoint>
{
    public int CompareTo(ReadingPoint other) => Block == other.Block
        ? Offset.CompareTo(other.Offset) : Block.CompareTo(other.Block);
}

internal readonly record struct ReadingRange
{
    public ReadingPoint Start { get; }
    public ReadingPoint End { get; }
    public bool IsEmpty => Start == End;

    public ReadingRange(ReadingPoint a, ReadingPoint b)
    {
        (Start, End) = a.CompareTo(b) < 0 ? (a, b) : (b, a);
    }

    public static ReadingRange Entire(ReadingDocument model) => model.Blocks.Count == 0 ? default :
        new(default, new ReadingPoint(model.Blocks.Count - 1, ReadingPlain.BlockText(model.Blocks[^1]).Length));

    public string Text(ReadingDocument model, HtmlFolds? folds = null) =>
        ReadingPlain.Slice(model, Start.Block, Start.Offset, End.Block, End.Offset, folds)
            .Replace("\r\n", "\n").Replace('\r', '\n');

    // A collapsed group removes entire blocks. Keep selection endpoints
    // on displayed text, without materializing long strings for CanExecute.
    internal ReadingRange Visible(ReadingDocument model, HtmlFolds? folds)
    {
        if (folds == null || IsEmpty || Start.Block < 0 || End.Block >= model.Blocks.Count) return this;
        var start = Start;
        var end = End;
        while (start.CompareTo(end) < 0 && model.Blocks[start.Block].Html?.Owner is { } first && folds.Hidden(first))
            start = new(first.Limit, 0);
        while (start.CompareTo(end) < 0 && model.Blocks[end.Block].Html?.Owner is { } last && folds.Hidden(last))
            end = new(last.Summary, ReadingPlain.BlockText(model.Blocks[last.Summary]).Length);
        return start.CompareTo(end) < 0 ? new(start, end) : default;
    }

    public ReadingRange Clip(ReadingPoint first, ReadingPoint last)
    {
        var start = Start.CompareTo(first) < 0 ? first : Start;
        var end = End.CompareTo(last) > 0 ? last : End;
        return start.CompareTo(end) < 0 ? new(start, end) : default;
    }
}
