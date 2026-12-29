using System.IO;

namespace Glancy.Files;

internal static class DocumentPaths
{
    internal static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    // Resolve relative arguments in the dispatching process. Never consult
    // the filesystem or normalize a share into a path on the current drive.
    internal static string Absolute(string path)
    {
        path = MarkdownPath.NormalizeDriveSeparators(path);
        if (path.Length == 0 || MarkdownPath.IsNetworkSharePath(path) ||
            path.StartsWith(@"\\", StringComparison.Ordinal))
            return path;
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            return path;
        }
    }

    internal static string[] Arguments(IEnumerable<string> args) =>
        args.Where(arg => !string.IsNullOrWhiteSpace(arg) && !arg.StartsWith('-'))
            .Select(Absolute).ToArray();

    // The final occurrence determines the activation and recent-item order.
    internal static string[] Ordered(IEnumerable<string> paths) =>
        paths.Where(path => !string.IsNullOrWhiteSpace(path)).Reverse().Distinct(Comparer).Reverse().ToArray();

    internal static string Label(string path, IEnumerable<string> others)
    {
        var name = Path.GetFileName(path);
        var matching = others.Where(p => !Comparer.Equals(path, p) && Comparer.Equals(Path.GetFileName(p), name))
            .ToArray();
        if (matching.Length == 0)
            return name;
        var parent = Path.GetDirectoryName(path) ?? "";
        var separator = Path.DirectorySeparatorChar;
        var parts = parent.Split(separator, StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 1; i >= 0; --i)
        {
            var suffix = string.Join(separator, parts.AsSpan(i));
            if (!matching.Any(other =>
                (separator + (Path.GetDirectoryName(other) ?? "").TrimEnd(separator))
                    .EndsWith(separator + suffix, StringComparison.OrdinalIgnoreCase)))
                return $"{name} — {suffix}";
        }
        return $"{name} — {parent}";
    }
}
