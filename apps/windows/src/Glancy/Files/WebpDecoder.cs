using System.Runtime.InteropServices;

namespace Glancy.Files;

// Verified against the public x64 libwebp 1.6.0 decode.h. Keep the decoder
// single-threaded, render directly into the bounded premultiplied output.
internal static class WebpDecoder
{
    private const int Abi = 0x0210;
    private const int PremultipliedBgra = 8;

    [StructLayout(LayoutKind.Explicit, Size = 240)]
    private struct Config
    {
        [FieldOffset(40)] internal int Mode;
        [FieldOffset(44)] internal int Width;
        [FieldOffset(48)] internal int Height;
        [FieldOffset(52)] internal int External;
        [FieldOffset(56)] internal nint Pixels;
        [FieldOffset(64)] internal int Stride;
        [FieldOffset(72)] internal nuint Size;
        [FieldOffset(188)] internal int Scale;
        [FieldOffset(192)] internal int ScaledWidth;
        [FieldOffset(196)] internal int ScaledHeight;
    }

    [DllImport("webp")] private static extern int WebPGetDecoderVersion();
    [DllImport("webp")] private static extern int WebPInitDecoderConfigInternal(out Config config, int abi);
    [DllImport("webp")] private static extern int WebPGetInfo(byte[] data, nuint length, out int width, out int height);
    [DllImport("webp")] private static extern int WebPDecode(byte[] data, nuint length, ref Config config);

    internal static byte[]? Decode(byte[] data, int originalWidth, int originalHeight, int width, int height)
    {
        if (IntPtr.Size != 8 || data.Length > RasterInfo.MaxBytes ||
            !RasterInfo.Fits(originalWidth, originalHeight) || width is < 1 or > RasterInfo.DecodeEdge ||
            height is < 1 or > RasterInfo.DecodeEdge || width > originalWidth || height > originalHeight)
            return null;
        try
        {
            if (WebPGetDecoderVersion() != 0x010600 || WebPInitDecoderConfigInternal(out var config, Abi) == 0 ||
                WebPGetInfo(data, (nuint)data.Length, out int w, out int h) == 0 ||
                w != originalWidth || h != originalHeight) return null;
            var pixels = new byte[4 * width * height];
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                config.Mode = PremultipliedBgra;
                config.External = 1;
                config.Pixels = pin.AddrOfPinnedObject();
                config.Stride = 4 * width;
                config.Size = (nuint)pixels.Length;
                config.Scale = width == w && height == h ? 0 : 1;
                config.ScaledWidth = width;
                config.ScaledHeight = height;
                return WebPDecode(data, (nuint)data.Length, ref config) == 0 && config.Width == width &&
                    config.Height == height ? pixels : null;
            }
            finally { pin.Free(); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }
}