using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Glancy.Files;
using Glancy.Reading;

namespace Glancy.View;

internal static class LocalImageLoader
{
    // One batch per load request. Bound both unsuccessful probes and the total
    // input retained by the frozen images. Never cache across content versions.
    private const int MaxFiles = 32;

    public static IReadOnlyDictionary<string, BitmapSource> Load(SessionDocument session, CancellationToken token)
    {
        var images = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        var budget = new PngBudget();
        foreach (var block in session.Document.Blocks)
        {
            token.ThrowIfCancellationRequested();
            if (block.Kind is not (ReadingBlockKind.Paragraph or ReadingBlockKind.Image or ReadingBlockKind.Table))
            {
                continue;
            }

            foreach (var span in block.Inlines)
            {
                if (span.ImageUrl is not { Length: > 0 } url || !LocalImage.IsSimplePngName(url)
                    || !attempted.Add(url))
                {
                    continue;
                }

                if (attempted.Count > MaxFiles)
                {
                    return images;
                }

                if (LocalImage.TryReadPng(session.Path, url, token, out var data, out _, budget) != LocalImageStatus.Ready)
                {
                    continue;
                }

                token.ThrowIfCancellationRequested();
                if (Decode(data) is { } bitmap)
                {
                    images.Add(url, bitmap);
                }
                token.ThrowIfCancellationRequested();
            }
        }
        return images;
    }

    private static BitmapSource? Decode(PngData data)
    {
        try
        {
            using var stream = new MemoryStream(data.Bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.StreamSource = stream;
            var edge = Math.Max(data.Width, data.Height);
            if (edge > LocalImage.MaxDecodeEdge)
            {
                bitmap.DecodePixelWidth = Math.Max(1, data.Width * LocalImage.MaxDecodeEdge / edge);
                bitmap.DecodePixelHeight = Math.Max(1, data.Height * LocalImage.MaxDecodeEdge / edge);
            }
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
            or InvalidOperationException or FormatException or COMException or OverflowException)
        {
            return null;
        }
    }
}
