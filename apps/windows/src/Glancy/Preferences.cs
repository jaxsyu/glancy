using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Glancy.Files;
using Glancy.View;

namespace Glancy;

internal sealed class Preferences
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private readonly string? _path;
    private Options _saved;
    private Task<bool>? _write;
    private Options? _writing;
    public Options Current { get; private set; } = new();
    internal bool Unavailable { get; private set; }
    internal event Action? Failed;

    internal Preferences()
    {
#if !GLANCY_DIAG
        try
        {
            var path = UserFile.PathFor("preferences.json");
            if (UserFile.Read(path, 512 * 1024) is { } bytes)
            {
                var loaded = JsonSerializer.Deserialize<Options>(bytes);
                if (loaded == null || !loaded.Valid())
                    throw new InvalidDataException();
                Current = loaded;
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
        _timer.Tick += (_, _) => Save();
    }

    internal void Set(Options next)
    {
        if (next == Current || !next.Valid())
            return;
        Current = next;
        if (_path == null)
            return;
        _timer.Stop();
        _timer.Start();
    }

    private bool Persist(Options value)
    {
        try
        {
            UserFile.Replace(_path!, JsonSerializer.SerializeToUtf8Bytes(value));
            return true;
        }
        catch (Exception e) when (UserFile.Expected(e)) { return false; }
    }

    private async void Save()
    {
        _timer.Stop();
        if (_write != null || Current == _saved)
            return;
        var snapshot = _writing = Current;
        var operation = _write = Task.Run(() => Persist(snapshot));
        var ok = await operation;
        if (_write != operation)
            return;
        _write = null;
        _writing = null;
        Unavailable = !ok;
        if (ok)
            _saved = snapshot;
        else
            Failed?.Invoke();
        if (snapshot != Current)
            _timer.Start();
    }

    internal void Flush()
    {
        _timer.Stop();
        if (_path == null)
            return;
        if (_write?.GetAwaiter().GetResult() == true)
            _saved = _writing!;
        _write = null;
        if (_saved != Current)
            Unavailable = !Persist(Current);
    }
}
