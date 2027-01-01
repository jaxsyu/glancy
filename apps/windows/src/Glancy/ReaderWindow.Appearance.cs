using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private void ShowAppearanceMenu(object sender, RoutedEventArgs e) => AppearancePanel(AppearanceButton);

    private void AppearancePanel(Button trigger)
    {
        var baseline = Host.Settings;
        var originalZoom = _textZoom;
        var adjustedZoom = _textZoom;
        // Keep the 17 DIP content inset, but let the outer selection
        // rings extend 3 DIP beyond it inside the scrollable surface.
        var panel = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        var controls = new StackPanel();
        var reset = ActionText(T("恢复默认排版", "Reset layout"), () => Host.ApplyOptions(Host.Settings.ResetLayout(), this));
        reset.Content = Row(new Glyph("reset", 16) { Margin = new Thickness(0, 0, 4, 0) },
            Label((string)reset.Content, 12.5, "AccentBrush"));
        var heading = Pair(Label(T("阅读偏好", "Reading"), 15, bold: true), reset, 29);
        // Keep the entire Reset focus ring inside the scrolling viewport.
        heading.Margin = new Thickness(0, 0, 0, 9);
        controls.Children.Add(heading);
        controls.Children.Add(ThemeOptions());
        var rule = Divider(0);
        rule.Margin = new Thickness(0, 14, 0, 8);
        controls.Children.Add(rule);
        controls.Children.Add(new LayoutEditor(Host, this, compact: true));
        panel.Children.Add(controls);
        var width = Label("", 12, "MutedBrush");
        var hold = new HoldButton();
        var caption = Label("", 12, "AccentBrush");
        hold.Content = Row(new Glyph("glance", 16) { Margin = new Thickness(0, 0, 5, 0) }, caption);
        void Describe(bool held)
        {
            caption.Text = held ? T("松开看调整", "Release to return") : T("按住看原样", "Hold for original");
            AutomationProperties.SetName(hold, caption.Text);
        }
        void MeasureColumn()
        {
            var space = ReaderHost.ActualWidth;
            if (space <= 0)
                return;
            var actual = ReadingTheme.ColumnMetrics(space, Host.Settings.Width).Column;
            var count = Math.Max(1, (int)Math.Floor(actual / _type.Size));
            width.Text = T($"当前行宽 {actual:0} · 约 {count} 字", $"{actual:0} DIP · ~{count} chars");
        }
        Describe(false);
        var footer = Pair(width, hold, 27);
        footer.Margin = new Thickness(0, 7, 0, 0);
        panel.Children.Add(footer);
        ResourceDictionary? preview = null;
        hold.Holding += held =>
        {
            Describe(held);
            controls.Opacity = width.Opacity = FlyPlate.Opacity = held ? 0 : 1;
            controls.IsHitTestVisible = !held;
            if (held)
            {
                adjustedZoom = _textZoom;
                _textZoom = originalZoom;
                preview = ReaderAppearance.Preview(baseline.Theme);
                Resources.MergedDictionaries.Add(preview);
                hold.SetResourceReference(BackgroundProperty, "PanelBrush");
                ApplyOptions(baseline, false);
            }
            else
            {
                if (preview != null)
                    Resources.MergedDictionaries.Remove(preview);
                preview = null;
                _textZoom = adjustedZoom;
                ApplyOptions(Host.Settings, false);
                MeasureColumn();
            }
        };
        ShowFly(Fly.Appearance, trigger, 312, panel, new Thickness(13, 13, 13, 12));
        _original = hold;
        _refreshFly = MeasureColumn;
        panel.Loaded += (_, _) => { MeasureColumn(); Host.SettingsChanged += MeasureColumn; };
        panel.Unloaded += (_, _) => Host.SettingsChanged -= MeasureColumn;
    }

    private UniformGrid ThemeOptions()
    {
        var themes = new[] { AppearanceChoice.Light, AppearanceChoice.Warm, AppearanceChoice.Dark, AppearanceChoice.System };
        var names = new[] { T("浅色", "Light"), T("暖白", "Warm"), T("深色", "Dark"), T("跟随系统", "System") };
        var choices = LayoutEditor.Choices(T("外观", "Theme"), names,
            index => Host.ApplyOptions(Host.Settings with { Theme = themes[index] }));
        for (int i = 0; i < choices.Length; ++i)
        {
            var button = choices[i];
            button.Style = Ui.Style("Swatch");
            button.Margin = new Thickness(1.5, 0, 1.5, 0);
            button.Content = names[i];
            button.IsChecked = Host.Settings.Theme == themes[i];
            var (paper, ink) = themes[i] switch
            {
                AppearanceChoice.Warm => (0xFBF2DE, 0x65492F),
                AppearanceChoice.Dark => (0x25282D, 0xF6F7FA),
                _ => (0xFFFFFF, 0x2B3038),
            };
            button.Background = ReadingTheme.Solid(paper);
            button.Foreground = ReadingTheme.Solid(ink);
            if (themes[i] == AppearanceChoice.System)
            {
                static Brush Split(Color left, Color right) => new LinearGradientBrush(
                    new GradientStopCollection { new(left, .49), new(right, .50) },
                    new Point(0, .24), new Point(1, .76));
                button.Background = Split(Colors.White, Color.FromRgb(44, 48, 53));
                button.Foreground = Split(Color.FromRgb(43, 48, 56), Colors.White);
            }
        }
        var themesRow = LayoutEditor.Group(choices);
        themesRow.Margin = new Thickness(-4.5, 0, -4.5, 0);
        return themesRow;
    }
}
