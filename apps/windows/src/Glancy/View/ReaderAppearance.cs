using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Glancy.View;

// One palette for every reading surface, including embedded documents and menus.
internal sealed class ReaderAppearance
{
    private readonly Application _app;
    private readonly ResourceDictionary _resources;
    private ResourceDictionary _palette;
    private bool _dark, _warm, _contrast, _queued;

    public ReaderAppearance(Application app, AppearanceChoice choice)
    {
        _app = app;
        _resources = app.Resources;
        Choice = choice;
        (_dark, _contrast, _warm) = Resolve(choice);
        _palette = Palette(_dark, _contrast, _warm);
        _resources.MergedDictionaries.Add(_palette);
    }

    public void Watch(Window window)
    {
        HwndSource? source = null;
        window.SourceInitialized += (_, _) =>
        {
            source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source?.AddHook(OnMessage);
            TintCaption(window);
        };
        window.Closed += (_, _) =>
        {
            if (source is { IsDisposed: false })
                source.RemoveHook(OnMessage);
            source = null;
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
            _app.Dispatcher.BeginInvoke(() =>
            {
                _queued = false;
                Refresh();
            });
        }
        return IntPtr.Zero;
    }

    private static (bool Dark, bool Contrast, bool Warm) Resolve(AppearanceChoice choice)
    {
        var contrast = SystemParameters.HighContrast;
        var dark = !contrast && (choice == AppearanceChoice.Dark ||
            (choice == AppearanceChoice.System && SystemDark()));
        return (dark, contrast, !contrast && choice == AppearanceChoice.Warm);
    }

    private void Refresh()
    {
        var (dark, contrast, warm) = Resolve(Choice);
        if (!contrast && !_contrast && dark == _dark && warm == _warm)
            return;

        var captionChanged = _dark != dark;
        _dark = dark;
        _contrast = contrast;
        _warm = warm;
        var next = Palette(dark, contrast, warm);
        _resources.MergedDictionaries[_resources.MergedDictionaries.IndexOf(_palette)] = next;
        _palette = next;
        if (captionChanged)
            foreach (Window window in _app.Windows)
                TintCaption(window);
    }

    private void TintCaption(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source)
            return;
        // DWMWA_USE_IMMERSIVE_DARK_MODE. Older systems can decline the hint.
        var dark = _dark ? 1 : 0;
        _ = DwmSetWindowAttribute(source.Handle, 20, ref dark, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    internal static ResourceDictionary Preview(AppearanceChoice choice)
    {
        var (dark, contrast, warm) = Resolve(choice);
        return Palette(dark, contrast, warm);
    }

    internal static ResourceDictionary Palette(bool dark, bool highContrast, bool warm = false)
    {
        Brush Tone(int light, int night, int cream, Brush system) =>
            highContrast ? system : ReadingTheme.Solid(dark ? night : warm ? cream : light);

        var paper = SystemColors.WindowBrush;
        var ink = SystemColors.WindowTextBrush;
        var highlight = SystemColors.HighlightBrush;
        var selected = SystemColors.HighlightTextBrush;
        var resources = new ResourceDictionary
        {
            ["SettingsCanvasBrush"] = highContrast ? paper : new LinearGradientBrush(
                ((SolidColorBrush)Tone(0xE5EEF9, 0x303C4B, 0xF4E5CD, paper)).Color,
                ((SolidColorBrush)Tone(0xF4F6F9, 0x24272B, 0xF6F1E7, paper)).Color,
                new Point(0, 0), new Point(0, 112)) { MappingMode = BrushMappingMode.Absolute },
            ["SettingsTileBrush"] = Tone(0xFFFFFF, 0x2E3136, 0xFFFBF3, paper),
            ["SettingsButtonBrush"] = Tone(0xFFFFFF, 0x3C4046, 0xFFFDF8, paper),
            ["SettingsEdgeBrush"] = Tone(0xEAEFF3, 0x404348, 0xEBE4D9, ink),
            ["SettingsControlBrush"] = Tone(0xE2E6ED, 0x53575D, 0xE6DED1, ink),
            ["PaperBrush"] = Tone(0xFFFFFF, 0x202225, 0xFCF7EC, paper),
            ["InkBrush"] = Tone(0x20232A, 0xECEEF0, 0x392F26, ink),
            ["MutedBrush"] = Tone(0x626771, 0xAFB5BE, 0x756856, ink),
            ["ExitRestOpacity"] = highContrast ? 1.0 : .1,
            ["PanelBrush"] = Tone(0xFBFCFD, 0x2A2D31, 0xFFFAF1, paper),
            ["AsideBrush"] = Tone(0xF4F6F9, 0x292C30, 0xF4EDDF, paper),
            ["TileBrush"] = Tone(0xFFFFFF, 0x393C41, 0xFFFCF5, paper),
            ["ScrollBrush"] = Tone(0x919BA5, 0x969DA6, 0xA89D88, ink),
            ["SelectionBrush"] = highContrast ? highlight : ReadingTheme.Solid(0x66ACFB),
            ["SelectedBrush"] = Tone(0xDFEDFA, 0x344961, 0xF2E5CF, highlight),
            ["ChapterTextBrush"] = Tone(0x1165B1, 0x86C5FF, 0x965522, selected),
            ["FoundBrush"] = Tone(0xFFE998, 0x65532B, 0xFFE998, highlight),
            ["PickBrush"] = Tone(0xFFC452, 0xFFC66D, 0xFFC452, highlight),
            ["FoundInkBrush"] = Tone(0x44340F, 0xFFEFB8, 0x44340F, selected),
            ["PickInkBrush"] = Tone(0x23180B, 0x23180B, 0x23180B, selected),
            ["PickLineBrush"] = Tone(0x754700, 0x392200, 0x754700, selected),
            ["ControlEdgeBrush"] = highContrast ? ink : Brushes.Transparent,
            ["HoverBrush"] = Tone(0xF3F5F7, 0x303338, 0xF4EEE1, highlight),
            ["PressBrush"] = Tone(0xE9ECF1, 0x393C42, 0xEFE5D6, highlight),
            ["HoverTextBrush"] = Tone(0x181B21, 0xF5F5F6, 0x31291F, selected),
            ["InputErrorBrush"] = Tone(0xB62227, 0xFF999A, 0xB62227, ink),
            ["DangerBrush"] = Tone(0xB72428, 0xB72428, 0xB72428, highlight),
            ["DangerHoverBrush"] = Tone(0xA01C20, 0xA01C20, 0xA01C20, highlight),
            ["DangerTextBrush"] = Tone(0xFFFFFF, 0xFFFFFF, 0xFFFFFF, selected),
            ["AccentBrush"] = Tone(0x1165B1, 0x86C5FF, 0x965522, highlight),
            ["AccentHoverBrush"] = Tone(0x1B71BC, 0x94CDFF, 0xA05F2C, highlight),
            ["AccentDownBrush"] = Tone(0x105699, 0x66ABE9, 0x85441A, highlight),
            ["AccentTextBrush"] = Tone(0xFFFFFF, 0x202225, 0xFFFFFF, selected),
            ["FocusBrush"] = Tone(0x1165B1, 0x86C5FF, 0x965522, ink),
            ["FeedbackFillBrush"] = Tone(0xFFF8EA, 0x423622, 0xF7ECD8, paper),
            ["FeedbackInkBrush"] = Tone(0x824900, 0xFFE1AD, 0x754219, ink),
        };
        var page = ((SolidColorBrush)resources["PaperBrush"]).Color;
        var clear = Color.FromArgb(0, page.R, page.G, page.B);
        var edge = Color.FromArgb(235, page.R, page.G, page.B);
        foreach (bool left in new[] { true, false })
        {
            var fade = new LinearGradientBrush(edge, clear, new Point(left ? 0 : 1, 0), new Point(left ? 1 : 0, 0));
            fade.Freeze();
            resources[left ? "TableEdgeLeft" : "TableEdgeRight"] = fade;
        }
        static int Rgb(Color c) => c.R << 16 | c.G << 8 | c.B;
        resources[Reading.DiagramPalette.Key] = highContrast
            ? Reading.DiagramPalette.SystemContrast(Rgb(paper.Color), Rgb(ink.Color))
            : new Reading.DiagramPalette(dark, false, warm);
        resources[SyntaxPaint.Key] = new SyntaxPaint(dark, highContrast, warm);
        ReadingTheme.AddInks(resources, dark, highContrast, warm);
        return resources;
    }
}
