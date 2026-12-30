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
    // The directory contains only two session-local rendezvous identifiers
    // and a PID. Each secondary launch owns its own short-lived payload.
    private const int Owner = 0, Signal = 4, Request = 20, DirectorySize = 36;
    private const int Sender = 0, Result = 4, Expires = 8, Count = 16, Payload = 20;
    private const int MessageSize = Payload + OpenPacket.Maximum + 8;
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
        _name = $"Glancy.Open.3.{self.SessionId}.{sid}.{admin}.{install}";
        _access = $"D:P(A;;GA;;;{sid})S:(ML;;NWNR;;;{(admin ? "HI" : "ME")})";
    }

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
                        return Send(directory, LaunchBatch.Create(paths).Encode());
                    }
                }
                finally { gate.ReleaseMutex(); }
            }
            catch (Exception e) when (Unavailable(e)) { return DeliveryStatus.Busy; }
        }
    }

    private void Listen(Func<LaunchBatch, CancellationToken, Task> deliver)
    {
        var signal = Guid.NewGuid();
        _arrival = new EventWaitHandle(false, EventResetMode.AutoReset, ArrivalName(signal), Local, out bool created);
        if (!created) throw new IOException();
        _published = Create(_name, DirectorySize);
        _directory = ReadWrite(_name, DirectorySize);
        _directory.Write(Owner, Environment.ProcessId);
        _directory.Write(Signal, ref signal);
        _registration = ThreadPool.RegisterWaitForSingleObject(_arrival, (_, _) => Receive(deliver),
            null, Timeout.Infinite, false);
    }

    private DeliveryStatus Send(MemoryMappedViewAccessor directory, byte[] body)
    {
        var owner = directory.ReadInt32(Owner);
        if (!SameProgram(owner)) return DeliveryStatus.Busy;
        directory.Read(Signal, out Guid signal);
        using var arrival = EventWaitHandle.OpenExisting(ArrivalName(signal), Local);
        var id = Guid.NewGuid();
        using var reply = new EventWaitHandle(false, EventResetMode.AutoReset, ReplyName(id), Local, out bool created);
        if (!created) return DeliveryStatus.Busy;
        using var packet = Create(MessageName(id), MessageSize);
        using var message = ReadWrite(MessageName(id), MessageSize);
        message.Write(Sender, Environment.ProcessId);
        message.Write(Count, body.Length);
        message.WriteArray(Payload, body, 0, body.Length);
        message.Write(Expires, Environment.TickCount64 + 2000);
        if (owner != Environment.ProcessId) AllowSetForegroundWindow(owner);
        directory.Write(Request, ref id);
        arrival.Set();
        return reply.WaitOne(4000) && message.ReadInt32(Result) == 1
            ? DeliveryStatus.Delivered : DeliveryStatus.Busy;
    }

    private async void Receive(Func<LaunchBatch, CancellationToken, Task> deliver)
    {
        try
        {
            Guid id;
            CancellationToken stop;
            lock (_sync)
            {
                if (_directory == null) return;
                _directory.Read(Request, out id);
                if (id == Guid.Empty) return;
                var empty = Guid.Empty;
                _directory.Write(Request, ref empty);
                stop = _stop.Token;
            }
            using var reply = EventWaitHandle.OpenExisting(ReplyName(id), Local);
            try
            {
                using var message = ReadWrite(MessageName(id), MessageSize);
                int bytes = message.ReadInt32(Count);
                if (bytes is < 8 or > OpenPacket.Maximum + 8 || Payload + bytes > message.Capacity ||
                    !SameProgram(message.ReadInt32(Sender))) return;
                long left = message.ReadInt64(Expires) - Environment.TickCount64;
                if (left is <= 0 or > 2000) return;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter((int)left);
                var body = new byte[bytes];
                if (message.ReadArray(Payload, body, 0, body.Length) != body.Length) return;
                using var stream = new MemoryStream(body, writable: false);
                var batch = await LaunchBatch.Read(stream, deadline.Token).ConfigureAwait(false);
                if (stream.Position != stream.Length) return;
                deadline.Token.ThrowIfCancellationRequested();
                await deliver(batch, deadline.Token).ConfigureAwait(false);
                message.Write(Result, 1);
            }
            finally { reply.Set(); }
        }
        catch (Exception e) when (Unavailable(e)) { }
    }

    private static bool Unavailable(Exception e) => e is IOException or InvalidDataException or ArgumentException
        or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException or Win32Exception
        or WaitHandleCannotBeOpenedException or NotSupportedException or System.Security.SecurityException;

    private string MessageName(Guid id) => $"{_name}.Data.{id:N}";
    private string ArrivalName(Guid id) => $"{_name}.Arrival.{id:N}";
    private string ReplyName(Guid id) => $"{_name}.Reply.{id:N}";

    private static bool SameProgram(int id)
    {
        try
        {
            using var peer = Process.GetProcessById(id);
            using var self = Process.GetCurrentProcess();
            return self.SessionId == peer.SessionId && Environment.ProcessPath is { } path &&
                DocumentPaths.Comparer.Equals(peer.MainModule?.FileName, path);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception
            or NotSupportedException) { return false; }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _registration?.Unregister(null);
            _directory?.Dispose();
            _directory = null;
            _published?.Dispose();
            _arrival?.Dispose();
        }
        _stop.Cancel();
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
