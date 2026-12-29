using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Shell;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly ReaderAppearance _appearance;
    private string _fileName = string.Empty;
    private WeakReference<IInputElement>? _beforeMenu;
    private ContextMenu? _menu;

    private bool _focusMode;
    private readonly WindowChrome _frame = new()
    {
        ResizeBorderThickness = new Thickness(5),
        CaptionHeight = 38, GlassFrameThickness = new Thickness(0),
        CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false,
    };

    private void InitializeChrome()
    {
        WindowChrome.SetWindowChrome(this, _frame);
        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is not HwndSource source)
                return;
            source.AddHook(WindowMessage);
            Closed += (_, _) => source.RemoveHook(WindowMessage);
        };
        StateChanged += (_, _) =>
        {
            UpdateFrameInsets();
            var restored = WindowState == WindowState.Maximized;
            MaxIcon.Symbol = restored ? "restore" : "max";
            MaxButton.ToolTip = restored ? "向下还原" : "最大化";
            AutomationProperties.SetName(MaxButton, (string)MaxButton.ToolTip);
        };
        SizeChanged += (_, _) => UpdateFrameInsets();
        PreviewKeyDown += ShellKey;
        PreviewMouseMove += (_, e) =>
        {
            if (_focusMode)
                ExitFocus.Visibility = e.GetPosition(this).Y < 55 ? Visibility.Visible : Visibility.Collapsed;
        };
        GearButton.IsEnabled = OutlineButton.IsEnabled = FindButton.IsEnabled = false;
        ExternalButton.IsEnabled = ChooseAppButton.IsEnabled = false;
        FitHeader();
    }

    private void UpdateFrameInsets()
    {
        var maximized = WindowState == WindowState.Maximized;
        _frame.ResizeBorderThickness = new Thickness(maximized ? 0 : 5);
        Client.Margin = maximized ? WindowPlacement.ClippedEdges(this) : default;
        FitHeader();
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0119) // WM_GESTURE
        {
            handled = Pinch(lParam);
            return 0;
        }
        if (message is 0x0231 or 0x0214 or 0x02E0 or 0x0232)
            TrackSizing(hwnd, message);
        if (message is not (0x84 or 0x020E))
            return 0;
        var screen = new Point((short)(long)lParam, (short)((long)lParam >> 16));
        if (message == 0x020E) // WM_MOUSEHWHEEL is not routed as WPF MouseWheel.
        {
            if (ReaderView.IsVisible && ReaderHost.IsMouseOver)
                handled = ScrollAcross(ReaderView.PointFromScreen(screen), (short)((long)wParam >> 16));
            return 0;
        }
        // Keep non-client maximize hit testing for the Windows snap menu.
        if (MaxButton.IsVisible && new Rect(MaxButton.RenderSize).Contains(MaxButton.PointFromScreen(screen)))
        {
            handled = true;
            return 9; // HTMAXBUTTON
        }
        return 0;
    }

    private void ShellKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (_dragStart != null || _joining))
        {
            StopDrag();
            ForgetJoined();
            e.Handled = true;
            return;
        }
        if (ZoomKey(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Close();
        }
        else if (_hasDocument && (e.Key == Key.F11 || (_focusMode && e.Key == Key.Escape)))
        {
            e.Handled = true;
            ToggleFocus();
        }
    }

    private void ToggleFocus()
    {
        _focusMode = !_focusMode;
        DocumentBar.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
        ExitFocus.Visibility = Visibility.Collapsed;
        FitHeader();
        ReaderView.Focus();
    }

    private void OnShellAction(object sender, RoutedEventArgs e)
    {
        switch (((Button)sender).Tag)
        {
            case "min": SystemCommands.MinimizeWindow(this); break;
            case "max":
                if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
                else SystemCommands.MaximizeWindow(this);
                break;
            case "close": SystemCommands.CloseWindow(this); break;
            case "focus": ToggleFocus(); break;
        }
    }

    private void OnFilesOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop, false)
            ? DragDropEffects.Copy & e.AllowedEffects : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFilesDropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop, false) is string[] { Length: > 0 } files)
            Host.OpenDocuments(files, this);
        else
            ShowFeedback("请拖入本地文档。");
    }

    internal void ShowLoading()
    {
        if (OpenSurface.Visibility == Visibility.Visible && WindowState == WindowState.Normal)
        {
            var area = WindowPlacement.WorkArea(this);
            var original = IsVisible ? new Rect(Left, Top, ActualWidth, ActualHeight) : area;
            var bounds = WindowPlacement.Fit(area, original, Host.Settings.WindowWidth, Host.Settings.WindowHeight);
            if (IsVisible)
            {
                Left = bounds.Left;
                Top = bounds.Top;
            }
            Width = bounds.Width;
            Height = bounds.Height;
        }
        OpenSurface.Visibility = Visibility.Collapsed;
        LoadingLabel.Visibility = Visibility.Visible;
    }

    private void ShowDocumentHeader(string name)
    {
        _menu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        LoadingLabel.Visibility = OpenSurface.Visibility = Visibility.Collapsed;
        _fileName = name;
        AutomationProperties.SetName(this, name + " — Glancy");
        AutomationProperties.SetName(FileButton, name + "，查看文件路径");
        FileButton.ToolTip = new TextBlock { Text = name, MaxWidth = 480, TextWrapping = TextWrapping.Wrap };
        FitHeader();
    }

    private void OnBarSizeChanged(object sender, SizeChangedEventArgs e) => FitHeader();

    private void FitHeader()
    {
        var width = BarContent.ActualWidth > 0 ? BarContent.ActualWidth : Width;
        var layout = TitleLayout.For(width, pdf: false, empty: !_hasDocument);
        DocumentBar.Height = layout.Height;
        _frame.CaptionHeight = _focusMode ? 0 :
            layout.Height + Client.Margin.Top - _frame.ResizeBorderThickness.Top;
        static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
        BrandTitle.Visibility = GearButton.Visibility = Show(!_hasDocument);
        LeadingTools.Visibility = Tools.Visibility = Show(_hasDocument);
        MinButton.Width = MaxButton.Width = CloseButton.Width = layout.SystemWidth;
        CaptionRule.Visibility = Show(layout.Divider);
        if ((!layout.Find && FindButton.IsKeyboardFocused) ||
            (!layout.External && Handoff.IsKeyboardFocusWithin))
            MoreButton.Focus();
        FileButton.Visibility = Show(layout.Name);
        FileArrow.Visibility = Show(layout.Arrow);
        Handoff.Visibility = Show(layout.External);
        FindButton.Visibility = Show(layout.Find);
        OutlineButton.Visibility = Show(layout.Outline);
        AppearanceButton.Visibility = Show(layout.Scale);
        LeadingTools.Margin = new Thickness(layout.LeftInset, 0, width > 740 ? 5 : 0, 0);
        var square = width <= 555 ? 30 : 34;
        OutlineButton.Width = BackButton.Width = FindButton.Width = MoreButton.Width = square;
        AppearanceButton.Width = square + 2;
        Tools.Margin = new Thickness(0, 0, width <= 415 ? 2 : width > 740 ? 15 : 9, 0);
        if (!layout.Name || _fileName.Length == 0)
            return;
        var dpi = VisualTreeHelper.GetDpi(TitleLabel).PixelsPerDip;
        var face = new Typeface(TitleLabel.FontFamily, TitleLabel.FontStyle,
            TitleLabel.FontWeight, TitleLabel.FontStretch);
        double Measure(string value) => new FormattedText(value, CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, face, TitleLabel.FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace;
        // Use measured slots so additional actions and native button widths
        // never force the file name through the edge of the caption.
        var space = new Size(double.PositiveInfinity, layout.Height);
        LeadingTools.Measure(space);
        Tools.Measure(space);
        SystemButtons.Measure(space);
        var room = width - LeadingTools.DesiredSize.Width - Tools.DesiredSize.Width -
            SystemButtons.DesiredSize.Width - (layout.Arrow ? 19 : 0) - 20;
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
            item.Click += (_, _) => Host.ApplyOptions(Host.Settings with { Theme = choice });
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
        menu.Items.Add(new MenuItem { Header = "打开文件…", CommandTarget = this,
                Command = ApplicationCommands.Open, InputGestureText = "Ctrl+O" });
        menu.Items.Add(new MenuItem { Header = "重新读取", CommandTarget = this,
            Command = NavigationCommands.Refresh, InputGestureText = "F5" });
        var focus = new MenuItem { Header = "专注阅读", InputGestureText = "F11" };
        focus.Click += (_, _) => ToggleFocus();
        menu.Items.Add(focus);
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
