using System.Windows;
using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public class ReaderLayoutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheNewestChapterIsTheOnlyMarkAfterNestedLayout(bool onArrival)
    {
        var entries = OutlineIndex.Create(MarkdownReader.Parse("# A\n## B\n## C")).Entries;
        var first = new ReaderWindow.ChapterRow(entries[0], false);
        var middle = new ReaderWindow.ChapterRow(entries[1], false);
        var last = new ReaderWindow.ChapterRow(entries[2], false);
        ReaderWindow.ChapterRow? current = null;
        Assert.True(ReaderWindow.ChapterRow.SetCurrent(ref current, first, false));
        (onArrival ? middle : first).PropertyChanged += (_, _) =>
        {
            if (current == middle)
                ReaderWindow.ChapterRow.SetCurrent(ref current, last, false);
        };
        Assert.False(ReaderWindow.ChapterRow.SetCurrent(ref current, middle, false));
        Assert.Same(last, current);
        Assert.False(first.Marked);
        Assert.False(middle.Marked);
        Assert.True(last.Marked);
        Assert.True(ReaderWindow.ChapterRow.SetCurrent(ref current, first, true));
        Assert.True(first.IsAncestor);
        Assert.False(last.Marked);
        Assert.False(ReaderWindow.ChapterRow.SetCurrent(ref current, first, false));
        Assert.False(first.IsAncestor);
        Assert.True(first.Marked);
        Assert.True(ReaderWindow.ChapterRow.SetCurrent(ref current, null, false));
        Assert.False(first.Marked);
    }

    [Fact]
    public void OpeningFromTheLauncherStaysOnItsDisplay()
    {
        var scaled = new Rect(48 * .8, 48 * .8, 768 * .8 - 48 * .8, 768 * .8 - 48 * .8);
        Assert.Equal(scaled, WindowPlacement.Fit(scaled, new Rect(80, 90, 510, 368), 920, 710));
        Assert.Equal(new Rect(180, 0, 920, 680), WindowPlacement.Fit(
            new Rect(0, 0, 1280, 680), new Rect(385, 156, 510, 368), 920, 710));
        Assert.Equal(new Rect(-920, 58, 920, 710), WindowPlacement.Fit(
            new Rect(-1280, 28, 1280, 740), new Rect(-510, 400, 510, 368), 920, 710));
    }

    [Fact]
    public void EveryWindowSymbolHasValidNativeGeometry() => StaTest.RunSta(() =>
    {
        foreach (var symbol in Glyph.Symbols)
            Assert.NotNull(new Glyph(symbol).Child);
    });

    [Fact]
    public void CodeHeaderDoesNotEnterReadingOrEmbeddedSource() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("```csharp\n\tvar x = 2;\n```");
        var bound = ReadingDocumentView.Create(model, null);
        Assert.True(bound.HasCode && bound.HasPanels);
        var paragraph = Assert.IsType<Paragraph>(bound.RootAt(0));
        Assert.Equal(new Thickness(17, 39, 17, 15), paragraph.Padding);
        Assert.Equal("\tvar x = 2;", new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text);
        Assert.Equal("\tvar x = 2;", ReadingRange.Entire(model).Text(model));
        Assert.Equal("csharp", CodeHeader.Caption(model.Blocks[0].Language, "代码"));
        Assert.Equal("Code", CodeHeader.Caption(null, "Code"));
        Assert.Equal("csv", CodeHeader.Caption("csv\u202eexe", "Code"));
        Assert.Equal(new string('x', 31), CodeHeader.Caption(new string('x', 31) + "📖", "Code"));
        var embedded = ReadingDocumentView.Code(model.Blocks[0], 0, embedded: true);
        Assert.Equal(12, embedded.Padding.Top);
        Assert.Empty(TextSearch.Find(model, "csharp"));
    });

    [Fact]
    public void WideCodeUsesNestedThemeInsideTheFrameAndReleasesItOnReturn() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("~~~cs\n" + new string('X', 65) + "\n~~~");
        var bound = ReadingDocumentView.Create(model, null);
        var width = Assert.Single(bound.SizedBlocks).Width;
        var code = Assert.IsType<Paragraph>(bound.RootAt(0));
        bound.FitBlocks(width - 1, null);
        var frame = Assert.IsType<BlockUIContainer>(bound.RootAt(0));
        var host = Assert.IsType<System.Windows.Controls.ScrollViewer>(frame.Child);
        host.Measure(new(width - 1, 180));
        host.Arrange(new(0, 0, width - 1, 180));
        host.UpdateLayout();
        Assert.NotNull(code.Background);
        Assert.IsType<System.Windows.Media.RectangleGeometry>(host.Clip);
        bound.FitBlocks(width + 1, null);
        Assert.Same(code, bound.RootAt(0));
        Assert.Null(code.Background);
        Assert.Equal(39, code.Padding.Top);
    });

    [Fact]
    public void SmallPreferredWidthDoesNotAlterBreakpoint() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("# Title\n\nBody");
        var bound = ReadingDocumentView.Create(model, null);
        foreach (var width in new[] { 920, 600, 601 })
        {
            var type = ReadingType.Default with { Width = 420 };
            bound.ApplyType(model, type, width);
            ViewportLayout.TryApply(bound.Document, ViewportLayout.CappedReaderWidth(width, 420), 420);
            Assert.Equal(420, bound.Document.ColumnWidth);
            Assert.Equal(width <= 600 ? 26 : 32, bound.Document.PagePadding.Top);
            Assert.Equal(17 * (width <= 600 ? 1.655 : 1.79), bound.RootAt(0).FontSize, 4);
        }
    });

    [Fact]
    public void ContinuationsAlignWithoutAnExtraTaskBullet() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("123. First\n\n     Second\n\n- [x] Done");
        var view = ReadingDocumentView.Create(model, null);
        Assert.Equal("123. First", ReadingPlain.BlockText(model.Blocks[0]));
        Assert.Equal("Second", ReadingPlain.BlockText(model.Blocks[1]));
        Assert.Equal("☑ Done", ReadingPlain.BlockText(model.Blocks[2]));
        var first = Assert.IsType<Paragraph>(view.RootAt(0));
        var continuation = Assert.IsType<Paragraph>(view.RootAt(1));
        Assert.Equal(first.Margin.Left, continuation.Margin.Left);
        Assert.True(first.TextIndent < 0);
        Assert.Equal(0, continuation.TextIndent);
    });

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
