using System.IO;

namespace Glancy.Files;

internal static class MarkdownPath
{
    public static bool IsMarkdownFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var extension = Path.GetExtension(path);
        return extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase);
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
