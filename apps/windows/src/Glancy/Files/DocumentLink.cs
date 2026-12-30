using System.Globalization;
using System.Text;

namespace Glancy.Files;

internal enum LinkKind { Blocked, Heading, Document, Web, InvalidPage, Attachment }

// Pure interpretation only. Opening a file still requires a verified local
// handle. The original link is never handed to a shell or a path resolver.
internal readonly record struct DocumentLink(LinkKind Kind, string Target = "", string? Heading = null, int? Page = null)
{
    private static readonly UTF8Encoding Strict = new(false, true);

    internal static DocumentLink Parse(string source, string? destination)
    {
        if (destination is not { Length: > 0 and <= 32766 } || Unsafe(destination)) return default;
        if (destination.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Web(destination);
        if (!LocalFile.ValidPath(source)) return default;
        var parts = destination.Split('#');
        if (parts.Length > 2 || !Decode(parts[0], out var path) || path.StartsWith('/') ||
            path.EndsWith('/') || path.Contains(':') || path.Contains('?')) return default;
        string? heading = null;
        if (parts.Length == 2 && (!Decode(parts[1], out heading) || heading.Length == 0)) return default;
        if (path.Length == 0) return heading == null ? default : new(LinkKind.Heading, source, heading);
        int separator = source.LastIndexOf('\\');
        var directory = source[..Math.Max(3, separator)];
        int depth = source.Count(c => c == '\\') - 1;
        foreach (var part in path.Split('/'))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (--depth < 0) return default;
                continue;
            }
            if (!LocalFile.ValidComponent(part)) return default;
            depth++;
        }
        if (path is "." or ".." || path.EndsWith("/.", StringComparison.Ordinal) ||
            path.EndsWith("/..", StringComparison.Ordinal)) return default;
        var absolute = DocumentPaths.ResolveWindows(path, directory);
        if (!LocalFile.ValidPath(absolute)) return default;
        if (!Handoff.Document(absolute))
            return heading == null ? new(LinkKind.Attachment, absolute) : default;
        if (!Handoff.Pdf(absolute) || heading == null)
            return new(LinkKind.Document, absolute, heading);
        if (!heading.StartsWith("page=", StringComparison.Ordinal)) return default;
        var digits = heading.AsSpan(5);
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9') ||
            !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var page) || page < 1)
            return new(LinkKind.InvalidPage);
        return new(LinkKind.Document, absolute, Page: page);
    }

    private static bool Unsafe(string text) => text.Any(c => c == '\\' || char.IsControl(c) ||
        c is '\u061c' or '\u200e' or '\u200f' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    internal static bool Decode(string raw, out string decoded)
    {
        decoded = raw;
        if (!raw.Contains('%')) return !Unsafe(raw);
        var text = new StringBuilder(raw.Length);
        byte[] bytes = new byte[raw.Length / 3];
        for (int i = 0; i < raw.Length;)
        {
            if (raw[i] != '%')
            {
                text.Append(raw[i++]);
                continue;
            }
            int n = 0;
            while (i < raw.Length && raw[i] == '%')
            {
                if (i + 2 >= raw.Length || !byte.TryParse(raw.AsSpan(i + 1, 2),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b)) return false;
                bytes[n++] = b;
                i += 3;
            }
            try { text.Append(Strict.GetString(bytes, 0, n)); }
            catch (DecoderFallbackException) { return false; }
        }
        decoded = text.ToString();
        return !Unsafe(decoded);
    }

    private static DocumentLink Web(string raw)
    {
        var authority = raw[(raw.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/', '?', '#')[0];
        if (authority.Length == 0 || authority.Contains('%') || authority.Contains('@') ||
            authority.Any(char.IsWhiteSpace) || !Uri.TryCreate(raw, UriKind.Absolute, out var url) ||
            url.Scheme is not ("http" or "https") || url.UserInfo.Length > 0 ||
            url.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return default;
        try
        {
            var address = new UriBuilder(url) { Host = url.IdnHost, Port = url.IsDefaultPort ? -1 : url.Port };
            return new(LinkKind.Web, address.Uri.AbsoluteUri);
        }
        catch (UriFormatException) { return default; }
    }
}