using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private Button? _flyTrigger;
    private IInputElement? _returnFocus;
    private WeakReference<IInputElement>? _resumeAfterFly;
    private HoldButton? _original;
    private Action? _refreshFly;
    private Action? _copyLocation;
    private Fly _fly;
    private enum Fly { None, Menu, Appearance, File, Open, Applications, Scale }

    private void InitializeFlyouts()
    {
        FlyShade.PreviewMouseDown += (_, e) =>
        {
            if (e.OriginalSource != FlyShade)
                return;
            e.Handled = true;
            HideFly();
        };
        FlyShade.PreviewKeyDown += (_, e) =>
        {
            if (e.OriginalSource == FlyShade && e.Key is Key.Up or Key.Down or Key.Tab && FlyScroll.Content is UIElement root)
            {
                root.MoveFocus(new TraversalRequest(e.Key == Key.Up || Keyboard.Modifiers == ModifierKeys.Shift
                    ? FocusNavigationDirection.Last : FocusNavigationDirection.First));
                e.Handled = true;
            }
            else if (_fly == Fly.File && e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!e.IsRepeat) _copyLocation?.Invoke();
            }
            else if (e.Key == Key.Escape && _original?.Held == true)
            {
                _original.Cancel();
                e.Handled = true;
            }
            else if (_fly is Fly.Menu or Fly.Open or Fly.Applications or Fly.Scale)
                Ui.Navigate(e);
        };
        FlyShade.KeyDown += (_, e) =>
        {
            if (!e.Handled && e.Key == Key.Escape)
            {
                e.Handled = true;
                HideFly();
            }
        };
        Deactivated += (_, _) =>
        {
            var prior = _returnFocus;
            HideFly(false);
            if (prior != null && IsVisibleHere(prior))
                _resumeAfterFly = new(prior);
        };
        // Restoring only on activation avoids taking focus back from the
        // app the user just switched to. A new pointer press wins.
        PreviewMouseDown += (_, _) => _resumeAfterFly = null;
        Activated += (_, _) =>
        {
            if (_resumeAfterFly is not { } pending) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (_resumeAfterFly != pending) return;
                _resumeAfterFly = null;
                if (!Alive || !IsActive || _fly != Fly.None || SettingsShade.IsVisible ||
                    Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed)
                    return;
                if (pending.TryGetTarget(out var prior) && IsVisibleHere(prior))
                    Keyboard.Focus(prior);
                else if (_hasDocument) FocusBody();
            }, System.Windows.Threading.DispatcherPriority.Input);
        };
        Closed += (_, _) => HideFly(false);
        FlyBox.SizeChanged += (_, _) => PlaceFly();
        Client.SizeChanged += (_, _) => PlaceFly();
    }

    private void ShowFly(Fly kind, Button trigger, double width, UIElement panel, Thickness padding)
    {
        var origin = _returnFocus ?? Keyboard.FocusedElement ?? trigger;
        if (_fly == Fly.None && InputManager.Current.MostRecentInputDevice is MouseDevice &&
            _beforeMenu != null && _beforeMenu.TryGetTarget(out var before) && IsVisibleHere(before))
            origin = before;
        _beforeMenu = null;
        HideFly(false);
        _fly = kind;
        _returnFocus = origin;
        _flyTrigger = trigger;
        trigger.SetResourceReference(BackgroundProperty, "PressBrush");
        FlyPlate.CornerRadius = new CornerRadius(kind is Fly.File or Fly.Appearance ? 12 : 9);
        FlyBox.Width = width;
        FlyScroll.Padding = padding;
        FlyScroll.Content = panel;
        FlyShade.Visibility = Visibility.Visible;
        PlaceFly();
        FlyScroll.ScrollToTop();
        // Pointer opening leaves the controls unmarked until keyboard
        // navigation begins. Keep copy and Esc routed to this window.
        if (InputManager.Current.MostRecentInputDevice is MouseDevice && IsActive)
            FlyShade.Focus();
        SyncFindLayer();
        Dispatcher.InvokeAsync(() =>
        {
            if (FlyScroll.Content == panel && IsActive && !FlyShade.IsKeyboardFocusWithin)
                FocusFirst(panel);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void PlaceFly()
    {
        if (_flyTrigger == null || Client.ActualWidth < 100 || Client.ActualHeight < 100)
            return;
        FlyBox.MaxHeight = Client.ActualHeight - 68;
        FlyBox.MaxWidth = Client.ActualWidth - 20;
        var owner = _flyTrigger.IsVisible ? _flyTrigger : MoreButton;
        var point = owner.TranslatePoint(new Point(0, owner.ActualHeight), Client);
        var width = Math.Min(FlyBox.Width, FlyBox.MaxWidth);
        var x = _fly == Fly.File ? point.X :
            point.X + owner.ActualWidth - width + (_fly == Fly.Appearance ? 55 : 8);
        var y = point.Y + 6;
        if (owner == StartButton)
        {
            x = (Client.ActualWidth - width) / 2;
            y = (Client.ActualHeight - FlyBox.ActualHeight) / 2;
        }
        // Canvas offsets never constrain the popup's desired size.
        Canvas.SetLeft(FlyBox, Math.Clamp(x, 10, Math.Max(10, Client.ActualWidth - width - 10)));
        Canvas.SetTop(FlyBox, Math.Clamp(y, 8, Math.Max(8, Client.ActualHeight - FlyBox.ActualHeight - 9)));
        _refreshFly?.Invoke();
    }

    private void HideFly(bool restore = true)
    {
        if (_fly == Fly.None)
            return;
        if (_fly == Fly.Applications)
            _externalOperation?.Cancel();
        _original?.Cancel();
        _original = null;
        _refreshFly = null;
        _copyLocation = null;
        _flyTrigger?.ClearValue(BackgroundProperty);
        _flyTrigger = null;
        _fly = Fly.None;
        SyncFindLayer();
        var previous = _returnFocus;
        _returnFocus = null;
        // Move focus before detaching the focused subtree. Otherwise WPF
        // can traverse to the first enabled toolbar item as it disappears.
        if (restore && IsActive)
        {
            bool canRestore = previous != null && IsVisibleHere(previous);
            if (canRestore) Keyboard.Focus(previous);
            // The first focus owner can be the window itself. If the menu
            // still has focus, detaching it can reactivate this reader as
            // WPF repairs keyboard focus during a switch to another window.
            if (!canRestore || FlyShade.IsKeyboardFocusWithin)
            {
                if (_hasDocument) FocusBody();
                else StartButton.Focus();
            }
        }
        FlyShade.Visibility = Visibility.Collapsed;
        FlyScroll.Content = null;
    }

    private bool IsVisibleHere(IInputElement input) =>
        input is UIElement { IsVisible: true, IsEnabled: true } element && Window.GetWindow(element) == this;

    private Button MenuAction(string icon, string label, string keys, Action action, bool close = true)
    {
        FrameworkElement symbol = icon == "type" ?
            new TextBlock
            {
                Text = "Aa", FontSize = 13.5, FontFamily = AppearanceButton.FontFamily,
                FontWeight = AppearanceButton.FontWeight
            } : new Glyph(icon, 16);
        var leading = new Grid { Width = 18, Margin = new Thickness(0, 0, 10, 0), Children = { symbol } };
        var caption = Label(label);
        caption.TextTrimming = TextTrimming.CharacterEllipsis;
        var row = new DockPanel();
        row.Children.Add(leading);
        row.Children.Add(Pair(caption, Label(keys, 12, "MutedBrush")));
        var button = Ui.Button(row, label, () =>
        {
            if (close)
                HideFly();
            action();
        });
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(10, 0, 10, 0);
        button.Height = 35;
        if (keys.Length > 0)
            AutomationProperties.SetAcceleratorKey(button, keys);
        return button;
    }

    private void ShowMoreMenu(object sender, RoutedEventArgs e)
    {
        var menu = new StackPanel();
        menu.Children.Add(MenuAction("folder", T("打开文件…", "Open file…"), "Ctrl + O",
            () => ShowOpenMenu(MoreButton), false));
        if (SourceWindow != null && !BackButton.IsVisible)
            menu.Children.Add(Forward(BackButton, "back", T("返回来源", "Back to source"), ""));
        if (!FileButton.IsVisible)
            menu.Children.Add(MenuAction("doc", T("文件位置", "File location"), "", () => FilePanel(MoreButton), false));
        if (!Handoff.IsVisible)
            menu.Children.Add(Forward(ChooseAppButton, "external", T("用其他应用打开", "Open with…")));
        menu.Children.Add(Divider());
        if (!OutlineButton.IsVisible)
            menu.Children.Add(Forward(OutlineButton, "panel", PdfShown != null ? T("书签", "Bookmarks") : T("目录", "Outline"), "Ctrl + B"));
        if (!FindButton.IsVisible)
            menu.Children.Add(Forward(FindButton, "search", T("查找", "Find"), "Ctrl + F"));
        if (PdfShown != null)
        {
            menu.Children.Add(MenuAction("search", T("缩放", "Zoom"), "", () => PdfScale(MoreButton), false));
            menu.Children.Add(MenuAction("width", T("适合宽度", "Fit width"), "Ctrl + 0", () => ChangeZoom(0)));
            menu.Children.Add(MenuAction("doc", T("跳转到页…", "Go to page…"), "Ctrl + G", GoToPageInput));
        }
        else
        {
            menu.Children.Add(MenuAction("type", T("阅读偏好", "Reading preferences"), "",
                () => AppearancePanel(AppearanceButton.IsVisible ? AppearanceButton : MoreButton), false));
            menu.Children.Add(MenuAction("reset", T("还原字号", "Actual text size"), "Ctrl + 0", () => ZoomTo(100)));
        }
        menu.Children.Add(MenuAction("focus", T("专注阅读", "Focus mode"), "F11", ToggleFocus));
        menu.Children.Add(MenuAction("restart", T("回到开头", "Back to top"), "Home", GoToStart));
        menu.Children.Add(Divider());
        menu.Children.Add(Forward(GearButton, "gear", T("设置", "Settings"), "Ctrl + ,"));
        menu.Children.Add(Forward(GearButton, "info", T("关于 Glancy", "About Glancy"), "", "about"));
        ShowFly(Fly.Menu, MoreButton, 238, menu, new Thickness(5));
    }

    private Button Forward(Button target, string symbol, string text, string keys = "", string? tag = null)
    {
        var item = MenuAction(symbol, text, keys,
            () => ShellAction(tag ?? (string)target.Tag));
        item.IsEnabled = target.IsEnabled;
        return item;
    }

    private void GoToStart()
    {
        FocusBody();
        if (PdfShown != null)
        {
            _pdfView!.Navigate(0);
            return;
        }
        UserIntervened();
        ReadingAction();
        if (Segmented)
        {
            NavigateEdge(false);
            return;
        }
        _documentScroll?.ScrollToTop();
    }

    private void ShowFileMenu(object sender, RoutedEventArgs e) => FilePanel(FileButton);

    internal static (string Text, bool IsName) LocationCopy(TextBox name, TextBox folder,
        IInputElement? focus, string path)
    {
        if (focus == name && name.SelectionLength > 0) return (name.SelectedText, true);
        if (focus == folder && folder.SelectionLength > 0) return (folder.SelectedText, false);
        return (path, false);
    }

    private void FilePanel(Button trigger)
    {
        if (_documentPath is not { } path)
            return;
        var name = Path.GetFileName(path);
        var folder = Path.GetDirectoryName(path) ?? "";
        var panel = new StackPanel();
        (TextBox Field, Action<string> Write) Add(string symbol, string value, string copy, string title, bool first)
        {
            var text = new TextBox
            {
                Text = value, IsReadOnly = true, IsReadOnlyCaretVisible = true,
                Background = Brushes.Transparent, BorderThickness = default, Padding = default,
                TextWrapping = TextWrapping.Wrap, FontSize = 13.5, MinHeight = 23,
                VerticalContentAlignment = VerticalAlignment.Center, FontWeight = first ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(7, 2, 7, 0), VerticalAlignment = VerticalAlignment.Top
            };
            text.SetResourceReference(ForegroundProperty, first ? "InkBrush" : "MutedBrush");
            text.SetResourceReference(TextBox.SelectionBrushProperty, "SelectionBrush");
            AutomationProperties.SetName(text, first ? T("文件名", "File name") : T("所在目录", "Folder"));
            var button = Ui.Icon("copy", title, null);
            var glyph = (Glyph)button.Content;
            button.VerticalAlignment = VerticalAlignment.Top;
            var stamp = 0;
            button.Click += (_, _) => Write(copy);
            async void Write(string content)
            {
                if (_documentPath != path || FlyScroll.Content != panel) return;
                var run = ++stamp;
                glyph.Symbol = "copy";
                if (!Ui.Copy(content))
                {
                    ShowFeedback("复制失败，请重试。", "Could not copy. Try again.");
                    return;
                }
                glyph.Symbol = "check";
                await Task.Delay(1100);
                if (run == stamp)
                    glyph.Symbol = "copy";
            }
            var row = new DockPanel();
            row.Children.Add(new Glyph(symbol, 17) { Margin = new Thickness(0, 5, 0, 0), VerticalAlignment = VerticalAlignment.Top });
            row.Children.Add(Pair(text, button));
            panel.Children.Add(row);
            return (text, Write);
        }
        var fileRow = Add("doc", name, name, T("复制文件名", "Copy file name"), true);
        panel.Children.Add(Divider(9));
        var folderRow = Add("folder", folder, path, T("复制完整路径", "Copy full path"), false);
        ShowFly(Fly.File, trigger, 342, panel, new Thickness(15));
        _copyLocation = () =>
        {
            var (text, isName) = LocationCopy(fileRow.Field, folderRow.Field, Keyboard.FocusedElement, path);
            (isName ? fileRow : folderRow).Write(text);
        };
    }

    private void StartOpen(object sender, RoutedEventArgs e) => ShowOpenMenu(StartButton);

    private void ShowOpenMenu(Button trigger, bool refresh = false)
    {
        var recents = Host.Recents;
        var panel = new StackPanel();
        panel.Children.Add(MenuAction("folder", T("从电脑选择…", "Choose files…"), "Ctrl + O",
            () => ApplicationCommands.Open.Execute(null, this)));
        if (recents.Busy)
        {
            panel.Children.Add(Divider());
            panel.Children.Add(Label(T("正在更新最近文档…", "Updating recent files…"), 12, "MutedBrush"));
            ShowFly(Fly.Open, trigger, 342, panel, new Thickness(6));
            _ = UpdateRecents(recents.Pending);
            return;
        }
        if (recents.Fault != DataFault.None)
        {
            panel.Children.Add(Divider());
            panel.Children.Add(MenuAction("restart", recents.Action switch
            {
                StoreAction.Save => T("最近文档未保存，重试", "Retry saving recent files"),
                StoreAction.Clear => T("最近文档未清空，重试", "Retry clearing recent files"),
                _ when recents.CanRestart => T("重试读取 · 可在隐私设置恢复", "Retry · Recovery in Privacy"),
                _ => T("最近文档无法读取，重试", "Retry loading recent files")
            }, "",
                () => _ = UpdateRecents(recents.Retry()), false));
        }
        else if (recents.Value.Items.Length > 0)
        {
            panel.Children.Add(Divider());
            var clear = ActionText(T("清空", "Clear"), async () =>
            {
                var shown = recents.Value;
                var generation = recents.Generation;
                if (!await Prompt.ClearRecent() || !Alive) return;
                if (recents.EditIfCurrent(shown, generation, list => list.Clear()) is { } edit)
                    await UpdateRecents(edit);
                else
                {
                    if (FlyScroll.Content == panel) ShowOpenMenu(trigger, refresh: true);
                    ShowFeedback("记录已变化，请重新确认。", "Records changed. Please confirm again.");
                }
            });
            var heading = Label(T("最近文档", "Recent files"), 12, "MutedBrush", true);
            heading.Margin = new Thickness(10, 0, 0, 0);
            panel.Children.Add(Pair(heading, clear, 29));
            foreach (var entry in recents.Value.Items)
            {
                var path = entry.Path;
                var name = Label(Path.GetFileName(path), 13.5, "InkBrush", true);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var location = Label(Path.GetDirectoryName(path) ?? "", 11.5, "MutedBrush");
                location.TextTrimming = TextTrimming.CharacterEllipsis;
                var file = Ui.Button(new StackPanel { Children = { name, location } }, path, () =>
                {
                    HideFly();
                    _ = OpenRecent(entry);
                });
                file.Height = 46;
                file.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                file.ToolTip = path;
                file.Padding = new Thickness(10, 0, 4, 0);
                var remove = Ui.Icon("x", T("从最近文档移除 ", "Remove from recent files ") + Path.GetFileName(path),
                    () => _ = UpdateRecents(Host.RemoveRecent(path)), 14);
                panel.Children.Add(Pair(file, remove, 46));
            }
        }
        else if (!refresh && trigger == StartButton)
        {
            HideFly();
            ApplicationCommands.Open.Execute(null, this);
            return;
        }
        ShowFly(Fly.Open, trigger, 342, panel, new Thickness(6));

        async Task UpdateRecents(Task operation)
        {
            await operation;
            if (Alive && FlyScroll.Content == panel)
                ShowOpenMenu(trigger, refresh: true);
            else if (Alive && recents.Fault != DataFault.None)
                ShowFeedback("最近文档未能更新，请在设置中重试。", "Recent files did not update. Retry in Settings.");
        }
    }
}
