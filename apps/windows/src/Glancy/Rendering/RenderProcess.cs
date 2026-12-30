using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Glancy.Rendering;

// The mapping and two events are the only inherited objects. Job assignment
// is atomic with process creation, including in a parent job (e.g. a VM).
internal sealed class RenderProcess : WaitHandle
{
    private readonly SafeFileHandle _job;

    internal RenderProcess(SafeHandle mapping, SafeHandle input, SafeHandle output)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Glancy.Render.exe");
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var fingerprint = typeof(RenderProcess).Assembly.GetManifestResourceStream("Glancy.Render.sha256")
            ?? throw new InvalidDataException();
        using var reader = new StreamReader(fingerprint);
        if (file.Length is < 1 or > 8 * 1024 * 1024 ||
            !Convert.ToHexString(SHA256.HashData(file)).Equals(reader.ReadToEnd().Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();

        _job = CreateJobObjectW(0, null);
        try
        {
            Check(!_job.IsInvalid);
            var limits = new JobLimits
            {
                Flags = 0x2000 | 0x400 | 0x100 | 0x08, // kill on close, no fault dialog, memory, active processes
                MaxProcesses = 1, ProcessMemory = 128 * 1024 * 1024
            };
            Check(SetInformationJobObject(_job, 9, ref limits, Marshal.SizeOf<JobLimits>()));
            var child = Launch(path, _job, [mapping, input, output]);
            using var thread = new SafeWaitHandle(child.Thread, ownsHandle: true);
            SafeWaitHandle = new SafeWaitHandle(child.Process, ownsHandle: true);
        }
        catch
        {
            _job.Dispose();
            throw;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _job.Dispose();
        base.Dispose(disposing);
    }

    private static ProcessInfo Launch(string path, SafeFileHandle job, SafeHandle[] handles)
    {
        nuint size = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref size);
        if (size is 0 or > 65536) throw new Win32Exception(Marshal.GetLastWin32Error());
        nint list = 0, values = 0;
        bool ready = false;
        var copies = new SafeWaitHandle[handles.Length];
        try
        {
            list = Marshal.AllocHGlobal((int)size);
            Check(InitializeProcThreadAttributeList(list, 2, 0, ref size));
            ready = true;
            values = Marshal.AllocHGlobal((handles.Length + 1) * IntPtr.Size);
            Marshal.WriteIntPtr(values, job.DangerousGetHandle());
            Check(UpdateProcThreadAttribute(list, 0, 0x2000D, values, (nuint)IntPtr.Size, 0, 0));
            var command = new StringBuilder("Glancy.Render.exe", 256);
            for (int i = 0; i < handles.Length; i++)
            {
                Check(DuplicateHandle(-1, handles[i], -1, out copies[i], 0, true, 2));
                var handle = copies[i].DangerousGetHandle();
                Marshal.WriteIntPtr(values, (i + 1) * IntPtr.Size, handle);
                command.Append(' ').Append((ulong)handle);
            }
            Check(UpdateProcThreadAttribute(list, 0, 0x20002, values + IntPtr.Size,
                (nuint)(IntPtr.Size * handles.Length), 0, 0));
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Attributes = list };
            // Keep parent environment variables, document names and the
            // working directory out of the renderer.
            var environment = "SystemRoot=" + Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\0\0";
            const uint flags = 0x08000000 | 0x00080000 | 0x400; // no window, extended startup, UTF-16
            Check(CreateProcessW(path, command, 0, 0, true, flags, environment, AppContext.BaseDirectory,
                ref startup, out var child));
            return child;
        }
        finally
        {
            if (ready) DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
            Marshal.FreeHGlobal(values);
            foreach (var copy in copies) copy?.Dispose();
            GC.KeepAlive(job);
        }
    }

    private static void Check(bool success)
    {
        if (!success) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        internal int Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, Width, Height, Columns, Rows, Fill, Flags;
        internal ushort ShowWindow, ReservedSize;
        internal nint ReservedData, Input, Output, Error, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        internal nint Process, Thread;
        internal uint ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        internal long ProcessTime, JobTime;
        internal uint Flags;
        internal nuint Minimum, Maximum;
        internal uint MaxProcesses;
        internal nuint Affinity;
        internal uint Priority, Scheduling;
        internal ulong Reads, Writes, Other, ReadBytes, WrittenBytes, OtherBytes;
        internal nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits data, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nuint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, int flags, nuint attribute,
        nint value, nuint size, nint previous, nint returned);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(nint owner, SafeHandle source, nint target, out SafeWaitHandle copy,
        uint access, bool inherit, uint options);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string application, StringBuilder command, nint processSecurity,
        nint threadSecurity, bool inherit, uint flags, string environment, string directory,
        ref StartupInfo startup, out ProcessInfo process);
}
