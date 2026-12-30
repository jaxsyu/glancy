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

    internal static (string Window, string Header) Label(string path, IEnumerable<string> others)
    {
        var name = Path.GetFileName(path);
        var matching = others.Where(p => !Comparer.Equals(path, p) && Comparer.Equals(Path.GetFileName(p), name))
            .ToArray();
        if (matching.Length == 0)
            return (name, name);
        var parent = Path.GetDirectoryName(path) ?? "";
        var separator = Path.DirectorySeparatorChar;
        var parts = parent.Split(separator, StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 1; i >= 0; --i)
        {
            var suffix = string.Join(separator, parts.AsSpan(i));
            if (!matching.Any(other =>
                (separator + (Path.GetDirectoryName(other) ?? "").TrimEnd(separator))
                    .EndsWith(separator + suffix, StringComparison.OrdinalIgnoreCase)))
                return WithFolder(suffix);
        }
        return WithFolder(parent);

        // Keep the file first in the system switcher. In our own narrow
        // title bar put the distinguishing part first and the extension last.
        (string, string) WithFolder(string folder) =>
            ($"{name} — {folder}", folder.TrimEnd(separator) + separator + name);
    }
}
