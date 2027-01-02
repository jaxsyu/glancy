using System.Text;

namespace Glancy.Files;

internal enum ImageOrigin { Invalid, Local, Remote }

// Images have a wider local scope than activated links. This step is syntax
// only, including for URLs. The downloader separately verifies each endpoint.
internal readonly record struct ImageAddress(ImageOrigin Origin, string Value)
{
    internal static ImageAddress Parse(string document, string? source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > 8192 ||
            Encoding.UTF8.GetByteCount(source) > 8192 || source.Any(char.IsControl)) return default;
        bool file = source.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
        if (file)
        {
            var tail = source[7..];
            int slash = tail.IndexOf('/');
            if (slash < 0 || slash > 0 && !tail[..slash].Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || tail.Contains('?') || tail.Contains('#')) return default;
            source = tail[(slash + 1)..];
        }
        else
        {
            int prefix = source.StartsWith("//", StringComparison.Ordinal) ? 0 :
                source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 5 :
                source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 6 : -1;
            if (prefix >= 0)
            {
                string value = "https:" + source[prefix..];
                // Keep the signed path and query intact. A UNC or device name
                // with backslashes is never upgraded to a URL.
                if (DocumentLink.Parse("", value).Kind != LinkKind.Web) return default;
                return new(ImageOrigin.Remote, value);
            }
        }
        if (source.Contains('\\'))
        {
            if (file || source.StartsWith('\\')) return default;
            source = source.Replace('\\', '/');
        }
        if (!DocumentLink.Decode(source, out var path) || path.Length == 0 ||
            path.StartsWith('/') || path.EndsWith('/') || path.Contains("//", StringComparison.Ordinal) ||
            path.EndsWith("/.", StringComparison.Ordinal) || path.EndsWith("/..", StringComparison.Ordinal) ||
            path is "." or ".." || Drive(source) != Drive(path) || file && !Drive(path) ||
            !LocalFile.ValidPath(document)) return default;
        var parent = document[..Math.Max(3, document.LastIndexOf('\\'))];
        if (!Drive(path) && path.Contains(':')) return default;
        var absolute = DocumentPaths.ResolveWindows(path, parent);
        return LocalFile.ValidPath(absolute) ? new(ImageOrigin.Local, absolute) : default;
    }

    internal static bool WithinPreviewFolder(string? document, string? source, ImageAddress address)
    {
        if (document == null || source == null || address.Origin != ImageOrigin.Local ||
            !LocalFile.ValidPath(document) || Drive(source) || source.Contains(':')) return false;
        var folder = document[..(document.LastIndexOf('\\') + 1)];
        return address.Value.StartsWith(folder, StringComparison.Ordinal);
    }

    private static bool Drive(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) &&
        path[1] == ':' && path[2] is '/' or '\\';
}