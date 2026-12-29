namespace Glancy.Files;

internal static class Handoff
{
    internal static bool Pdf(string path) => path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    internal static bool Document(string path) => LocalFile.ValidPath(path) &&
        (MarkdownPath.IsMarkdownFile(path) || Pdf(path));

    internal static bool IsApplication(string? id, string? label)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) ||
            label.Length > 260 || id.Length > 32766 || label.Any(char.IsControl) ||
            id.Any(char.IsControl) || id.Contains("glancy", StringComparison.OrdinalIgnoreCase) ||
            label.Contains("glancy", StringComparison.OrdinalIgnoreCase))
            return false;
        // Packaged applications may have a package family + '!' + app id.
        // Treat this as an opaque Shell identity and never as a command line.
        int separator = id.IndexOf('!');
        if (separator > 0 && separator < id.Length - 1 && id.AsSpan(0, separator).Contains('_') &&
            id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '!' or '_' or '-'))
            return true;
        if (!LocalFile.ValidPath(id) || !id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;
        var leaf = id[(id.LastIndexOf('\\') + 1)..].ToLowerInvariant();
        return leaf is not ("cmd.exe" or "powershell.exe" or "pwsh.exe" or "wscript.exe" or "cscript.exe"
            or "rundll32.exe" or "mshta.exe" or "msiexec.exe" or "explorer.exe" or "dotnet.exe");
    }

    internal static bool SameProgram(string id)
    {
        if (!LocalFile.ValidPath(id))
            return false;
        using var candidate = LocalFile.Open(id, out _);
        if (candidate == null)
            return true;
        if (Environment.ProcessPath is not { } own)
            return true;
        using var current = LocalFile.Open(own, out _);
        if (current == null)
            return true;
        var a = LocalFile.Revision(candidate);
        var b = LocalFile.Revision(current);
        return a.Volume == b.Volume && a.FileId == b.FileId;
    }
}
