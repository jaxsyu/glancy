using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using Glancy.Reading;
using Glancy.View;

namespace Glancy.Preview;

// Typeset only a small, shared set of equations. Fall back to the literal
// for missing fonts, exhausted budgets or a formula too wide for its line.
internal sealed class Equations
{
    private readonly Dictionary<(string Text, bool Display), FormulaDrawing?> _drawings = [];
    private readonly HashSet<(int Block, int Offset)> _sitesInBudget = [];
    private readonly List<(Paragraph Paragraph, InlineEquation Site, FormulaDrawing Drawing)> _sites = [];

    internal static Equations Prepare(ReadingDocument document, CancellationToken token)
    {
        var result = new Equations();
        int cost = 0, count = 0;
        int index = -1;
        foreach (var block in document.Blocks)
        {
            ++index;
            token.ThrowIfCancellationRequested();
            if (count >= 96 || cost >= 12000) break;
            if (FormulaMarkup.Source(block) is { } display) Add(display, true, -1);
            int offset = 0;
            foreach (var span in block.Inlines)
            {
                if (count >= 96 || cost >= 12000) break;
                if (FormulaMarkup.Source(span) is { } text) Add(text, false, offset);
                offset += span.Text.Length;
            }
        }
        return result;

        void Add(string text, bool display, int offset)
        {
            ++count;
            result._sitesInBudget.Add((index, offset));
            var key = (text, display);
            if (text.Length > 4096 || result._drawings.ContainsKey(key)) return;
            FormulaDrawing? ink;
            try { ink = FormulaDrawing.Create(text, display, token); }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                ink = null;
            }
            cost += ink?.Cost ?? text.Length;
            result._drawings[key] = cost <= 12000 ? ink : null;
        }
    }

    internal SourcePanel? Panel(ReadingBlock block, int index)
    {
        if (!_sitesInBudget.Contains((index, -1)) || FormulaMarkup.Source(block) is not { } tex ||
            _drawings.GetValueOrDefault((tex, true)) is not { } ink) return null;
        var panel = new SourcePanel(block, index);
        var glyph = new FormulaGlyph(tex, (ReadingMark)panel.Tag, false)
        {
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 8)
        };
        glyph.Show(ink, ReadingTheme.BodyFontSize * 1.14);
        var host = new ScrollViewer
        {
            Content = glyph, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        };
        host.Resources[typeof(ScrollBar)] = Ui.Style("WideBar");
        panel.Children.Add(host);
        return panel;
    }

    internal void Register(Paragraph paragraph, Run run, string tex)
    {
        var mark = (ReadingMark)run.Tag;
        if (!_sitesInBudget.Contains((mark.BlockIndex, mark.Offset)) ||
            _drawings.GetValueOrDefault((tex, false)) is not { } ink) return;
        var site = new InlineEquation(run, tex);
        site.Measure(ink);
        _sites.Add((paragraph, site, ink));
    }

    internal void Fit(BoundReadingView view)
    {
        _sites.RemoveAll(item => item.Paragraph.Parent == null);
        foreach (var (paragraph, site, ink) in _sites)
        {
            double em = paragraph.FontSize;
            static double Inset(double value) => double.IsFinite(value) ? value : 0;
            double available = view.InnerWidth(site.Mark.BlockIndex, view.Document.ColumnWidth)
                - Inset(paragraph.Padding.Left) - Inset(paragraph.Padding.Right);
            site.Present(paragraph, site.Fits(em, available) ? ink : null, em);
            if (site.Glyph is { } glyph)
            {
                glyph.Focusable = false;
                KeyboardNavigation.SetIsTabStop(glyph, false);
            }
        }
    }
}
