using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

// A theme change replaces this resource in-place. Text, selection, images
// and the logical offset map all stay in their original containers.
internal sealed class HtmlPaint(bool dark, bool highContrast, bool warm)
{
    internal const string Key = "ReadingHtmlPaint";
    private static readonly DependencyProperty Source = DependencyProperty.RegisterAttached(
        "Source", typeof(InlineSpan), typeof(HtmlPaint));

    private static readonly DependencyProperty Appearance = DependencyProperty.RegisterAttached(
        "Appearance", typeof(HtmlPaint), typeof(HtmlPaint),
        new PropertyMetadata(null, (target, change) =>
        {
            if (change.NewValue is HtmlPaint paint && target is Run run &&
                run.GetValue(Source) is InlineSpan span) paint.Paint(run, span);
        }));

    private readonly Dictionary<int, Brush> _brushes = [];

    private Brush Brush(int rgb)
    {
        if (_brushes.TryGetValue(rgb, out var known)) return known;
        var brush = ReadingTheme.Solid(rgb);
        if (_brushes.Count < 256) _brushes.Add(rgb, brush);
        return brush;
    }

    internal Brush Background(int rgb) => highContrast ? SystemColors.WindowBrush : Brush(HtmlColors.Fill(rgb, dark));

    internal Brush Edge(int rgb) => highContrast ? SystemColors.WindowTextBrush : Brush(rgb);

    internal static void Bind(Run run, InlineSpan span)
    {
        var style = span.Style;
        if (style.HasFlag(InlineStyle.Underline) || span.Link != null && span.Html?.Color != null)
        {
            if (style.HasFlag(InlineStyle.Strikethrough))
            {
                var both = TextDecorations.Strikethrough.Clone();
                both.Add(TextDecorations.Underline[0]);
                both.Freeze();
                run.TextDecorations = both;
            }
            else run.TextDecorations = TextDecorations.Underline;
        }
        if (style.HasFlag(InlineStyle.Sub)) run.BaselineAlignment = BaselineAlignment.Subscript;
        if (style.HasFlag(InlineStyle.Sup)) run.BaselineAlignment = BaselineAlignment.Superscript;
        if (style.HasFlag(InlineStyle.Key))
        {
            run.FontFamily = ReadingTheme.MonoFont;
            run.FontWeight = FontWeights.SemiBold;
        }
        if (span.Title != null && span.Link == null) run.ToolTip = span.Title;
        run.SetValue(Source, span);
        run.SetResourceReference(Appearance, Key);
    }

    internal static void Resize(Run run, double em)
    {
        if (run.GetValue(Source) is not InlineSpan span) return;
        var style = span.Style;
        if ((style & (InlineStyle.Sub | InlineStyle.Sup)) != 0) run.FontSize = em * .72;
        else if (style.HasFlag(InlineStyle.Small)) run.FontSize = em * .84;
        else if (style.HasFlag(InlineStyle.Key)) run.FontSize = em * .87;
    }

    private void Paint(Run run, InlineSpan span)
    {
        var ink = span.Html!;
        bool mark = span.Style.HasFlag(InlineStyle.Mark);
        if (highContrast)
        {
            run.Background = mark ? SystemColors.HighlightBrush : SystemColors.WindowBrush;
            run.Foreground = mark ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush;
            return;
        }

        int? fill = mark ? dark ? 0x715320 : 0xffeb99 :
            (span.Style & (InlineStyle.Code | InlineStyle.Key)) != 0 ? Tone(ReadingTheme.Soft) :
            ink.Background is { } color ? HtmlColors.Fill(color, dark) : null;
        var link = span.Link != null;
        var text = ink.Color ?? Tone(link ? ReadingTheme.Link : span.Style.HasFlag(InlineStyle.Strong)
            ? ReadingTheme.Heading : span.Style.HasFlag(InlineStyle.Strikethrough) ? ReadingTheme.Secondary : ReadingTheme.Body);
        if (fill != null) run.Background = Brush(fill.Value);
        else run.ClearValue(TextElement.BackgroundProperty);
        if (ink.Color == null && fill == null && !link &&
            (span.Style & (InlineStyle.Strong | InlineStyle.Strikethrough)) == 0)
            run.ClearValue(TextElement.ForegroundProperty);
        else run.Foreground = Brush(HtmlColors.Ink(text, fill ?? (dark ? 0x202225 : warm ? 0xfcf7ec : 0xffffff),
            ink.Color == null && !link ? 7 : 4.6));

        int Tone(ReadingTheme.Ink tone)
        {
            var c = ((SolidColorBrush)(dark ? tone.Dark : warm ? tone.Warm : tone.Light)).Color;
            return c.R << 16 | c.G << 8 | c.B;
        }
    }
}
