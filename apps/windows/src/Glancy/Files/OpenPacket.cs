using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Glancy.Files;

internal sealed record LaunchBatch(string[] Paths, int Rejected)
{
    internal static LaunchBatch Create(string[] input)
    {
        var paths = input.Where(Path.IsPathFullyQualified).ToArray();
        return new(paths, input.Length - paths.Length);
    }

    internal byte[] Encode()
    {
        var body = OpenPacket.Encode(Paths);
        var packet = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, Rejected);
        body.CopyTo(packet, 4);
        return packet;
    }

    internal static async Task<LaunchBatch> Read(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var rejected = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (rejected is < 0 or > 32767)
            throw new InvalidDataException();
        return new(await OpenPacket.Read(stream, token).ConfigureAwait(false), rejected);
    }
}

// One bounded, length-prefixed list per connection. This is intentionally
// not a command channel: only paths already resolved by the caller travel.
internal static class OpenPacket
{
    private const int Maximum = 128 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static byte[] Encode(IReadOnlyList<string> paths)
    {
        if (paths.Any(path => string.IsNullOrEmpty(path) || path.Contains('\0')))
            throw new InvalidDataException();
        var text = string.Join('\0', paths);
        var size = Utf8.GetByteCount(text);
        if (size > Maximum)
            throw new InvalidDataException();
        var result = new byte[4 + size];
        BinaryPrimitives.WriteInt32LittleEndian(result, size);
        Utf8.GetBytes(text, result.AsSpan(4));
        return result;
    }

    internal static async Task<string[]> Read(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is < 0 or > Maximum)
            throw new InvalidDataException();
        if (size == 0)
            return [];
        var payload = new byte[size];
        await stream.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        var paths = Utf8.GetString(payload).Split('\0');
        if (paths.Any(path => !Path.IsPathFullyQualified(path)))
            throw new InvalidDataException();
        return paths;
    }
}
