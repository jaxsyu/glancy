using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Glancy.Files;
using Microsoft.Win32.SafeHandles;

namespace Glancy;

internal enum DeliveryStatus { Listening, Delivered, Busy }

internal sealed class OpenDelivery : IDisposable
{
    // Only process IDs and opaque handle numbers go in the named directory.
    private const int Owner = 0, Listener = 8, Sender = 16, Request = 24, DirectorySize = 32;
    private Guid _signal;
    private LaunchSection? _listener;
    private bool _retiring;
    private static readonly NamedWaitHandleOptions Local = new() { CurrentUserOnly = true, CurrentSessionOnly = true };
    private readonly CancellationTokenSource _stop = new();
    private readonly object _sync = new();
    private readonly string _name, _access;
    private SafeMemoryMappedFileHandle? _published;
    private MemoryMappedViewAccessor? _directory;
    private EventWaitHandle? _arrival;
    private RegisteredWaitHandle? _registration;

    internal OpenDelivery()
    {
        using var user = WindowsIdentity.GetCurrent();
        using var self = Process.GetCurrentProcess();
        var admin = new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
        var image = Environment.ProcessPath?.ToUpperInvariant() ?? "";
        var install = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(image)).AsSpan(0, 16));
        var sid = user.User?.Value ?? throw new InvalidOperationException();
        _name = $"Glancy.Open.4.{self.SessionId}.{sid}.{admin}.{install}";
        _access = $"D:P(A;;GA;;;{sid})S:(ML;;NWNR;;;{(admin ? "HI" : "ME")})";
    }

    private readonly TaskCompletionSource<Func<LaunchBatch, CancellationToken, Task>> _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void Ready(Func<LaunchBatch, CancellationToken, Task> accept) => _ready.SetResult(accept);

    // Keep the original deadline even while the first reader is starting.
    // Re-election after a closing owner follows the same path.
    internal Task<DeliveryStatus> Start(string[] paths) => Start(paths, async (batch, token) =>
    {
        var accept = await _ready.Task.WaitAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        await accept(batch, token).ConfigureAwait(false);
    });

    internal Task<DeliveryStatus> Start(string[] paths, Func<LaunchBatch, CancellationToken, Task> deliver)
    {
        // First launch does not queue or wait for a worker. A secondary
        // caller serializes with other senders without holding up the UI.
        var first = Connect(false);
        return first.HasValue ? Task.FromResult(first.Value) :
            Task.Run(() => Connect(true) ?? DeliveryStatus.Busy);

        DeliveryStatus? Connect(bool wait)
        {
            try
            {
                using var gate = new Mutex(false, _name + ".Gate", Local);
                try { if (!gate.WaitOne(wait ? 4500 : 0)) return null; }
                catch (AbandonedMutexException) { }
                try
                {
                    for (int attempt = 0; ; attempt++)
                    {
                        MemoryMappedViewAccessor directory;
                        try { directory = ReadWrite(_name, DirectorySize); }
                        catch (FileNotFoundException)
                        {
                            Listen(deliver);
                            return DeliveryStatus.Listening;
                        }
                        using (directory)
                        {
                            if (!wait) return null;
                            if (Send(directory, paths) is { } status) return status;
                        }
                        // A retiring listener drains its state before releasing
                        // the directory. Never replay a published batch.
                        if (attempt >= 30) return DeliveryStatus.Busy;
                        Thread.Sleep(50);
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
            catch (Exception e) when (Unavailable(e)) { return DeliveryStatus.Busy; }
        }
    }

    private void Listen(Func<LaunchBatch, CancellationToken, Task> deliver)
    {
        _signal = Guid.NewGuid();
        _arrival = NewEvent(ArrivalName(_signal));
        _listener = new LaunchSection(_signal, Guid.Empty);
        _published = Create(_name, DirectorySize);
        _directory = ReadWrite(_name, DirectorySize);
        _directory.Write(Listener, _listener.Handle);
        _directory.Write(Owner, Environment.ProcessId);
        _registration = ThreadPool.RegisterWaitForSingleObject(_arrival, (_, _) => Receive(deliver),
            null, Timeout.Infinite, false);
    }

    private static EventWaitHandle NewEvent(string name, bool set = false)
    {
        var result = new EventWaitHandle(set, EventResetMode.AutoReset, name, Local, out bool created);
        if (created) return result;
        result.Dispose();
        throw new IOException();
    }

    private DeliveryStatus? Send(MemoryMappedViewAccessor directory, string[] paths)
    {
        int owner = directory.ReadInt32(Owner);
        if (owner == 0) return null;
        Guid signal = LaunchSection.Signal(owner, directory.ReadInt64(Listener));
        if (signal == Guid.Empty ||
            !EventWaitHandle.TryOpenExisting(ArrivalName(signal), Local, out var arrival)) return null;
        using (arrival)
        {
            var id = Guid.NewGuid();
            using var ticket = NewEvent(TicketName(id), true);
            using var reply = NewEvent(ReplyName(id));
            using var refused = NewEvent(RefusedName(id));
            using var section = new LaunchSection(id, signal, LaunchBatch.Create(paths).Encode());
            if (directory.ReadInt32(Owner) != owner) return null;
            if (owner != Environment.ProcessId) AllowSetForegroundWindow(owner);
            directory.Write(Sender, Environment.ProcessId);
            directory.Write(Request, section.Handle);
            arrival.Set();
            return WaitHandle.WaitAny([reply, refused], 4000) == 0
                ? DeliveryStatus.Delivered : DeliveryStatus.Busy;
        }
    }

    private async void Receive(Func<LaunchBatch, CancellationToken, Task> deliver)
    {
        try
        {
            int pid;
            long handle;
            CancellationToken stop;
            lock (_sync)
            {
                if (_directory == null || _retiring) return;
                pid = _directory.ReadInt32(Sender);
                handle = _directory.ReadInt64(Request);
                if (handle == 0) return;
                _directory.Write(Request, 0L);
                stop = _stop.Token;
            }
            var body = LaunchSection.Packet(pid, handle, _signal, out var id, out long expires);
            if (body == null) return;
            using var ticket = EventWaitHandle.OpenExisting(TicketName(id), Local);
            if (!ticket.WaitOne(0)) return;
            using var refused = EventWaitHandle.OpenExisting(RefusedName(id), Local);
            bool accepted = false;
            try
            {
                using var reply = EventWaitHandle.OpenExisting(ReplyName(id), Local);
                long left = expires - Environment.TickCount64;
                if (left is <= 0 or > 2000) return;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter((int)left);
                using var stream = new MemoryStream(body, writable: false);
                var batch = await LaunchBatch.Read(stream, deadline.Token).ConfigureAwait(false);
                if (stream.Position != stream.Length) return;
                deadline.Token.ThrowIfCancellationRequested();
                await deliver(batch, deadline.Token).ConfigureAwait(false);
                accepted = reply.Set();
            }
            finally { if (!accepted) refused.Set(); }
        }
        catch (Exception e) when (Unavailable(e)) { }
    }

    private static bool Unavailable(Exception e) => e is IOException or InvalidDataException or ArgumentException
        or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException or Win32Exception
        or WaitHandleCannotBeOpenedException or NotSupportedException or System.Security.SecurityException;

    private string TicketName(Guid id) => $"{_name}.Ticket.{id:N}";
    private string RefusedName(Guid id) => $"{_name}.Refused.{id:N}";
    private string ArrivalName(Guid id) => $"{_name}.Arrival.{id:N}";
    private string ReplyName(Guid id) => $"{_name}.Reply.{id:N}";

    internal void Retire()
    {
        lock (_sync)
        {
            if (_retiring) return;
            _retiring = true;
            _directory?.Write(Owner, 0);
            _registration?.Unregister(null);
        }
        _stop.Cancel();
    }

    public void Dispose()
    {
        Retire();
        lock (_sync)
        {
            _directory?.Dispose();
            _directory = null;
            _published?.Dispose();
            _arrival?.Dispose();
            _listener?.Dispose();
        }
        _stop.Dispose();
    }

    private static MemoryMappedViewAccessor ReadWrite(string name, int bytes)
    {
        using var map = MemoryMappedFile.OpenExisting(@"Local\" + name, MemoryMappedFileRights.ReadWrite);
        return map.CreateViewAccessor(0, bytes, MemoryMappedFileAccess.ReadWrite);
    }

    // No file is opened or created. Restrict the section at creation time,
    // before its name can be used, and reject pre-existing sections.
    private SafeMemoryMappedFileHandle Create(string name, int bytes)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(_access, 1, out nint descriptor, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var security = new Attributes { Size = Marshal.SizeOf<Attributes>(), Descriptor = descriptor };
            var handle = CreateFileMappingW(-1, ref security, 4, 0, bytes, @"Local\" + name);
            int error = Marshal.GetLastPInvokeError();
            if (!handle.IsInvalid && error != 183) return handle;
            handle.Dispose();
            throw new Win32Exception(error);
        }
        finally { LocalFree(descriptor); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes
    {
        internal int Size;
        internal nint Descriptor;
        internal int Inherit;
    }

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string sddl, int version, out nint descriptor, nint length);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeMemoryMappedFileHandle CreateFileMappingW(nint file, ref Attributes security,
        int protect, int high, int low, string name);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool AllowSetForegroundWindow(int id);
}
