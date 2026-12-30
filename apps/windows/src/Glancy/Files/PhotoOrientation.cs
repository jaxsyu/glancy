using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Glancy.Files;

internal static class PhotoOrientation
{
    // Read only one inline SHORT from IFD0. Never traverse thumbnails, linked
    // directories, embedded profiles, strings or pointers to external data.
    internal static int Read(ReadOnlySpan<byte> tiff)
    {
        bool little = tiff.StartsWith("II"u8);
        if (tiff.Length < 8 || !little && !tiff.StartsWith("MM"u8)) return 1;
        int Short(ReadOnlySpan<byte> p) => little ? ReadUInt16LittleEndian(p) : ReadUInt16BigEndian(p);
        int Long(ReadOnlySpan<byte> p) => little ? ReadInt32LittleEndian(p) : ReadInt32BigEndian(p);
        if (Short(tiff[2..]) != 42) return 1;
        int directory = Long(tiff[4..]);
        if (directory < 8 || directory > tiff.Length - 2) return 1;
        var count = Short(tiff[directory..]);
        var entries = tiff[(directory + 2)..];
        if (count > entries.Length / 12) return 1;
        for (int i = 0; i < count; i++)
        {
            var entry = entries.Slice(i * 12, 12);
            if (Short(entry) != 274 || Short(entry[2..]) != 3 || Long(entry[4..]) != 1) continue;
            int value = Short(entry[8..]);
            return value is >= 1 and <= 8 ? value : 1;
        }
        return 1;
    }

    internal static byte[] Apply(byte[] frame, int width, int height, int orientation, CancellationToken token)
    {
        if (orientation is < 2 or > 8) return frame;
        var output = new byte[frame.Length];
        var src = MemoryMarshal.Cast<byte, int>(frame);
        var dest = MemoryMarshal.Cast<byte, int>(output.AsSpan());
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                int u = orientation is 2 or 3 or 7 or 8 ? width - 1 - x : x;
                int v = orientation is 3 or 4 or 6 or 7 ? height - 1 - y : y;
                dest[orientation >= 5 ? u * height + v : v * width + u] = src[y * width + x];
            }
        }
        return output;
    }
}
