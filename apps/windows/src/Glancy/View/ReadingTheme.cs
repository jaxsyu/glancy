using System.Windows;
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
    public const double TopPadding = 28;
    public const double BottomPadding = 100;
    public const double ParagraphSpace = 13.6;

    public static readonly Color Paper = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public static readonly Color Body = Color.FromRgb(0x26, 0x27, 0x2A);
    public static readonly Color Heading = Color.FromRgb(0x15, 0x16, 0x19);
    public static readonly Color Secondary = Color.FromRgb(0x50, 0x55, 0x5E);
    public static readonly Color QuoteBar = Color.FromRgb(0xC8, 0xCD, 0xD4);
    public static readonly Color CodeBackground = Color.FromRgb(0xF5, 0xF6, 0xF8);
    public static readonly Color InlineCodeBackground = Color.FromRgb(0xEF, 0xF0, 0xF3);
    public static readonly Color Rule = Color.FromRgb(0xDF, 0xE1, 0xE6);
    public static readonly Color ChromeText = Color.FromRgb(0x23, 0x24, 0x28);
    public static readonly Color ChromeMuted = Color.FromRgb(0x68, 0x6B, 0x72);
    public static readonly Color Accent = Color.FromRgb(0x00, 0x6E, 0xE6);
    public static readonly Color FeedbackFill = Color.FromRgb(0xFF, 0xF8, 0xEA);
    public static readonly Color FeedbackInk = Color.FromRgb(0xA8, 0x5B, 0x06);

    public static readonly FontFamily BodyFont = new(
        "Microsoft YaHei UI, Microsoft YaHei, Segoe UI, sans-serif");

    public static readonly FontFamily HeadingFont = new(
        "Microsoft YaHei UI, Microsoft YaHei, Segoe UI, sans-serif");

    public static readonly FontFamily MonoFont = new(
        "Cascadia Mono, Cascadia Code, Consolas, Courier New, monospace");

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
