using System.Globalization;

namespace Glancy.View;

internal static class FileNameLabel
{
    public static string Fit(string name, double width, Func<string, double> measure, int difference = -1)
    {
        const string ellipsis = "…";
        if (!(width > 0) || name.Length == 0)
            return string.Empty;
        if (measure(name) <= width)
            return name;
        if (measure(ellipsis) > width)
            return string.Empty;

        // Reserve the extension first. Split the remaining text elements
        // between the two ends, giving the tail the extra one on odd counts.
        var starts = StringInfo.ParseCombiningCharacters(name);
        var focus = Array.BinarySearch(starts, difference);
        if (focus < 0) focus = ~focus - 1;
        var dot = Array.BinarySearch(starts, name.LastIndexOf('.'));
        var extension = dot > 0 ? starts.Length - dot : 0;
        var best = ellipsis;
        var low = 1;
        var high = starts.Length - 1;
        while (low <= high)
        {
            var keep = low + (high - low) / 2;
            var head = Math.Max(0, keep - extension) / 2;
            if (focus >= 0 && keep > Math.Max(extension, 1)) head = Math.Max(head, 1);
            var tail = keep - head;
            var prefix = name[..starts[head]];
            if (head > 0 && head <= focus && focus < starts.Length - tail)
            {
                // Skip a shared prefix rather than hiding the difference in
                // the middle ellipsis. Never split a combining sequence.
                int from = focus + 1 - Math.Max(1, head - 1);
                prefix = (from > 0 ? ellipsis : "") + name[starts[from]..starts[focus + 1]];
            }
            var candidate = prefix + ellipsis + name[starts[^tail]..];
            if (measure(candidate) <= width)
            {
                best = candidate;
                low = keep + 1;
            }
            else
            {
                high = keep - 1;
            }
        }
        return best;
    }
}
