using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public class TableContentTests
{
    [Fact]
    public void OnlyExplicitInlineBreaksCreateInCellNewlines()
    {
        var source = "| 时间 | 说明 |\n| --- | --- |\n| 20:00 | 两层<br />北窗 |\n| 21:00 | &lt;br&gt; |";
        var table = Assert.Single(MarkdownReader.Parse(source).Blocks);
        Assert.Equal(3, table.Rows!.Count);
        Assert.Equal("时间\t说明\n20:00\t两层\n北窗\n21:00\t<br>", table.Literal);
    }

    [Fact]
    public void CellBoundariesDoNotDependOnTheVisualLineOrder()
    {
        var model = MarkdownReader.Parse("| 左 | 中 | 右 |\n|:---|:---:|---:|\n| **夜**读 | | 32 |\n| `a` | 😀 | 1 |");
        var table = Assert.Single(model.Blocks);
        var rows = table.Rows!;
        Assert.Equal(3, rows.Count);
        Assert.True(rows[0].Header);
        Assert.False(rows[1].Header);
        Assert.Equal([CellAlignment.Left, CellAlignment.Center, CellAlignment.Right],
            rows[1].Cells.Select(cell => cell.Alignment));
        Assert.Equal("左\t中\t右\n夜读\t\t32\na\t😀\t1", table.Literal);
        Assert.Equal(0, rows[1].Cells[1].Length);
        Assert.Equal(2, rows[2].Cells[1].Length);
        foreach (var cell in rows.SelectMany(r => r.Cells))
            Assert.Equal(table.Literal!.Substring(cell.Offset, cell.Length),
                string.Concat(table.Inlines.Skip(cell.FirstSpan).Take(cell.SpanCount).Select(span => span.Text)));
    }
}
