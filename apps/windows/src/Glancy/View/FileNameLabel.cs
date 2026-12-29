using System.Globalization;

namespace Glancy.View;

internal static class FileNameLabel
{
    public static string Fit(string name, double width, Func<string, double> measure)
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
        var dot = Array.BinarySearch(starts, name.LastIndexOf('.'));
        var extension = dot > 0 ? starts.Length - dot : 0;
        var best = ellipsis;
        var low = 1;
        var high = starts.Length - 1;
        while (low <= high)
        {
            var keep = low + (high - low) / 2;
            var head = Math.Max(0, keep - extension) / 2;
            var tail = keep - head;
            var candidate = name[..starts[head]] + ellipsis + name[starts[^tail]..];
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
