using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Glancy.Bench;

// Reference pixels come from this executable, document and machine after
// settling. Match a large interior area, excluding chrome and scrollbars.
// A blank shell, a spinner or a low-resolution page cannot be a hit.
internal sealed class ReaderPixels : IDisposable
{
    private readonly Rectangle _body;
    private readonly Bitmap _bitmap;
    private readonly Graphics _graphics;
    private readonly int[] _pixels;
    internal Size Window { get; }
    internal uint Dpi { get; }
    internal int[] Top { get; private set; } = [];
    internal int[] Below { get; private set; } = [];
    internal double Gap { get; private set; }

    internal ReaderPixels(nint window, bool finder = false)
    {
        Window = Desktop.Area(window).Size;
        Dpi = Desktop.GetDpiForWindow(window);
        int Scale(int x) => (int)Math.Round(x * Dpi / 96d);
        int width = Math.Min(Window.Width - Scale(64), Scale(588));
        int top = finder ? 125 : 78; // Exclude the search field and blinking caret.
        _body = new Rectangle((Window.Width - width) / 2, Scale(top), width,
            Math.Min(Window.Height - Scale(top + 44), Scale(494)));
        _bitmap = new Bitmap(_body.Width, _body.Height, PixelFormat.Format32bppRgb);
        _graphics = Graphics.FromImage(_bitmap);
        _pixels = new int[_body.Width * _body.Height];
    }

    internal Point Center { get; private set; }

    internal void PointAtDocument(nint window, int pid)
    {
        Desktop.Check(window, pid);
        var area = Desktop.Area(window);
        if (area.Size != Window || Desktop.GetDpiForWindow(window) != Dpi)
            throw new InvalidOperationException("Geometry or scale changed during the series.");
        Center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
        Cursor.Position = Center;
    }

    private void Read(nint window, int pid)
    {
        Desktop.Check(window, pid);
        var area = Desktop.Area(window);
        if (area.Size != Window) throw new InvalidOperationException("Reader resized.");
        _graphics.CopyFromScreen(area.Left + _body.Left, area.Top + _body.Top, 0, 0, _body.Size);
        var data = _bitmap.LockBits(new Rectangle(Point.Empty, _body.Size),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try { Marshal.Copy(data.Scan0, _pixels, 0, _pixels.Length); }
        finally { _bitmap.UnlockBits(data); }
        Desktop.Check(window, pid);
    }

    internal static string Maximized(nint window, int pid, string title, string path)
    {
        var area = Desktop.Frame(window, pid, title, true);
        using var frame = new Bitmap(area.Width, area.Height);
        using (var g = Graphics.FromImage(frame))
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        if (Desktop.Frame(window, pid, title, true) != area)
            throw new InvalidOperationException("Maximized window changed during capture.");
        using (var file = new FileStream(path, FileMode.CreateNew)) frame.Save(file, ImageFormat.Png);

        // Match actual ink, excluding chrome, scrollbars and the pointer.
        var bytes = new byte[480 * 420 * 4];
        var region = new Rectangle(area.Width / 2 - 240, 114, 480, 420);
        var data = frame.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < region.Height; ++y)
                Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * 1920, 1920);
        }
        finally { frame.UnlockBits(data); }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    internal static void Save(nint window, int pid, string path, nint owner = 0)
    {
        Desktop.Check(window, pid);
        if (owner != 0 && !Desktop.Owned(owner, pid))
            throw new InvalidOperationException("The preview document is unavailable.");
        var box = Desktop.Area(owner == 0 ? window : owner);
        using var full = new Bitmap(box.Width, box.Height);
        using (var g = Graphics.FromImage(full))
            g.CopyFromScreen(box.Location, Point.Empty, box.Size);
        Desktop.Check(window, pid);
        full.Save(path, ImageFormat.Png);
    }

    // The same inset covers lines of the reference document or the top
    // rows of Reading settings, clear of the pointer and focus indicators.
    internal static string PreviewRows(nint active, nint reader, int pid, string title)
    {
        CheckReader();
        var box = Desktop.Area(reader);
        using var strip = new Bitmap(456, 114);
        using (var g = Graphics.FromImage(strip))
            g.CopyFromScreen(box.Left + 232, box.Top + 175, 0, 0, strip.Size);
        CheckReader();
        using var result = new MemoryStream();
        strip.Save(result, ImageFormat.Bmp);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(result.ToArray()));

        void CheckReader()
        {
            Desktop.Check(active, pid);
            if (!Desktop.Owned(reader, pid) || !Desktop.Titled(reader, title) || Desktop.Area(reader).Size != new Size(920, 710)
                || Desktop.GetDpiForWindow(reader) != 96 || !Screen.FromHandle(reader).WorkingArea.Contains(Desktop.Area(reader)))
                throw new InvalidOperationException("Unexpected reader behind settings.");
        }
    }

    internal static bool Paper(nint window, int pid, int rgb)
    {
        Desktop.Check(window, pid);
        var area = Desktop.Area(window);
        using var strip = new Bitmap(6, 1);
        using (var g = Graphics.FromImage(strip))
            g.CopyFromScreen(area.Left + 32, area.Top + 128, 0, 0, strip.Size);
        Desktop.Check(window, pid);
        return Enumerable.Range(0, strip.Width).All(i => (strip.GetPixel(i, 0).ToArgb() & 0xffffff) == rgb);
    }

    internal static int ThumbTop(nint window, int pid)
    {
        Desktop.Check(window, pid);
        var box = Desktop.Area(window);
        if (box.Height != 710 || Desktop.GetDpiForWindow(window) != 96)
            throw new InvalidOperationException("Unexpected scrollbar geometry.");
        using var strip = new Bitmap(1, 651);
        using (var g = Graphics.FromImage(strip))
            g.CopyFromScreen(box.Right - 9, box.Top + 54, 0, 0, strip.Size);
        Desktop.Check(window, pid);
        var rows = Enumerable.Range(0, strip.Height).Where(y => strip.GetPixel(0, y).R < 241).ToArray();
        if (rows.Length is < 6 or > 9 || rows[^1] - rows[0] + 1 != rows.Length)
            throw new InvalidOperationException("Expected one visible long-document thumb on light paper.");
        return rows[0] + 54;
    }

    internal void ObserveMovement(nint window, int pid, int[] initial, long start, Action<string> log)
    {
        var previous = initial;
        var changed = new int[_pixels.Length];
        double first = -1, elapsed;
        int transitions = 0;
        do
        {
            Read(window, pid);
            elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (!_pixels.AsSpan().SequenceEqual(previous))
            {
                if (first < 0) first = elapsed;
                RequireContent(_pixels);
                _pixels.CopyTo(changed, 0);
                previous = changed;
                var digest = System.Security.Cryptography.SHA256.HashData(MemoryMarshal.AsBytes(previous.AsSpan()));
                log($"frame={++transitions} ms={elapsed:F2} backToStart={initial.AsSpan().SequenceEqual(previous)} " +
                    $"interiorSha256={Convert.ToHexString(digest)}");
            }
            if (first < 0 && elapsed > 3000) throw new TimeoutException("No visible response.");
            Thread.Sleep(10);
        } while (first < 0 || elapsed - first < 1600);
        log($"firstChangeMs={first:F2} observedMs={elapsed - first:F2} transitions={transitions}");
    }

    internal int[] StableFrame(nint window, int pid)
    {
        Read(window, pid);
        var image = (int[])_pixels.Clone();
        RequireContent(image);
        Thread.Sleep(200);
        Read(window, pid);
        if (!image.AsSpan().SequenceEqual(_pixels))
            throw new InvalidOperationException("Reference did not settle.");
        return image;
    }

    // Track the last change, not the first invalidation. The caller also
    // checks the final revision in the external clipboard and saved frames.
    internal (long Stable, int Changes, int[] FinalBody) WatchSaves(nint window, int pid, int[] before, long saved)
    {
        int changes = 0;
        long previous = saved, last = saved;
        var frame = (int[])before.Clone();
        while (true)
        {
            Read(window, pid);
            long now = Stopwatch.GetTimestamp();
            Gap = Math.Max(Gap, Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
            if (!_pixels.AsSpan().SequenceEqual(frame))
            {
                _pixels.CopyTo(frame, 0);
                last = now;
                changes++;
            }
            var elapsed = Stopwatch.GetElapsedTime(saved, now);
            if (elapsed.TotalSeconds >= 2 && Stopwatch.GetElapsedTime(last, now).TotalSeconds >= 1.5 &&
                !before.AsSpan().SequenceEqual(frame))
            {
                RequireContent(frame);
                return (last, changes, frame);
            }
            if (elapsed.TotalSeconds > 8)
                throw new TimeoutException("No stable revision visible near the original paragraph.");
            Thread.Sleep(10);
        }
    }

    internal void RequireUnchanged(nint window, int pid, int[] body)
    {
        Read(window, pid);
        if (!_pixels.AsSpan().SequenceEqual(body))
            throw new InvalidOperationException("The timed body changed during the evidence capture.");
    }

    private static void RequireContent(int[] image)
    {
        int background = image[0] & 255;
        if (image.Count(p => Math.Abs((p & 255) - background) > 45) < image.Length / 100)
            throw new InvalidOperationException("Reference lacks visible text.");
    }

    internal void Calibrate(nint window, int pid, string output)
    {
        PointAtDocument(window, pid);
        Thread.Sleep(1400);
        Save(window, pid, Path.Combine(output, "reference.png"));
        Top = StableFrame(window, pid);
        Desktop.Wheel(window, pid, -120, Center);
        Thread.Sleep(660);
        Save(window, pid, Path.Combine(output, "reference-down.png"));
        Read(window, pid);
        Below = (int[])_pixels.Clone();
        if (Top.AsSpan().SequenceEqual(Below)) throw new InvalidOperationException("No scroll on calibration.");
        Desktop.Wheel(window, pid, 120, Center);
        Await(window, pid, Top, "return");
        Gap = 0;
    }

    internal long Await(nint window, int pid, int[] expected, string phase)
    {
        long began = Stopwatch.GetTimestamp(), previous = began;
        while (true)
        {
            Read(window, pid);
            long now = Stopwatch.GetTimestamp();
            Gap = Math.Max(Gap, Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            if (_pixels.AsSpan().SequenceEqual(expected)) return now;
            if (Stopwatch.GetElapsedTime(began, now).TotalSeconds > 8)
                throw new TimeoutException($"No matching frame at {phase}. Last frame top={_pixels.AsSpan().SequenceEqual(Top)} below={_pixels.AsSpan().SequenceEqual(Below)}.");
            previous = now;
            Thread.Yield();
        }
    }

    public void Dispose()
    {
        _graphics.Dispose();
        _bitmap.Dispose();
    }
}
