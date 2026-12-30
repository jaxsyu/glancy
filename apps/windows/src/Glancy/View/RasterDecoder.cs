using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Files;

namespace Glancy.View;

internal static class RasterDecoder
{
    // Keep at most two native codec calls active, including across windows.
    private static readonly SemaphoreSlim Slots = new(2);

    internal static async Task<BitmapSource?> Decode(byte[] bytes, RasterInfo info, int pixels,
        CancellationToken token)
    {
        await Slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => DecodeCore(bytes, info, pixels, token), token).ConfigureAwait(false);
        }
        finally { Slots.Release(); }
    }

    private static BitmapSource? DecodeCore(byte[] bytes, RasterInfo info, int pixels, CancellationToken token)
    {
        try
        {
            var (width, height) = info.Scaled(pixels);
            int x = info.Left * width / info.Width, y = info.Top * height / info.Height;
            int fw = Math.Max(1, info.FrameWidth * width / info.Width);
            int fh = Math.Max(1, info.FrameHeight * height / info.Height);
            var first = info.FirstFrame(bytes);
            token.ThrowIfCancellationRequested();
            byte[]? frame;
            if (info.Format == RasterFormat.Webp)
            {
                frame = WebpDecoder.Decode(first, info.FrameWidth, info.FrameHeight, fw, fh);
                if (frame == null) return null;
            }
            else
            {
                using var stream = new MemoryStream(first, writable: false);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.StreamSource = stream;
                bitmap.DecodePixelWidth = fw;
                bitmap.DecodePixelHeight = fh;
                bitmap.EndInit();
                token.ThrowIfCancellationRequested();
                if (bitmap.PixelWidth != fw || bitmap.PixelHeight != fh) return null;
                var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
                frame = new byte[4 * fw * fh];
                converted.CopyPixels(frame, 4 * fw, 0);
            }
            token.ThrowIfCancellationRequested();
            var data = frame;
            if (fw != width || fh != height)
            {
                data = new byte[4 * width * height];
                for (int row = 0; row < fh; row++)
                    Buffer.BlockCopy(frame, row * fw * 4, data, ((y + row) * width + x) * 4, fw * 4);
            }
            var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, data, width * 4);
            result.Freeze();
            return result;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or
            NotSupportedException or IOException or COMException or OverflowException)
        {
            return null;
        }
    }
}