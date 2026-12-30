namespace Glancy.Files;

// UI-thread request order. A later failed choice never wins over a
// successful one, and an explicit clear counts even if already empty.
internal sealed class HandlerOrder
{
    private long _next;
    private readonly long[] _committed = new long[2];
    internal long Begin() => ++_next;
    internal long Current(bool pdf) => _committed[pdf ? 1 : 0];

    internal bool Accept(bool pdf, long order)
    {
        if (order <= Current(pdf) || order > _next)
            return false;
        _committed[pdf ? 1 : 0] = order;
        return true;
    }
}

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

    internal static bool AttachmentApplication(string id, string label)
    {
        if (!IsApplication(id, label) || !Displayable(id) || !Displayable(label)) return false;
        var leaf = id[(id.LastIndexOf('\\') + 1)..].ToLowerInvariant();
        return !leaf.StartsWith("python", StringComparison.Ordinal) &&
            !leaf.StartsWith("ruby", StringComparison.Ordinal) &&
            !leaf.StartsWith("perl", StringComparison.Ordinal) &&
            !leaf.StartsWith("php", StringComparison.Ordinal) &&
            !leaf.Contains("powershell", StringComparison.Ordinal) &&
            !leaf.Contains("windowsterminal", StringComparison.Ordinal) &&
            leaf is not ("java.exe" or "javaw.exe" or "node.exe" or "deno.exe" or "bun.exe" or "py.exe"
                or "bash.exe" or "sh.exe" or "wsl.exe" or "wt.exe" or "reg.exe" or "regedit.exe" or "hh.exe"
                or "msbuild.exe" or "rundll.exe" or "regsvr32.exe" or "msiexec.exe" or "installutil.exe");
    }

    internal static bool Displayable(string text) => text.Length <= 2048 && !ContainsFormatting(text);

    internal static bool ContainsFormatting(string text) => text.Any(c => char.IsControl(c) ||
        c is '\u061c' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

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
