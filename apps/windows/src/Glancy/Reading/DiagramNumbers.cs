using System.Globalization;

namespace Glancy.Reading;

// Absolute commands and numeric forms used by the bundled SVG writer.
// Do not pass arbitrary mini-language strings through to a platform parser.
internal static class DiagramNumbers
{
    private const NumberStyles Decimal = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    internal static bool Number(ReadOnlySpan<char> text, out double n)
    {
        n = 0;
        return !text.IsEmpty && text[0] != '+' &&
            double.TryParse(text, Decimal, CultureInfo.InvariantCulture, out n) && Math.Abs(n) <= 16000;
    }

    internal static double[]? Values(string raw)
    {
        var items = raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (items.Length == 0 || raw[0] == ',' || raw[^1] == ',' || raw.Contains(",,", StringComparison.Ordinal))
            return null;
        var result = new double[items.Length];
        for (var i = 0; i < items.Length; ++i)
            if (!Number(items[i], out result[i])) return null;
        return result;
    }

    internal static bool Path(string path)
    {
        if (!path.StartsWith('M')) return false;
        int i = 0;
        while (i < path.Length)
        {
            var command = path[i++];
            if (command == 'Z') continue;
            var first = i;
            while (i < path.Length && !char.IsAsciiLetter(path[i])) i++;
            if (Values(path[first..i]) is not { } args) return false;
            bool valid = command switch
            {
                'M' or 'L' => args.Length == 2,
                'Q' => args.Length == 4,
                'C' => args.Length == 6,
                'A' => args.Length == 7 && args[0] >= 0 && args[1] >= 0 &&
                    args[3] is 0 or 1 && args[4] is 0 or 1,
                _ => false
            };
            if (!valid) return false;
        }
        return true;
    }

    internal static bool Transform(string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 4) return false;
        foreach (var part in parts)
        {
            int start = part.IndexOf('(');
            if (start <= 0 || part[^1] != ')' || Values(part[(start + 1)..^1]) is not { } args)
                return false;
            bool valid = part[..start] switch
            {
                "translate" => args.Length == 2,
                "rotate" => args.Length is 1 or 3,
                "scale" => args.Length == 2 && args.All(n => n > 0 && n <= 1),
                _ => false
            };
            if (!valid) return false;
        }
        return true;
    }
}
