using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly ReaderAppearance _appearance;
    private string _fileName = string.Empty, _headerLabel = string.Empty;
    private int _headerDifference = -1;
    private WeakReference<IInputElement>? _beforeMenu;

    private const string FocusHint = "按 Esc 退出专注阅读";
    private bool _focusMode, _snapHover, _snapPress;
    private DispatcherTimer? _dimExit;
    private long _dimAt;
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
        MaxButton.PreviewGotKeyboardFocus += (_, e) =>
        {
            // Native caption clicks leave the current editor or reading
            // surface focused. Keyboard traversal still reaches the button.
            if (_snapPress) e.Handled = true;
        };
        Deactivated += (_, _) => ClearSnapHover();
        StateChanged += (_, _) =>
        {
            ClearSnapHover();
            UpdateFrameInsets();
            var restored = WindowState == WindowState.Maximized;
            MaxIcon.Symbol = restored ? "restore" : "max";
            MaxButton.ToolTip = restored ? Ui.T("向下还原", "Restore") : Ui.T("最大化", "Maximize");
            AutomationProperties.SetName(MaxButton, (string)MaxButton.ToolTip);
        };
        SizeChanged += (_, _) => UpdateFrameInsets();
        InitializeFlyouts();
        PreviewKeyDown += ShellKey;
        SettingsShade.MouseDown += (_, e) =>
        {
            e.Handled = true;
            OwnedWindows.OfType<SettingsWindow>().FirstOrDefault()?.Activate();
        };
        PreviewMouseMove += (_, _) =>
        {
            if (!_focusMode || !ExitFocus.IsVisible) return;
            _dimAt = Environment.TickCount64 + 1600;
            if (_dimExit != null) return;
            ExitFocus.Opacity = 1;
            _dimExit = new DispatcherTimer(TimeSpan.FromMilliseconds(1600),
                DispatcherPriority.Background, OnDimExit, Dispatcher);
        };
        Closed += (_, _) => StopDimExit();
        HookOutline();
        HookHandoff();
        FitHeader();
    }

    private void UpdateFrameInsets()
    {
        var maximized = WindowState == WindowState.Maximized;
        _frame.ResizeBorderThickness = new Thickness(maximized ? 0 : 5);
        Client.Margin = maximized ? WindowPlacement.ClippedEdges(this) : default;
        FitHeader();
    }

    private void ClearSnapHover()
    {
        if (!_snapHover) return;
        _snapHover = false;
        MaxButton.ClearValue(BackgroundProperty);
    }

    internal static bool RouteInitialWheel(UIElement window, UIElement reader, Point at, int delta)
    {
        if (delta == 0 || window.InputHitTest(at) is not { } target ||
            target != reader.InputHitTest(window.TranslatePoint(at, reader))) return false;
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = Mouse.PreviewMouseWheelEvent
        };
        target.RaiseEvent(wheel);
        return wheel.Handled;
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        // HTMAXBUTTON receives non-client motion instead of WPF MouseEnter.
        if (message == 0xA0 && wParam == 9) // WM_NCMOUSEMOVE
        {
            if (!_snapHover && WindowPlacement.TrackCaptionLeave(hwnd))
            {
                _snapHover = true;
                MaxButton.SetResourceReference(BackgroundProperty, "HoverBrush");
            }
        }
        else if (_snapHover && message is 0xA0 or 0x2A2 or 0x200) // other caption, leave, client move
            ClearSnapHover();
        if (message == 0x0119) // WM_GESTURE
        {
            handled = Pinch(lParam);
            return 0;
        }
        if (message is 0x0231 or 0x0214 or 0x02E0 or 0x0232)
            TrackSizing(hwnd, message);
        // HTMAXBUTTON enables the Windows snap menu. DefWindowProc would
        // track a different (standard caption) rectangle on mouse down.
        bool press = wParam == 9 && message is 0xA1 or 0xA3; // WM_NCLBUTTONDOWN / DBLCLK
        if (!press && message is not (0x84 or 0x020A or 0x020E))
            return 0;
        var screen = new Point((short)(long)lParam, (short)((long)lParam >> 16));
        if (message == 0x020A) // WM_MOUSEWHEEL
        {
            // A wheel doesn't activate WPF's mouse source. With a stationary
            // pointer the first wheel over a new window may precede any move.
            // Leave normal routing, gestures and non-document controls alone.
            if (!handled && !ReaderHost.IsMouseOver && ReaderHost.IsVisible && IsEnabled &&
                (_hasDocument || PdfShown != null) && !Prompt.Showing && _fly == Fly.None &&
                (ushort)(long)wParam == 0 && Keyboard.Modifiers == ModifierKeys.None &&
                Mouse.Captured == null && WindowPlacement.OwnsPoint(hwnd, screen))
                handled = RouteInitialWheel(this, ReaderHost, PointFromScreen(screen), (short)((long)wParam >> 16));
            return 0;
        }
        if (message == 0x020E) // WM_MOUSEHWHEEL is not routed as WPF MouseWheel.
        {
            if (PdfShown != null && ReaderHost.IsMouseOver && _pdfView!.ExtentWidth > _pdfView.ViewportWidth)
            {
                _pdfView.SetHorizontalOffset(_pdfView.HorizontalOffset + (short)((long)wParam >> 16));
                handled = true;
            }
            else if (ReaderView.IsVisible && ReaderHost.IsMouseOver)
            {
                var point = ReaderView.PointFromScreen(screen);
                int amount = (short)((long)wParam >> 16);
                handled = (_diagrams != null && DiagramView.From(ReaderView.InputHitTest(point))?.Canvas.Across(amount) == true)
                    || ScrollAcross(point, amount);
            }
            return 0;
        }
        bool hit = !Prompt.Showing && _fly == Fly.None && MaxButton.IsVisible && MaxButton.IsEnabled &&
            WindowPlacement.InButton(MaxButton.PointFromScreen(screen), MaxButton.RenderSize);
        if (press)
        {
            handled = true;
            if (hit && !_snapPress)
            {
                _snapPress = true;
                try { WindowPlacement.PressButton(hwnd, screen); }
                finally { _snapPress = false; }
            }
            return 0;
        }
        if (!hit) return 0;
        handled = true;
        return 9; // HTMAXBUTTON
    }

    private void ShellKey(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat && e.Key is Key.Escape or Key.F11)
        {
            e.Handled = true;
            return;
        }
        if (Prompt.Handle(e)) return;
        if (e.Key == Key.ImeProcessed || _composing && Query.IsKeyboardFocused)
            return;
        if (_fly != Fly.None)
        {
            if (e.Key == Key.Escape)
                return;
            if (e.Key == Key.F11 || e.Key == Key.F5 || (Keyboard.Modifiers == ModifierKeys.Control &&
                e.Key is Key.O or Key.F or Key.B or Key.OemComma or Key.R))
                HideFly();
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_fly == Fly.None && ReaderHost.IsKeyboardFocusWithin &&
            (key == Key.Apps || key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) &&
            (_reading != null || PdfShown?.Book.CanCopy == true))
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenCopyMenu(keyboard: true);
            return;
        }
        if (PageKey(e) || FindKey(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && (_dragStart != null || _joining))
        {
            StopDrag();
            ForgetJoined();
            e.Handled = true;
            return;
        }
        if (_hasDocument && e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            ToggleOutline();
            return;
        }
        if (e.Key == Key.Escape && _overlay)
        {
            e.Handled = true;
            ToggleOutline();
            return;
        }
        if (e.Key == Key.Escape && Sidebar.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            FocusBody();
            return;
        }
        if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Host.ShowSettings(this, false);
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
        ArrangeOutline();
        DocumentBar.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
        StopDimExit();
        FitHeader();
        FocusBody();
        if (_focusMode && FeedbackBar.Visibility != Visibility.Visible)
            ShowFeedback(FocusHint, "Press Esc to leave focus mode", 2200);
        else if (!_focusMode && _feedback == FocusHint)
            HideFeedback();
    }

    private void SyncExitFocus() =>
        ExitFocus.Visibility = _focusMode && (!Finding || Finder.VerticalAlignment == VerticalAlignment.Bottom)
            ? Visibility.Visible : Visibility.Collapsed;

    private void OnDimExit(object? sender, EventArgs e)
    {
        if (_dimExit == null) return;
        long remaining = _dimAt - Environment.TickCount64;
        if (remaining > 0) _dimExit.Interval = TimeSpan.FromMilliseconds(remaining);
        else StopDimExit();
    }

    private void StopDimExit()
    {
        _dimExit?.Stop();
        _dimExit = null;
        ExitFocus.ClearValue(OpacityProperty);
    }

    private void OnShellAction(object sender, RoutedEventArgs e) => ShellAction((string)((Button)sender).Tag);

    private void ShellAction(string action)
    {
        switch (action)
        {
            case "find":
                if (!Finding) OpenFind(false);
                else if (_overlay)
                {
                    ToggleOutline();
                    Query.Focus();
                }
                else CloseFind();
                break;
            case "back": ReturnToSource(); break;
            case "outline": ToggleOutline(); break;
            case "external": External(false); break;
            case "choose": External(true); break;
            case "retry-external": External(true, retry: true); break;
            case "settings": Host.ShowSettings(this, false); break;
            case "about": Host.ShowSettings(this, true); break;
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
        e.Effects = !Prompt.Showing && e.Data.GetDataPresent(DataFormats.FileDrop, false)
            ? DragDropEffects.Copy & e.AllowedEffects : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFilesDropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (Prompt.Showing) return;
        if ((e.AllowedEffects & DragDropEffects.Copy) != 0 &&
            e.Data.GetData(DataFormats.FileDrop, false) is string[] { Length: > 0 } files)
        {
            e.Effects = DragDropEffects.Copy;
            HideFly();
            Host.OpenDocuments(files, this);
        }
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
        if (name != _fileName)
            HideFly();
        LoadingLabel.Visibility = OpenSurface.Visibility = Visibility.Collapsed;
        _fileName = name;
        _headerLabel = "";
        UpdateHandler();
        if (_documentPath != null)
            Host.RestoreHandler(Files.Handoff.Pdf(_documentPath));
        // UpdateCaptions assigns both native and visible labels together.
    }

    private void OnBarSizeChanged(object sender, SizeChangedEventArgs e) => FitHeader();

    private void FitHeader()
    {
        var width = BarContent.ActualWidth > 0 ? BarContent.ActualWidth : Width;
        bool pdf = PdfShown != null;
        var layout = TitleLayout.For(width, pdf, empty: !_hasDocument);
        Finder.MaxWidth = Math.Max(0, width - 24);
        DocumentBar.Height = layout.Height;
        DockFinder(Finder.VerticalAlignment == VerticalAlignment.Bottom);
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
        BackButton.Visibility = Show(_hasDocument && SourceWindow != null && (!pdf || width > 430));
        OutlineButton.Visibility = Show(layout.Outline);
        AppearanceButton.Visibility = Show(!pdf && layout.Scale);
        if ((!layout.Scale && ScaleButton.IsKeyboardFocused) || (!layout.Outline && OutlineButton.IsKeyboardFocused) ||
            (!layout.Name && FileButton.IsKeyboardFocused))
            MoreButton.Focus();
        ScaleButton.Visibility = Show(pdf && layout.Scale);
        PageTools.Visibility = Show(pdf);
        HandoffDivider.Margin = pdf ? new Thickness(8, 0, 9, 0) : new Thickness(13, 0, 13, 0);
        if (PdfShown is { } display)
        {
            int digits = display.Pages.Count.ToString().Length;
            PageCount.Margin = width > 850 ? new Thickness(5, 0, 3, 0) : new Thickness(3, 0, 2, 0);
            PageInput.Width = Math.Max(width <= 430 ? 29 : 34, 12 + 8 * digits);
            PreviousPage.Width = NextPage.Width = width <= 430 ? 22 : 26;
            PageTools.Margin = new Thickness(0, 0, width <= 430 ? 3 : 10, 0);
        }
        LeadingTools.Margin = new Thickness(layout.LeftInset, 0, width > 740 ? 5 : 0, 0);
        var square = width <= 555 ? 30 : 34;
        OutlineButton.Width = BackButton.Width = FindButton.Width = MoreButton.Width = square;
        AppearanceButton.Width = square + 2;
        FindButton.Margin = width > 740 ? new Thickness(2, 0, 2, 0) : default;
        Tools.Margin = new Thickness(0, 0, width <= 415 ? 2 : width > 740 ? 20 : 9, 0);
        if (!layout.Name || _headerLabel.Length == 0)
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
        TitleLabel.Text = FileNameLabel.Fit(_headerLabel, Math.Floor(room), Measure, _headerDifference);
    }

    private void RememberMenuFocus(object sender, MouseButtonEventArgs e)
    {
        // A mouse press focuses a Button before Click. Give the native menu
        // the original focus owner, including an embedded wide-block viewer.
        _beforeMenu = Keyboard.FocusedElement is { } focused ? new WeakReference<IInputElement>(focused) : null;
    }
}
