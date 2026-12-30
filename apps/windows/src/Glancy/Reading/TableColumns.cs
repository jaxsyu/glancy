namespace Glancy.Reading;

// Widths exclude cell padding. Reflow changes only the allocation, never
// the model's tabs, explicit breaks or character indices.
internal sealed class TableColumns(int count)
{
    private struct Column
    {
        internal double Ideal, Minimum, Demand;
    }
    private readonly Column[] _columns = new Column[count];

    internal void Reset() => Array.Clear(_columns);

    internal void Add(int index, double measured, double em, ReadOnlySpan<char> value, double image = 0)
    {
        double ideal = Math.Max(1, Math.Ceiling(Math.Max(measured, image)) + 1);
        double min = Math.Min(ideal, Math.Ceiling(6.5 * em));
        if (ideal > min && ideal <= 13 * em && value.Length <= 32 && IsIdentifier(value))
            min = ideal;
        // A long, unbroken identifier needs more context than prose.
        if (value.Length >= 96 && value.IndexOfAnyExcept(
            "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_") < 0)
            min = Math.Min(ideal, Math.Ceiling(16 * em));
        min = Math.Max(min, Math.Ceiling(image) + 1);
        ref var column = ref _columns[index];
        column.Ideal = Math.Max(column.Ideal, ideal);
        column.Minimum = Math.Max(column.Minimum, min);
        column.Demand += ideal;
    }

    private static bool IsIdentifier(ReadOnlySpan<char> value)
    {
        bool digit = false;
        foreach (var c in value)
        {
            if (char.IsNumber(c)) digit = true;
            else if (!char.IsAsciiLetter(c) && !"-−+/:.,_%".Contains(c)) return false;
        }
        return digit;
    }

    internal void LimitMinimum(double space)
    {
        if (Minimum <= space) return;
        double ceiling = Math.Floor(space / _columns.Length);
        foreach (ref var col in _columns.AsSpan())
            col.Minimum = Math.Min(col.Minimum, ceiling);
    }

    internal double Minimum => _columns.Sum(c => c.Minimum);

    internal void Fit(double available, double[] widths)
    {
        double extra = available - _columns.Sum(c => c.Ideal);
        if (extra >= 0)
        {
            for (int i = 0; i < widths.Length; i++)
                widths[i] = _columns[i].Ideal + extra / widths.Length;
            return;
        }
        double spare = available;
        for (int i = 0; i < widths.Length; i++)
            spare -= widths[i] = _columns[i].Minimum;
        // Water-fill flexible columns by sqrt(total measured demand).
        // Short columns saturate first. Width increases never remove
        // space from another column.
        while (spare > .01)
        {
            double weights = 0;
            for (int i = 0; i < widths.Length; i++)
                if (widths[i] < _columns[i].Ideal)
                    weights += Math.Sqrt(_columns[i].Demand);
            if (weights == 0) break;
            double unit = spare / weights;
            for (int i = 0; i < widths.Length; i++)
            {
                double gain = Math.Min(_columns[i].Ideal - widths[i], unit * Math.Sqrt(_columns[i].Demand));
                widths[i] += gain;
                spare -= gain;
            }
        }
    }

    internal const double FadeWidth = 19;

    // Centre a result that reaches a fade. If the full word barely
    // fits, split the remaining space instead of clipping the last glyph.
    internal static double Reveal(double start, double width, double offset, double viewport,
        double maximum, double pinned, double inset)
    {
        if (start < pinned) return offset;
        double space = viewport - pinned - width;
        double gap = space < 0 ? inset : Math.Min(inset, space / 2);
        if (start >= offset + pinned + gap && start + width <= offset + viewport - gap) return offset;
        return Math.Clamp(start - pinned - (space < 0 ? inset : space / 2), 0, maximum);
    }

    internal static (bool Left, bool Right) HiddenEdges(double offset, double maximum, double pinned) =>
        (pinned <= 0 && offset > 1, maximum - offset > 1);

    internal static double Pinned(double first, double total, double viewport) =>
        total - viewport > 1 && viewport >= 480 && first <= viewport / 3 ? first : 0;
}
