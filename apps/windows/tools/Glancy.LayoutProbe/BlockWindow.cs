using Glancy.Reading;

namespace Glancy.LayoutProbe;

internal sealed class BlockWindow
{
    private const int Radius = 40;

    public ReadingDocument Full { get; }
    public ReadingDocument Local { get; }
    public int First { get; }
    public int Limit => First + Local.Blocks.Count;

    public BlockWindow(ReadingDocument full, int center)
    {
        if ((uint)center >= (uint)full.Blocks.Count)
            throw new ArgumentOutOfRangeException(nameof(center));

        Full = full;
        First = Math.Max(0, center - Radius);
        var count = (int)Math.Min(full.Blocks.Count - First, (long)center - First + Radius + 1);
        // Keep the original source and block instances, including their absolute source ranges.
        Local = full with { Blocks = full.Blocks.Skip(First).Take(count).ToArray() };
    }

    public int ToGlobal(int local) => (uint)local < (uint)Local.Blocks.Count
        ? First + local : throw new ArgumentOutOfRangeException(nameof(local));

    public int ToLocal(int global) => global >= First && global < Limit
        ? global - First : throw new ArgumentOutOfRangeException(nameof(global));

    // This historical address is only a starting point. A comes from the rendered viewport.
    public static (int Block, int Offset, bool Historical) Start(ReadingDocument full)
    {
        const int block = 6928, offset = 116;
        var blocks = full.Blocks;
        string Text(int index) => ReadingPlain.BlockText(blocks[index]);

        if (blocks.Count > block + 1 && blocks[block].Kind == ReadingBlockKind.Paragraph
            && Text(block - 1).StartsWith("「06915」", StringComparison.Ordinal)
            && Text(block + 1).StartsWith("「06917」", StringComparison.Ordinal)
            && Text(block).StartsWith("「06916」", StringComparison.Ordinal)
            && Text(block).Length > offset && Text(block)[offset] == '出'
            && Text(block).AsSpan(offset - 6).StartsWith("重复句会再次出现：石桥西望见渔灯。"))
            return (block, offset, true);

        for (var distance = 0; distance <= Radius; distance++)
        {
            foreach (var index in new[] { block - distance, block + distance })
            {
                if ((uint)index >= (uint)blocks.Count || blocks[index].Kind != ReadingBlockKind.Paragraph)
                    continue;
                var text = Text(index);
                for (var i = text.Length / 2; i < text.Length; i++)
                    if (char.IsLetterOrDigit(text[i]))
                        return (index, i, false);
            }
        }
        throw new InvalidOperationException("No readable paragraph near the starting position.");
    }
}
