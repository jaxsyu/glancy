using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly ReaderAppearance _appearance;
    private string _fileName = string.Empty;
    private WeakReference<IInputElement>? _beforeMenu;
    private ContextMenu? _menu;

    internal void ShowLoading()
    {
        OpenSurface.Visibility = Visibility.Collapsed;
        LoadingLabel.Visibility = Visibility.Visible;
    }

    private void ShowDocumentHeader(string name)
    {
        _menu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        LoadingLabel.Visibility = OpenSurface.Visibility = Visibility.Collapsed;
        DocumentBar.Visibility = Visibility.Visible;
        _fileName = name;
        AutomationProperties.SetName(this, name + " — Glancy");
        AutomationProperties.SetName(FileButton, name + "，查看文件路径");
        TitleLabel.ToolTip = null;
        FileButton.ToolTip = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap };
        FitHeader();
    }

    private void OnBarSizeChanged(object sender, SizeChangedEventArgs e) => FitHeader();

    private void FitHeader()
    {
        if (BarContent.ActualWidth <= 0 || _fileName.Length == 0)
            return;

        var dpi = VisualTreeHelper.GetDpi(TitleLabel).PixelsPerDip;
        var face = new Typeface(TitleLabel.FontFamily, TitleLabel.FontStyle,
            TitleLabel.FontWeight, TitleLabel.FontStretch);
        double Measure(string value) => new FormattedText(value, CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, face, TitleLabel.FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace;
        static double Slot(FrameworkElement element) => element.Width + element.Margin.Left + element.Margin.Right;

        // Leave space for the title padding, stroke and gap to the action group.
        var room = BarContent.ActualWidth - Slot(PageIcon) - Slot(MoreButton)
            - FileButton.Padding.Left - FileButton.Padding.Right - 14;
        var reserve = Math.Clamp(Math.Ceiling(Measure(_fileName)), 180, 254);
        void Arrange(Button button)
        {
            var fits = room >= reserve + Slot(button);
            if (!fits && button.IsKeyboardFocused)
                MoreButton.Focus();
            button.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
            if (fits)
                room -= Slot(button);
        }

        Arrange(AppearanceButton);
        Arrange(OpenButton);
        TitleLabel.Text = FileNameLabel.Fit(_fileName, Math.Floor(room), Measure);
    }

    private void RememberMenuFocus(object sender, MouseButtonEventArgs e)
    {
        // A mouse press focuses a Button before Click. Give the native menu
        // the original focus owner, including an embedded wide-block viewer.
        _beforeMenu = Keyboard.FocusedElement is { } focused ? new WeakReference<IInputElement>(focused) : null;
    }

    private void ShowMenu(Button trigger, ContextMenu menu)
    {
        if (InputManager.Current.MostRecentInputDevice is MouseDevice &&
            _beforeMenu != null && _beforeMenu.TryGetTarget(out var previous) && IsVisibleHere(previous))
            Keyboard.Focus(previous);
        _beforeMenu = null;

        var origin = Keyboard.FocusedElement ?? trigger;
        _menu = menu;
        menu.Style = (Style)FindResource("Flyout");
        menu.PlacementTarget = trigger;
        menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, _) =>
        {
            var x = trigger == FileButton ? 0 : target.Width - popup.Width;
            return new[]
            {
                new CustomPopupPlacement(new Point(x, target.Height + 5), PopupPrimaryAxis.Horizontal),
                new CustomPopupPlacement(new Point(x, -popup.Height - 5), PopupPrimaryAxis.Horizontal),
            };
        };
        menu.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
            {
                args.Handled = true;
                menu.IsOpen = false;
            }
        };
        menu.Closed += (_, _) =>
        {
            if (_menu != menu)
                return;
            _menu = null;
            if (IsActive && IsVisibleHere(origin) && (Keyboard.FocusedElement == null ||
                Keyboard.FocusedElement == trigger || menu.IsKeyboardFocusWithin))
                Keyboard.Focus(origin);
        };
        menu.IsOpen = true;
    }

    private bool IsVisibleHere(IInputElement input) =>
        input is UIElement { IsVisible: true, IsEnabled: true } element && Window.GetWindow(element) == this;

    private void ShowAppearanceMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        AddAppearanceChoices(menu);
        ShowMenu((Button)sender, menu);
    }

    private void AddAppearanceChoices(ContextMenu menu)
    {
        void Add(string title, AppearanceChoice choice)
        {
            var item = new MenuItem { Header = title, IsCheckable = true, IsChecked = _appearance.Choice == choice };
            item.Click += (_, _) => _appearance.Choose(choice);
            menu.Items.Add(item);
        }
        Add("跟随系统", AppearanceChoice.System);
        Add("浅色", AppearanceChoice.Light);
        Add("暖白", AppearanceChoice.Warm);
        Add("深色", AppearanceChoice.Dark);
    }

    private void ShowMoreMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        if (!OpenButton.IsVisible)
            menu.Items.Add(new MenuItem { Header = "打开文件…", CommandTarget = this,
                Command = ApplicationCommands.Open, InputGestureText = "Ctrl+O" });
        menu.Items.Add(new MenuItem { Header = "重新读取", CommandTarget = this,
            Command = NavigationCommands.Refresh, InputGestureText = "F5" });
        menu.Items.Add(CopyPathItem());
        if (!AppearanceButton.IsVisible)
            AddAppearanceChoices(menu);
        ShowMenu(MoreButton, menu);
    }

    private void ShowFileMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { MaxHeight = Math.Max(140, ActualHeight - 120) };
        var path = new TextBlock
        {
            Text = _documentPath,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = Math.Clamp(BarContent.ActualWidth - 100, 120, 300),
        };
        menu.Items.Add(new MenuItem { Header = path, Focusable = false, StaysOpenOnClick = true });
        menu.Items.Add(CopyPathItem());
        ShowMenu(FileButton, menu);
    }

    private MenuItem CopyPathItem()
    {
        var item = new MenuItem { Header = "复制完整路径" };
        item.Click += (_, _) =>
        {
            if (_documentPath == null)
                return;
            try
            {
                Clipboard.SetText(_documentPath);
            }
            catch (ExternalException)
            {
                ShowFeedback("未能复制路径，请重试。");
            }
        };
        return item;
    }
}
