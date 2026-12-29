using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Glancy.View;

internal static class ReadingTheme
{
    public const double BodyFontSize = 17;
    public const double BodyLineHeight = 28.9;
    public const double MaxColumnWidth = 750;
    public const double RegularGutter = 28;
    public const double NarrowGutter = 21;
    public const double NarrowWindowWidth = 460;
    public const double TopPadding = 26;
    public const double BottomPadding = 100;
    public const double ParagraphSpace = 13.6;

    internal sealed class Ink
    {
        public Ink(string key, int light, int dark)
        {
            Key = key;
            Light = Solid(light);
            Dark = Solid(dark);
        }

        public string Key { get; }
        public Brush Light { get; }
        public Brush Dark { get; }

        public void Apply(FrameworkContentElement element, DependencyProperty property) =>
            element.SetResourceReference(property, Key);
    }

    internal static Brush Solid(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public static readonly Ink Body = new("BodyBrush", 0x26272A, 0xE3E4E7);
    public static readonly Ink Heading = new("HeadingBrush", 0x151619, 0xF7F8FA);
    public static readonly Ink Secondary = new("QuoteBrush", 0x50555E, 0xBDC2CA);
    public static readonly Ink QuoteBar = new("QuoteBarBrush", 0xC8CDD4, 0x686E78);
    public static readonly Ink Soft = new("SoftBrush", 0xF5F6F8, 0x2B2D31);
    public static readonly Ink InlineCode = new("InlineCodeBrush", 0xEFF0F3, 0x35383D);
    public static readonly Ink Rule = new("RuleBrush", 0xDFE1E6, 0x45474E);

    internal static void AddInks(ResourceDictionary resources, bool dark, bool highContrast)
    {
        void Add(Ink ink, bool background = false) =>
            resources[ink.Key] = highContrast
                ? (background ? SystemColors.WindowBrush : SystemColors.WindowTextBrush)
                : (dark ? ink.Dark : ink.Light);

        Add(Body);
        Add(Heading);
        Add(Secondary);
        Add(QuoteBar);
        Add(Soft, background: true);
        Add(InlineCode, background: true);
        Add(Rule);
    }

    internal static void Bind(FlowDocument flow)
    {
        // The standalone layout probe and STA tests have no application palette.
        if (Application.Current?.TryFindResource(Body.Key) is not Brush)
            AddInks(flow.Resources, dark: false, highContrast: false);
        Body.Apply(flow, FlowDocument.ForegroundProperty);
    }

    public static readonly FontFamily BodyFont = new(
        "Segoe UI Variable Text, Segoe UI Variable, Segoe UI, Microsoft YaHei UI, Microsoft YaHei, sans-serif");

    public static readonly FontFamily HeadingFont = BodyFont;

    public static readonly FontFamily MonoFont = new(
        "Consolas, Cascadia Mono, Courier New, monospace");

    public static (double Left, double Right, double Column) ColumnMetrics(double viewportWidth)
    {
        var gutter = viewportWidth < NarrowWindowWidth ? NarrowGutter : RegularGutter;
        var column = Math.Min(MaxColumnWidth, Math.Max(0, viewportWidth - (2 * gutter)));
        var extra = Math.Max(0, viewportWidth - column);
        var left = Math.Floor(extra / 2);
        var right = extra - left;
        return (left, right, column);
    }

    public static double HeadingSize(int level) => level switch
    {
        1 => 30,
        2 => 24,
        3 => 20,
        4 => 18,
        5 => 17,
        _ => 16,
    };

    public static double HeadingLineHeight(int level) => level switch
    {
        1 => 38.4,
        2 => 33.12,
        3 => 27.6,
        4 => 24.84,
        5 => 23.46,
        _ => 22.08,
    };

    public static Thickness HeadingMargin(int level, bool first) => level switch
    {
        1 => new Thickness(0, first ? 0 : 8, 0, 14),
        2 => new Thickness(0, first ? 0 : 32, 0, 11),
        3 => new Thickness(0, first ? 0 : 24, 0, 8),
        4 => new Thickness(0, first ? 0 : 22, 0, 7),
        5 => new Thickness(0, first ? 0 : 20, 0, 6),
        _ => new Thickness(0, first ? 0 : 18, 0, 5),
    };
}
