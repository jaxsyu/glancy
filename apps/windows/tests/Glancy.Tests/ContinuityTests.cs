using System.IO;
using System.Security.Cryptography;
using System.Text;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class ContinuityTests
{
    [Fact]
    public void MountedFragmentsDoNotChangeTheFullCopy()
    {
        var model = MarkdownReader.Parse("甲\n\n乙 e\u0301 🌿\n\n![山间小路](trail.png)\n\n丙");
        var range = ReadingRange.Entire(model);
        Assert.Equal("甲\n乙 e\u0301 🌿\n山间小路\n丙", range.Text(model));
        Assert.Equal("乙 e\u0301 🌿", range.Clip(new(1, 0), new(1, 7)).Text(model));
        Assert.Equal("山间小路", range.Clip(new(2, 0), new(2, 4)).Text(model));
        Assert.True(range.Clip(new(4, 0), new(5, 0)).IsEmpty);
        Assert.Empty(new ReadingRange(new(0, 1), new(0, 1)).Text(model));
        Assert.True(ReadingRange.Entire(MarkdownReader.Parse("")).IsEmpty);
    }

    [Fact]
    public void ActualTableToCsvPreservesEveryReadableCharacter()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "排版测试.md"));
        var document = MarkdownReader.Parse(text);
        var first = Endpoint("NB-2049", ReadingBlockKind.Table);
        var last = Endpoint("NIGHT-ROW-END", ReadingBlockKind.FencedCode);
        var copy = ReadingPlain.Slice(document, first.Block, first.Offset, last.Block, last.Offset + "NIGHT-ROW-END".Length);
        var a = new ReadingPoint(first.Block, first.Offset);
        var b = new ReadingPoint(last.Block, last.Offset + "NIGHT-ROW-END".Length);
        Assert.Equal(copy, new ReadingRange(a, b).Text(document));
        Assert.Equal(copy, new ReadingRange(b, a).Text(document));
        var bytes = Encoding.UTF8.GetBytes(copy);
        Assert.Equal(476, copy.Length);
        Assert.Equal(596, bytes.Length);
        Assert.Equal("99D181820A7F603C6DB0AB36C05781205ABE253DCAE2E4B19F2BB08106BEE4F1",
            Convert.ToHexString(SHA256.HashData(bytes)));

        (int Block, int Offset) Endpoint(string needle, ReadingBlockKind kind)
        {
            var index = Assert.Single(Enumerable.Range(0, document.Blocks.Count), i =>
                document.Blocks[i].Kind == kind && ReadingPlain.BlockText(document.Blocks[i]).Contains(needle));
            return (index, ReadingPlain.BlockText(document.Blocks[index]).IndexOf(needle, StringComparison.Ordinal));
        }
    }
}
