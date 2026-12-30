using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Glancy.View;

internal readonly record struct ReadingType(BodyFace Face, double Size, double Spacing, double Width)
{
    public static ReadingType Default => new(BodyFace.System, 17, 1.79, 704);
    public FontFamily Family => Face switch
    {
        BodyFace.Song => ReadingTheme.SongFont,
        BodyFace.Kai => ReadingTheme.KaiFont,
        _ => ReadingTheme.BodyFont,
    };
    public double LineHeight => Size * Spacing;
    public double HeadingSize(int level, double width) => Size * (level switch
    {
        1 => width <= 440 ? 1.5 : width <= 600 ? 1.655 : 1.79,
        2 => width <= 440 ? 1.24 : width <= 600 ? 1.31 : 1.37,
        3 => 1.17,
        4 => 1.08,
        5 => 1,
        _ => .96,
    });
}

internal static class ReadingTheme
{
    public const double BodyFontSize = 17;
    public const double BodyLineHeight = BodyFontSize * 1.79;
    public const double MaxColumnWidth = 704;
    public const double RegularGutter = 28;
    public const double TopPadding = 32;
    public const double BottomPadding = 126;
    public const double ParagraphSpace = BodyFontSize * .83;

    internal sealed class Ink(string key, int light, int dark, int warm)
    {
        public string Key => key;
        public Brush Light { get; } = Solid(light);
        public Brush Dark { get; } = Solid(dark);
        public Brush Warm { get; } = Solid(warm);

        public void Apply(FrameworkContentElement element, DependencyProperty property) =>
            element.SetResourceReference(property, Key);
    }

    internal static Brush Solid(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public static readonly Ink Body = new("BodyBrush", 0x292C32, 0xDEDFE2, 0x40372E);
    public static readonly Ink Heading = new("HeadingBrush", 0x181B21, 0xF5F5F6, 0x31291F);
    public static readonly Ink Secondary = new("QuoteBrush", 0x555E6C, 0xB0B8C5, 0x6F604E);
    public static readonly Ink TaskOutline = new("TaskOutlineBrush", 0x7B818A, 0x9199A3, 0x867760);
    public static readonly Ink QuoteBar = new("QuoteBarBrush", 0xBBC9D8, 0x535E6A, 0xCFC0A4);
    public static readonly Ink Soft = new("SoftBrush", 0xF4F6F8, 0x2B2E33, 0xF3ECDD);
    public static readonly Ink Code = new("CodeBrush", 0x315C91, 0xA2C7F0, 0x975226);
    public static readonly Ink Rule = new("RuleBrush", 0xE9EBED, 0x383B40, 0xE7DECF);
    public static readonly Ink Link = new("LinkBrush", 0x1165B1, 0x86C5FF, 0x965522);

    internal static void AddInks(ResourceDictionary resources, bool dark, bool highContrast, bool warm = false)
    {
        void Add(Ink ink, bool background = false) =>
            resources[ink.Key] = highContrast
                ? (background ? SystemColors.WindowBrush : SystemColors.WindowTextBrush)
                : dark ? ink.Dark : warm ? ink.Warm : ink.Light;

        resources[HtmlPaint.Key] = new HtmlPaint(dark, highContrast, warm);
        Add(Body);
        Add(Heading);
        Add(Secondary);
        Add(TaskOutline);
        Add(QuoteBar);
        Add(Soft, background: true);
        Add(Code);
        Add(Rule);
        Add(Link);
    }

    internal static void Bind(FlowDocument flow)
    {
        if (Application.Current?.TryFindResource(Body.Key) is not Brush)
            AddInks(flow.Resources, dark: false, highContrast: false);
        Body.Apply(flow, FlowDocument.ForegroundProperty);
    }

    public static readonly FontFamily BodyFont = new(
        "Segoe UI Variable Text, Segoe UI Variable, Segoe UI, Microsoft YaHei UI, Microsoft YaHei, Global User Interface");
    public static readonly FontFamily SongFont = new("SimSun, NSimSun, STSong, Microsoft YaHei, Global Serif");
    public static readonly FontFamily KaiFont = new("KaiTi, STKaiti, SimSun, Microsoft YaHei, Global Serif");
    public static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Microsoft YaHei, Segoe UI Emoji, Segoe UI Symbol, Global Monospace");

    public static double Top(double width) => width <= 440 ? 21 : width <= 600 ? 26 : TopPadding;
    public static (double Left, double Right, double Column) ColumnMetrics(double viewportWidth,
        double maxColumn = MaxColumnWidth)
    {
        var gutter = viewportWidth <= 440 ? 20 : viewportWidth <= 600 ? 25 : RegularGutter;
        var column = Math.Min(maxColumn, Math.Max(0, viewportWidth - 2 * gutter));
        var left = Math.Floor((viewportWidth - column) / 2);
        return (left, viewportWidth - column - left, column);
    }
}
