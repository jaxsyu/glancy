using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using static Glancy.View.Ui;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private InlineResources? _resources;
    private HtmlPanels? _panels;
    private bool _refreshAfterLayout;

    private void RefreshPanels()
    {
        QueueFences();
        QueueCodeHeaders();
        if (_panels == null && _bound?.HasPanels == true)
        {
            _panels = new HtmlPanels(ReaderView, () => _bound, () => _reading);
            // Arrange text first. Z-order alone puts its background behind it.
            Panel.SetZIndex(_panels, -1);
            ReaderHost.Children.Add(_panels);
        }
        _panels?.InvalidateVisual();
        // Invalidate the outgoing pinned column too. The next segment may
        // have no tables and therefore no scroll-driven marks refresh.
        _marks.InvalidateVisual();

        // A new FlowDocument can still be waiting for the first text layout
        // even when its scroll offset stays zero. Coalesce one extra paint.
        if (_refreshAfterLayout || (_bound?.HasPanels != true && !_marks.Needed)) return;
        _refreshAfterLayout = true;
        Dispatcher.InvokeAsync(() =>
        {
            _refreshAfterLayout = false;
            if (!Alive || !ReaderView.IsVisible) return;
            if (_bound?.HasPanels == true) _panels?.InvalidateVisual();
            if (_marks.Needed) _marks.InvalidateVisual();
        }, DispatcherPriority.Loaded);
    }

    private Disclosure? SummaryAt(int index) =>
        _reading != null && (uint)index < (uint)_reading.Blocks.Count
            ? _reading.Blocks[index].Html?.Summary : null;

    private void ToggleSummary(Disclosure group)
    {
        if (!Alive || _resources?.Folds is not { } folds || SummaryAt(group.Summary) != group) return;
        UserIntervened();
        ReadingAction();
        folds.Set(group, !folds.Expanded(group));
        RefreshFolds(keepPosition: true);
    }

    private void RevealSummary(ReadingPoint point)
    {
        if (_reading == null || _resources?.Folds is not { } folds ||
            (uint)point.Block >= (uint)_reading.Blocks.Count) return;
        if (folds.Reveal(_reading.Blocks[point.Block].Html?.Owner)) RefreshFolds(keepPosition: false);
    }

    private void EndTemporaryExpansion()
    {
        if (_resources?.Folds?.Finish() == true) RefreshFolds(keepPosition: true);
    }

    private void RefreshSummaryButtons()
    {
        if (_bound == null || _resources?.Folds is not { } folds) return;
        foreach (var root in _bound.BlockRoots)
            if (root is Paragraph { Inlines.FirstInline: InlineUIContainer { Child: DisclosureButton button } })
                button.Update(folds.Expanded(button.Group));
    }

    private void RefreshFolds(bool keepPosition)
    {
        if (_reading == null || _bound == null || _resources?.Folds is not { } folds) return;
        var anchor = keepPosition && _pending == null ? CaptureVisible() : null;
        var selected = SelectionRange();
        RetireHiddenPictures(folds);
#if GLANCY_LONG_READING
        if (Segmented)
        {
            _segments.Heights.ApplyFolds(folds);
            if (_bound.BlockRoots.Count > 2 * SegmentRange.SideLimit + 1)
                Mount(WindowAround(anchor?.BlockIndex ?? CurrentHit?.Start.Block ?? _bound.First));
        }
#endif
        RefreshSummaryButtons();
        if (_bound.UpdateVisibility(_reading, _resources))
        {
            CancelProjection();
            SetSelectionOwner(ReaderView);
            ApplyReaderLayout();
            if (selected is { } range) SetJoined(range);
            _marks.InvalidateVisual();
            QueueImages();
            if (anchor != null)
            {
                var group = _reading.Blocks[anchor.BlockIndex].Html?.Owner;
                while (group != null && folds.Hidden(group))
                {
                    anchor = LocationMatcher.Capture(_reading, _position.Version, group.Summary, 0, 12, _type.LineHeight);
                    group = group.Parent;
                }
                RestoreCharacter(anchor);
            }
        }
#if GLANCY_LONG_READING
        if (Segmented)
        {
            _segments.Measure = true;
            WatchSegmentFrame();
        }
#endif
    }

    private ReadingPoint? _contextPoint;

    private ReadingPoint? ContentPoint(bool keyboard)
    {
        if (_bound == null || _reading == null || _bound.BlockRoots.Count == 0 ||
            !ReaderView.IsVisible || !ReaderView.IsArrangeValid) return null;
        if (keyboard)
        {
            if (Keyboard.FocusedElement is Button { Tag: CodeHeader code })
                return _bound.Contains(code.Index) && _codeHeaders.GetValueOrDefault(code.Index) == code
                    ? new(code.Index, 0) : null;
            if (Keyboard.FocusedElement is FormulaGlyph { Tag: ReadingMark math }) return new(math.BlockIndex, math.Offset);
            if (_math != null && FormulaPanel.From(Keyboard.FocusedElement) is { } formula) return new(formula.Index, 0);
            if (Keyboard.FocusedElement is DisclosureButton summary) return new(summary.Group.Summary, 0);
            if (Keyboard.FocusedElement is Inline { Tag: ReadingMark mark }) return new(mark.BlockIndex, mark.Offset);
            if (SelectionRange()?.Visible(_reading, _resources?.Folds) is { IsEmpty: false } selection)
                return selection.Start;
            if (_followingHit && CurrentHit is { } match) return match.Start;
            if (_contextPoint is { } press && _bound.Contains(press.Block)) return press;
            if (ActiveSelection() is { } caret && SelectionCopy.TryMap(caret.Start, out var start))
                return new(start.BlockIndex, start.Offset);
            return null;
        }

        var point = Mouse.GetPosition(ReaderView);
        if (_math != null && ReaderView.InputHitTest(point) is FormulaGlyph { Tag: ReadingMark symbol })
            return new(symbol.BlockIndex, symbol.Offset);
        if (LinkHit(point) is { } clicked) return new(clicked.BlockIndex, clicked.Offset);
        var viewer = ViewerAt(point, out var bar);
        return bar == null ? DragPoint(viewer, point) : null;
    }

    private void AddSourceMenu(ContextMenu menu, bool keyboard)
    {
        if (_reading is not { } model || ContentPoint(keyboard) is not { } at ||
            (uint)at.Block >= (uint)model.Blocks.Count) return;
        var block = model.Blocks[at.Block];
        if (CurrentFormula(at.Block) is { } formula)
        {
            menu.Items.Add(new Separator());
            if (!formula.State.Failed)
                Add(formula.State.ShowCode ? T("查看公式", "Show formula") : T("查看源码", "Show source"),
                    () => SwitchFormula(formula));
            Add(T("复制源码", "Copy source"), () => CopyText(formula.Tex));
            return;
        }
        if (EquationAt(at) is { } equation)
        {
            menu.Items.Add(new Separator());
            Add(T("查看源码", "Show source"), () => ShowEquation(equation));
            Add(T("复制源码", "Copy source"), () => CopyText(equation.Source));
            return;
        }
        bool code = block.Kind is ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode;
        var range = HtmlContent.Original(block, at.Offset);
        if (!code && range == null) return;
        menu.Items.Add(new Separator());
        if (code) Add(T("复制代码", "Copy code"), () => CopyText(block.Literal ?? ""));
        if (range is not { } source) return;
        string Original() => model.SourceText.Substring(source.Start, source.Length);
        Add(T("查看原始 HTML", "View original HTML"), () => ShowHtml(Original()));
        Add(T("复制原始 HTML", "Copy original HTML"), () => CopyText(Original()));

        void CopyText(string text)
        {
            if (!Copy(text)) ShowFeedback("未能复制，请重试。", "Could not copy. Try again.");
        }
        void Add(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                if (Alive && ReferenceEquals(model, _reading)) action();
            };
            menu.Items.Add(item);
        }
    }

    private void ShowHtml(string source)
    {
        var title = T("原始 HTML", "Original HTML");
        var dialog = new Window
        {
            Owner = this, Title = title + " · Glancy", ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp(ActualWidth - 64, 360, 820), Height = Math.Clamp(ActualHeight - 72, 280, 580),
            MinWidth = 320, MinHeight = 200, FontFamily = ReadingTheme.BodyFont
        };
        Host.Appearance.Watch(dialog);
        dialog.SetResourceReference(BackgroundProperty, "PaperBrush");
        dialog.Content = SourceContent(source, title, null);
        dialog.ShowDialog();
    }

    private static DockPanel SourceContent(string source, string title, Action? dismiss)
    {
        bool compact = dismiss != null;
        var content = new DockPanel { Margin = new Thickness(compact ? 12 : 16) };
        var text = new TextBox
        {
            Text = source, FontFamily = ReadingTheme.MonoFont, FontSize = 14,
            IsReadOnly = true, IsUndoEnabled = false, AcceptsReturn = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.NoWrap
        };
        AutomationProperties.SetName(text, title);
        text.SetResourceReference(ForegroundProperty, "BodyBrush");
        var label = compact ? T("复制源码", "Copy source") : T("复制全部", "Copy all");
        var copy = Ui.Button(label, label);
        copy.Click += (_, _) => copy.Content = Copy(source) ? T("已复制", "Copied") : T("重试复制", "Retry copy");
        var close = Ui.Button(T("关闭", "Close"), T("关闭", "Close"));
        close.IsCancel = !compact;
        if (compact)
        {
            text.MinHeight = 32;
            text.MaxHeight = 210;
            text.TextWrapping = TextWrapping.Wrap;
            close.Click += (_, _) => dismiss!();
            content.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                dismiss!();
            };
        }
        close.Width = copy.Width = 104;
        var actions = Row(copy, close);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        content.Children.Add(text);
        content.Loaded += (_, _) => text.Focus();
        return content;
    }

    private void ClickSummary(Disclosure group)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive || HasSelection || _bound?.Contains(group.Summary) != true ||
                SummaryAt(group.Summary) != group) return;
            if (_bound.RootAt(group.Summary) is Paragraph
                { Inlines.FirstInline: InlineUIContainer { Child: DisclosureButton button } })
                button.Focus();
            ToggleSummary(group);
        }, DispatcherPriority.Input);
    }
}
