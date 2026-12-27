using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class SelectionCopyTests
{
    [Fact]
    public void WholeImageAndSurroundingRunsHaveDifferentEndpoints() => StaTest.RunSta(() =>
    {
        var document = MarkdownReader.Parse("前文![山间小路](trail.png) 后文");
        var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null, new byte[] { 1 }, 1);
        var view = ReadingDocumentView.Create(document, new Dictionary<string, BitmapSource> { ["trail.png"] = pixel });
        var body = Assert.IsType<Paragraph>(view.BlockRoots[0]);
        var image = Assert.Single(body.Inlines.OfType<InlineUIContainer>());
        var start = SelectionCopy.PointerAt(body, 1)!;
        var end = SelectionCopy.PointerAt(body, 8)!;
        Assert.True(SelectionCopy.TryMap(image.ContentStart, out var before));
        Assert.True(SelectionCopy.TryMap(image.ContentEnd, out var after, isEnd: true));
        Assert.Equal((2, 6), (before.Offset, after.Offset));
        Assert.Null(SelectionCopy.PointerAt(body, 3));
        Assert.Equal("文", SelectionCopy.FromSelection(document, new TextRange(start, image.ElementStart)));
        Assert.Equal("山间小路", SelectionCopy.FromSelection(document, new TextRange(image.ElementStart, image.ElementEnd)));
        Assert.Equal("文山间小路 后", SelectionCopy.FromSelection(document, new TextRange(end, start)));
        Assert.Equal("", SelectionCopy.FromSelection(document, new TextRange(end, end)));
    });

    [Fact]
    public void OverflowExposesObjectEdgesAndAnIndependentLocalRange() => StaTest.RunSta(() =>
    {
        var line = new string('宽', 35) + "\tEND";
        var document = MarkdownReader.Parse("甲\n\n```\n" + line + "\n  next\n```\n\n乙");
        var view = ReadingDocumentView.Create(document, null);
        var width = Assert.Single(view.SizedBlocks).Width;
        view.FitBlocks(width, null);
        var inline = Assert.IsType<Paragraph>(view.BlockRoots[1]);
        view.FitBlocks(width - 1, null);
        var block = Assert.IsType<BlockUIContainer>(view.BlockRoots[1]);
        var outer = Assert.IsType<ScrollViewer>(block.Child);
        Assert.Equal(ScrollBarVisibility.Disabled, outer.VerticalScrollBarVisibility);
        var local = Assert.IsType<FlowDocumentScrollViewer>(outer.Content);
        var first = SelectionCopy.PointerAt(view.BlockRoots[0], 0)!;
        Assert.True(SelectionCopy.TryMap(block.ContentStart, out var before));
        Assert.True(SelectionCopy.TryMap(block.ContentEnd, out var after, isEnd: true));
        Assert.Equal(0, before.Offset);
        Assert.Equal(line.Length + 7, after.Offset);
        Assert.Equal("甲\n" + line + "\n  next\n乙", SelectionCopy.FromSelection(document,
            new TextRange(first, view.BlockRoots[2].ContentEnd)));

        var code = local.Document.Blocks.FirstBlock!;
        var inside = SelectionCopy.PointerAt(code, 35)!;
        var next = SelectionCopy.PointerAt(code, line.Length + 3)!;
        Assert.Equal("\tEND\n  ", SelectionCopy.FromSelection(document, new TextRange(next, inside)));
        Assert.Throws<ArgumentException>(() => new TextRange(first, inside));

        view.FitBlocks(width, null);
        Assert.Same(inline, view.BlockRoots[1]);
    });
}
