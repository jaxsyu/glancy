using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class ReaderAppearanceTests
{
    [Fact]
    public void SourceMenuOpensWithASeparatorBetweenActions() => StaTest.RunSta(() =>
    {
        var style = new Style(typeof(MenuItem));
        var menu = new ContextMenu { ItemContainerStyleSelector = new FlyoutStyles { ItemStyle = style } };
        var copy = new MenuItem { Header = "复制" };
        var divider = new Separator();
        var source = new MenuItem { Header = "查看原始 HTML" };
        menu.Items.Add(copy);
        menu.Items.Add(divider);
        menu.Items.Add(source);
        try
        {
            menu.IsOpen = true;
            menu.UpdateLayout();
            Assert.True(menu.IsOpen);
            Assert.Same(style, copy.Style);
            Assert.NotSame(style, divider.Style);
            Assert.Same(style, source.Style);
        }
        finally { menu.IsOpen = false; }
    });

    [Fact]
    public void SessionColorsRespectSystemContrast() => StaTest.RunSta(() =>
    {
        var light = ReaderAppearance.Palette(false, false);
        var dark = ReaderAppearance.Palette(true, false);
        var contrast = ReaderAppearance.Palette(true, true);
        Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(light["PaperBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x29, 0x2C, 0x32), Assert.IsType<SolidColorBrush>(light["BodyBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x20, 0x22, 0x25), Assert.IsType<SolidColorBrush>(dark["PaperBrush"]).Color);
        Assert.Equal(Color.FromRgb(0xDE, 0xDF, 0xE2), Assert.IsType<SolidColorBrush>(dark["BodyBrush"]).Color);
        var warm = ReaderAppearance.Palette(false, false, warm: true);
        Assert.Equal(Color.FromRgb(0xFC, 0xF7, 0xEC), Assert.IsType<SolidColorBrush>(warm["PaperBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x40, 0x37, 0x2E), Assert.IsType<SolidColorBrush>(warm["BodyBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x96, 0x55, 0x22), Assert.IsType<SolidColorBrush>(warm["AccentBrush"]).Color);
        Assert.Same(SystemColors.WindowBrush, contrast["PaperBrush"]);
        Assert.Same(SystemColors.WindowTextBrush, contrast["BodyBrush"]);
        Assert.Same(SystemColors.HighlightTextBrush, contrast["HoverTextBrush"]);
    });

    [Fact]
    public void ChangingBrushesKeepsTextRangesAndStylesNewBlocks() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("# 标题\n\n甲乙丙丁\n\n```\nlong line\n```\n\n> 引用");
        var view = ReadingDocumentView.CreateEmpty();
        ReadingDocumentView.AppendTo(view, model, null, 3);
        view.FitBlocks(Assert.Single(view.SizedBlocks).Width - 1, null);
        var container = Assert.IsType<BlockUIContainer>(view.RootAt(2));
        var nested = Assert.IsType<FlowDocumentScrollViewer>(Assert.IsType<ScrollViewer>(container.Child).Content);
        var code = nested.Document.Blocks.FirstBlock!;
        var body = view.RootAt(1);
        var text = new TextRange(SelectionCopy.PointerAt(body, 1)!, SelectionCopy.PointerAt(body, 3)!);

        // Exercise the two native resource scopes without starting an Application in the test process.
        foreach (var flow in new[] { view.Document, nested.Document })
        {
            flow.Resources = new ResourceDictionary();
            flow.Resources.MergedDictionaries.Add(ReaderAppearance.Palette(false, false));
        }
        Assert.Same(ReadingTheme.Heading.Light, view.RootAt(0).Foreground);
        Assert.Same(ReadingTheme.Soft.Light, code.Background);
        foreach (var flow in new[] { view.Document, nested.Document })
            flow.Resources.MergedDictionaries[0] = ReaderAppearance.Palette(true, false);

        Assert.Equal(3, view.Limit);
        Assert.Same(ReadingTheme.Body.Dark, view.Document.Foreground);
        Assert.Same(ReadingTheme.Heading.Dark, view.RootAt(0).Foreground);
        Assert.Same(ReadingTheme.Soft.Dark, code.Background);
        Assert.Same(ReadingTheme.Body.Dark, nested.Document.Foreground);
        ReadingDocumentView.AppendTo(view, model, null, model.Blocks.Count);
        Assert.Same(ReadingTheme.QuoteBar.Dark, view.RootAt(3).BorderBrush);
        Assert.Same(body, view.RootAt(1));
        Assert.Equal("乙丙", SelectionCopy.FromSelection(model, text));
    });
}
