using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class App
{
    private SettingsWindow? _panel;

    internal void ShowSettings(ReaderWindow reader, bool about)
    {
        if (_panel == null)
        {
            _panel = new SettingsWindow(this);
            _panel.Closed += (_, _) => _panel = null;
        }
        _panel.Present(reader, about);
    }
}

public partial class ReaderWindow
{
    internal bool HasText => _reading?.Blocks.Count > 0 && ReaderView.IsVisible;
    private WeakReference<IInputElement>? _beforeSettings;

    internal void ShowSettingsShade(bool show)
    {
        SettingsShade.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void AttachSettings()
    {
        if (Keyboard.FocusedElement is { } current && IsVisibleHere(current))
            _beforeSettings = new(current);
        ShowSettingsShade(true);
    }

    internal void DetachSettings(bool restore)
    {
        ShowSettingsShade(false);
        var focus = _beforeSettings;
        _beforeSettings = null;
        if (!restore || !Alive)
            return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive || !Alive || SettingsShade.IsVisible)
                return;
            if (focus != null && focus.TryGetTarget(out var prior) && IsVisibleHere(prior))
                Keyboard.Focus(prior);
            else if (_hasDocument)
                FocusBody();
            else
                StartButton.Focus();
        }, DispatcherPriority.Input);
    }
}

internal partial class SettingsWindow : Window
{
    private enum Section { General, Reading, Privacy, About }
    private readonly App _host;
    private readonly List<RadioButton> _tabs = [];
    private readonly List<Glyph> _symbols = [];
    private ReaderWindow _reader = null!;
    private Section _section;
    private HoldButton? _preview;
    private bool _small, _narrow;
    private Options _last;
    private bool _licenses;
    private Action? _privacyStatus;
    private Action? _sync;
    private bool _closing;

    internal SettingsWindow(App host)
    {
        _host = host;
        _last = host.Settings;
        InitializeComponent();
        host.Appearance.Watch(this);
        SizeChanged += (_, _) =>
        {
            var small = ActualWidth < 500;
            var narrow = ActualWidth < 548;
            if (_reader == null || ActualWidth <= 1)
                return;
            if (_small != small || _narrow != narrow)
            {
                _small = small;
                _narrow = narrow;
                Populate(keepFocus: true);
            }
            AdjustHeader();
        };
        host.SettingsChanged += Changed;
        host.Preferences.StorageChanged += UpdateStorage;
        RetrySave.Click += async (_, _) =>
        {
            if (host.Preferences.CanRetry) host.Preferences.Retry();
            else if (await host.Preferences.Reload() is { } loaded)
            {
                host.ApplyOptions(loaded);
                if (!_closing) _sync?.Invoke();
            }
        };
        host.PrivacyChanged += PrivateDataChanged;
        host.ApplicationIconsChanged += IconChanged;
        PreviewKeyDown += (_, e) =>
        {
            if (Prompt.Handle(e)) return;
            if (e.Key == Key.Escape && _preview?.Held == true)
            {
                _preview.Cancel();
                e.Handled = true;
            }
            if (e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                Close();
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.Handled || e.Key != Key.Escape)
                return;
            e.Handled = true;
            if (_licenses)
                SelectPage(Section.About);
            else
                Close();
        };
        Closing += (_, _) => { _closing = true; _preview?.Cancel(); };
        Closed += (_, _) =>
        {
            _closing = true;
            _preview?.Cancel();
            host.SettingsChanged -= Changed;
            host.Preferences.StorageChanged -= UpdateStorage;
            host.PrivacyChanged -= PrivateDataChanged;
            host.ApplicationIconsChanged -= IconChanged;
            _reader.DetachSettings(true);
        };
    }

    internal void Present(ReaderWindow source, bool about)
    {
        Prompt.Cancel();
        if (_reader != source)
        {
            _preview?.Cancel();
            _reader?.DetachSettings(false);
            Owner = _reader = source;
            source.AttachSettings();
            var work = WindowPlacement.WorkArea(source);
            var area = source.WindowState == WindowState.Maximized
                ? work : new Rect(source.Left, source.Top, source.ActualWidth, source.ActualHeight);
            var target = WindowPlacement.Fit(work, area, 612, 532);
            Width = target.Width;
            Height = target.Height;
            Left = target.Left;
            Top = target.Top;
            _small = Width < 500;
            _narrow = Width < 548;
        }
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        SetTabs();
        SelectPage(about ? Section.About : _section);
        if (!IsVisible)
            Show();
        Activate();
        _tabs[(int)_section].Focus();
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    private void Changed()
    {
        var previous = _last;
        _last = _host.Settings;
        if (previous.Language != _last.Language)
        {
            Prompt.Cancel();
            SetTabs();
            Populate(keepFocus: true);
        }
        else
            _sync?.Invoke();
    }

    private void IconChanged() => _sync?.Invoke();

    private void PrivateDataChanged() => _privacyStatus?.Invoke();

    private void UpdateStorage()
    {
        var preferences = _host.Preferences;
        if (!preferences.Unavailable)
        {
            if (RetrySave.IsKeyboardFocused && IsActive && !Prompt.Showing && _tabs.Count != 0)
                _tabs[(int)_section].Focus();
            StorageWarning.Visibility = Visibility.Collapsed;
            return;
        }
        RetrySave.Visibility = preferences.CanRetry || preferences.NeedsReload ? Visibility.Visible : Visibility.Collapsed;
        RetrySave.Content = T("重试", "Retry");
        StorageMessage.Text = preferences.CanRetry
            ? T("未能保存偏好。下次启动时仍会使用原设置。",
                "Couldn’t save preferences. Previous settings will apply on restart.")
            : T("无法读取偏好，已暂停远图。重试将重新载入已保存的设置。",
                "Images paused. Retry to reload saved preferences.");
        StorageWarning.Visibility = Visibility.Visible;
        if (IsVisible && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(StorageMessage)
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void SetTabs()
    {
        UpdateStorage();
        Title = T("设置", "Settings") + " — Glancy";
        Heading.Text = T("设置", "Settings");
        Done.ToolTip = T("关闭", "Close");
        AutomationProperties.SetName(Done, (string)Done.ToolTip);
        _tabs.Clear();
        _symbols.Clear();
        Tabs.Children.Clear();
        var names = new[] { T("通用", "General"), T("阅读", "Reading"), T("隐私", "Privacy"), T("关于", "About") };
        var symbols = new[] { "gear", "book", "shield", "info" };
        var choices = LayoutEditor.Choices(Heading.Text, names, index => SelectPage((Section)index));
        for (int i = 0; i < choices.Length; ++i)
        {
            var option = choices[i];
            option.Style = (Style)FindResource("SectionTab");
            option.IsChecked = i == (int)_section;
            var icon = new Glyph(symbols[i], 17) { Margin = new Thickness(0, 0, 7, 0) };
            option.Content = Row(icon, new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center });
            _tabs.Add(option);
            _symbols.Add(icon);
            Tabs.Children.Add(option);
        }
        AdjustHeader();
    }

    private void AdjustHeader()
    {
        var available = ActualWidth > 0 ? ActualWidth : Width;
        var compact = available < (English ? 568 : 440);
        Header.Height = ActualHeight is > 0 and < 490 ? 51 : 63;
        Heading.Visibility = available < (English ? 605 : 486) ? Visibility.Collapsed : Visibility.Visible;
        PageBody.Margin = _small ? new Thickness(13, 4, 13, 15) : new Thickness(22, 6, 22, 19);
        var space = Math.Min(English ? 100 : 77, (available - 96) / 4 - 4);
        for (int i = 0; i < _tabs.Count; ++i)
        {
            _symbols[i].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            _tabs[i].Width = space;
            _tabs[i].FontSize = compact ? 12 : 13.5;
        }
    }

    private void SelectPage(Section section)
    {
        _licenses = false;
        _confirmAgain = null;
        _section = section;
        _tabs[(int)section].IsChecked = true;
        Populate();
        Scroll.ScrollToTop();
        _tabs[(int)section].Focus();
    }

    private void Populate(bool keepFocus = false)
    {
        var old = keepFocus && Keyboard.FocusedElement is FrameworkElement element ? element.Name : "";
        _preview?.Cancel();
        _preview = null;
        _privacyStatus = _sync = null;
        PageBody.Children.Clear();
        if (_licenses)
            LicensePage();
        else switch (_section)
        {
            case Section.General: General(); break;
            case Section.Reading: ReadingPage(); break;
            case Section.Privacy: Privacy(); break;
            case Section.About: About(); break;
        }
        _sync?.Invoke();
        _privacyStatus?.Invoke();
        if (keepFocus)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsActive || _closing || Prompt.Showing)
                    return;
                if (old.Length > 0 && Named(PageBody, old) is { } field)
                    field.Focus();
                else if (!PageBody.IsKeyboardFocusWithin)
                    _tabs[(int)_section].Focus();
            }, DispatcherPriority.Input);
        }

        static FrameworkElement? Named(DependencyObject node, string name)
        {
            if (node is FrameworkElement candidate && candidate.Name == name)
                return candidate;
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                if (Named(child, name) is { } found)
                    return found;
            return null;
        }
    }

    private static TextBlock Description(string text, double size = 12.3)
    {
        var label = Label(text, size, "MutedBrush");
        label.TextWrapping = TextWrapping.Wrap;
        label.LineHeight = size * 1.55;
        return label;
    }

    private void TitleRow(string label, UIElement? action = null)
    {
        var row = Pair(Label(label, 13, bold: true), action ?? new Border(), 24);
        row.Margin = new Thickness(3, PageBody.Children.Count == 0 ? 0 : 17, 3, 7);
        PageBody.Children.Add(row);
    }

    private void Hint(string text)
    {
        var tip = Description(text);
        tip.Margin = new Thickness(3, 8, 3, 0);
        PageBody.Children.Add(tip);
    }

    private void Card(params UIElement[] rows)
    {
        var stack = new StackPanel();
        foreach (var row in rows)
        {
            if (stack.Children.Count != 0)
                stack.Children.Add(Ui.Divider(0));
            stack.Children.Add(row);
        }
        var tile = new Border
        {
            CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Padding = new Thickness(_small ? 11 : 16, 0, _small ? 11 : 16, 0), Child = stack
        };
        tile.SetResourceReference(Border.BackgroundProperty, "SettingsTileBrush");
        tile.SetResourceReference(Border.BorderBrushProperty, "SettingsEdgeBrush");
        PageBody.Children.Add(tile);
    }

    private static DockPanel Field(UIElement text, UIElement control, double height = 54)
    {
        var panel = Pair(text, control);
        panel.MinHeight = height;
        return panel;
    }

    private static Button Command(string caption, Action? action = null)
    {
        var button = Ui.Button(caption, caption, action);
        button.SetResourceReference(Control.BorderBrushProperty, "SettingsControlBrush");
        button.SetResourceReference(Control.BackgroundProperty, "SettingsButtonBrush");
        button.Padding = new Thickness(12, 0, 12, 0);
        button.Height = 30;
        return button;
    }

    private CheckBox Switch(string label, string help, Action<bool>? changed = null)
    {
        var box = new CheckBox { Style = (Style)FindResource("Switch") };
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetHelpText(box, help);
        if (changed != null)
            box.Click += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private static DockPanel DescriptionRow(string caption, string help, CheckBox box)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 10, 10, 10) };
        var label = Label(caption);
        label.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(label);
        var detail = Description(help);
        detail.Margin = new Thickness(0, 3, 0, 0);
        text.Children.Add(detail);
        return Field(text, box, 60);
    }
}
