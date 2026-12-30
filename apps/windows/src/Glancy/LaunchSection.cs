using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Glancy.Files;
using Microsoft.Win32.SafeHandles;

namespace Glancy;

// The named directory only holds a hint. Both endpoints must prove that
// the indicated Glancy process actually holds the anonymous section.
// No view in another process is writable through this API.
internal sealed class LaunchSection : IDisposable
{
    private readonly MemoryMappedFile _memory;
    private const uint FileMapRead = 4;
    private const int Header = 32;
    private static readonly Guid Listener = new("f2221263-100f-4e99-8955-0c92150a727d");

    internal LaunchSection(Guid ticket, Guid signal, byte[]? body = null)
    {
        _memory = MemoryMappedFile.CreateNew(null, Size(body != null));
        try
        {
            using var view = _memory.CreateViewAccessor();
            var kind = body == null ? Listener : signal;
            view.Write(0, ref kind);
            view.Write(16, ref ticket);
            if (body == null) return;
            view.Write(Header, Environment.TickCount64 + 2000);
            view.Write(Header + 8, body.Length);
            view.WriteArray(Header + 12, body, 0, body.Length);
        }
        catch
        {
            _memory.Dispose();
            throw;
        }
    }

    internal long Handle => _memory.SafeMemoryMappedFileHandle.DangerousGetHandle().ToInt64();
    public void Dispose() => _memory.Dispose();

    internal static Guid Signal(int pid, long handle) =>
        Read(pid, handle, Listener, false, out var signal, out _) == null ? Guid.Empty : signal;

    internal static byte[]? Packet(int pid, long handle, Guid signal, out Guid ticket, out long expires) =>
        Read(pid, handle, signal, true, out ticket, out expires);

    private static int Size(bool request) => request ? Header + 12 + OpenPacket.Maximum + 8 : Header;

    private static byte[]? Read(int pid, long handle, Guid expected, bool request, out Guid ticket, out long expires)
    {
        ticket = default;
        expires = 0;
        if (pid <= 0 || handle <= 0 || expected == Guid.Empty) return null;
        // Pin the process identity across validation and duplication. Neither
        // an image name alone nor a PID stored in a shared page proves origin.
        const int queryLimitedInformation = 0x1000, duplicate = 0x40;
        using var process = OpenProcess(queryLimitedInformation | duplicate, false, pid);
        if (process.IsInvalid || !SameInstallation(process, pid)) return null;
        if (!DuplicateHandle(process, (nint)handle, -1, out var copy, FileMapRead, false, 0))
            return null;
        using (copy)
        {
            nint address = MapViewOfFile(copy, FileMapRead, 0, 0, (nuint)Size(request));
            if (address == 0) return null;
            try
            {
                if (Marshal.PtrToStructure<Guid>(address) != expected) return null;
                ticket = Marshal.PtrToStructure<Guid>(address + 16);
                if (ticket == Guid.Empty) return null;
                if (!request) return [];
                int count = Marshal.ReadInt32(address, Header + 8);
                if (count is < 8 or > OpenPacket.Maximum + 8) return null;
                expires = Marshal.ReadInt64(address, Header);
                var message = new byte[count];
                Marshal.Copy(address + Header + 12, message, 0, count);
                return message;
            }
            finally { UnmapViewOfFile(address); }
        }
    }

    private static bool SameInstallation(SafeProcessHandle process, int pid)
    {
        if (!ProcessIdToSessionId(pid, out var session) ||
            !ProcessIdToSessionId(Environment.ProcessId, out var here) || session != here ||
            !OpenProcessToken(process, 0xA, out var token)) return false;
        using (token)
        using (var caller = WindowsIdentity.GetCurrent())
        using (var peer = new WindowsIdentity(token.DangerousGetHandle()))
        {
            if (caller.User == null || peer.User == null || !caller.User.Equals(peer.User) ||
                Admin(caller) != Admin(peer)) return false;
        }
        var path = new char[32768];
        int length = path.Length;
        return QueryFullProcessImageNameW(process, 0, path, ref length) &&
            DocumentPaths.Comparer.Equals(new string(path, 0, length), Environment.ProcessPath);

        static bool Admin(WindowsIdentity user) =>
            new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    private static extern bool ProcessIdToSessionId(int pid, out int session);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, int flags,
        [Out] char[] name, ref int length);
    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, int access, out SafeAccessTokenHandle token);
    [DllImport("kernel32.dll")]
    private static extern bool DuplicateHandle(SafeProcessHandle process, nint source, nint self,
        out SafeMemoryMappedFileHandle copy, uint access, bool inherit, int options);
    [DllImport("kernel32.dll")]
    private static extern nint MapViewOfFile(SafeMemoryMappedFileHandle file, uint access,
        int high, int low, nuint bytes);
    [DllImport("kernel32.dll")]
    private static extern bool UnmapViewOfFile(nint address);
}
