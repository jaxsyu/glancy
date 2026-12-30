using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Glancy.Files;

namespace Glancy;

internal enum DataFault { None, Access, Key, Damaged, Unavailable }

internal sealed class PersonalState<T> where T : class
{
    private sealed record Envelope(int Version, T Value);
    private readonly string _file;
    private readonly T _initial;
    private readonly Func<T, bool> _valid;
    private readonly Func<T, bool>? _inactive;
    private readonly byte[] _purpose;
    private readonly object _gate = new();
    private Task _queue = Task.CompletedTask;
    private volatile T _value;
    private volatile DataFault _fault;
    private long _generation;
    private int _pendingOperations;
    private T? _retry;
    private readonly List<Func<T, T>> _pendingEdits = [];
#if !GLANCY_DIAG
    private volatile byte[]? _snapshot;
#endif
    private readonly string? _folder;

    internal PersonalState(string file, T initial, Func<T, bool> valid, Func<T, bool>? inactive = null,
        string? folder = null)
    {
        _file = file;
        _initial = _value = initial;
        _valid = valid;
        _inactive = inactive;
        _folder = folder;
        _purpose = Encoding.UTF8.GetBytes("Glancy/1/" + file);
    }

    internal T Value => _value;
    internal DataFault Fault => _fault;
    internal long Generation => Interlocked.Read(ref _generation);
    internal event Action? Changed;
    internal bool Busy => Volatile.Read(ref _pendingOperations) != 0;
    internal Task Pending { get { lock (_gate) return _queue; } }

    private string StorePath => _folder == null ? UserFile.PathFor(_file) : Path.Combine(_folder, _file);

    // One queue per privacy control. Completion never depends on the UI
    // thread, so immediate process exit can flush the last accepted update.
    private Task Enqueue(Action operation)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _pendingOperations);
            return _queue = _queue.ContinueWith(_ =>
            {
                try { operation(); }
                catch (Exception e) when (UserFile.Expected(e) || e is CryptographicException)
                {
                    _fault = e switch
                    {
                        UnauthorizedAccessException or System.Security.SecurityException => DataFault.Access,
                        CryptographicException crypto when (uint)crypto.HResult is
                            0x8009000B or 0x8009000D or 0x80090016 => DataFault.Key,
                        CryptographicException or InvalidDataException or JsonException => DataFault.Damaged,
                        _ => DataFault.Unavailable,
                    };
                }
                finally { Interlocked.Decrement(ref _pendingOperations); }
                Changed?.Invoke();
            }, default, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    internal Task Load() => Enqueue(Read);

    private void Read()
    {
#if !GLANCY_DIAG
        var bytes = UserFile.Read(StorePath, 4 * 1024 * 1024);
        if (_retry != null && !IsCurrent(bytes))
            _retry = null;
        if (bytes == null || _inactive != null && bytes.AsSpan().SequenceEqual("Glancy:off:1"u8))
        {
            _value = _initial;
        }
        else
        {
            var plain = ProtectedData.Unprotect(bytes, _purpose, DataProtectionScope.CurrentUser);
            try
            {
                var data = JsonSerializer.Deserialize<Envelope>(plain);
                if (data is not { Version: 1, Value: not null } || !_valid(data.Value))
                    throw new InvalidDataException();
                _value = data.Value;
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        _snapshot = bytes == null ? null : SHA256.HashData(bytes);
#endif
        _fault = DataFault.None;
    }

    internal Task Retry() => Enqueue(() =>
    {
        Read();
        if (_pendingEdits.Count != 0)
            ApplyEdits();
        else if (_retry is { } previous)
            Write(_ => previous);
    });

    // An explicit removal, clear or switch invalidates older registrations
    // and stale document callbacks, including work that has not yet queued.
    internal Task Edit(Func<T, T> change)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
            return Enqueue(() =>
            {
                _retry = null;
                _pendingEdits.Add(change);
                if (_fault == DataFault.None)
                    ApplyEdits();
            });
        }
    }

    // A record from another window can replace the visible list without
    // advancing the generation. Check and reserve the queue in one step.
    internal Task? EditIfCurrent(T shown, long generation, Func<T, T> change)
    {
        lock (_gate)
        {
            if (Busy || _fault != DataFault.None || !ReferenceEquals(_value, shown) || generation != Generation)
                return null;
            return Edit(change);
        }
    }

    // Replay all user choices on the latest durable snapshot and commit once.
    // A failed write must preserve both an earlier clear and a later toggle.
    private void ApplyEdits()
    {
        Write(value =>
        {
            foreach (var edit in _pendingEdits)
                value = edit(value);
            return value;
        });
        _pendingEdits.Clear();
    }

    // Publication is separate from the storage queue. Other installations
    // can commit a newer snapshot while the shell is busy.
    internal bool CurrentForPublication(T value)
    {
        if (Busy || _fault != DataFault.None || !ReferenceEquals(value, _value)) return false;
#if !GLANCY_DIAG
        var saved = UserFile.Read(StorePath, 4 * 1024 * 1024);
        if (!IsCurrent(saved)) return false;
#endif
        return !Busy && ReferenceEquals(value, _value);
    }

    // An independent shell removal applies to the same surviving entry
    // even if an unrelated local edit has advanced the generation.
    internal Task Reconcile(long generation, Func<T, bool, T> merge) => Enqueue(() =>
    {
        T Change(T current) => merge(current, generation == Generation);
        if (_fault == DataFault.None) Write(Change);
        else if (_retry != null && _pendingEdits.Count == 0) _retry = Change(_retry);
        else _pendingEdits.Add(Change);
    });

    internal Task Record(long generation, Func<T, T> change) => Enqueue(() =>
    {
        if (_fault == DataFault.None && generation == Generation)
            Write(change);
    });

#if !GLANCY_DIAG
    private static string SavedLockName(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));

    private bool IsCurrent(byte[]? bytes) => bytes == null ? _snapshot == null :
        _snapshot != null && SHA256.HashData(bytes).AsSpan().SequenceEqual(_snapshot);
#endif

    private void Write(Func<T, T> change)
    {
        var next = change(_value);
        if (!_valid(next))
            throw new InvalidDataException();
        _retry = null;
        if (next == _value)
            return;
        _retry = next;
#if !GLANCY_DIAG
        byte[] bytes;
        if (_inactive?.Invoke(next) == true)
            bytes = "Glancy:off:1"u8.ToArray();
        else
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, next));
            try { bytes = ProtectedData.Protect(plain, _purpose, DataProtectionScope.CurrentUser); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        var path = StorePath;
        // Different installs, sessions and elevation levels can use the same
        // per-account file. Serialize the compare and atomic replacement.
        using var mutex = new Mutex("Glancy.UserState." + SavedLockName(path),
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try
        {
            if (!mutex.WaitOne(1000))
                throw new IOException("Storage busy.");
        }
        catch (AbandonedMutexException) { /* The snapshot must still match. */ }
        try
        {
            if (!IsCurrent(UserFile.Read(path, 4 * 1024 * 1024)))
            {
                _retry = null;
                throw new InvalidDataException();
            }
            UserFile.Replace(path, bytes);
            _snapshot = SHA256.HashData(bytes);
        }
        finally { mutex.ReleaseMutex(); }
#endif
        _value = next;
        _retry = null;
    }
}
