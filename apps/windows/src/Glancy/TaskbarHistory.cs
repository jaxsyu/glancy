using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Shell;
using Glancy.Files;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

// Publish only links to this executable. JumpPath and SHAddToRecentDocs
// resolve the document or update the system-wide history.
internal sealed class TaskbarHistory
{
    internal const string AppId = "Glancy.Reader";
    private readonly string _image;
    private bool _bound;
    private readonly PersonalState<RecentList> _store;
    private readonly Action _notify;
    private readonly object _gate = new();
    private long _revision;
    private bool _running;
    private Task _work = Task.CompletedTask;
    private volatile bool _unavailable;
    private volatile bool _limited;

    private TaskbarHistory(string image, PersonalState<RecentList> store, Action notify)
    {
        _image = image;
        _store = store;
        _notify = notify;
        store.Changed += Refresh;
    }

    internal bool Unavailable => _unavailable;
    internal bool Limited => _limited;

    internal static TaskbarHistory? Attach(PersonalState<RecentList> store, Action notify)
    {
        // A test host or independent reader must not own the installed list.
        if (Environment.ProcessPath is not { } image ||
            !DocumentPaths.Comparer.Equals(Path.GetFileName(image), "Glancy.exe")) return null;
        var history = new TaskbarHistory(image, store, notify);
        history._bound = SetCurrentProcessExplicitAppUserModelID(AppId) >= 0;
        history._unavailable = !history._bound;
        return history;
    }

    internal void Refresh()
    {
        lock (_gate)
        {
            ++_revision;
            if (_running) return;
            _running = true;
            _work = Task.Run(Drain);
        }
    }

    // Coalesce bursts. Never call Explorer from the UI or from the queue
    // that persists the user's settings. A durable clear is retried at startup.
    private async Task Drain()
    {
        while (true)
        {
            long revision;
            lock (_gate) revision = _revision;
            long generation = _store.Generation;
            var list = _store.Value;
            if (_store.Fault == DataFault.None)
            {
                try
                {
                    var result = await ShellThread.Run(() =>
                    {
                        return PublishCurrent(list, revision, generation);
                    }, default).ConfigureAwait(false);
                    if (result != null)
                    {
                        if (result.Cleared || list.Items.Any(i => !i.HiddenOnTaskbar && result.Removed.Contains(i.Path)))
                            await _store.Reconcile(generation,
                                (current, same) => current.Acknowledge(list, result.Removed, same && result.Cleared))
                                .ConfigureAwait(false);
                        Status(list.ClearTaskbar && !result.Cleared, result.Limited);
                    }
                }
                catch (Exception e) when (e is InvalidOperationException or InvalidCastException
                    or ArgumentException or ExternalException ||
                    UserFile.Expected(e))
                {
                    Status(true, false);
                }
            }
            lock (_gate)
            {
                if (revision != _revision) continue;
                _running = false;
                return;
            }
        }
    }

    internal void Flush()
    {
        Task pending;
        lock (_gate) pending = _work;
        // A third-party shell extension must never hold shutdown indefinitely.
        _ = Task.WhenAny(pending, Task.Delay(1000)).GetAwaiter().GetResult();
    }

    private void Status(bool unavailable, bool limited)
    {
        if (_unavailable == unavailable && _limited == limited) return;
        _unavailable = unavailable;
        _limited = limited;
        _notify();
    }

    private sealed class Update
    {
        internal readonly HashSet<string> Removed = new(DocumentPaths.Comparer);
        internal bool Limited, Cleared;
    }

    private Update? PublishCurrent(RecentList list, long revision, long generation)
    {
        using var user = WindowsIdentity.GetCurrent();
        using var gate = new Mutex("Glancy.Taskbar." + user.User?.Value,
            new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });
        try { if (!gate.WaitOne(1500)) throw new IOException("Jump List busy."); }
        catch (AbandonedMutexException) { }
        try
        {
            if (revision != Interlocked.Read(ref _revision) || generation != _store.Generation ||
                !_store.CurrentForPublication(list)) return null;
            if (!_bound)
            {
                Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(AppId));
                _bound = true;
            }
            return Publish(list);
        }
        finally { gate.ReleaseMutex(); }
    }

    private Update Publish(RecentList list)
    {
        var result = new Update();
        var tasks = Tasks(list, _image, Ui.T("最近文档", "Recent documents"));
        // WPF does not return a failure for an empty CommitList. Always
        // remove old destinations with a checked HRESULT before repopulating
        // after a clear, including a clear immediately followed by an open.
        if (list.ClearTaskbar || list.Items.Length == 0)
            EmptyCategory();
        if (list.ClearTaskbar)
        {
            ClearAutomatic();
            result.Cleared = true;
        }
        if (list.Items.Length > 0)
        {
            var jump = new JumpList(tasks, showFrequent: false, showRecent: false);
            jump.JumpItemsRejected += (_, args) =>
            {
                for (int i = 0; i < args.RejectionReasons.Count; ++i)
                    if (args.RejectionReasons[i] != JumpItemRejectionReason.RemovedByUser)
                        result.Limited = true;
            };
            jump.JumpItemsRemovedByUser += (_, args) =>
            {
                foreach (var item in args.RemovedItems.OfType<JumpTask>())
                    if (DocumentPaths.Comparer.Equals(item.ApplicationPath, _image) &&
                        item.Arguments is { Length: > 2 } argument && argument[0] == '"' && argument[^1] == '"')
                        result.Removed.Add(argument[1..^1]);
            };
            // Let WPF report shell removals even when disabling tracking.
            jump.Apply();
            if (tasks.Length == 0 && !list.ClearTaskbar)
                EmptyCategory();
        }
        return result;
    }

    internal static JumpTask[] Tasks(RecentList list, string image, string category) =>
        list.Destinations().Select(entry => new JumpTask
        {
            CustomCategory = category,
            Title = Path.GetFileName(entry.Path),
            Description = Path.GetDirectoryName(entry.Path) ?? "",
            ApplicationPath = image,
            Arguments = "\"" + entry.Path + "\""
        }).ToArray();

    private static void EmptyCategory()
    {
        var id = new Guid("77f10cf0-3db5-4966-b520-b7c54fd35ed6");
        var destination = (IDestinations)Activator.CreateInstance(Type.GetTypeFromCLSID(id, true)!)!;
        try
        {
            destination.SetAppID(AppId);
            var array = new Guid("92ca9dcd-5622-4bba-a805-5e9f541bd8c9");
            destination.BeginList(out _, ref array, out var removed);
            try { destination.CommitList(); }
            finally { if (removed != 0) Marshal.Release(removed); }
        }
        finally { Marshal.FinalReleaseComObject(destination); }
    }

    private static void ClearAutomatic()
    {
        var id = new Guid("86c14003-4d6b-4ef3-a7b4-0506663b2e68");
        var history = (IHistory)Activator.CreateInstance(Type.GetTypeFromCLSID(id, true)!)!;
        try
        {
            history.SetAppID(AppId);
            history.RemoveAllDestinations();
        }
        finally { Marshal.FinalReleaseComObject(history); }
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [ComImport, Guid("6332debf-87b5-4670-90c0-5e57b408a49e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDestinations
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void BeginList(out uint slots, ref Guid iid, out nint removed);
        void AppendCategory(nint name, nint entries);
        void AppendKnownCategory(int category);
        void AddUserTasks(nint tasks);
        void CommitList();
    }

    [ComImport, Guid("12337d35-94c6-48a0-bce7-6a9c69d4d600"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IHistory
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void RemoveDestination(nint destination);
        void RemoveAllDestinations();
    }
}
