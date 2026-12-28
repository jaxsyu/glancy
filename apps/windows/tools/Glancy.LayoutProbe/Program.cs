using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using Glancy.Files;
using Glancy.Reading;

namespace Glancy.LayoutProbe;

internal static class Program
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static double Now => Clock.Elapsed.TotalMilliseconds;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Usage: Glancy.LayoutProbe.exe <local fixture directory>");
            return 2;
        }

        var app = new Application();
        var window = new ProbeWindow(args[0]);
        app.Run(window);
        // No console I/O in the resize or rendering callbacks.
        var options = new JsonSerializerOptions { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        foreach (var item in window.Events)
            Console.WriteLine(JsonSerializer.Serialize(item, options));
        return window.Failed ? 1 : 0;
    }

    public static (BlockWindow Slice, ReadingAnchor Seed, Dictionary<string, BitmapSource> Images,
        object Report) Load(string folder, CancellationToken token)
    {
        var startMs = Now;
        var path = Path.GetFullPath(Path.Combine(folder, "sample.md"));
        if (LocalImage.TryReadPng(path, "trail.png", token, out var png, out _) != LocalImageStatus.Ready
            || Convert.ToHexString(SHA256.HashData(png.Bytes)) != "9A75BE728BE228D8FAE6E4C89B3ED7385CFF6B5C73DE13B110AD2F83DFF679C4")
            throw new InvalidDataException("Expected local fixture and original trail.png.");

        var bytes = new byte[5_242_948];
        using (var file = File.OpenRead(path))
        {
            if (file.Length != bytes.Length)
                throw new InvalidDataException("Unexpected sample.md length.");
            file.ReadExactly(bytes);
        }
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (hash != "AE21E6734F399A1A77EA976F6867ECEBDBAC74DC85CF72BE937BF2F57420B393")
            throw new InvalidDataException("Unexpected sample.md SHA-256.");

        token.ThrowIfCancellationRequested();
        var source = new UTF8Encoding(false, true).GetString(bytes);
        var parseMs = Now;
        var full = MarkdownReader.Parse(source);
        var parsedMs = Now;
        token.ThrowIfCancellationRequested();
        var start = BlockWindow.Start(full);
        var slice = new BlockWindow(full, start.Block);
        var seed = LocationMatcher.Capture(slice.Local, 1, slice.ToLocal(start.Block), start.Offset, 0, 0);
        var images = new Dictionary<string, BitmapSource>();
        if (slice.Local.Blocks.Any(b => b.Inlines.Any(i => i.ImageUrl == "trail.png")))
        {
            using var stream = new MemoryStream(png.Bytes, writable: false);
            var image = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            image.Freeze();
            images.Add("trail.png", image);
        }
        return (slice, seed, images, new
        {
            kind = "model", startMs, parseMs, parsedMs, hash, total = full.Blocks.Count,
            slice.First, slice.Limit, mounted = slice.Local.Blocks.Count,
            kinds = slice.Local.Blocks.GroupBy(b => b.Kind).ToDictionary(g => g.Key.ToString(), g => g.Count()),
            start.Historical, global = start.Block, local = seed.BlockIndex, start.Offset,
            text = seed.BlockText.Substring(start.Offset, 1), source = full.Blocks[start.Block].Source,
        });
    }
}
