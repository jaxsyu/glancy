using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Glancy.Files;

// App-owned state only. Each domain has its own version and commit point.
internal static class UserFile
{
    internal static string PathFor(string name)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrEmpty(root) || !LocalFile.ValidPath(root, directory: true))
            throw new IOException("Local application data unavailable.");
        using var appData = LocalFile.Open(root, out var status, directory: true);
        if (appData == null)
            throw StorageFailure(status);
        return Path.Combine(root, "Glancy", name);
    }

    private static Exception StorageFailure(DocumentReadStatus status) =>
        status == DocumentReadStatus.AccessDenied ? new UnauthorizedAccessException() :
            new IOException("Local storage unavailable.");

    internal static byte[]? Read(string path, int maxBytes, bool allowEmpty = false)
    {
        try
        {
            var status = DocumentReadStatus.Read;
            using var handle = OperatingSystem.IsWindows() ?
                LocalFile.Open(path, out status, share: FileShare.Read | FileShare.Delete) : null;
            if (OperatingSystem.IsWindows() && handle == null)
            {
                if (status == DocumentReadStatus.Missing)
                    return null;
                throw StorageFailure(status);
            }
            using var input = handle != null ? new FileStream(handle, FileAccess.Read) :
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var length = input.Length;
            if (length > maxBytes || length == 0 && !allowEmpty)
                throw new InvalidDataException();
            var bytes = new byte[(int)length];
            input.ReadExactly(bytes);
            return bytes;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string SavedLockName(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));

    internal static void Commit(string path, Action write)
    {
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
        try { write(); }
        finally { mutex.ReleaseMutex(); }
    }

    internal static void Replace(string path, byte[] bytes, string? backup = null)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var status = DocumentReadStatus.Read;
        using var lease = OperatingSystem.IsWindows() ? LocalFile.Open(folder, out status,
            directory: true, share: FileShare.ReadWrite) : null;
        if (OperatingSystem.IsWindows() && lease == null)
            throw StorageFailure(status);
        var pending = Path.Combine(folder, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            if (backup == null) File.Move(pending, path, overwrite: true);
            else File.Replace(pending, path, backup);
            created = false;
        }
        finally
        {
            if (created)
                File.Delete(pending);
        }
    }

    internal static bool Expected(Exception error) => error is IOException or UnauthorizedAccessException
        or InvalidDataException or JsonException or NotSupportedException or System.Security.SecurityException;
}
