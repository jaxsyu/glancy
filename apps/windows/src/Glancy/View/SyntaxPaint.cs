using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

// A foreground effect keeps the original WPF runs, marks, selection and
// insertion positions. Splitting runs would change the text container.
internal sealed class SyntaxPaint(bool dark, bool contrast, bool warm)
{
    internal const string Key = "SyntaxPalette";
    private sealed record Painted(SyntaxPaint Palette, int At);
    private static readonly DependencyProperty Applied = DependencyProperty.RegisterAttached(
        "Applied", typeof(Painted), typeof(SyntaxPaint));
    private Brush[]? _brushes;

    private Brush Ink(SyntaxInk kind)
    {
        if (contrast) return SystemColors.WindowTextBrush;
        _brushes ??= (dark ? new[] { 0xF197DA, 0x93C8FF, 0x98D9A7, 0xF1BA7C, 0xAAB2BC } :
            warm ? [0x74236A, 0x153F81, 0x155130, 0x733806, 0x474F59] :
            [0x953389, 0x2359A5, 0x236B42, 0x995115, 0x636B76]).Select(ReadingTheme.Solid).ToArray();
        return _brushes[(int)kind - 1];
    }

    internal static void Clear(Paragraph paragraph)
    {
        if (paragraph.GetValue(Applied) is not Painted) return;
        for (var inline = paragraph.Inlines.FirstInline; inline != null; inline = inline.NextInline)
            if (inline is Run run) run.ClearValue(TextElement.TextEffectsProperty);
        paragraph.ClearValue(Applied);
    }

    internal void Apply(Paragraph paragraph, SyntaxRun[] runs)
    {
        if (runs.Length == 0)
        {
            Clear(paragraph);
            return;
        }
        var start = paragraph.ContentStart;
        int at = start.DocumentStart.GetOffsetToPosition(start);
        if (paragraph.GetValue(Applied) is Painted last && last.Palette == this && last.At == at) return;

        // TextEffect positions count WPF symbols from the document start.
        // A resized block may now live in a separate horizontal viewer, or
        // have a different prefix following a fold or segment replacement.
        int next = 0;
        for (var inline = paragraph.Inlines.FirstInline; inline != null; inline = inline.NextInline)
        {
            if (inline is not Run { Tag: ReadingMark mark } run) continue;
            int end = mark.Offset + mark.Length;
            while (next < runs.Length && runs[next].Offset + runs[next].Length <= mark.Offset) next++;
            if (next == runs.Length) break;
            if (runs[next].Offset >= end) continue;
            int origin = at + start.GetOffsetToPosition(run.ContentStart);
            var effects = new TextEffectCollection();
            for (int i = next; i < runs.Length && runs[i].Offset < end; ++i)
            {
                var token = runs[i];
                int from = Math.Max(mark.Offset, token.Offset);
                int to = Math.Min(end, token.Offset + token.Length);
                if (from < to)
                    effects.Add(new TextEffect(null, Ink(token.Ink), null, origin + from - mark.Offset, to - from));
            }
            if (effects.Count == 0) continue;
            effects.Freeze();
            run.TextEffects = effects;
        }
        paragraph.SetValue(Applied, new Painted(this, at));
    }
}
