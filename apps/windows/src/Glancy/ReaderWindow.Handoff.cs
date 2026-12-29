using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Glancy.Files;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class App
{
    private readonly Dictionary<bool, OpenApplication> _preferred = [];
    private readonly HashSet<bool> _discovering = [];
    internal event Action? ApplicationIconsChanged;
    internal HandlerOrder HandlerOrder { get; } = new();

    internal void ForgetIcon(bool pdf, string id)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(PreferredApp(pdf)?.Id, id) && _preferred.Remove(pdf))
            ApplicationIconsChanged?.Invoke();
    }

    internal string? HandlerId(bool pdf) => pdf ? Settings.PdfHandler : Settings.MarkdownHandler;

    internal OpenApplication? PreferredApp(bool pdf) => _preferred.TryGetValue(pdf, out var app) &&
        app.Id.Equals(HandlerId(pdf), StringComparison.OrdinalIgnoreCase) ? app : null;

    internal void ChooseHandler(bool pdf, OpenApplication? application, long? request = null)
    {
        if (!HandlerOrder.Accept(pdf, request ?? HandlerOrder.Begin()))
            return;
        _preferred.Remove(pdf);
        if (application != null)
            _preferred[pdf] = application;
        ApplyOptions(pdf ? Settings with { PdfHandler = application?.Id } :
            Settings with { MarkdownHandler = application?.Id });
        ApplicationIconsChanged?.Invoke();
    }

    internal async void RestoreHandler(bool pdf)
    {
        if (HandlerId(pdf) is not { } id || PreferredApp(pdf) != null || !_discovering.Add(pdf))
            return;
        var order = HandlerOrder.Current(pdf);
        try
        {
            var apps = await ShellApplications.Choices(pdf, CancellationToken.None);
            var match = apps.FirstOrDefault(app => app.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (!Dispatcher.HasShutdownStarted && match != null && id == HandlerId(pdf) && HandlerOrder.Current(pdf) == order)
            {
                _preferred[pdf] = match;
                ApplicationIconsChanged?.Invoke();
            }
        }
        catch (Exception) { /* Missing handlers remain saved until the user chooses another. */ }
        finally { _discovering.Remove(pdf); }
    }
}

public partial class ReaderWindow
{
    private CancellationTokenSource? _externalOperation;

    private void HookHandoff()
    {
        Host.ApplicationIconsChanged += UpdateHandler;
        Closed += (_, _) =>
        {
            Host.ApplicationIconsChanged -= UpdateHandler;
            _externalOperation?.Cancel();
        };
    }

    private void UpdateHandler()
    {
        if (_documentPath == null)
            return;
        var pdf = Files.Handoff.Pdf(_documentPath);
        var preferred = Host.PreferredApp(pdf);
        var caption = preferred == null ? T("用其他应用打开", "Open in another app") :
            T("使用 " + preferred.Name + " 打开", "Open with " + preferred.Name);
        ExternalButton.Content = Ui.ApplicationIcon(preferred, 18);
        ExternalButton.ToolTip = caption;
        AutomationProperties.SetName(ExternalButton, caption);
    }

    private void External(bool choose, bool retry = false)
    {
        var path = retry ? _retryPath : _documentPath;
        if (path == null || !Files.Handoff.Document(path))
            return;
        var pdf = Files.Handoff.Pdf(path);
        var existing = Host.HandlerId(pdf);
        if (!choose && existing != null)
            _ = SendToApplication(path, retry, existing, null);
        else
            _ = PickApplication(path, retry);
    }

    private async Task PickApplication(string path, bool retry)
    {
        var pdf = Files.Handoff.Pdf(path);
        var panel = new StackPanel();
        var status = Label(T("正在查找可用应用…", "Looking for applications…"), 13, "MutedBrush");
        status.TextWrapping = TextWrapping.Wrap;
        status.Margin = new Thickness(10, 8, 10, 8);
        panel.Children.Add(status);
        var target = retry ? ExternalRetry : Handoff.IsVisible ? ChooseAppButton : MoreButton;
        ShowFly(Fly.Applications, target, 270, panel, new Thickness(5));
        using var request = new CancellationTokenSource();
        _externalOperation?.Cancel();
        _externalOperation = request;
        var version = OpenVersion;
        try
        {
            var applications = await ShellApplications.Choices(pdf, request.Token);
            if (request.IsCancellationRequested || !Alive || OpenVersion != version || FlyScroll.Content != panel)
                return;
            status.Text = applications.Count == 0 ?
                T("没有找到可用的应用。", "No available applications found.") : T("用其他应用打开", "Open in another app");
            foreach (var application in applications)
            {
                var tick = StringComparer.OrdinalIgnoreCase.Equals(Host.HandlerId(pdf), application.Id);
                var row = MenuAction("external", application.Name, tick ? "✓" : "", () =>
                {
                    if (version == OpenVersion)
                        _ = SendToApplication(path, retry, application.Id, application);
                });
                if (application.Icon != null && row.Content is DockPanel options && options.Children[0] is Grid icon)
                {
                    icon.Children.Clear();
                    icon.Children.Add(Ui.ApplicationIcon(application, 16));
                }
                row.ToolTip = application.Name;
                panel.Children.Add(row);
            }
            if (applications.Count == 0)
                panel.Children.Add(MenuAction("restart", T("重试", "Try again"), "", () => External(true, retry)));
            if (!FlyShade.IsKeyboardFocused && IsActive)
                FocusFirst(panel);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            status.Text = T("无法列出应用，请重试。", "Could not list applications. Try again.");
            panel.Children.Add(MenuAction("restart", T("重试", "Try again"), "", () => External(true, retry)));
        }
        finally
        {
            if (_externalOperation == request)
                _externalOperation = null;
        }
    }

    private async Task SendToApplication(string path, bool retry, string id, OpenApplication? choice)
    {
        var pdf = Files.Handoff.Pdf(path);
        var order = Host.HandlerOrder.Begin();
        var version = OpenVersion;
        var revision = retry ? null : _revision;
        _externalOperation?.Cancel();
        using var request = new CancellationTokenSource();
        _externalOperation = request;
        ExternalButton.IsEnabled = ChooseAppButton.IsEnabled = ExternalRetry.IsEnabled = false;
        try
        {
            var success = await ShellApplications.Open(path, revision, id, request.Token);
            if (!Alive || request.IsCancellationRequested || OpenVersion != version)
                return;
            if (success)
            {
                if (choice != null)
                    Host.ChooseHandler(pdf, choice, order);
            }
            else
            {
                if (order > Host.HandlerOrder.Current(pdf))
                    Host.ForgetIcon(pdf, id);
                ShowFeedback("原应用已不可用，请重新选择。", "This app is unavailable. Choose another app.");
                if (IsActive)
                    External(true, retry);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (Alive && !request.IsCancellationRequested && OpenVersion == version)
                ShowFeedback("无法交给所选应用。请确认文件与应用仍可用。",
                    "Could not open the document. Check that the file and application are available.");
        }
        finally
        {
            if (_externalOperation == request)
                _externalOperation = null;
            if (Alive)
                ExternalButton.IsEnabled = ChooseAppButton.IsEnabled = ExternalRetry.IsEnabled = true;
        }
    }
}

internal partial class SettingsWindow
{
    private async Task SelectHandler(Button picker, bool pdf)
    {
        var menu = new ContextMenu
        {
            Style = Ui.Style("Flyout"), PlacementTarget = picker, Placement = PlacementMode.Bottom,
            MinWidth = picker.ActualWidth, MaxHeight = Math.Max(160, ActualHeight - 90)
        };
        var remove = new MenuItem { Header = T("未指定", "Not set"), IsCheckable = true, IsChecked = _host.HandlerId(pdf) == null };
        remove.Click += (_, _) => _host.ChooseHandler(pdf, null);
        menu.Items.Add(remove);
        var info = new MenuItem { Header = T("正在查找…", "Looking for apps…"), IsEnabled = false };
        menu.Items.Add(info);
        using var request = new CancellationTokenSource();
        void CloseRequest(object? sender, RoutedEventArgs e) => request.Cancel();
        menu.Closed += CloseRequest;
        menu.IsOpen = true;
        try
        {
            var applications = await ShellApplications.Choices(pdf, request.Token);
            if (request.IsCancellationRequested || _closing || !picker.IsVisible)
                return;
            if (applications.Count == 0)
                info.Header = T("没有可用应用", "No apps found");
            else
                menu.Items.Remove(info);
            foreach (var app in applications)
            {
                var item = new MenuItem
                {
                    Header = app.Name, Icon = Ui.ApplicationIcon(app, 16), IsCheckable = true,
                    IsChecked = StringComparer.OrdinalIgnoreCase.Equals(_host.HandlerId(pdf), app.Id)
                };
                item.Click += (_, _) => _host.ChooseHandler(pdf, app);
                menu.Items.Add(item);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { info.Header = T("无法列出应用", "Could not list apps"); }
        finally { menu.Closed -= CloseRequest; }
    }
}
