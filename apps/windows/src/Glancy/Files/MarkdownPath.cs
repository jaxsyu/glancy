using System.IO;

namespace Glancy.Files;

internal static class MarkdownPath
{
    public static string NormalizeDriveSeparators(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\'
            ? path.Replace('/', '\\') : path;

    public static bool IsMarkdownFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var extension = Path.GetExtension(path.Trim());
        return extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsNetworkSharePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var text = path.Trim().Replace('/', '\\');
        if (text.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith(@"\\.\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text.StartsWith(@"\\?\", StringComparison.Ordinal)
            || text.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return false;
        }

        return text.StartsWith(@"\\", StringComparison.Ordinal);
    }

    public static string DisplayName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "Glancy";
        }

        var name = Path.GetFileName(path);
        return string.IsNullOrEmpty(name) ? "Glancy" : name;
    }
}
