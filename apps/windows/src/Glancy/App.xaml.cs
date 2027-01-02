using System.Windows;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class App : Application
{
    internal PersonalState<RecentList> Recents { get; } = new("recent.bin", RecentList.Default, v => v.Valid());
    internal PersonalState<PositionList> Positions { get; } =
        new("positions.bin", PositionList.Default, v => v.Valid(), v => !v.Enabled);
    internal RemoteImages Images { get; } = new(new ImageNetwork());
    private Rendering.RenderWorker? _renderer;
    internal Rendering.RenderWorker Renderer => _renderer ??= new();
    private long _requestOrder;
    private (LaunchBatch Batch, ReadingSession? Session)? _launch;
    internal TaskbarHistory? Taskbar { get; private set; }
    internal event Action? PrivacyChanged;
    internal Preferences Preferences { get; private set; } = null!;
    internal Options Settings => Preferences.Current;
    internal event Action? SettingsChanged;
    internal ReaderAppearance Appearance { get; private set; } = null!;
    internal IEnumerable<ReaderWindow> Readers => Windows.OfType<ReaderWindow>().Where(w => w.Alive);
#if GLANCY_DIAG
    private bool _segmented;
#endif

#if !GLANCY_DIAG
    private OpenDelivery? _delivery;
#endif

    static partial void TraceStartup(string phase);
    static partial void ReportStartup();

    protected override void OnExit(ExitEventArgs e)
    {
#if !GLANCY_DIAG
        _delivery?.Retire();
#endif
        _renderer?.Dispose();
        Images.Enable(false);
        Pdf.PdfBook.EndSession();
#if !GLANCY_DIAG
        Preferences?.Flush();
        Preferences?.PausePreview(false);
        Task.WaitAll(Recents.Pending, Positions.Pending);
        Taskbar?.Flush();
#endif
        ReportStartup();
        base.OnExit(e);
    }

#if !GLANCY_DIAG
    private async Task AcceptDelivery(LaunchBatch batch, CancellationToken token)
    {
        // Acknowledge acceptance on the UI thread, before creating any
        // windows. Unstarted deliveries time out without reaching OpenDocuments.
        var accepted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation = Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            accepted.SetResult();
            OpenDocuments(batch.Paths, rejected: batch.Rejected);
        }, System.Windows.Threading.DispatcherPriority.Normal, token);
        await Task.WhenAny(accepted.Task, operation.Task).Unwrap().ConfigureAwait(false);
    }

    internal static int RunReader(OpenDelivery delivery, DeliveryStatus status, string[] paths)
    {
        if (status != DeliveryStatus.Listening)
        {
            Ui.Language(new Preferences().Current.Language);
            MessageBox.Show(Ui.T("无法将文档交给已运行的 Glancy。请稍后重试。",
                "Could not deliver the documents to Glancy. Try again shortly."), "Glancy",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        TraceStartup("primary");
        // Only the primary process loads preferences. Resolve the privacy
        // choice before opening any documents, even if disk access is slow.
        var preferences = Task.Run(static () => new Preferences());
        var app = CreatePrimary(delivery, LaunchBatch.Create(paths));
        TraceStartup("app");
        try
        {
            app.InitializeComponent();
            TraceStartup("resources");
            app.Preferences = preferences.GetAwaiter().GetResult();
            TraceStartup("preferencesReady");
            return app.Run();
        }
        finally { app._launch?.Session?.Dispose(); }
    }

    // Keep the session rooted here only until App takes ownership. A
    // secondary delivery never reaches this point.
    private static App CreatePrimary(OpenDelivery delivery, LaunchBatch batch)
    {
        var first = ReadingSession.PrepareFirst(batch);
        try { return new App { _delivery = delivery, _launch = (batch, first) }; }
        catch
        {
            first?.Dispose();
            throw;
        }
    }
#endif

    private void OnStartup(object sender, StartupEventArgs e)
    {
        var batch = _launch?.Batch ?? LaunchBatch.Create(DocumentPaths.Arguments(e.Args));
#if !GLANCY_DIAG && !GLANCY_ISOLATED
        Taskbar = TaskbarHistory.Attach(Recents, OnPrivateDataChanged);
#endif
        TraceStartup("startup");
        Preferences ??= new Preferences();
        Preferences.StorageChanged += NotifyPreferenceFailure;
        Images.Enable(Settings.RemoteImages);
        Ui.Language(Settings.Language);
        TraceStartup("preferences");
        Appearance = new ReaderAppearance(this, Settings.Theme);
        TraceStartup("appearance");
        Recents.Changed += OnPrivateDataChanged;
        Positions.Changed += OnPrivateDataChanged;
        _ = Recents.Load();
        _ = Positions.Load();
        TraceStartup("historyQueued");
#if GLANCY_DIAG
        _segmented = e.Args.Contains("--segmented", StringComparer.Ordinal);
#endif
        OpenDocuments(batch.Paths, rejected: batch.Rejected);
        _launch?.Session?.Dispose();
        _launch = null;
#if !GLANCY_DIAG
        _delivery!.Ready(AcceptDelivery);
#endif
        if (Preferences.Unavailable)
            NotifyPreferenceFailure();
    }

    private void OnPrivateDataChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(() => PrivacyChanged?.Invoke());
    }

    private void NotifyPreferenceFailure()
    {
        if (Preferences.Unavailable && _panel is not { IsVisible: true })
            (Readers.FirstOrDefault(w => w.IsActive) ?? Readers.FirstOrDefault())?.PreferenceFailure();
    }

    internal void ApplyOptions(Options next, ReaderWindow? resetZoom = null)
    {
        if (Preferences.NeedsReload) next = next with { RemoteImages = false };
        if (!next.Valid() || (Settings == next && resetZoom == null))
            return;
        if (next.RemoteImages != Settings.RemoteImages)
        {
#if !GLANCY_DIAG && !GLANCY_ISOLATED
            Preferences.PausePreview(!next.RemoteImages);
#endif
            Images.Enable(next.RemoteImages);
        }
        var languageChanged = Settings.Language != next.Language;
        Preferences.Set(next);
        Ui.Language(next.Language);
        if (languageChanged) Taskbar?.Refresh();
        Appearance.Choose(next.Theme);
        foreach (var reader in Readers.ToArray())
            reader.ApplyOptions(next, resetZoom == reader);
        SettingsChanged?.Invoke();
    }

    internal static string? StartupDocumentPath(IReadOnlyList<string> args) =>
        args.FirstOrDefault(arg => !string.IsNullOrWhiteSpace(arg) && !arg.StartsWith('-') &&
            MarkdownPath.IsMarkdownFile(arg));

    private ReaderWindow CreateReader(string? path = null, FileRevision? expected = null)
    {
        ReadingSession? session = null;
        if (expected == null && _launch is { Batch.Paths: [var only], Session: { } first } && path == only)
        {
            session = first;
        }
        TraceStartup("window");
        var reader = new ReaderWindow(session ?? new ReadingSession(path, expected));
        if (session != null) _launch = null;
        if (path != null)
            reader.ShowLoading(createdForFile: true);
        reader.Closed += (_, _) => UpdateCaptions();
        TraceStartup("show");
        reader.Show();
        TraceStartup("shown");
#if GLANCY_DIAG
        reader.StartDiagnostics(_segmented);
#endif
        return reader;
    }

    internal static void BringForward(ReaderWindow reader)
    {
        if (reader.WindowState == WindowState.Minimized)
            SystemCommands.RestoreWindow(reader);
        reader.Activate();
    }

    internal void UpdateCaptions()
    {
        var readers = Readers.Where(w => w.PathInView != null).ToArray();
        foreach (var group in readers.GroupBy(w => System.IO.Path.GetFileName(w.PathInView!), DocumentPaths.Comparer))
        {
            var paths = group.Select(w => w.PathInView!).ToArray();
            foreach (var reader in group)
                reader.SetCaption(DocumentPaths.Label(reader.PathInView!, paths));
        }
    }

    internal ReaderWindow? OpenDocuments(IEnumerable<string> sources, ReaderWindow? source = null,
        bool relocate = false, int rejected = 0, long? recentGeneration = null, FileRevision? expected = null)
    {
        var paths = DocumentPaths.Ordered(sources.Select(DocumentPaths.Absolute));
        var generation = recentGeneration ?? Recents.Generation;
        if (paths.Length == 0 && rejected == 0)
        {
            var home = Readers.FirstOrDefault(w => w.Available) ?? CreateReader();
            BringForward(home);
            return home;
        }

        var pending = new List<(ReaderWindow Window, Task Open, int Version)>();
        var failed = new List<OpenProblem>();
        if (rejected != 0)
            failed.Add(new("", "", rejected));
        ReaderWindow? last = null;
        foreach (var path in paths)
        {
            var reader = Readers.FirstOrDefault(w => w.Owns(path));
            if (reader != null)
            {
                if (DocumentPaths.Comparer.Equals(reader.PathInView, path))
                    KeepRecent(path, ++_requestOrder, generation);
                else
                    reader.RequestRecent(path, ++_requestOrder, generation);
                pending.Add((reader, reader.Opening, reader.OpenVersion));
                last = reader;
                continue;
            }
            if (paths.Length + rejected > 1 && !Handoff.Pdf(path) && StartupDocumentPath([path]) == null)
            {
                failed.Add(new(MarkdownPath.DisplayName(path), "不支持此格式"));
                continue;
            }
            reader = source is { Alive: true } && (source.Available || relocate && paths.Length == 1)
                ? source : Readers.FirstOrDefault(w => w.Available) ?? CreateReader(path, expected);
            reader.RequestRecent(path, ++_requestOrder, generation);
            var task = reader.OpenFromPath(path, expected);
            pending.Add((reader, task, reader.OpenVersion));
            last = reader;
        }
        last ??= source ?? Readers.FirstOrDefault(w => w.Available) ?? CreateReader();
        BringForward(last);
        if (paths.Length > 1 || rejected > 0)
            _ = ReportBatch(pending, failed, pending.Count == 0 ? last : null, rejected);
        return last;
    }

    // Keep failed edits independent of menu closures and their reader windows.
    internal Task RemoveRecent(string path) => Recents.Edit(list => list.Remove(path));

    internal void KeepRecent(string path, long order, long generation) =>
        _ = Recents.Record(generation, state => state.Opened(path, order));

    private async Task ReportBatch(List<(ReaderWindow Window, Task Open, int Version)> pending,
        List<OpenProblem> failed, ReaderWindow? empty, int rejected)
    {
        await Task.WhenAll(pending.Select(item => item.Open));
        if (Dispatcher.HasShutdownStarted)
            return;
        var failedWindows = new List<ReaderWindow>();
        ReaderWindow? destination = empty;
        foreach (var (window, _, version) in pending)
        {
            if (!window.Alive || window.OpenVersion != version)
                continue;
            if (window.PathInView != null)
                destination = window;
            if (window.OpenFailure is not { } reason)
                continue;
            failed.Add(reason);
            failedWindows.Add(window);
        }
        if (failed.Count == 0)
            return;
        destination ??= failedWindows.FirstOrDefault();
        foreach (var window in failedWindows)
            if (window != destination && window.Available)
                window.Close();
        destination?.ReportFailures(failed, failed.Count + Math.Max(0, rejected - 1));
    }
}
