using System.Buffers.Binary;
using System.IO;

namespace Glancy.Files;

internal enum LocalImageStatus
{
    Ready,
    Missing,
    Rejected,
    Failed,
}

internal readonly record struct PngData(byte[] Bytes, int Width, int Height);

internal sealed class PngBudget
{
    private int _bytes = 32 * 1024 * 1024;
    private int _pixels = 16 * 1024 * 1024;

    public bool TryReserve(int bytes, int pixels)
    {
        if (bytes <= 0 || pixels <= 0 || bytes > _bytes || pixels > _pixels)
        {
            return false;
        }

        _bytes -= bytes;
        _pixels -= pixels;
        return true;
    }
}

internal static class LocalImage
{
    public const int MaxBytes = 8 * 1024 * 1024;
    public const int MaxEdge = 8192;
    public const int MaxPixels = 8 * 1024 * 1024;
    public const int MaxDecodeEdge = 2048;

    public static LocalImageStatus TryReadPng(string documentPath, string? relativeUrl,
        CancellationToken token, out PngData data, out string fullPath, PngBudget? budget = null)
    {
        token.ThrowIfCancellationRequested();
        data = default;
        fullPath = string.Empty;
        if (!OperatingSystem.IsWindows() || !IsSimplePngName(relativeUrl)
            || !Path.IsPathFullyQualified(documentPath))
        {
            return LocalImageStatus.Rejected;
        }

        try
        {
            using var source = LocalFile.Open(documentPath, out _);
            if (source == null)
                return LocalImageStatus.Rejected;
            fullPath = Path.Combine(Path.GetDirectoryName(documentPath)!, relativeUrl!);
            using var image = LocalFile.Open(fullPath, out var status, share: FileShare.Read);
            if (image == null)
                return status == DocumentReadStatus.Missing ? LocalImageStatus.Missing : LocalImageStatus.Rejected;

            using var stream = new FileStream(image, FileAccess.Read, bufferSize: 1);
            return ReadPng(stream, token, out data, budget);
        }
        catch (IOException)
        {
            return LocalImageStatus.Failed;
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return LocalImageStatus.Rejected;
        }
    }

    internal static bool IsSimplePngName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || name.Contains("..", StringComparison.Ordinal)
            || name.Any(c => c < 32 || "<>:\"/\\|?*#".Contains(c)))
        {
            return false;
        }

        return LocalFile.ValidComponent(name);
    }

    internal static bool IsLocalVolume(string target) => LocalFile.IsLocalVolume(target);
    internal static bool IsRegularFile(FileAttributes attributes) => LocalFile.IsRegularFile(attributes);

    internal static LocalImageStatus ReadPng(Stream stream, CancellationToken token, out PngData data,
        PngBudget? budget = null)
    {
        data = default;
        token.ThrowIfCancellationRequested();
        var length = stream.Length;
        if (length is < 57 or > MaxBytes)
        {
            return LocalImageStatus.Rejected;
        }

        Span<byte> header = stackalloc byte[33];
        stream.ReadExactly(header);
        if (!PngHeader(header, out var width, out var height) ||
            width is < 1 or > MaxEdge || height is < 1 or > MaxEdge || (long)width * height > MaxPixels ||
            (budget is not null && !budget.TryReserve((int)length, width * height)))
            return LocalImageStatus.Rejected;

        var bytes = new byte[(int)length];
        header.CopyTo(bytes);
        var offset = header.Length;
        while (offset < bytes.Length)
        {
            token.ThrowIfCancellationRequested();
            var count = Math.Min(64 * 1024, bytes.Length - offset);
            stream.ReadExactly(bytes, offset, count);
            offset += count;
        }

        if (stream.Length != length || !HasCompleteChunks(bytes, token))
        {
            return LocalImageStatus.Rejected;
        }

        data = new PngData(bytes, width, height);
        return LocalImageStatus.Ready;
    }

    internal static bool PngHeader(ReadOnlySpan<byte> header, out int width, out int height)
    {
        width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        var validDepth = header[25] switch
        {
            0 => header[24] is 1 or 2 or 4 or 8 or 16,
            2 or 4 or 6 => header[24] is 8 or 16,
            3 => header[24] is 1 or 2 or 4 or 8,
            _ => false,
        };
        return validDepth && header[0] == 0x89 && header[1..16].SequenceEqual("PNG\r\n\x1a\n\0\0\0\rIHDR"u8)
            && header[26] == 0 && header[27] == 0 && header[28] <= 1;
    }

    // Check the PNG framing and CRCs without expanding any compressed payload.
    // A tolerant codec must not turn a damaged file into an apparent success.
    internal static bool HasCompleteChunks(ReadOnlySpan<byte> bytes, CancellationToken token)
    {
        var hasData = false;
        var offset = 8;
        while (offset <= bytes.Length - 12)
        {
            token.ThrowIfCancellationRequested();
            var size = BinaryPrimitives.ReadInt32BigEndian(bytes[offset..]);
            if (size < 0 || size > bytes.Length - offset - 12)
            {
                return false;
            }

            var chunk = bytes.Slice(offset + 4, size + 4);
            var type = chunk[..4];
            if (offset != 8 && type.SequenceEqual("IHDR"u8))
            {
                return false;
            }

            var crc = uint.MaxValue;
            foreach (var value in chunk)
            {
                crc = (crc >> 8) ^ CrcTable[(byte)(crc ^ value)];
            }
            offset += size + 12;
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(bytes[(offset - 4)..]))
            {
                return false;
            }

            hasData |= size > 0 && type.SequenceEqual("IDAT"u8);
            if (type.SequenceEqual("IEND"u8))
            {
                return hasData && size == 0 && offset == bytes.Length;
            }
        }
        return false;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(index =>
    {
        var crc = (uint)index;
        for (var bit = 0; bit < 8; bit++)
        {
            crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        return crc;
    }).ToArray();
}
