using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Glancy.View;

namespace Glancy.Preview;

internal static class Program
{
    private const int ThemeMessage = 0x8000 + 421, FocusMessage = ThemeMessage + 1;

    [STAThread]
    private static int Main(string[] args)
    {
        SetErrorMode(0x0001 | 0x0002 | 0x8000);
        try
        {
            if (Snapshot.Take(args) is not { } snapshot || !GetClientRect(snapshot.Parent, out var rect)) return 2;
            Ui.Language(LanguageChoice.System);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(
                new Uri("/Glancy;component/View/ReadingControls.xaml", UriKind.Relative)));
            uint background = snapshot.Background, foreground = snapshot.Foreground;
            var palette = app.Resources.MergedDictionaries;
            palette.Add(Palette(background, foreground));

            using var cancelled = new CancellationTokenSource();
            // HwndSource has no Window in the Application's window lists.
            // Keep initial lookup for detached documents, and invalidate
            // dynamic references on this visual tree when the host changes.
            var page = new PreviewPage { Resources = palette[1] };
            void RefreshPalette()
            {
                page.Resources = palette[1] = Palette(background, foreground);
                page.Repaint();
            }
            using var host = new HwndSource(new HwndSourceParameters("Glancy Markdown",
                Math.Max(1, rect.Right), Math.Max(1, rect.Bottom))
            {
                ParentWindow = snapshot.Parent,
                WindowStyle = 0x56000000, // WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS
                PositionX = 0, PositionY = 0
            });
            host.Disposed += (_, _) => { cancelled.Cancel(); app.Shutdown(); };
            host.AddHook(Messages);
            host.SizeToContent = SizeToContent.Manual;
            host.RootVisual = page;
            app.Startup += async (_, _) => await page.LoadAsync(snapshot.Bytes, cancelled.Token);
            return app.Run();

            nint Messages(nint window, int message, nint w, nint l, ref bool handled)
            {
                switch (message)
                {
                    case 0x15 or 0x1a or 0x31a:
                        app.Dispatcher.InvokeAsync(RefreshPalette);
                        break;
                    case ThemeMessage:
                        background = (uint)w;
                        foreground = (uint)l;
                        RefreshPalette();
                        handled = true;
                        break;
                    case FocusMessage:
                        page.FocusReader();
                        handled = true;
                        break;
                    case 0x100: // WM_KEYDOWN
                        handled = page.Scroll((int)w);
                        break;
                }
                return 0;
            }
        }
        catch (Exception) { return 1; } // Surrogate shows a local, path-free error.
    }

    private static ResourceDictionary Palette(uint paper, uint ink)
    {
        static int Light(uint rgb) => (int)((299 * (rgb & 255) + 587 * ((rgb >> 8) & 255)
            + 114 * ((rgb >> 16) & 255)) / 1000);
        static int Rgb(uint value) => (int)(((value & 255) << 16) | (value & 0xff00) | ((value >> 16) & 255));

        if (paper > 0xffffff || SystemParameters.HighContrast)
            return ReaderAppearance.Preview(AppearanceChoice.System);
        var result = ReaderAppearance.Palette(Light(paper) < 135, false);
        result["PaperBrush"] = ReadingTheme.Solid(Rgb(paper));
        if (ink <= 0xffffff && Math.Abs(Light(paper) - Light(ink)) >= 110)
            result[ReadingTheme.Body.Key] = result["InkBrush"] = ReadingTheme.Solid(Rgb(ink));
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out Bounds rect);
    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint flags);
}
