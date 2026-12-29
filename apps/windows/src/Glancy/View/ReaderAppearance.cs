using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Glancy.View;

internal enum AppearanceChoice { System, Light, Dark }

// One session palette. Windows keeps ownership of the caption, buttons and hit tests.
internal sealed class ReaderAppearance
{
    private readonly Window _window;
    private readonly ResourceDictionary _resources;
    private ResourceDictionary _palette;
    private HwndSource? _source;
    private bool _dark, _contrast, _queued;

    public ReaderAppearance(Window window)
    {
        _window = window;
        _resources = Application.Current.Resources;
        _contrast = SystemParameters.HighContrast;
        _dark = !_contrast && SystemDark();
        _palette = Palette(_dark, _contrast);
        _resources.MergedDictionaries.Add(_palette);
        window.SourceInitialized += (_, _) =>
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            _source?.AddHook(OnMessage);
            TintCaption();
        };
        window.Closed += (_, _) =>
        {
            if (_source is { IsDisposed: false })
                _source.RemoveHook(OnMessage);
            _source = null;
        };
    }

    public AppearanceChoice Choice { get; private set; }

    public void Choose(AppearanceChoice choice)
    {
        Choice = choice;
        Refresh();
    }

    private static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_SYSCOLORCHANGE, WM_SETTINGCHANGE and WM_THEMECHANGED. Let WPF update
        // its cached accessibility colors first, and coalesce a burst of messages.
        if ((message is 0x15 or 0x1A or 0x031A) && !_queued)
        {
            _queued = true;
            _window.Dispatcher.BeginInvoke(() =>
            {
                _queued = false;
                if (_source != null)
                    Refresh();
            });
        }
        return IntPtr.Zero;
    }

    private void Refresh()
    {
        var contrast = SystemParameters.HighContrast;
        var dark = !contrast && (Choice == AppearanceChoice.Dark ||
            (Choice == AppearanceChoice.System && SystemDark()));
        if (!contrast && !_contrast && dark == _dark)
            return;

        var captionChanged = _dark != dark;
        _dark = dark;
        _contrast = contrast;
        var next = Palette(dark, contrast);
        _resources.MergedDictionaries[_resources.MergedDictionaries.IndexOf(_palette)] = next;
        _palette = next;
        if (captionChanged)
            TintCaption();
    }

    private void TintCaption()
    {
        if (_source == null)
            return;
        // DWMWA_USE_IMMERSIVE_DARK_MODE. Older systems can decline the hint.
        var dark = _dark ? 1 : 0;
        _ = DwmSetWindowAttribute(_source.Handle, 20, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static ResourceDictionary Palette(bool dark, bool highContrast)
    {
        Brush Tone(int light, int night, Brush system) =>
            highContrast ? system : ReadingTheme.Solid(dark ? night : light);

        var paper = SystemColors.WindowBrush;
        var ink = SystemColors.WindowTextBrush;
        var highlight = SystemColors.HighlightBrush;
        var selected = SystemColors.HighlightTextBrush;
        var resources = new ResourceDictionary
        {
            ["PaperBrush"] = Tone(0xFFFFFF, 0x202123, paper),
            ["BarBrush"] = Tone(0xF3F6FA, 0x272A30, paper),
            ["MutedBrush"] = Tone(0x5E626B, 0xB5BAC5, ink),
            ["PanelBrush"] = Tone(0xFBFCFE, 0x303237, paper),
            ["ControlEdgeBrush"] = highContrast ? ink : Brushes.Transparent,
            ["HoverBrush"] = Tone(0xE8ECF1, 0x36393F, highlight),
            ["PressBrush"] = Tone(0xDFE4EB, 0x44474C, highlight),
            ["HoverTextBrush"] = Tone(0x151619, 0xF7F8FA, selected),
            ["AccentBrush"] = Tone(0x005FB8, 0x7BC1FF, highlight),
            ["AccentHoverBrush"] = Tone(0x006BCB, 0x94CDFF, highlight),
            ["AccentDownBrush"] = Tone(0x004F9A, 0x66ABE9, highlight),
            ["AccentTextBrush"] = Tone(0xFFFFFF, 0x202123, selected),
            ["FocusBrush"] = Tone(0x005FB8, 0x7BC1FF, ink),
            ["FeedbackFillBrush"] = Tone(0xFFF8EA, 0x423622, paper),
            ["FeedbackInkBrush"] = Tone(0x824900, 0xFFE1AD, ink),
        };
        ReadingTheme.AddInks(resources, dark, highContrast);
        return resources;
    }
}
