using System.Globalization;
using System.IO;
using Glancy.Files;
using System.Runtime.InteropServices;
using Glancy.Reading;
using Microsoft.Win32.SafeHandles;

namespace Glancy.Preview;

// Read the single inherited anonymous section and close it before parsing.
// There is no file, URL, command or general-purpose window-hosting entry.
internal sealed record Snapshot(nint Parent, uint Background, uint Foreground, byte[] Bytes, string? Selection)
{
    internal static Snapshot? Take(string[] args)
    {
        if (args.Length != 1 || !long.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out long handle) ||
            handle <= 0 || !IsProcessInJob(-1, 0, out bool isolated) || !isolated) return null;
        using var section = new SafeFileHandle((nint)handle, true);
        nint view = MapViewOfFile(section, 4, 0, 0, 32 + PreviewDocument.ByteLimit + 1);
        if (view == 0) return null;
        try
        {
            if (Marshal.ReadInt32(view) != 0x31504C47) return null;
            int count = Marshal.ReadInt32(view, 4);
            nint parent = Marshal.ReadIntPtr(view, 8);
            int pid = Marshal.ReadInt32(view, 16);
            if (count < 0 || count > PreviewDocument.ByteLimit + 1 || parent == 0 || pid <= 0 ||
                GetWindowThreadProcessId(parent, out int owner) == 0 || owner != pid ||
                GetPropW(parent, "Glancy.Preview.D2C35586") != pid) return null;
            int kind = Marshal.ReadInt32(view, 28);
            if (kind is not (0 or 1) || kind == 1 && (count is < 8 or > 65532 || count % 2 != 0)) return null;
            string? path = kind == 1 ? Marshal.PtrToStringUni(view + 32, count / 2) : null;
            if (path != null && (!LocalFile.ValidPath(path) || !MarkdownPath.IsMarkdownFile(path))) return null;
            var data = kind == 0 ? new byte[count] : [];
            if (data.Length != 0) Marshal.Copy(view + 32, data, 0, count);
            return new Snapshot(parent, (uint)Marshal.ReadInt32(view, 20),
                (uint)Marshal.ReadInt32(view, 24), data, path);
        }
        finally { UnmapViewOfFile(view); }
    }

    internal FileRevision? Version { get; private set; }

    internal bool Current()
    {
        if (Selection == null) return true;
        using var current = LocalFile.Open(Selection, out _);
        return current != null && LocalFile.Revision(current) == Version;
    }

    internal byte[] Read(CancellationToken token)
    {
        if (Selection == null) return Bytes;
        using var handle = LocalFile.Open(Selection, out _, share: FileShare.Read | FileShare.Delete)
            ?? throw new IOException();
        var version = LocalFile.Revision(handle);
        using var input = new FileStream(handle, FileAccess.Read);
        var bytes = new byte[(int)Math.Min(PreviewDocument.ByteLimit + 1, input.Length)];
        token.ThrowIfCancellationRequested();
        input.ReadExactly(bytes);
        Version = version;
        if (!Current()) throw new IOException();
        return bytes;
    }

    [DllImport("kernel32.dll")]
    private static extern bool IsProcessInJob(nint process, nint job, out bool isolated);
    [DllImport("kernel32.dll")]
    private static extern nint MapViewOfFile(SafeFileHandle file, uint access, int high, int low, nuint bytes);
    [DllImport("kernel32.dll")]
    private static extern bool UnmapViewOfFile(nint address);
    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint GetPropW(nint window, string name);
}
