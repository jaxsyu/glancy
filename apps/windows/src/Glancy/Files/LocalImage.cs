using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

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
            // RequestOpen has already resolved the source before starting the load.
            var document = documentPath;
            if (document.Length < 4 || !char.IsAsciiLetter(document[0]) || document[1] != ':'
                || document[2] != '\\' || document.IndexOf(':', 2) >= 0 || document.Contains('/')
                || document[3..].Split('\\').Any(part => part is "" or "." or ".."))
            {
                return LocalImageStatus.Rejected;
            }

            // Check the DOS mapping before touching the volume. A drive letter alone
            // may be a network mapping, a SUBST alias or another device.
            var target = new char[512];
            if (QueryDosDeviceW(document[..2], target, target.Length) == 0)
            {
                return LocalImageStatus.Rejected;
            }
            var volume = new string(target, 0, Array.IndexOf(target, '\0'));
            if (!IsLocalVolume(volume))
            {
                return LocalImageStatus.Rejected;
            }

            fullPath = Path.Combine(Path.GetDirectoryName(document)!, relativeUrl!);
            using var source = OpenLocal(volume + document[2..], FileShare.ReadWrite | FileShare.Delete, out _);
            if (source is null)
            {
                return LocalImageStatus.Rejected;
            }

            using var image = OpenLocal(volume + fullPath[2..], FileShare.Read, out var status);
            if (image is null)
            {
                return status;
            }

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

        var stem = name[..name.IndexOf('.')].TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
            && !(stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "0123456789¹²³".Contains(stem[3]));
    }

    internal static bool IsLocalVolume(string target)
    {
        const string prefix = @"\Device\HarddiskVolume";
        return target.Length > prefix.Length && target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && target.Skip(prefix.Length).All(char.IsAsciiDigit);
    }

    internal static bool IsRegularFile(FileAttributes attributes)
    {
        const FileAttributes recall = (FileAttributes)(0x40000 | 0x400000);
        return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device
            | FileAttributes.Offline | recall)) == 0;
    }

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
        var width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        var validDepth = header[25] switch
        {
            0 => header[24] is 1 or 2 or 4 or 8 or 16,
            2 or 4 or 6 => header[24] is 8 or 16,
            3 => header[24] is 1 or 2 or 4 or 8,
            _ => false,
        };
        if (!validDepth || header[0] != 0x89 || !header[1..16].SequenceEqual("PNG\r\n\x1a\n\0\0\0\rIHDR"u8)
            || width is < 1 or > MaxEdge || height is < 1 or > MaxEdge
            || (long)width * height > MaxPixels || header[26] != 0 || header[27] != 0 || header[28] > 1
            || (budget is not null && !budget.TryReserve((int)length, width * height)))
        {
            return LocalImageStatus.Rejected;
        }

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

    // Check the PNG framing and CRCs without expanding any compressed payload.
    // A tolerant codec must not turn a damaged file into an apparent success.
    private static bool HasCompleteChunks(ReadOnlySpan<byte> bytes, CancellationToken token)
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

    // Resolve the whole path in one kernel open. Do not follow reparse points
    // in any parent or reopen a checked path by name before consuming its bytes.
    private static SafeFileHandle? OpenLocal(string path, FileShare share, out LocalImageStatus status)
    {
        status = LocalImageStatus.Rejected;
        if (path.Length > 32766)
        {
            return null;
        }

        const uint caseInsensitive = 0x40, dontReparse = 0x1000;
        const uint readData = 1, readAttributes = 0x80, synchronize = 0x100000;
        const uint synchronous = 0x20, nonDirectory = 0x40, openReparsePoint = 0x200000, noRecall = 0x400000;
        var text = GCHandle.Alloc(path, GCHandleType.Pinned);
        GCHandle name = default;
        SafeFileHandle? handle = null;
        try
        {
            name = GCHandle.Alloc(new UnicodeString
            {
                Length = (ushort)(path.Length * 2),
                MaximumLength = (ushort)((path.Length + 1) * 2),
                Buffer = text.AddrOfPinnedObject(),
            }, GCHandleType.Pinned);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                ObjectName = name.AddrOfPinnedObject(),
                Attributes = caseInsensitive | dontReparse,
            };
            var result = NtOpenFile(out handle, readData | readAttributes | synchronize,
                ref attributes, out _, share, synchronous | nonDirectory | openReparsePoint | noRecall);
            if (result != 0 || handle.IsInvalid)
            {
                if (result is 0xC0000034 or 0xC000003A)
                {
                    status = LocalImageStatus.Missing;
                }
                return null;
            }
            if (!IsRegularFile(File.GetAttributes(handle)))
            {
                return null;
            }
            status = LocalImageStatus.Ready;
            return handle;
        }
        finally
        {
            if (status != LocalImageStatus.Ready) handle?.Dispose();
            if (name.IsAllocated) name.Free();
            text.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length, MaximumLength;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public nint RootDirectory, ObjectName;
        public uint Attributes;
        public nint SecurityDescriptor, SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public nint Status, Information;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint QueryDosDeviceW(string drive, [Out] char[] target, int capacity);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern uint NtOpenFile(out SafeFileHandle handle, uint access,
        ref ObjectAttributes attributes, out IoStatusBlock io, FileShare share, uint options);
}
