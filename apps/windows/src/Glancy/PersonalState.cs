using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Glancy.Files;

namespace Glancy;

internal enum StoreAction { Read, Save, Clear, Restart }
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
    private volatile StoreAction _action;
    private volatile byte[]? _unreadable = null;
    private volatile bool _repeated = false;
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
    internal StoreAction Action => _action;
    internal bool CanRestart => _value is Reading.RecentList && _repeated && _unreadable != null && !Busy &&
        _action == StoreAction.Read && _fault is DataFault.Key or DataFault.Damaged;
    internal object? RecoveryTicket => CanRestart ? _unreadable : null;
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
        _action = StoreAction.Read;
        _repeated = false;
        var bytes = UserFile.Read(StorePath, 4 * 1024 * 1024, allowEmpty: _value is Reading.RecentList);
        if (_retry != null && !IsCurrent(bytes))
            _retry = null;
        if (bytes == null || _inactive != null && bytes.AsSpan().SequenceEqual("Glancy:off:1"u8))
        {
            _value = _initial;
        }
        else
        {
            var digest = SHA256.HashData(bytes);
            _repeated = _unreadable != null && digest.AsSpan().SequenceEqual(_unreadable);
            _unreadable = digest;
            if (bytes.Length == 0) throw new InvalidDataException();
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
        _unreadable = null;
        _snapshot = bytes == null ? null : SHA256.HashData(bytes);
#endif
        _fault = DataFault.None;
    }

    // Only offer this after a second failed read of the same protected bytes.
    // Preserve those bytes in the same account directory, never auto-enable history.
    internal Task? RestartIfCurrent(object? ticket, T empty)
    {
#if GLANCY_DIAG
        return null;
#else
        lock (_gate)
        {
            if (!CanRestart || _unreadable is not { } digest || !ReferenceEquals(ticket, digest) ||
                empty is not Reading.RecentList { Enabled: false, Items.Length: 0, ClearTaskbar: false } ||
                !_valid(empty) || _retry != null) return null;
            Interlocked.Increment(ref _generation);
            return Enqueue(() =>
            {
                _action = StoreAction.Restart;
                var path = StorePath;
                var bytes = Protect(empty);
                UserFile.Commit(path, () =>
                {
                    if (UserFile.Read(path, 4 * 1024 * 1024, allowEmpty: true) is not { } current ||
                        !SHA256.HashData(current).AsSpan().SequenceEqual(digest))
                        throw new InvalidDataException();
                    UserFile.Replace(path, bytes, path + "." + Guid.NewGuid().ToString("N") + ".bak");
                    _snapshot = SHA256.HashData(bytes);
                });
                // Old queued preferences belong to the backed-up list.
                _pendingEdits.Clear();
                _unreadable = null;
                _value = empty;
                _fault = DataFault.None;
            });
        }
#endif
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
    private bool IsCurrent(byte[]? bytes) => bytes == null ? _snapshot == null :
        _snapshot != null && SHA256.HashData(bytes).AsSpan().SequenceEqual(_snapshot);
#endif

#if !GLANCY_DIAG
    private byte[] Protect(T value)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, value));
        try { return ProtectedData.Protect(plain, _purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
#endif

    private void Write(Func<T, T> change)
    {
        _action = StoreAction.Save;
        var next = change(_value);
        if (next is Reading.RecentList { ClearTaskbar: true, Items.Length: 0 })
            _action = StoreAction.Clear;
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
        else bytes = Protect(next);
        var path = StorePath;
        UserFile.Commit(path, () =>
        {
            if (!IsCurrent(UserFile.Read(path, 4 * 1024 * 1024)))
            {
                _retry = null;
                throw new InvalidDataException();
            }
            UserFile.Replace(path, bytes);
            _snapshot = SHA256.HashData(bytes);
        });
#endif
        _value = next;
        _retry = null;
    }
}
