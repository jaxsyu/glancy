using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Glancy.Files;

internal static class ImageFile
{
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint control, nint input, int size,
        [Out] byte[] buffer, int capacity, out int length, nint overlapped);

    internal static DocumentBytes Read(string path, CancellationToken token, bool allowLinks = true)
    {
        try
        {
            SafeFileHandle? Checked(out DocumentReadStatus result) => allowLinks ?
                Open(path, token, out result) :
                LocalFile.Open(path, out result, share: FileShare.Read | FileShare.Delete);
            using var file = Checked(out var status);
            if (file == null) return new(status, [], false);
            var revision = LocalFile.Revision(file);
            if (revision.Size is <= 0 or > RasterInfo.MaxBytes)
                return new(DocumentReadStatus.Failed, [], false);
            using var stream = new FileStream(file, FileAccess.Read, bufferSize: 1);
            var data = Utf8DocumentReader.ReadSnapshot(stream, token);
            if (revision != LocalFile.Revision(file))
                return new(DocumentReadStatus.Changed, [], false);
            using var current = Checked(out _);
            return current == null || LocalFile.Revision(current) != revision
                ? new(DocumentReadStatus.Changed, [], false) : data with { Revision = revision };
        }
        catch (UnauthorizedAccessException) { return new(DocumentReadStatus.AccessDenied, [], false); }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException)
        {
            return new(DocumentReadStatus.Failed, [], false);
        }
    }

    private static SafeFileHandle? Open(string path, CancellationToken token, out DocumentReadStatus status)
    {
        status = DocumentReadStatus.NotLocal;
        var origin = path;
        for (int attempt = 0; attempt <= 8; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var file = LocalFile.Open(path, out status, share: FileShare.Read | FileShare.Delete);
            if (file != null || status != DocumentReadStatus.NotLocal || attempt == 8) return file;
            if (ResolveOne(path, token) is not { } next ||
                DocumentPaths.Comparer.Equals(next, origin) || DocumentPaths.Comparer.Equals(next, path)) break;
            path = next;
        }
        status = DocumentReadStatus.NotLocal;
        return null;
    }

    // Never let the kernel expand an unchecked link. Each prefix and each new
    // destination is independently restricted to an ordinary local volume.
    private static string? ResolveOne(string path, CancellationToken token)
    {
        if (!LocalFile.ValidPath(path)) return null;
        int limit = 3;
        for (int n = 0; n < 128; n++)
        {
            token.ThrowIfCancellationRequested();
            int end = path.IndexOf('\\', limit);
            if (end < 0) end = path.Length;
            using var part = LocalFile.Inspect(path[..end]);
            if (part == null) return null;
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint))
            {
                var bytes = new byte[16 * 1024];
                const uint getReparsePoint = 0x900A8;
                if (!DeviceIoControl(part, getReparsePoint, 0, 0, bytes, bytes.Length, out int size, 0))
                    return null;
                return Substitute(path, end, bytes.AsSpan(0, size));
            }
            if (end == path.Length) break;
            limit = end + 1;
        }
        return null;
    }

    internal static string? Substitute(string path, int limit, ReadOnlySpan<byte> bytes)
    {
        const uint symbolicLink = 0xA000000C;
        if (bytes.Length < 20 || ReadUInt32LittleEndian(bytes) != symbolicLink ||
            ReadUInt16LittleEndian(bytes[4..]) != bytes.Length - 8) return null;
        int start = 20 + ReadUInt16LittleEndian(bytes[8..]);
        int count = ReadUInt16LittleEndian(bytes[10..]);
        uint mode = ReadUInt32LittleEndian(bytes[16..]);
        if (mode > 1 || (start & 1) != 0 || (count & 1) != 0 || count == 0 ||
            start + count > bytes.Length || limit < 4 || limit > path.Length) return null;
        string name;
        try { name = new UnicodeEncoding(false, false, true).GetString(bytes.Slice(start, count)); }
        catch (DecoderFallbackException) { return null; }
        if (name.Contains('/')) return null;
        if (mode == 1)
        {
            if (name.StartsWith('\\') || name.Contains(':')) return null;
        }
        else
        {
            if (!name.StartsWith(@"\??\", StringComparison.Ordinal) || !LocalFile.ValidPath(name[4..]))
                return null;
            name = name[4..];
        }
        var folder = path[..Math.Max(3, path.LastIndexOf('\\', limit - 1))];
        var result = DocumentPaths.ResolveWindows(name + path[limit..], folder);
        return LocalFile.ValidPath(result) ? result : null;
    }
}