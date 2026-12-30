using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Glancy.Reading;
using static Glancy.View.Ui;

namespace Glancy.View;

internal sealed class FormulaState
{
    internal bool Manual, Temporary, Failed;
    internal double Height = 72, Left;

    internal FormulaState? Preserve() => !Manual && !Temporary && Left == 0 ? null :
        new() { Manual = Manual, Temporary = Temporary, Height = Height, Left = Left };
    internal bool ShowCode => Manual || Temporary || Failed;

    internal void Toggle()
    {
        Manual = !ShowCode;
        Temporary = false;
    }
}

// The toolbar occupies the same space while hidden. Moving the mouse over
// an equation must not push its fraction bar, or the following text, away.
internal sealed class FormulaPanel : SourcePanel
{
    internal readonly string Tex;
    internal readonly FormulaState State;
    internal Action<FormulaPanel>? Toggle, CopySource;
    internal FormulaDrawing? Drawing => _glyph?.Drawing;
    internal override ScrollViewer? ScrollSurface => Source ?? _canvas;
    private FormulaGlyph? _glyph;
    private ScrollViewer? _canvas;
    private StackPanel? _tools;
    private Button? _switch, _copy;
    private double _em = ReadingTheme.BodyFontSize;
    private int _notice;

    internal FormulaPanel(ReadingBlock block, int index, FormulaState state, string tex) : base(block, index)
    {
        State = state;
        Tex = tex;
        Height = state.Height;
        Background = Brushes.Transparent;
        MouseEnter += (_, _) => UpdateTools();
        MouseLeave += (_, _) => UpdateTools();
        IsKeyboardFocusWithinChanged += (_, _) => UpdateTools();
        if (state.ShowCode) Present(null);
    }

    internal static FormulaPanel? From(object? hit)
    {
        for (var visual = hit as Visual; visual != null && visual is not FlowDocumentScrollViewer;
             visual = VisualTreeHelper.GetParent(visual) as Visual)
            if (visual is FormulaPanel panel) return panel;
        return null;
    }

    internal bool IsTool(object? source) => _tools != null && source is Visual visual &&
        (visual == _tools || _tools.IsAncestorOf(visual));

    private void UpdateTools()
    {
        if (_tools == null) return;
        _tools.Opacity = IsMouseOver || IsKeyboardFocusWithin || State.ShowCode || _notice != 0 ? 1 : 0;
    }

    private void Attach()
    {
        _switch = ActionText("", () => Toggle?.Invoke(this));
        _copy = ActionText("", () => CopySource?.Invoke(this));
        _tools = Row(_switch, _copy);
        _tools.HorizontalAlignment = HorizontalAlignment.Right;
        _tools.Height = 28;
        SetDock(_tools, Dock.Top);
        Children.Add(_tools);
    }

    internal void RefreshLanguage()
    {
        if (_tools == null) return;
        _switch!.Content = State.ShowCode ? T("公式", "Formula") : T("源码", "Source");
        _switch.Visibility = State.Failed ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(_switch, State.ShowCode ? T("查看公式", "Show formula") : T("查看源码", "Show source"));
        _copy!.Content = T("复制", "Copy");
        AutomationProperties.SetName(_copy, T("复制公式源码", "Copy formula source"));
    }

    internal void Copied()
    {
        if (_copy == null) return;
        _copy.Content = T("已复制", "Copied");
        UpdateAfterCopy(new(this), ++_notice);
        UpdateTools();

        static async void UpdateAfterCopy(WeakReference<FormulaPanel> target, int id)
        {
            await Task.Delay(2000);
            if (!target.TryGetTarget(out var panel) || panel._notice != id) return;
            panel._notice = 0;
            panel.RefreshLanguage();
            panel.UpdateTools();
        }
    }

    internal override void Fit(double column, double em)
    {
        base.Fit(column, em);
        _em = em;
        if (Drawing != null) _glyph!.Show(Drawing, em * 1.12);
    }

    internal void Present(FormulaDrawing? drawing)
    {
        if (_tools == null) Attach();
        Height = double.NaN;
        UseSource(State.ShowCode);
        if (State.ShowCode)
        {
            if (_canvas != null) Children.Remove(_canvas);
            _canvas = null;
            _glyph = null;
        }
        else if (drawing != null)
        {
            if (_canvas == null)
            {
                _glyph = new(Tex, ((ReadingMark)Tag) with { IsAttachment = true }, false)
                {
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _canvas = new ScrollViewer
                {
                    Content = _glyph, HorizontalContentAlignment = HorizontalAlignment.Center,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Focusable = false, Padding = new(0, 5, 0, 9),
                    PanningMode = PanningMode.HorizontalOnly
                };
                _canvas.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = Ui.Style("WideBar");
                // WPF queues this offset until layout. It precedes any user
                // input and is clamped to the new extent by the scroll host.
                if (State.Left > 0) _canvas.ScrollToHorizontalOffset(State.Left);
                _canvas.ScrollChanged += (sender, e) =>
                {
                    if (sender == _canvas && e.OriginalSource == _canvas && e.HorizontalChange != 0)
                        State.Left = e.HorizontalOffset;
                };
                Children.Add(_canvas);
            }
            _glyph!.Show(drawing, _em * 1.12);
            State.Height = _glyph.Height + 42;
        }
        RefreshLanguage();
        UpdateTools();
    }

    internal bool TryRelease()
    {
        if (_tools == null || Source != null) return true;
        if (IsKeyboardFocusWithin || IsMouseCaptureWithin) return false;
        if (IsArrangeValid && ActualHeight > 0) State.Height = ActualHeight;
        Height = State.Height;
        Children.Clear();
        _tools = null;
        _switch = _copy = null;
        _canvas = null;
        _glyph = null;
        return true;
    }
}
