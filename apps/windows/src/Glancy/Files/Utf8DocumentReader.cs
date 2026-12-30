using System.IO;
using System.Text;

namespace Glancy.Files;

internal enum DocumentReadStatus
{
    Read,
    Empty,
    Missing,
    NotAFile,
    DecodeFailed,
    Changed,
    NotLocal,
    AccessDenied,
    Failed,
}

internal sealed record DocumentBytes(
    DocumentReadStatus Status,
    byte[] Bytes,
    bool HasUtf8Bom,
    FileRevision? Revision = null);

internal sealed record DocumentText(
    DocumentReadStatus Status,
    string Text,
    bool HasUtf8Bom,
    FileRevision? Revision = null);

internal static class Utf8DocumentReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static DocumentBytes ReadSnapshot(string path, CancellationToken token = default,
        FileRevision? expected = null)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                if (expected.HasValue) return new(DocumentReadStatus.Changed, [], false);
                using var local = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return ReadSnapshot(local, token);
            }
            using var handle = LocalFile.Open(path, out var status);
            if (handle == null)
                return new DocumentBytes(status, [], false);
            var revision = LocalFile.Revision(handle);
            if (expected.HasValue && revision != expected.Value)
                return new(DocumentReadStatus.Changed, [], false);
            using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1);
            var snapshot = ReadSnapshot(stream, token);
            if (revision != LocalFile.Revision(handle))
                return new DocumentBytes(DocumentReadStatus.Changed, [], false);
            // A replace can leave the original handle valid but unreachable
            // by this name. Check the name again before parsing the snapshot.
            using var current = LocalFile.Open(path, out status);
            if (current == null || revision != LocalFile.Revision(current))
                return new DocumentBytes(DocumentReadStatus.Changed, [], false);
            return snapshot with { Revision = revision };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (FileNotFoundException)
        {
            return new DocumentBytes(DocumentReadStatus.Missing, [], false);
        }
        catch (DirectoryNotFoundException)
        {
            return new DocumentBytes(DocumentReadStatus.Missing, [], false);
        }
        catch (UnauthorizedAccessException)
        {
            return new DocumentBytes(DocumentReadStatus.AccessDenied, [], false);
        }
        catch (IOException)
        {
            return new DocumentBytes(DocumentReadStatus.Failed, [], false);
        }
    }

    internal static DocumentBytes ReadSnapshot(Stream stream, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (stream.CanSeek)
        {
            var length = stream.Length - stream.Position;
            if (length < 0 || length > Array.MaxLength)
                return new DocumentBytes(DocumentReadStatus.Failed, [], false);
            var result = GC.AllocateUninitializedArray<byte>((int)length);
            for (var offset = 0; offset < result.Length;)
            {
                token.ThrowIfCancellationRequested();
                var count = stream.Read(result, offset, Math.Min(64 * 1024, result.Length - offset));
                if (count == 0)
                    return new DocumentBytes(DocumentReadStatus.Changed, [], false);
                offset += count;
            }
            token.ThrowIfCancellationRequested();
            return stream.Length == stream.Position ? Complete(result) :
                new DocumentBytes(DocumentReadStatus.Changed, [], false);
        }
        using var memory = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }

            memory.Write(buffer, 0, read);
        }

        return Complete(memory.ToArray());
    }

    private static DocumentBytes Complete(byte[] bytes)
    {
        var bom = HasUtf8Bom(bytes);
        if (bytes.Length == 0 || (bom && bytes.Length == 3))
        {
            return new DocumentBytes(DocumentReadStatus.Empty, [], bom);
        }

        return new DocumentBytes(DocumentReadStatus.Read, bytes, bom);
    }

    public static DocumentText Decode(DocumentBytes snapshot)
    {
        if (snapshot.Status is not DocumentReadStatus.Read)
        {
            return new DocumentText(snapshot.Status, string.Empty, snapshot.HasUtf8Bom, snapshot.Revision);
        }

        var bytes = snapshot.Bytes;
        var offset = snapshot.HasUtf8Bom ? 3 : 0;
        try
        {
            var text = StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
            return new DocumentText(DocumentReadStatus.Read, text, snapshot.HasUtf8Bom, snapshot.Revision);
        }
        catch (DecoderFallbackException)
        {
            return new DocumentText(DocumentReadStatus.DecodeFailed, string.Empty, snapshot.HasUtf8Bom, snapshot.Revision);
        }
        catch (ArgumentException)
        {
            return new DocumentText(DocumentReadStatus.DecodeFailed, string.Empty, snapshot.HasUtf8Bom, snapshot.Revision);
        }
    }

    public static DocumentText ReadText(string path, CancellationToken token = default,
        FileRevision? expected = null) => Decode(ReadSnapshot(path, token, expected));

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
}
