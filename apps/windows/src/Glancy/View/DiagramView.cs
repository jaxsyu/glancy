using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;
using static Glancy.View.Ui;

namespace Glancy.View;

internal sealed class DiagramView : Border
{
    private readonly Button _less, _more, _reset, _copy, _extra;
    private readonly Button? _switch;
    private readonly TextBlock _notice;
    private readonly StackPanel _zoom;
    private readonly Grid _picture;
    internal DiagramCanvas Canvas { get; }
    internal Action CopySource { get; }
    private readonly bool _standalone;
    private bool _source;

    internal static DiagramView? From(object? source)
    {
        for (var item = source as DependencyObject; item != null;)
        {
            if (item is DiagramView view) return view;
            if (item is FlowDocumentScrollViewer) return null;
            item = item switch
            {
                Visual visual => VisualTreeHelper.GetParent(visual),
                FrameworkContentElement content => content.Parent,
                _ => null
            };
        }
        return null;
    }

    internal DiagramView(DiagramZoom zoom, Action copy, Action extra, Action? toggle = null)
    {
        CopySource = copy;
        _standalone = toggle == null;
        CornerRadius = new(_standalone ? 0 : 8);
        BorderThickness = new(_standalone ? 0 : 1);
        SetResourceReference(BorderBrushProperty, "RuleBrush");
        SetResourceReference(BackgroundProperty, "PaperBrush");
        TextElement.SetFontFamily(this, (FontFamily)Application.Current.FindResource("UiFont"));
        Canvas = new(zoom, _standalone);
        _less = Icon("min", "", () => Canvas.Step(-1), 14);
        _more = Icon("plus", "", () => Canvas.Step(1), 14);
        _reset = Button("100%", "", () => Canvas.Step(0));
        _reset.Width = 49;
        _reset.Height = 28;
        _zoom = Row(_less, _reset, _more);
        _copy = Icon("copy", "", copy);
        _extra = Icon(_standalone ? "focus" : "external", "", extra);
        var tools = new WrapPanel { Margin = new(6, 4, 6, 4), HorizontalAlignment = HorizontalAlignment.Right };
        if (toggle != null)
        {
            _switch = ActionText("", toggle);
            tools.Children.Add(_switch);
        }
        tools.Children.Add(_zoom);
        tools.Children.Add(_extra);
        tools.Children.Add(_copy);
        var header = new DockPanel { LastChildFill = false };
        header.SetResourceReference(BackgroundProperty, "AsideBrush");
        DockPanel.SetDock(tools, Dock.Right);
        header.Children.Add(tools);
        var label = Label("Mermaid", 12.5, "MutedBrush", true);
        label.Margin = new(13, 0, 0, 0);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.Visibility = Visibility.Collapsed;
        header.Children.Add(label);
        SizeChanged += (_, e) => label.Visibility = e.NewSize.Width >= 344 || _standalone ? Visibility.Visible : Visibility.Collapsed;
        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        _notice = Label("", 12.5, "MutedBrush");
        AutomationProperties.SetLiveSetting(_notice, System.Windows.Automation.AutomationLiveSetting.Polite);
        _notice.TextWrapping = TextWrapping.Wrap;
        _notice.Margin = new(12, 7, 12, 7);
        DockPanel.SetDock(_notice, Dock.Top);
        dock.Children.Add(_notice);
        _picture = new Grid { Margin = new(8) };
        _picture.Children.Add(Canvas);
        dock.Children.Add(_picture);
        Child = dock;
        Canvas.Changed = UpdateButtons;
        RefreshLanguage();
    }

    private static void Describe(Button button, string text)
    {
        AutomationProperties.SetName(button, text);
        button.ToolTip = text;
    }

    internal void AllowCopy(bool allow) => _copy.IsEnabled = allow;

    internal void Warn(string message)
    {
        _notice.Text = message;
        _notice.Visibility = Visibility.Visible;
    }

    internal void RefreshLanguage()
    {
        Describe(_less, T("缩小图表", "Zoom out of diagram"));
        Describe(_more, T("放大图表", "Zoom in on diagram"));
        Describe(_reset, T("回到 100% 并居中", "Reset to 100% and center"));
        Describe(_copy, T("复制源码", "Copy source"));
        Describe(_extra, _standalone ? T("切换全屏 (F11)", "Toggle full screen (F11)") :
            T("在新窗口中查看", "Open diagram in a new window"));
        if (_switch != null)
        {
            _switch.Content = _source ? T("图表", "Diagram") : T("源码", "Source");
            Describe(_switch, _source ? T("查看图表", "Show diagram") : T("查看源码", "Show source"));
        }
    }

    private void UpdateButtons()
    {
        _reset.Content = $"{Canvas.Percent:0}%";
        _less.IsEnabled = Canvas.Percent > 25;
        _more.IsEnabled = Canvas.Percent < 400;
    }

    internal void Show(DiagramDrawing? drawing, bool source, string message, string accessible)
    {
        _source = source;
        _notice.Text = message;
        _notice.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _picture.Visibility = source ? Visibility.Collapsed : Visibility.Visible;
        _zoom.Visibility = source ? Visibility.Collapsed : Visibility.Visible;
        _zoom.IsEnabled = !source && drawing != null;
        _extra.Visibility = _standalone || !source ? Visibility.Visible : Visibility.Collapsed;
        _extra.IsEnabled = _standalone || drawing != null;
        if (Keyboard.FocusedElement == Canvas && source) _switch?.Focus();
        Canvas.Show(source ? null : drawing, accessible);
        RefreshLanguage();
    }
}
