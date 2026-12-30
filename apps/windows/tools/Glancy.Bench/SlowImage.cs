using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Glancy.Bench;

// A delayed first read of one new fixture on a local volume. No network,
// driver, changes to the reader, special file paths or arbitrary lock target.
internal static class SlowImage
{
    private const string Digest = "0CDD943CFFDB5DB20623104C479692BFB2A1889EF9C20381C1F9B32D09C3890E";

    internal static int Run(string output)
    {
        string root = Path.GetFullPath(output);
        if (Path.Exists(root) || !Path.IsPathFullyQualified(output) || root.StartsWith(@"\\") ||
            new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new IOException("Provide a new local fixture directory.");
        Directory.CreateDirectory(root);
        string file = Path.Combine(root, "map.png");
        string document = Path.Combine(root, "slow.md");
        using (var bytes = typeof(SlowImage).Assembly.GetManifestResourceStream("map.png")!)
        using (var copy = new FileStream(file, FileMode.CreateNew))
            bytes.CopyTo(copy);
        if (Hash(file) != Digest) throw new InvalidDataException("Unexpected map digest.");
        var sample = new StringBuilder("# 观测日志 · Coast\n\n");
        for (int i = 1; i <= 6; ++i) sample.AppendLine($"上行 {i} · West quay, early light.").AppendLine();
        sample.AppendLine("![座位分布](map.png)").AppendLine();
        sample.AppendLine("静水线 COAST-511 清晨的第一班渡船。").AppendLine();
        sample.AppendLine("岸边记录 · Keep this line in sight.").AppendLine();
        for (int i = 1; i <= 215; ++i)
        {
            if (i == 40)
                sample.Append("## 交接\n\n```mermaid\nflowchart TD\n A[北岸] --> B[南岸]\n```\n\n图后定位 BERTH-40\n\n");
            if (i == 100)
                sample.Append("<details open><summary>潮汐表</summary>\n\n清晨涨潮。\\\n北岸换班。\\\n晴间多云。\n\n</details>\n\n折叠后定位 BERTH-100\n\n");
            sample.AppendLine($"下行 {i} · A quiet morning on the river.").AppendLine();
        }
        using (var writer = new StreamWriter(new FileStream(document, FileMode.CreateNew), new UTF8Encoding(false)))
            writer.Write(sample);
        var original = Hash(document);
        Hold(file, original);
        if (Hash(file) != Digest || Hash(document) != original)
            throw new InvalidDataException("Changed sample.");
        return 0;
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void Hold(string file, string hash)
    {
        // Do not pass our private OVERLAPPED to a handle bound to the
        // .NET completion port. Only this event consumes the notification.
        const uint read = 0x80000000, overlapped = 0x40000000, openLink = 0x00200000;
        using var handle = CreateFileW(file, read, FileShare.ReadWrite, 0, FileMode.Open, overlapped | openLink, 0);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastPInvokeError());
        if (File.GetAttributes(handle).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Unexpected link.");
        using var signal = new ManualResetEvent(false);
        var io = Marshal.AllocHGlobal(Marshal.SizeOf<OverlappedStatus>());
        try
        {
            Marshal.StructureToPtr(new OverlappedStatus { Event = signal.SafeWaitHandle.DangerousGetHandle() }, io, false);
            const uint RequestLevelOne = 0x90000;
            if (DeviceIoControl(handle, RequestLevelOne, 0, 0, 0, 0, 0, io))
                throw new IOException("The fixture must have a pending first read.");
            int error = Marshal.GetLastPInvokeError();
            if (error != 997) throw new Win32Exception(error);
            try
            {
                Console.WriteLine($"READY slow.md {hash} map.png {Digest} {DateTime.UtcNow:O}");
                if (!signal.WaitOne(90000)) throw new TimeoutException("No read requested.");
            }
            finally
            {
                // Keep the OVERLAPPED and event alive until completion even
                // when the actor never opens the sample.
                if (!signal.WaitOne(0)) CancelIoEx(handle, io);
                if (!GetOverlappedResult(handle, io, out _, true) && Marshal.GetLastPInvokeError() != 995)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            long start = Stopwatch.GetTimestamp();
            Console.WriteLine($"BREAK {DateTime.UtcNow:O}");
            do { Thread.Sleep(Math.Max(1, 5000 - (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds)); }
            while (Stopwatch.GetElapsedTime(start).TotalSeconds < 5);
            handle.Dispose();
            Console.WriteLine($"RELEASE {DateTime.UtcNow:O} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2}");
        }
        finally { Marshal.FreeHGlobal(io); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OverlappedStatus
    {
        public nuint Status, Information;
        public long Offset;
        public nint Event;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security,
        FileMode mode, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, nint input, uint inputLength,
        nint output, uint outputLength, nint bytes, nint overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle handle, nint overlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle handle, nint overlapped, out uint length, bool wait);
}
