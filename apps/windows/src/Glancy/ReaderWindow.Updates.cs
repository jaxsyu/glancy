using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.View;
using Glancy.Reading;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _openingTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private CancellationTokenSource? _monitor;
    private FileRevision? _revision;
    private long _watchEpoch;
    private string? _loadingPath, _retryPath;
    private bool _changedWhileLoading;
    private bool _closeOnFirstCancel;

    private void HookUpdates()
    {
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            if (_hasDocument && _documentPath != null && _session.IsAlive)
            {
                if (_loadingPath != null)
                    _changedWhileLoading = true;
                else
                {
                    DiagOnOpen("watch");
                    _ = RequestOpen(_documentPath, true, automatic: true);
                }
            }
        };
        _openingTimer.Tick += (_, _) =>
        {
            _openingTimer.Stop();
            if (_loadingPath == null)
                return;
            AlertDetails.Visibility = Visibility.Collapsed;
            ShowStatus(pending: true);
        };
        Activated += (_, _) => _ = RecheckOnActivation();
        Closed += (_, _) =>
        {
            _openingTimer.Stop();
            StopMonitoring();
        };
    }

    private async Task RecheckOnActivation()
    {
        if (!_hasDocument || _documentPath is not { } path || _loadingPath != null || !_session.IsAlive)
            return;
        var id = _session.CurrentLoadId;
        var revision = _revision;
        var matches = await Task.Run(() => DocumentMonitor.Matches(path, revision));
        if (!_session.IsCurrent(id) || _documentPath != path)
            return;
        if (matches)
        {
            if (_monitor == null)
                StartMonitoring(path, revision);
        }
        else
            ScheduleSave();
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void StartMonitoring(string path, FileRevision? revision)
    {
        _revision = revision;
        // A same-named parent may have been replaced. Rebind after
        // presentation. The newly armed watch rechecks the snapshot.
        StopMonitoring();
        var watch = _monitor = new CancellationTokenSource();
        _ = MonitorAsync(path, watch, revision);
    }

    private async Task MonitorAsync(string path, CancellationTokenSource owner, FileRevision? revision)
    {
        var token = owner.Token;
        try
        {
            await Task.Run(() => DocumentMonitor.Run(path, revision, () =>
            {
                if (token.IsCancellationRequested)
                    return;
                Interlocked.Increment(ref _watchEpoch);
                Dispatcher.InvokeAsync(() =>
                {
                    if (_monitor == owner && _session.IsAlive && _documentPath == path)
                        ScheduleSave();
                }, DispatcherPriority.Background, token);
            }, token), token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // Reactivation and the manual command can both rebind a lost watch.
        }
        finally
        {
            if (_monitor == owner && _session.IsAlive)
            {
                _monitor = null;
                ShowFeedback("自动更新已暂停。请按 F5 重新读取。");
            }
            owner.Dispose();
        }
    }

    private void StopMonitoring()
    {
        _saveTimer.Stop();
        _monitor?.Cancel();
        _monitor = null;
        _changedWhileLoading = false;
    }

    private void BeginOpening(string path)
    {
        // Opening a different file may fail or be cancelled. Preserve the
        // displayed document's pending notification until a new watch takes over.
        _changedWhileLoading |= _saveTimer.IsEnabled;
        _saveTimer.Stop();
        _openingTimer.Stop();
        if (_fly == Fly.Applications)
            HideFly();
        _externalOperation?.Cancel();
        _loadingPath = path;
        _retryPath = null;
        UpdateBar.Visibility = Visibility.Collapsed;
        _openingTimer.Start();
    }

    private void FinishOpening()
    {
        _openingTimer.Stop();
        _loadingPath = null;
        UpdateBar.Visibility = Visibility.Collapsed;
        Notices.VerticalAlignment = VerticalAlignment.Bottom;
        if (_changedWhileLoading && _hasDocument)
            ScheduleSave();
        _changedWhileLoading = false;
    }

    private void ShowStatus(bool pending)
    {
        var center = pending && !_hasDocument;
        UpdateBar.HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Notices.VerticalAlignment = center ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        AlertToggle.Visibility = pending ? Visibility.Collapsed : Visibility.Visible;
        LoadingLabel.Visibility = CancelLoad.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        UpdateIssueLabels();
        UpdateBar.Visibility = Visibility.Visible;
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(pending ? LoadingLabel : IssueText)
                ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ShowLoadIssue(string path, string message, bool empty)
    {
        _retryPath = path;
        _loadIssue = message;
        ExternalRetry.Visibility = !_hasDocument && Files.Handoff.Document(path)
            ? Visibility.Visible : Visibility.Collapsed;
        EmptyAction.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        HideFeedback();
        AlertDetails.Visibility = Visibility.Visible;
        ShowStatus(pending: false);
        FeedbackText.Text = IssueText.Text;
    }

    private void UpdateAction(object sender, RoutedEventArgs e)
    {
        switch ((sender as Button)?.Tag)
        {
            case "cancel":
                if (_loadingPath == null)
                    return;
                _session.BeginLoad();
                _registration = null;
                FinishOpening();
                if (!_hasDocument && _closeOnFirstCancel)
                    Close();
                else if (!_hasDocument)
                {
                    ShowOpenSurface();
                    StartButton.Focus();
                }
                else if (Finding && Query.IsVisible)
                    Query.Focus();
                else
                    FocusBody();
                break;
            case "details":
                AlertDetails.Visibility = AlertDetails.IsVisible ? Visibility.Collapsed : Visibility.Visible;
                break;
            case "dismiss":
                UpdateBar.Visibility = Visibility.Collapsed;
                break;
            case "retry":
            case "empty":
                if (_retryPath is { } path)
                {
                    if (!DocumentPaths.Comparer.Equals(path, _documentPath))
                        Host.OpenDocuments([path], this, relocate: _hasDocument);
                    else
                        _ = RequestOpen(path, _hasDocument, acceptEmpty: sender == EmptyAction);
                }
                break;
        }
    }
}
