using static System.Buffers.Binary.BinaryPrimitives;

namespace Glancy.Files;

internal enum RasterFormat { Png, Jpeg, Gif, Webp }

internal sealed record RasterInfo(RasterFormat Format, int Width, int Height, int Left, int Top,
    int FrameWidth, int FrameHeight, int Start = 0, int End = 0, int Orientation = 1)
{
    internal const int MaxBytes = 20 * 1024 * 1024, DecodeEdge = 1800;

    internal static bool Fits(int width, int height) => width is >= 1 and <= 32768 &&
        height is >= 1 and <= 32768 && (long)width * height <= 48_000_000 &&
        Math.Max(width, height) <= 100 * Math.Min(width, height);

    internal (int Width, int Height) Scaled(int pixels)
    {
        var edge = Math.Max(Width, Height);
        var target = Math.Clamp(pixels, 1, Math.Min(edge, DecodeEdge));
        return (Math.Max(1, (Width * target + edge / 2) / edge),
            Math.Max(1, (Height * target + edge / 2) / edge));
    }

    internal (int Width, int Height) DisplaySize => Orientation >= 5 ? (Height, Width) : (Width, Height);

    internal (int X, int Y, int W, int H) FrameBox(int width, int height)
    {
        int x = Left * width / Width, y = Top * height / Height;
        // Use the same rounding at both boundaries, including a flush far edge.
        return (x, y, Math.Max(1, (Left + FrameWidth) * width / Width - x),
            Math.Max(1, (Top + FrameHeight) * height / Height - y));
    }

    private static RasterInfo? Full(RasterFormat kind, int w, int h) =>
        Fits(w, h) ? new(kind, w, h, 0, 0, w, h) : null;

    internal static RasterInfo? Read(ReadOnlySpan<byte> data, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (data.Length is < 14 or > MaxBytes) return null;
        if (data.Length >= 57 && data[0] == 0x89 &&
            LocalImage.PngHeader(data[..33], out int w, out int h) && Fits(w, h) &&
            LocalImage.HasCompleteChunks(data, token))
            return Full(RasterFormat.Png, w, h);
        if (data[0] == 0xff && data[1] == 0xd8) return Jpeg(data, token);
        if (data.StartsWith("GIF89a"u8) || data.StartsWith("GIF87a"u8)) return Gif(data, token);
        if (data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8) &&
            ReadUInt32LittleEndian(data[4..]) == data.Length - 8)
            return Webp(data, token);
        return null;
    }

    private static RasterInfo? Jpeg(ReadOnlySpan<byte> data, CancellationToken token)
    {
        int at = 2, orientation = 1;
        RasterInfo? image = null;
        bool scanned = false;
        while (at < data.Length - 1)
        {
            token.ThrowIfCancellationRequested();
            if (scanned)
            {
                int delta = data[at..].IndexOf((byte)0xff);
                if (delta < 0) return null;
                at += delta;
            }
            if (data[at++] != 0xff) return null;
            while (at < data.Length && data[at] == 0xff) ++at;
            if (at >= data.Length) return null;
            byte type = data[at++];
            if (type == 0xd9)
                return scanned && at == data.Length && image != null ? image with { Orientation = orientation } : null;
            if (type is 0 or >= 0xd0 and <= 0xd7)
            {
                if (!scanned) return null;
                continue;
            }
            if (type == 0xd8 || at > data.Length - 2) return null;
            var length = ReadUInt16BigEndian(data[at..]);
            if (length < 2 || at + length > data.Length) return null;
            if (type == 0xe1 && !scanned && length >= 16 && data.Slice(at + 2, 6).SequenceEqual("Exif\0\0"u8))
                orientation = PhotoOrientation.Read(data.Slice(at + 8, length - 8));
            if (type is 0xc0 or 0xc1 or 0xc2)
            {
                if (length < 11 || image != null || data[at + 2] != 8) return null;
                int h = ReadUInt16BigEndian(data[(at + 3)..]), w = ReadUInt16BigEndian(data[(at + 5)..]);
                image = Full(RasterFormat.Jpeg, w, h);
                if (image == null) return null;
            }
            else if (type == 0xda)
            {
                if (image == null || length < 6) return null;
                scanned = true;
            }
            else if (type is >= 0xc0 and <= 0xcf and not (0xc4 or 0xcc) or 0xdc)
                return null;
            at += length;
        }
        return null;
    }

    private static int Palette(int flags) => (flags & 128) == 0 ? 0 : 6 << (flags & 7);

    private static RasterInfo? Gif(ReadOnlySpan<byte> data, CancellationToken token)
    {
        int w = ReadUInt16LittleEndian(data[6..]), h = ReadUInt16LittleEndian(data[8..]);
        if (!Fits(w, h) || data[^1] != 0x3b) return null;
        int at = 13 + Palette(data[10]);
        while (at < data.Length - 1)
        {
            token.ThrowIfCancellationRequested();
            int descriptor = at;
            byte type = data[at++];
            int x = 0, y = 0, fw = 0, fh = 0;
            if (type == 0x21)
                at++;
            else if (type == 0x2c && at <= data.Length - 10)
            {
                x = ReadUInt16LittleEndian(data[at..]);
                y = ReadUInt16LittleEndian(data[(at + 2)..]);
                fw = ReadUInt16LittleEndian(data[(at + 4)..]);
                fh = ReadUInt16LittleEndian(data[(at + 6)..]);
                if (!Fits(fw, fh) || fw + x > w || fh + y > h) return null;
                at += 9 + Palette(data[at + 8]);
                if (at >= data.Length - 1 || data[at++] is < 2 or > 8 || data[at] == 0) return null;
            }
            else return null;
            while (at < data.Length && data[at] != 0) at += data[at] + 1;
            if (++at >= data.Length) return null;
            if (type == 0x2c) return new(RasterFormat.Gif, w, h, x, y, fw, fh, descriptor, at);
        }
        return null;
    }

    private static int UInt24(ReadOnlySpan<byte> bytes) => ReadUInt16LittleEndian(bytes) | bytes[2] << 16;

    private static RasterInfo? Webp(ReadOnlySpan<byte> data, CancellationToken token)
    {
        int at = 12, w = 0, h = 0, x = 0, y = 0, fw = 0, fh = 0, start = 0, end = data.Length;
        bool animation = false;
        while (at <= end - 8)
        {
            token.ThrowIfCancellationRequested();
            var type = data.Slice(at, 4);
            int length = ReadInt32LittleEndian(data[(at + 4)..]);
            at += 8;
            if (length < 0 || length > end - at) return null;
            var block = data.Slice(at, length);
            if (type.SequenceEqual("VP8X"u8))
            {
                if (at != 20 || length != 10 || (block[0] & 0xc1) != 0) return null;
                animation = (block[0] & 2) != 0;
                w = UInt24(block[4..]) + 1;
                h = UInt24(block[7..]) + 1;
                if (!Fits(w, h)) return null;
            }
            else if (type.SequenceEqual("ANMF"u8))
            {
                if (!animation || start != 0 || length < 24) return null;
                x = UInt24(block) * 2;
                y = UInt24(block[3..]) * 2;
                fw = UInt24(block[6..]) + 1;
                fh = UInt24(block[9..]) + 1;
                if (!Fits(fw, fh) || fw + x > w || fh + y > h) return null;
                end = at + length;
                at = start = at + 16;
                continue;
            }
            else if (type.SequenceEqual("VP8L"u8) || type.SequenceEqual("VP8 "u8))
            {
                int width, height;
                if (type[3] == 'L')
                {
                    if (length < 5 || block[0] != 0x2f) return null;
                    uint bits = ReadUInt32LittleEndian(block[1..]);
                    width = 1 + (int)(bits & 0x3fff);
                    height = 1 + (int)((bits >> 14) & 0x3fff);
                }
                else
                {
                    if (length < 10 || block[3] != 0x9d || block[4] != 1 || block[5] != 0x2a) return null;
                    width = ReadUInt16LittleEndian(block[6..]) & 0x3fff;
                    height = ReadUInt16LittleEndian(block[8..]) & 0x3fff;
                }
                if (animation)
                    return fw == width && fh == height && start > 0 && at + length + (length & 1) == end
                        ? new(RasterFormat.Webp, w, h, x, y, fw, fh, start, end) : null;
                return w == 0 || w == width && h == height ? Full(RasterFormat.Webp, width, height) : null;
            }
            at += length + (length & 1);
        }
        return null;
    }

    // Isolate the first frame before invoking a codec. Its offset within the
    // original canvas is applied after decoding at the selected display scale.
    internal byte[] FirstFrame(byte[] data)
    {
        if (Start == 0) return data;
        if (Format == RasterFormat.Gif)
        {
            var first = data[..(End + 1)];
            first[End] = 0x3b;
            WriteUInt16LittleEndian(first.AsSpan(6), (ushort)FrameWidth);
            WriteUInt16LittleEndian(first.AsSpan(8), (ushort)FrameHeight);
            first.AsSpan(Start + 1, 4).Clear();
            return first;
        }
        var image = new byte[End - Start + 30];
        "RIFF"u8.CopyTo(image);
        WriteInt32LittleEndian(image.AsSpan(4), image.Length - 8);
        "WEBPVP8X"u8.CopyTo(image.AsSpan(8));
        image[16] = 10;
        image[20] = 16;
        WriteUInt16LittleEndian(image.AsSpan(24), (ushort)(FrameWidth - 1));
        WriteUInt16LittleEndian(image.AsSpan(27), (ushort)(FrameHeight - 1));
        data.AsSpan(Start, End - Start).CopyTo(image.AsSpan(30));
        return image;
    }
}