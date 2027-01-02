using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

internal partial class SettingsWindow
{
    private Button Picker(string name, string caption)
    {
        var value = Label(caption, 13);
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        var item = Pair(value, new Glyph("down", 14));
        var button = Command("");
        button.Content = item;
        button.Width = _small ? 146 : 196;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(11, 0, 10, 0);
        AutomationProperties.SetName(button, name + " " + caption);
        return button;
    }

    private void General()
    {
        var options = _host.Settings;
        var title = T("外观", "Appearance");
        var names = new[] { T("跟随系统", "System"), T("浅色", "Light"), T("暖白", "Warm"), T("深色", "Dark") };
        var choices = LayoutEditor.Choices(title, names, i => _host.ApplyOptions(_host.Settings with { Theme = (AppearanceChoice)i }));
        for (int i = 0; i < choices.Length; i++)
        {
            var choice = choices[i];
            choice.Style = (Style)FindResource("Look");
            choice.Tag = names[i];
            choice.Content = new ThemeSample((AppearanceChoice)i);
        }
        var samples = LayoutEditor.Group(choices);
        samples.MaxWidth = 420;
        FrameworkElement appearance;
        if (_narrow)
        {
            samples.Margin = new Thickness(0, 9, 0, 0);
            var stack = new StackPanel { Margin = new Thickness(0, 11, 0, 10) };
            stack.Children.Add(Label(title));
            stack.Children.Add(samples);
            appearance = stack;
        }
        else
        {
            samples.Width = Math.Min(420, Math.Max(328, (ActualWidth > 0 ? ActualWidth : Width) - 184));
            samples.Margin = new Thickness(0, 0, -6, 0);
            samples.VerticalAlignment = VerticalAlignment.Center;
            appearance = Field(Label(title), samples, 121);
        }
        var languageTitle = T("语言", "Language");
        var languages = new[] { T("跟随系统", "System default"), "简体中文", "English" };
        var picker = Picker(languageTitle, languages[(int)options.Language]);
        picker.Name = "LanguageChoice";
        picker.Click += (_, _) =>
        {
            var menu = new ContextMenu { Style = Ui.Style("Flyout"), PlacementTarget = picker,
                Placement = PlacementMode.Bottom, MinWidth = picker.ActualWidth };
            for (var i = 0; i < languages.Length; i++)
            {
                var language = (LanguageChoice)i;
                var item = new MenuItem { Header = languages[i], IsCheckable = true,
                    IsChecked = language == _host.Settings.Language };
                item.Click += (_, _) => _host.ApplyOptions(_host.Settings with { Language = language });
                menu.Items.Add(item);
            }
            Ui.ShowMenu(menu);
        };
        var sidebar = T("记住目录展开状态", "Remember sidebar state");
        var description = T("缩窄窗口时自动收起，恢复宽度后仍按上次状态显示。",
            "Narrow windows hide the sidebar without changing this preference.");
        var remember = Switch(sidebar, description,
            enabled => _host.ApplyOptions(_host.Settings with { RememberOutline = enabled }));
        _sync += () =>
        {
            remember.IsChecked = _host.Settings.RememberOutline;
            choices[(int)_host.Settings.Theme].IsChecked = true;
        };
        Card(appearance, Field(Label(languageTitle), picker, 55), DescriptionRow(sidebar, description, remember));
        TitleRow(T("用其他应用打开", "Open with another app"));
        Card(HandlerRow(false), HandlerRow(true));
        Hint(T("仅影响 Glancy 工具栏中的打开方式。Windows 默认应用保持不变。",
            "These choices only affect the Glancy toolbar. Windows defaults stay unchanged."));
    }

    private DockPanel HandlerRow(bool pdf)
    {
        var name = pdf ? "PDF" : "Markdown";
        var picker = Picker(name, T("未指定", "Not set"));
        picker.Name = pdf ? "PdfHandler" : "MarkdownHandler";
        picker.Click += async (_, _) => await SelectHandler(picker, pdf);
        _host.RestoreHandler(pdf);
        _sync += () =>
        {
            var id = _host.HandlerId(pdf);
            var app = _host.PreferredApp(pdf);
            var caption = id == null ? T("未指定", "Not set") : app?.Name ?? T("应用不可用", "App unavailable");
            var text = Label(caption, 13);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            var details = new DockPanel();
            if (app?.Icon != null)
            {
                var icon = Ui.ApplicationIcon(app, 16);
                icon.Margin = new Thickness(0, 0, 7, 0);
                details.Children.Add(icon);
            }
            details.Children.Add(text);
            picker.Content = Pair(details, new Glyph("down", 14));
            picker.ToolTip = caption;
            AutomationProperties.SetName(picker, name + " " + caption);
        };
        var label = Row(new Glyph(pdf ? "page" : "doc", 16) { Margin = new Thickness(0, 0, 9, 0) }, Label(name));
        return Field(label, picker, 47);
    }

    private void ReadingPage()
    {
        var reset = ActionText(T("恢复默认排版", "Reset layout"), () => _host.ApplyOptions(_host.Settings.ResetLayout(), _reader));
        reset.Content = Row(new Glyph("reset", 15) { Margin = new Thickness(0, 0, 4, 0) },
            Label((string)reset.Content, 12.5, "AccentBrush"));
        TitleRow("Markdown", reset);
        _sync += () =>
        {
            var enabled = _reader.CanResetLayout;
            if (!enabled && reset.IsKeyboardFocused)
                _tabs[(int)Section.Reading].Focus();
            reset.IsEnabled = enabled;
        };
        var editor = new LayoutEditor(_host, _reader, compact: false, narrow: _small);
        if (_reader.HasText)
        {
            _preview = new HoldButton { Height = 32, MinWidth = 118, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 6) };
            var caption = T("按住看正文", "Hold to preview");
            AutomationProperties.SetName(_preview, caption);
            _preview.Content = Row(new Glyph("glance", 16) { Margin = new Thickness(0, 0, 6, 0) },
                Label(caption, 12.5, "AccentBrush"));
            _preview.Holding += ShowReader;
            Card(editor, _preview);
        }
        else
            Card(editor);
        TitleRow("PDF");
        var zoom = T("默认缩放", "Default zoom");
        var fit = LayoutEditor.Choices(zoom, [T("适合宽度", "Fit width"), T("适合页面", "Fit page")],
            i => _host.ApplyOptions(_host.Settings with { FitPage = i == 1 }), readingPage: true);
        _sync += () => fit[_host.Settings.FitPage ? 1 : 0].IsChecked = true;
        Card(Field(Label(zoom), LayoutEditor.Inset(LayoutEditor.Group(fit), _small ? 172 : 216)));
        Hint(T("仅用于没有阅读记录的 PDF，已打开的文档保留当前缩放。",
            "Only for PDFs without a saved position. Open documents keep their current zoom."));
    }

    private void ShowReader(bool pressed)
    {
        // Keep the same native window, focused control and capture until release.
        _reader.ShowSettingsShade(!pressed && !_closing);
        Opacity = pressed ? 0 : 1;
    }

    private void Privacy()
    {
        PrivacyGroup(false);
        PrivacyGroup(true);
        var images = T("自动加载远程图片", "Load remote images automatically");
        var detail = T("阅读和资源管理器预览时加载网络图片。图片提供方可能获知你的 IP 地址和访问时间。",
            "Load images in the reader and Explorer previews. Hosts may see your IP address and access time.");
        var remote = Switch(images, detail, on => _host.ApplyOptions(_host.Settings with { RemoteImages = on }));
        void SyncImages()
        {
            remote.IsEnabled = !_host.Preferences.NeedsReload;
            remote.IsChecked = _host.Settings.RemoteImages;
        }
        _sync += SyncImages;
        SyncImages();
        PageBody.Children.Add(new Border { Height = 12 });
        Card(DescriptionRow(images, detail, remote));
        var bottom = new DockPanel { Margin = new Thickness(4, 14, 4, 0) };
        bottom.Children.Add(new Glyph("shield", 19) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 11, 0) });
        var privacy = new StackPanel();
        privacy.Children.Add(Label(T("仅保存在此设备上", "Stored only on this device"), 13, bold: true));
        privacy.Children.Add(Description(T("最近文档和阅读位置由当前 Windows 账户保护。",
            "Your Windows account protects recent documents and reading positions.")));
        bottom.Children.Add(privacy);
        PageBody.Children.Add(bottom);
    }

    private bool? _confirmAgain;

    private void PrivacyGroup(bool positions)
    {
        TitleRow(positions ? T("阅读位置", "Reading position") : T("最近文档", "Recent documents"));
        var name = positions ? T("记住阅读位置", "Remember reading position") :
            T("记录最近打开的文档", "Keep recent documents");
        var help = positions ? T("重新打开时回到上次读到的地方。关闭会清除记录。",
                "Reopen where you left off. Turning this off clears saved positions.") :
            T("关闭后停止新增并隐藏任务栏列表。清除不影响固定项和阅读位置。",
                "Turning this off stops new entries and hides the Jump List category. Clearing keeps pins and positions.");
        var recents = _host.Recents;
        var places = _host.Positions;
        var status = Description("");
        status.Margin = new Thickness(0, 5, 8, 5);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        DataFault Fault() => positions ? places.Fault : recents.Fault;
        var clear = positions ? T("清除阅读位置…", "Clear positions…") : T("清除最近文档", "Clear recents");
        var toggle = Switch(name, help);
        var action = Command(clear);
        var recover = Command("");
        toggle.Click += (_, _) => Toggle(toggle.IsChecked == true);
        action.Click += (_, _) => ClearOrRetry();
        action.FontSize = 12.5;
        action.Height = 28;
        _privacyStatus += Refresh;
        recover.Click += (_, _) => Recover();
        recover.Visibility = Visibility.Collapsed;
        recover.HorizontalAlignment = HorizontalAlignment.Right;
        var controls = new StackPanel();
        controls.Children.Add(Field(status, action, 44));
        controls.Children.Add(recover);
        Card(DescriptionRow(name, help, toggle), controls);

        async void Recover()
        {
            if (positions) return;
            if (recents.CanRestart)
            {
                var ticket = recents.RecoveryTicket;
                if (await Prompt.RestartRecent() && !_closing)
                    Submit(recents.RestartIfCurrent(ticket, new(false, [])));
            }
            else if (recents.Fault == DataFault.None && _host.Taskbar is { Unavailable: true } shell)
                shell.Refresh();
        }

        void Refresh()
        {
            var count = positions ? places.Value.Items.Length : recents.Value.Items.Length;
            var fault = Fault();
            var retryShell = !positions && _host.Taskbar is { Unavailable: true } && count == 0;
            var failed = fault != DataFault.None;
            var pending = positions ? places.Busy : recents.Busy;
            bool restart = !positions && recents.CanRestart;
            recover.Visibility = restart || (!positions && !failed && count > 0 &&
                _host.Taskbar is { Unavailable: true }) ? Visibility.Visible : Visibility.Collapsed;
            recover.Content = restart ? T("备份并重新开始…", "Back up and restart…") :
                T("重试任务栏", "Retry Jump List");
            AutomationProperties.SetName(recover, (string)recover.Content);
            toggle.IsEnabled = !failed && !pending;
            toggle.IsChecked = positions ? places.Value.Enabled : recents.Value.Enabled;
            action.IsEnabled = !pending && (failed || retryShell || count > 0);
            action.Content = failed || retryShell ? T("重试", "Retry") : clear;
            AutomationProperties.SetName(action, (string)action.Content);
            status.Text = fault switch
            {
                _ when failed && !positions && recents.Action == StoreAction.Restart =>
                    T("未能重新开始，请重试读取。", "Could not restart. Retry reading."),
                _ when failed && !positions && recents.Action == StoreAction.Clear =>
                    T("未能清空列表，请重试。", "Could not clear recents. Retry."),
                _ when failed && !positions && recents.Action == StoreAction.Save =>
                    T("未能保存列表，请重试。", "Could not save recents. Retry."),
                _ when !positions && fault is DataFault.Key or DataFault.Damaged =>
                    T("无法读取，已保留原记录。暂停新增，请重试。", "Cannot read recents. Original kept. Recording paused. Retry."),
                DataFault.Access => T("访问被拒，已暂停读写。", "Access denied. Storage paused."),
                DataFault.Key => T("当前账户密钥不可用，已保留原记录。", "Account key unavailable. Existing data is preserved."),
                DataFault.Damaged => T("记录损坏或已更改，已暂停读写。", "Data is damaged or changed. Storage paused."),
                DataFault.Unavailable => T("本地存储不可用，已保留原记录。", "Storage unavailable. Existing data is preserved."),
                _ when _confirmAgain == positions => T("记录已变化，请重新确认。", "Records changed. Please confirm again."),
                _ when positions => count == 0 ? T("暂无保存的阅读位置", "No saved positions") :
                    T($"已保存 {count} 份文档的阅读位置", count == 1 ? "1 saved position" : $"{count} saved positions"),
                _ when _host.Taskbar is { Unavailable: true } =>
                    T("任务栏未更新。", "Jump List update failed."),
                _ when _host.Taskbar is { Limited: true } =>
                    T($"本地 {count} 份，任务栏受系统限制。", $"{count} local. Windows limits the Jump List."),
                _ => count == 0 ? T("暂无最近文档", "No recent documents") :
                    T($"已记录 {count} 份文档", count == 1 ? "1 recent document" : $"{count} recent documents")
            };
        }

        async void Run(Task write)
        {
            Refresh();
            try { await write; }
            finally
            {
                if (!_closing)
                    PrivateDataChanged();
            }
        }

        async void ClearPositions(bool disable)
        {
            var shown = places.Value;
            var generation = places.Generation;
            Refresh();
            if (shown.Items.Length > 0 && !await Prompt.ClearPositions(disable)) return;
            if (!_closing)
                Submit(places.EditIfCurrent(shown, generation,
                    list => disable ? PositionList.Default : list with { Items = [] }));
        }

        void Submit(Task? edit)
        {
            if (edit != null)
                Run(edit);
            else
            {
                _confirmAgain = positions;
                PrivateDataChanged();
            }
        }

        void Toggle(bool enabled)
        {
            _confirmAgain = null;
            if (positions && !enabled)
                ClearPositions(disable: true);
            else
                Run(positions ? places.Edit(v => v with { Enabled = true }) : SetRecent(recents, enabled));
        }

        async void ClearOrRetry()
        {
            _confirmAgain = null;
            if (Fault() != DataFault.None)
                Run(positions ? places.Retry() : recents.Retry());
            else if (!positions && recents.Value.Items.Length == 0 && _host.Taskbar is { Unavailable: true } history)
                history.Refresh();
            else if (positions)
                ClearPositions(disable: false);
            else
            {
                var shown = recents.Value;
                var generation = recents.Generation;
                Refresh();
                if (await Prompt.ClearRecent() && !_closing)
                    Submit(recents.EditIfCurrent(shown, generation, list => list.Clear()));
            }
        }
    }

    private static Task SetRecent(PersonalState<RecentList> store, bool on) =>
        store.Edit(v => v with { Enabled = on });
}
