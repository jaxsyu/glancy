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
    AccessDenied,
    Failed,
}

internal sealed record DocumentBytes(
    DocumentReadStatus Status,
    byte[] Bytes,
    bool HasUtf8Bom);

internal sealed record DocumentText(
    DocumentReadStatus Status,
    string Text,
    bool HasUtf8Bom);

internal static class Utf8DocumentReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static DocumentBytes ReadSnapshot(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                return new DocumentBytes(DocumentReadStatus.NotAFile, [], false);
            }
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

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                FileOptions.SequentialScan);
            return ReadSnapshot(stream, token);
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

        var bytes = memory.ToArray();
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
            return new DocumentText(snapshot.Status, string.Empty, snapshot.HasUtf8Bom);
        }

        var bytes = snapshot.Bytes;
        var offset = snapshot.HasUtf8Bom ? 3 : 0;
        try
        {
            var text = StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
            return new DocumentText(DocumentReadStatus.Read, text, snapshot.HasUtf8Bom);
        }
        catch (DecoderFallbackException)
        {
            return new DocumentText(DocumentReadStatus.DecodeFailed, string.Empty, snapshot.HasUtf8Bom);
        }
        catch (ArgumentException)
        {
            return new DocumentText(DocumentReadStatus.DecodeFailed, string.Empty, snapshot.HasUtf8Bom);
        }
    }

    public static DocumentText ReadText(string path, CancellationToken token = default) =>
        Decode(ReadSnapshot(path, token));

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
}
