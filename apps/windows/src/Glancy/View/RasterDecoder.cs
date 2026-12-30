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

    internal static async Task<AttachmentAction> CheckAttachment(string extension, byte[] bytes, CancellationToken token)
    {
        if (bytes.Length <= RasterInfo.MaxBytes && extension is ".png" or ".gif" or ".jpg" or ".jpeg" or ".webp")
        {
            var info = RasterInfo.Read(bytes, token);
            return info != null && await Decode(bytes, info, 128, token).ConfigureAwait(false) != null
                ? AttachmentAction.Open : AttachmentAction.Reject;
        }
        // An installed Windows codec must recognize the expected container.
        // Consume the entire first frame in bounded strips. A valid header
        // and dimensions alone do not establish that the pixels survived.
        await Slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (extension == ".bmp" && (bytes.Length < 26 ||
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(2)) != bytes.Length))
                return AttachmentAction.Reject;
            using var stream = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile |
                BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.CodecInfo?.FileExtensions.Split(',').Any(s =>
                    extension.Equals(s.Trim(), StringComparison.OrdinalIgnoreCase)) != true ||
                decoder.Frames.Count == 0) return AttachmentAction.Reject;
            var first = decoder.Frames[0];
            int w = first.PixelWidth, h = first.PixelHeight;
            if (!RasterInfo.Fits(w, h) || first.Format.BitsPerPixel is < 1 or > 128) return AttachmentAction.Reveal;
            int stride = (w * first.Format.BitsPerPixel + 7) / 8;
            int rows = Math.Min(h, 2 * 1024 * 1024 / stride);
            var buffer = new byte[stride * rows];
            for (int top = 0; top < h; top += rows)
            {
                token.ThrowIfCancellationRequested();
                first.CopyPixels(new Int32Rect(0, top, w, Math.Min(h - top, rows)), buffer, stride, 0);
            }
            return AttachmentAction.Open;
        }
        catch (NotSupportedException) when (extension is ".heic" or ".webp") { return AttachmentAction.Reveal; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or
            NotSupportedException or IOException or COMException or OverflowException)
        {
            return AttachmentAction.Reject;
        }
        finally { Slots.Release(); }
    }

    private static BitmapSource? DecodeCore(byte[] bytes, RasterInfo info, int pixels, CancellationToken token)
    {
        try
        {
            var (width, height) = info.Scaled(pixels);
            var (x, y, fw, fh) = info.FrameBox(width, height);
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
            data = PhotoOrientation.Apply(data, width, height, info.Orientation, token);
            if (info.Orientation >= 5) (width, height) = (height, width);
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