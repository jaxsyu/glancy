using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static Glancy.View.Ui;

namespace Glancy.View;

internal sealed class LayoutEditor : StackPanel
{
    private readonly App _host;
    private readonly ReaderWindow _reader;
    private readonly TextBox _size, _width;
    private readonly Button _minus, _plus;
    private readonly Slider _measure;
    private readonly RadioButton[] _faces, _spacing;
    private readonly TextBlock _inputError;
    private bool _updating;

    internal LayoutEditor(App host, ReaderWindow reader, bool compact, bool narrow = false)
    {
        _host = host;
        _reader = reader;
        var width = compact ? 184 : narrow ? 174 : 216;
        var row = compact ? 46 : 53;
        var font = !compact ? T("正文字体", "Typeface") : T("字体", "Font");
        var size = !compact ? T("默认字号", "Font size") : T("字号", "Size");
        var spacing = !compact ? T("行距", "Line spacing") : T("行距", "Spacing");
        var column = !compact ? T("正文最大宽度", "Maximum width") : T("正文最大宽度", "Max. text width");
        _faces = Choices(font, [T("系统", "System"), T("宋体", "Song"), T("楷体", "Kai")],
            index => Change(host.Settings with { Face = (BodyFace)index }), readingPage: !compact);
        _faces[1].FontFamily = new FontFamily("SimSun, NSimSun, Georgia");
        _faces[2].FontFamily = new FontFamily("KaiTi, STKaiti, Georgia");
        _faces[1].FontSize = _faces[2].FontSize = English ? 14 : 15;
        _spacing = Choices(spacing, [T("紧凑", "Tight"), T("标准", "Normal"), T("宽松", "Loose")],
            index => Change(host.Settings with { Spacing = index switch { 0 => 1.56, 1 => 1.79, _ => 2.02 } }), readingPage: !compact);
        _size = Number(size, 64, 12, 32, () => host.Settings.Size,
            value => Change(host.Settings with { Size = value }));
        _size.FontWeight = FontWeights.SemiBold;
        _size.FontSize = 14;
        _minus = Icon("min", T("减小字号", "Decrease size"), () => Change(host.Settings with { Size = host.Settings.Size - 1 }));
        _plus = Icon("plus", T("增大字号", "Increase size"), () => Change(host.Settings with { Size = host.Settings.Size + 1 }));
        foreach (var step in new[] { _minus, _plus })
        {
            step.Width = (width - 70) / 2;
            step.Height = 27;
        }
        Children.Add(Pair(Label(font), Inset(Group(_faces), width), row));
        if (!compact) Children.Add(Divider(0));
        var stepper = Inset(Row(_minus, _size, _plus), width);
        if (!compact)
        {
            stepper.SetResourceReference(Border.BackgroundProperty, "SettingsTileBrush");
            _size.SetResourceReference(Control.BackgroundProperty, "SettingsTileBrush");
            _size.FontWeight = FontWeights.Normal;
            _size.FontSize = 13;
        }
        Children.Add(Pair(Label(size), stepper, row));
        if (!compact) Children.Add(Divider(0));
        Children.Add(Pair(Label(spacing), Inset(Group(_spacing), width), row));

        _width = Number(column, 50, 420, 900, () => host.Settings.Width,
            value => Change(host.Settings with { Width = value }));
        if (!compact) _width.Style = Ui.Style("SettingsWidth");
        _measure = new Slider
        {
            Minimum = 420, Maximum = 900, TickFrequency = 1, SmallChange = 1, LargeChange = 10,
            Height = 24, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true,
            Template = (ControlTemplate)Application.Current.FindResource("ReadingSlider"),
            Margin = new Thickness(0, 4, 0, 0)
        };
        AutomationProperties.SetName(_measure, column);
        _measure.ValueChanged += (_, _) =>
        {
            if (!_updating)
                Change(host.Settings with { Width = (int)Math.Round(_measure.Value) });
        };
        if (compact || narrow)
        {
            var top = Pair(Label(column), _width, 25);
            top.Margin = new Thickness(0, compact ? 11 : 8, 0, 0);
            Children.Add(top);
            Children.Add(_measure);
        }
        else
        {
            Children.Add(Divider(0));
            _measure.Width = 220;
            _measure.Margin = new Thickness(0, 0, 12, 0);
            _width.Height = 30;
            _width.Width = 55;
            _width.FontSize = 13;
            Children.Add(Pair(Label(column), Row(_measure, _width), row));
        }
        _inputError = Label("", 12, "InputErrorBrush");
        _inputError.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_inputError, AutomationLiveSetting.Assertive);
        Children.Add(_inputError);
        Refresh();
        Loaded += (_, _) => { Refresh(); _host.SettingsChanged += Refresh; };
        Unloaded += (_, _) => _host.SettingsChanged -= Refresh;
    }

    private void Change(Options options)
    {
        if (!_updating)
            _host.ApplyOptions(options, options.Size == _host.Settings.Size ? null : _reader);
    }

    private void Refresh()
    {
        _updating = true;
        var options = _host.Settings;
        _faces[(int)options.Face].IsChecked = true;
        _spacing[options.Spacing switch { 1.56 => 0, 1.79 => 1, _ => 2 }].IsChecked = true;
        if (!_size.IsKeyboardFocused)
            _size.Text = options.Size.ToString();
        if (!_width.IsKeyboardFocused)
            _width.Text = options.Width.ToString();
        _measure.Value = options.Width;
        _minus.IsEnabled = options.Size > 12;
        _plus.IsEnabled = options.Size < 32;
        _updating = false;
    }

    private TextBox Number(string label, double width, int minimum, int maximum, Func<int> current, Action<int> set)
    {
        var input = new TextBox
        {
            Width = width, Height = 25, Style = Ui.Style("Number"),
            TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(input, label);
        AutomationProperties.SetHelpText(input, $"{minimum}–{maximum}");
        string initial = "";
        void Restore()
        {
            initial = current().ToString();
            input.Text = initial;
            input.ClearValue(Control.BorderBrushProperty);
            _inputError.Visibility = Visibility.Collapsed;
        }
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                var basis = Options.TryNumber(input.Text, minimum, maximum, out var typed) ? typed : current();
                set(Math.Clamp(basis + (e.Key == Key.Up ? 1 : -1), minimum, maximum));
                Restore();
                input.SelectAll();
                return;
            }
            if (e.Key is not (Key.Escape or Key.Enter))
                return;
            if (e.Key == Key.Escape && input.Text == current().ToString() && !_inputError.IsVisible)
                return;
            e.Handled = true;
            if (e.Key == Key.Enter)
            {
                if (!Options.TryNumber(input.Text, minimum, maximum, out var number))
                {
                    _inputError.Text = T($"{label}请输入 {minimum}–{maximum} 的整数。",
                        $"{label} requires a whole number from {minimum} to {maximum}.");
                    _inputError.TextWrapping = TextWrapping.Wrap;
                    _inputError.Visibility = Visibility.Visible;
                    input.SetResourceReference(Control.BorderBrushProperty, "InputErrorBrush");
                    input.SelectAll();
                    return;
                }
                set(number);
            }
            Restore();
            input.SelectAll();
        };
        input.GotKeyboardFocus += (_, _) =>
        {
            initial = input.Text;
            input.SelectAll();
        };
        input.LostKeyboardFocus += (_, e) =>
        {
            // A Tab or click within the editor's window finishes an edit. Never
            // replay an untouched, potentially stale value when the panel leaves.
            if (input.IsVisible && input.Text != initial && e.NewFocus is DependencyObject next &&
                Window.GetWindow(input) is { } owner && Window.GetWindow(next) == owner &&
                Options.TryNumber(input.Text, minimum, maximum, out var number))
                set(number);
            Restore();
        };
        return input;
    }

    internal static Border Inset(UIElement control, double width)
    {
        var border = new Border
        {
            Width = width, Height = 33, CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1), Padding = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center, Child = control
        };
        border.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "RuleBrush");
        return border;
    }

    internal static UniformGrid Group(RadioButton[] options)
    {
        var grid = new UniformGrid { Rows = 1, Columns = options.Length };
        KeyboardNavigation.SetTabNavigation(grid, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(grid, KeyboardNavigationMode.Cycle);
        foreach (var option in options)
            grid.Children.Add(option);
        return grid;
    }

    internal static RadioButton[] Choices(string title, string[] labels, Action<int> change, bool readingPage = false)
    {
        var style = Ui.Style(readingPage ? "ReadingOption" : "Option");
        var choices = labels.Select(text =>
        {
            var button = new RadioButton { Style = style, Content = text, Margin = new Thickness(1, 0, 1, 0) };
            AutomationProperties.SetName(button, title + " " + text);
            return button;
        }).ToArray();
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            choices[i].Click += (_, _) => change(index);
            choices[i].PreviewKeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Left or Key.Up or Key.Right or Key.Down or Key.Enter))
                    return;
                e.Handled = true;
                var delta = e.Key == Key.Enter ? 0 : e.Key is Key.Left or Key.Up ? -1 : 1;
                var target = (index + delta + choices.Length) % choices.Length;
                choices[target].Focus();
                choices[target].IsChecked = true;
                change(target);
            };
        }
        return choices;
    }
}
