using System.IO;
using System.Text;
using Glancy.Files;
using Xunit;

namespace Glancy.Tests;

public class OpenPacketTests
{
    [Fact]
    public async Task PathsRetainSpacesUnicodeAndOrder()
    {
        string[] paths = [Path.GetFullPath("(北) A.md"), Path.GetFullPath("e\u0301 + 📚.markdown")];
        using var stream = new MemoryStream(OpenPacket.Encode(paths));
        Assert.Equal(paths, await OpenPacket.Read(stream, default));
        Assert.Equal(stream.Length, stream.Position);
        using var empty = new MemoryStream(OpenPacket.Encode([]));
        Assert.Empty(await OpenPacket.Read(empty, default));
    }

    [Fact]
    public async Task InvalidItemsAreCountedWithoutGivingTheReceiverRelativePaths()
    {
        var path = Path.GetFullPath("北岸.md");
        var packet = LaunchBatch.Create(["Z:relative.md", path, "x"]).Encode();
        using var input = new MemoryStream(packet);
        var batch = await LaunchBatch.Read(input, default);
        Assert.Equal(2, batch.Rejected);
        Assert.Equal(path, Assert.Single(batch.Paths));
    }

    [Fact]
    public async Task RejectsRelativePathsTruncationAndInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => OpenPacket.Encode(["a\0b"]));
        Assert.Throws<InvalidDataException>(() => OpenPacket.Encode([new string('a', 131073)]));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read(OpenPacket.Encode(["file.md"])));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read([255, 255, 255, 255]));
        await Assert.ThrowsAsync<InvalidDataException>(() => Read([1, 0, 2, 0]));
        await Assert.ThrowsAsync<EndOfStreamException>(() => Read([3, 0, 0, 0, 65]));
        await Assert.ThrowsAsync<DecoderFallbackException>(() => Read([1, 0, 0, 0, 255]));

        static async Task Read(byte[] bytes)
        {
            using var input = new MemoryStream(bytes);
            await OpenPacket.Read(input, default);
        }
    }
}
