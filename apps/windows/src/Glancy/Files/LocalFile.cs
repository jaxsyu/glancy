using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Glancy.Files;

internal readonly record struct FileRevision(uint Volume, ulong FileId, long Size, long WriteTime, long ChangeTime);

internal static class LocalFile
{
    internal static bool ValidComponent(string part)
    {
        if (part.Length is 0 or > 255 || part[^1] is ' ' or '.' ||
            part.Any(c => c < 32 || "<>:\"/\\|?*".Contains(c)))
            return false;
        var dot = part.IndexOf('.');
        var stem = (dot < 0 ? part : part[..dot]).TrimEnd(' ').ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
            && !(stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "0123456789¹²³".Contains(stem[3]));
    }

    internal static bool ValidPath(string path, bool directory = false) =>
        path.Length is >= 3 and <= 32766 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        path[2] == '\\' && (directory && path.Length == 3 || path[3..].Split('\\').All(ValidComponent));

    // Resolve the DOS drive first, before asking a filesystem about a path.
    // Never probe a mapped provider, device alias or UNC server.
    internal static SafeFileHandle? Open(string path, out DocumentReadStatus status,
        bool directory = false, FileShare share = FileShare.ReadWrite | FileShare.Delete)
    {
        return OpenChecked(path, out status, directory, share, false);
    }

    // Inspect a possible final symbolic link without following it. No file
    // data access. Only the image resolver may interpret the substitute name.
    internal static SafeFileHandle? Inspect(string path) =>
        OpenChecked(path, out _, false, FileShare.ReadWrite | FileShare.Delete, true);

    private static SafeFileHandle? OpenChecked(string path, out DocumentReadStatus status,
        bool directory, FileShare share, bool inspect)
    {
        status = DocumentReadStatus.NotLocal;
        if (!OperatingSystem.IsWindows() || !ValidPath(path, directory))
            return null;
        var target = new char[512];
        if (QueryDosDeviceW(path[..2], target, target.Length) == 0)
            return null;
        var end = Array.IndexOf(target, '\0');
        if (end <= 0)
            return null;
        var volume = new string(target, 0, end);
        return IsLocalVolume(volume) ? OpenLocal(volume + path[2..], share, out status, directory, inspect) : null;
    }

    internal static FileRevision Revision(SafeFileHandle file)
    {
        if (!GetFileInformationByHandle(file, out var data) ||
            !GetFileInformationByHandleEx(file, 0, out var basic, Marshal.SizeOf<BasicInfo>()))
            throw new IOException("Unable to verify the local file.");
        return new(data.Volume, ((ulong)data.IdHigh << 32) | data.IdLow,
            ((long)data.SizeHigh << 32) | data.SizeLow, basic.WriteTime, basic.ChangeTime);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoByHandle
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public long CreationTime, AccessTime, WriteTime, ChangeTime;
        public uint Attributes;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoByHandle data);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out BasicInfo data, int size);

    internal static bool IsLocalVolume(string target)
    {
        const string prefix = @"\Device\HarddiskVolume";
        return target.Length > prefix.Length && target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && target.Skip(prefix.Length).All(char.IsAsciiDigit);
    }

    internal static bool IsRegularFile(FileAttributes attributes)
    {
        const FileAttributes recall = (FileAttributes)(0x40000 | 0x400000);
        return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device
            | FileAttributes.Offline | recall)) == 0;
    }

    // Resolve the whole path in one kernel open. Do not follow reparse points
    // in any parent or reopen a checked path by name before consuming its bytes.
    private static SafeFileHandle? OpenLocal(string path, FileShare share, out DocumentReadStatus status,
        bool directory, bool inspect)
    {
        status = DocumentReadStatus.NotLocal;
        if (path.Length > 32766)
        {
            return null;
        }

        const uint caseInsensitive = 0x40, dontReparse = 0x1000;
        const uint readData = 1, readAttributes = 0x80, synchronize = 0x100000;
        const uint synchronous = 0x20, nonDirectory = 0x40, openReparsePoint = 0x200000, noRecall = 0x400000;
        var text = GCHandle.Alloc(path, GCHandleType.Pinned);
        GCHandle name = default;
        SafeFileHandle? handle = null;
        try
        {
            name = GCHandle.Alloc(new UnicodeString
            {
                Length = (ushort)(path.Length * 2),
                MaximumLength = (ushort)((path.Length + 1) * 2),
                Buffer = text.AddrOfPinnedObject(),
            }, GCHandleType.Pinned);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                ObjectName = name.AddrOfPinnedObject(),
                Attributes = caseInsensitive | dontReparse,
            };
            // FILE_DIRECTORY_FILE only permits a narrow subset of open
            // options. Keep NO_RECALL and OPEN_REPARSE_POINT for watches,
            // then require a real directory on this same asynchronous handle.
            var options = (inspect ? synchronous : directory ? 0u : synchronous | nonDirectory) |
                openReparsePoint | noRecall;
            var result = NtOpenFile(out handle, (inspect ? 0u : readData) | readAttributes | synchronize,
                ref attributes, out _, share, options);
            if (result != 0 || handle.IsInvalid)
            {
                status = result switch
                {
                    0xC0000034 or 0xC000003A => DocumentReadStatus.Missing,
                    0xC0000022 or 0xC0000061 => DocumentReadStatus.AccessDenied,
                    0xC00000BA => DocumentReadStatus.NotAFile,
                    0xC0000043 or 0xC0000056 => DocumentReadStatus.Changed,
                    _ => DocumentReadStatus.NotLocal,
                };
                return null;
            }
            var flags = File.GetAttributes(handle);
            if (inspect ? !IsRegularFile(flags & ~(FileAttributes.Directory | FileAttributes.ReparsePoint)) :
                flags.HasFlag(FileAttributes.Directory) != directory || !IsRegularFile(flags & ~FileAttributes.Directory))
                return null;
            status = DocumentReadStatus.Read;
            return handle;
        }
        finally
        {
            if (status != DocumentReadStatus.Read) handle?.Dispose();
            if (name.IsAllocated) name.Free();
            text.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length, MaximumLength;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public nint RootDirectory, ObjectName;
        public uint Attributes;
        public nint SecurityDescriptor, SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public nint Status, Information;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint QueryDosDeviceW(string drive, [Out] char[] target, int capacity);

    [DllImport("ntdll.dll", ExactSpelling = true)]
    private static extern uint NtOpenFile(out SafeFileHandle handle, uint access,
        ref ObjectAttributes attributes, out IoStatusBlock io, FileShare share, uint options);
}
