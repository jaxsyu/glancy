using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private Popup? _equationSource;

    private InlineEquation? EquationAt(ReadingPoint at)
    {
        if (_math == null || _bound == null || !_bound.Contains(at.Block) ||
            _bound.RootAt(at.Block) is not Paragraph paragraph ||
            !_math.Runs.TryGetValue(paragraph, out var sites)) return null;
        return sites.FirstOrDefault(site => at.Offset >= site.Mark.Offset &&
            at.Offset < site.Mark.Offset + site.Mark.Length);
    }

    private bool EquationKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return false;
        if (e.OriginalSource is FormulaGlyph { Tag: ReadingMark mark } &&
            EquationAt(new(mark.BlockIndex, mark.Offset)) is { } inline)
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                if (!e.IsRepeat) ShowEquation(inline);
                return true;
            }
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                FocusBody();
                return true;
            }
        }
        if (FormulaPanel.From(e.OriginalSource) is not { } panel || !panel.IsTool(e.OriginalSource)) return false;
        if (e.Key is Key.Left or Key.Right && panel.ScrollSurface is { ScrollableWidth: > 0 } scroll)
        {
            StopFollowingHit();
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + (e.Key == Key.Left ? -56 : 56));
            e.Handled = true;
            return true;
        }
        return e.Key is Key.Enter or Key.Space;
    }

    private void CloseEquation()
    {
        if (_equationSource != null) _equationSource.IsOpen = false;
        _equationSource = null;
    }

    private void ShowEquation(InlineEquation item)
    {
        if (!Alive || !ReaderView.IsVisible || EquationAt(new(item.Mark.BlockIndex, item.Mark.Offset)) != item)
            return;
        CloseEquation();
        FrameworkElement target = item.Glyph is { IsVisible: true } glyph ? glyph : ReaderView;
        var popup = _equationSource = new Popup
        {
            AllowsTransparency = true, StaysOpen = false, PlacementTarget = target,
            Placement = target == ReaderView ? PlacementMode.Center : PlacementMode.Bottom,
            VerticalOffset = 5
        };
        var frame = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Width = Math.Clamp(ActualWidth - 48, 260, 404),
            Child = SourceContent(item.Source, T("公式源码", "Formula source"), () =>
            {
                popup.IsOpen = false;
                if (target.IsVisible) target.Focus();
            })
        };
        frame.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "RuleBrush");
        popup.Child = frame;
        popup.Closed += (_, _) =>
        {
            if (_equationSource == popup) _equationSource = null;
        };
        popup.IsOpen = true;
    }
}
