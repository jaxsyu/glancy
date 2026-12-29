using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public class ReaderLayoutTests
{
    [Theory]
    [InlineData(1920, 704, 32, 1.79)]
    [InlineData(920, 704, 32, 1.79)]
    [InlineData(601, 545, 32, 1.79)]
    [InlineData(600, 550, 26, 1.655)]
    [InlineData(580, 530, 26, 1.655)]
    [InlineData(441, 391, 26, 1.655)]
    [InlineData(440, 400, 21, 1.5)]
    [InlineData(360, 320, 21, 1.5)]
    public void ActualReadingAreaDeterminesColumnAndHeadings(double width, double expected,
        double top, double scale) => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("# 北岸图书馆夜读计划\n\n第一段\n\n第二段\n\n## 开放时间\n\n> 引用\n\n第三段");
        var view = ReadingDocumentView.Create(model, null);
        var firstParagraph = view.RootAt(1);
        var presenter = ViewportLayout.CappedReaderWidth(width);
        Assert.True(ViewportLayout.TryApply(view.Document, presenter));
        view.ApplyType(model, ReadingType.Default, width);
        Assert.Equal(expected, view.Document.ColumnWidth);
        Assert.Equal((width - expected) / 2, (width - presenter) / 2 + view.Document.PagePadding.Left, 6);
        Assert.Equal(top, view.Document.PagePadding.Top);
        Assert.Equal(17 * scale, view.RootAt(0).FontSize, 5);
        Assert.Equal(17 * scale * 1.32, view.RootAt(0).LineHeight, 5);
        Assert.Equal(17 * scale * .54, firstParagraph.Margin.Top, 5);
        Assert.Equal(0, view.RootAt(0).Margin.Top);
        Assert.Equal(30.43, view.Document.LineHeight, 5);
        Assert.Equal(.83 * 17, view.RootAt(2).Margin.Top, 5);
        Assert.Equal(0, view.RootAt(4).Margin.Bottom);
        Assert.Equal(1.04 * .965 * 17, view.RootAt(5).Margin.Top, 5);
        Assert.False(ViewportLayout.TryApply(view.Document, presenter));
        view.ApplyType(model, new ReadingType(BodyFace.Kai, 20, 2.02, 420), 360);
        Assert.Same(firstParagraph, view.RootAt(1));
        Assert.Equal(30, view.RootAt(0).FontSize);
        Assert.Equal(40.4, view.Document.LineHeight, 5);
        Assert.Equal(320, ReadingTheme.ColumnMetrics(360, 420).Column);
    });
}
