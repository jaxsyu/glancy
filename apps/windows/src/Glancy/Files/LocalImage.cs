using System.IO;

namespace Glancy.Files;

internal enum LocalImageStatus
{
    Ready,
    Missing,
    Rejected,
    Failed,
}

internal readonly record struct LocalImagePath(string FullPath, string FileName);

internal static class LocalImage
{
    public const long MaxBytes = 8 * 1024 * 1024;
    public const int MaxDecodeWidth = 2048;

    public static LocalImageStatus TryResolve(string documentPath, string? relativeUrl, out LocalImagePath resolved)
    {
        resolved = default;
        if (string.IsNullOrWhiteSpace(documentPath) || string.IsNullOrWhiteSpace(relativeUrl))
        {
            return LocalImageStatus.Rejected;
        }

        var url = relativeUrl.Trim();
        if (url.Contains("://", StringComparison.Ordinal)
            || url.StartsWith("//", StringComparison.Ordinal)
            || url.Contains('?')
            || url.Contains('#')
            || url.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return LocalImageStatus.Rejected;
        }

        var slashNormalized = url.Replace('/', '\\');
        if (slashNormalized.StartsWith('\\')
            || slashNormalized.Contains(":\\", StringComparison.Ordinal)
            || Path.IsPathRooted(url)
            || MarkdownPath.IsNetworkSharePath(url)
            || slashNormalized.Contains("..", StringComparison.Ordinal))
        {
            return LocalImageStatus.Rejected;
        }

        if (slashNormalized.Contains('\\'))
        {
            return LocalImageStatus.Rejected;
        }

        var extension = Path.GetExtension(slashNormalized);
        if (!extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            return LocalImageStatus.Rejected;
        }

        var fileName = Path.GetFileName(slashNormalized);
        if (string.IsNullOrEmpty(fileName)
            || !fileName.Equals(slashNormalized, StringComparison.OrdinalIgnoreCase)
            || IsReservedDeviceName(fileName))
        {
            return LocalImageStatus.Rejected;
        }

        string documentFull;
        string documentDir;
        try
        {
            documentFull = Path.GetFullPath(documentPath);
            documentDir = Path.GetDirectoryName(documentFull) ?? string.Empty;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return LocalImageStatus.Rejected;
        }

        if (string.IsNullOrEmpty(documentDir))
        {
            return LocalImageStatus.Rejected;
        }

        string imageFull;
        try
        {
            imageFull = Path.GetFullPath(Path.Combine(documentDir, fileName));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return LocalImageStatus.Rejected;
        }

        var prefix = documentDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                     + Path.DirectorySeparatorChar;
        if (!imageFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetDirectoryName(imageFull), documentDir, StringComparison.OrdinalIgnoreCase))
        {
            return LocalImageStatus.Rejected;
        }

        try
        {
            var attributes = File.GetAttributes(imageFull);
            if ((attributes & FileAttributes.Directory) != 0
                || (attributes & FileAttributes.ReparsePoint) != 0)
            {
                return LocalImageStatus.Rejected;
            }
        }
        catch (FileNotFoundException)
        {
            return LocalImageStatus.Missing;
        }
        catch (DirectoryNotFoundException)
        {
            return LocalImageStatus.Missing;
        }
        catch (UnauthorizedAccessException)
        {
            return LocalImageStatus.Rejected;
        }
        catch (IOException)
        {
            return LocalImageStatus.Failed;
        }

        resolved = new LocalImagePath(imageFull, fileName);
        return LocalImageStatus.Ready;
    }

    public static LocalImageStatus TryReadPng(LocalImagePath path, out byte[] bytes)
    {
        bytes = [];
        try
        {
            var info = new FileInfo(path.FullPath);
            if (!info.Exists)
            {
                return LocalImageStatus.Missing;
            }

            if (info.Length <= 0 || info.Length > MaxBytes)
            {
                return LocalImageStatus.Rejected;
            }

            bytes = File.ReadAllBytes(path.FullPath);
            if (bytes.Length < 8
                || bytes[0] != 0x89
                || bytes[1] != 0x50
                || bytes[2] != 0x4E
                || bytes[3] != 0x47)
            {
                bytes = [];
                return LocalImageStatus.Rejected;
            }

            return LocalImageStatus.Ready;
        }
        catch (UnauthorizedAccessException)
        {
            bytes = [];
            return LocalImageStatus.Rejected;
        }
        catch (IOException)
        {
            bytes = [];
            return LocalImageStatus.Failed;
        }
    }

    private static bool IsReservedDeviceName(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4
                && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                    || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                && char.IsDigit(stem[3]));
    }
}
