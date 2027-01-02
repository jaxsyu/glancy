using System.Text.Json;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.View;

namespace Glancy;

internal sealed class Preferences
{
    private DispatcherTimer? _timer;
    private string? _path;
    private readonly string? _folder;
    private Options _saved;
    private bool _haveFile;
    private Task<bool>? _write;
    private Options? _writing;
    public Options Current { get; private set; } = new();
    internal bool Unavailable { get; private set; }
    internal bool CanRetry => Unavailable && _path != null;
    internal event Action? StorageChanged;

    // Existence is a veto only, never evidence of consent. This closes
    // the window between an opt-out and the asynchronous disk commit.
    private const string PreviewPause = @"Local\Glancy.Preview.RemoteImagesOff.1";
    private EventWaitHandle? _pause;

    internal void PausePreview(bool paused)
    {
        if (!paused)
        {
            _pause?.Dispose();
            _pause = null;
            return;
        }
        try { _pause ??= new EventWaitHandle(false, EventResetMode.ManualReset, PreviewPause); }
        catch (Exception e) when (UserFile.Expected(e) || e is WaitHandleCannotBeOpenedException) { }
    }

    internal static bool PreviewPaused()
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(PreviewPause, out var signal)) return false;
            signal.Dispose();
            return true;
        }
        catch (Exception e) when (UserFile.Expected(e) || e is WaitHandleCannotBeOpenedException) { return true; }
    }

    internal Preferences(string? folder = null)
    {
        _folder = folder;
#if !GLANCY_DIAG
        try
        {
            var path = folder == null ? UserFile.PathFor("preferences.json") :
                System.IO.Path.Combine(folder, "preferences.json");
            if (UserFile.Read(path, 512 * 1024) is { } bytes)
            {
                Current = Options.FromStorage(bytes);
                _haveFile = true;
            }
            _path = path;
        }
        catch (Exception e) when (UserFile.Expected(e))
        {
            // A newer schema or unavailable file must not be overwritten.
            Current = new Options { RemoteImages = false };
            Unavailable = true;
        }
#else
        _path = null;
#endif
        _saved = Current;
    }

    // Only the initial absence of a file can mean first use. Once a
    // preview has seen a saved or unreadable choice, a temporary gap
    // during file replacement must not turn image loading on.
    internal sealed class PreviewReader(string? folder = null)
    {
        private volatile bool _requireFile;

        internal bool? Read()
        {
            var loaded = new Preferences(folder);
            if (loaded._haveFile || loaded.Unavailable) _requireFile = true;
            if (_requireFile && !loaded._haveFile) return null;
            return loaded.Current.RemoteImages;
        }
    }

    // Construction may run on a worker. Create the debounce timer only
    // when an edit is actually made on the owning dispatcher.
    private void ScheduleSave()
    {
        if (_timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _timer.Tick += (_, _) => Save();
        }
        _timer.Start();
    }

    internal void Set(Options next)
    {
        if (next == Current || !next.Valid())
            return;
        bool privacy = next.RemoteImages != Current.RemoteImages;
        Current = next;
        if (_path == null)
            return;
        _timer?.Stop();
        if (_write != null) return;
        if (Current == _saved) Report(false);
        else if (privacy) Save();
        else ScheduleSave();
    }

    internal bool NeedsReload => Unavailable && _path == null;

    internal async Task<Options?> Reload()
    {
        if (!NeedsReload) return null;
        var retry = await Task.Run(() => new Preferences(_folder));
        if (!NeedsReload || retry.Unavailable || !retry._haveFile) return null;
        _path = retry._path;
        _haveFile = true;
        _saved = retry.Current;
        Report(false);
        return retry.Current;
    }

    internal void Retry()
    {
        if (CanRetry) Save();
    }

    private void Report(bool failed)
    {
        if (!failed && !Unavailable) return;
        Unavailable = failed;
        StorageChanged?.Invoke();
    }

    private bool Persist(Options value)
    {
        try
        {
            var path = _path!;
            UserFile.Commit(path, () =>
            {
                var bytes = UserFile.Read(path, 512 * 1024);
                if (bytes == null && _haveFile)
                    throw new System.IO.InvalidDataException();
                var disk = bytes == null ? new Options() : Options.FromStorage(bytes);
                var merged = disk.MergeEdits(_saved, value);
                if (merged != disk)
                    UserFile.Replace(path, JsonSerializer.SerializeToUtf8Bytes(merged));
                _haveFile = true;
            });
            return true;
        }
        catch (Exception e) when (UserFile.Expected(e)) { return false; }
    }

    private async void Save()
    {
        _timer?.Stop();
        if (_write != null || Current == _saved)
            return;
        var snapshot = _writing = Current;
        var operation = _write = Task.Run(() => Persist(snapshot));
        var ok = await operation;
        if (_write != operation)
            return;
        _write = null;
        _writing = null;
        if (ok) _saved = snapshot;
        Report(!ok && Current != _saved);
        if (snapshot != Current && Current != _saved)
        {
            if (Current.RemoteImages != _saved.RemoteImages) Save();
            else ScheduleSave();
        }
    }

    internal void Flush()
    {
        _timer?.Stop();
        if (_path == null)
            return;
        if (_write?.GetAwaiter().GetResult() == true)
            _saved = _writing!;
        _write = null;
        _writing = null;
        if (_saved != Current && Persist(Current)) _saved = Current;
        Unavailable = _saved != Current;
    }
}
