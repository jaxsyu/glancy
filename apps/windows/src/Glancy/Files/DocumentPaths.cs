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
        if (OperatingSystem.IsWindows())
            return ResolveWindows(path, Environment.CurrentDirectory);
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            return path;
        }
    }

    // Path.GetFullPath may expand 8.3 names through Win32. Resolve dot
    // components lexically before the local-volume and handle checks.
    internal static string ResolveWindows(string value, string directory)
    {
        var path = value.Replace('/', '\\');
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return path;
        if (path.Length >= 2 && path[1] == ':' && (path.Length == 2 || path[2] != '\\'))
        {
            if (!LocalFile.ValidPath(directory, directory: true) ||
                !path.StartsWith(directory[..2], StringComparison.OrdinalIgnoreCase))
                return path;
            path = directory.TrimEnd('\\') + "\\" + path[2..];
        }
        else if (path.Length < 2 || path[1] != ':')
        {
            if (!LocalFile.ValidPath(directory, directory: true))
                return path;
            path = path.StartsWith('\\') ? directory[..2] + path : directory.TrimEnd('\\') + "\\" + path;
        }
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[2] != '\\' || path.EndsWith('\\'))
            return path;
        var parts = new List<string>();
        foreach (var component in path[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (component == ".")
                continue;
            if (component == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }
            if (!LocalFile.ValidComponent(component))
                return path;
            parts.Add(component);
        }
        return path[..3] + string.Join('\\', parts);
    }

    internal static string[] Arguments(IEnumerable<string> args) =>
        args.Where(arg => !string.IsNullOrWhiteSpace(arg) && !arg.StartsWith('-'))
            .Select(Absolute).ToArray();

    // The final occurrence determines the activation and recent-item order.
    internal static string[] Ordered(IEnumerable<string> paths) =>
        paths.Where(path => !string.IsNullOrWhiteSpace(path)).Reverse().Distinct(Comparer).Reverse().ToArray();

    internal static (string Window, string Header, int Difference) Label(string path, IEnumerable<string> others)
    {
        var name = Path.GetFileName(path);
        var separator = Path.DirectorySeparatorChar;
        string[] Folders(string p) => (Path.GetDirectoryName(p) ?? "")
            .Split(separator, StringSplitOptions.RemoveEmptyEntries);
        var matching = others.Where(p => !Comparer.Equals(path, p) && Comparer.Equals(Path.GetFileName(p), name))
            .Select(Folders).ToArray();
        if (matching.Length == 0)
            return (name, name, -1);

        // The first folder beyond the common suffix distinguishes this file.
        // Keep the differing text element even if the folder itself is long.
        var parts = Folders(path);
        int depth = 0, difference = 0;
        foreach (var other in matching)
        {
            int shared = 0;
            while (shared < Math.Min(parts.Length, other.Length) &&
                Comparer.Equals(parts[^(shared + 1)], other[^(shared + 1)]))
                shared++;
            if (shared + 1 < depth) continue;
            if (shared + 1 > depth) difference = 0;
            depth = shared + 1;
            if (depth > parts.Length || depth > other.Length) continue;
            var first = parts[^depth];
            var second = other[^depth];
            int start = 0;
            while (start < Math.Min(first.Length, second.Length) &&
                char.ToUpperInvariant(first[start]) == char.ToUpperInvariant(second[start]))
                start++;
            // If one name prefixes another, its following separator is
            // significant (for example, the folders "Book1" and "Book11").
            difference = Math.Max(difference, start);
        }
        var folder = depth > parts.Length ? Path.GetDirectoryName(path) ?? "" :
            string.Join(separator, parts.AsSpan(parts.Length - depth));
        return ($"{name} — {folder}", folder.TrimEnd(separator) + separator + name, difference);
    }
}
