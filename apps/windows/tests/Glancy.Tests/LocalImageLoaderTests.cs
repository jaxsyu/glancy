using System.IO;
using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class LocalImageLoaderTests
{
    [Fact]
    public void RemeasuringAnOverflowingImageCellKeepsTheViewerAndUpdatesItsFullWidth() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| Pic | Label |\n| --- | --- |\n| ![wide](wide.png) | " +
            new string('x', 140) + " |");
        ImageSite? picture = null;
        var bound = ReadingDocumentView.Build(model, new(null, (span, mark) =>
            picture = new ImageSite(span, mark, @"D:\text\readme.md", _ => { })));
        bound.FitBlocks(300, null);
        var host = Assert.IsType<ScrollViewer>(Assert.IsType<BlockUIContainer>(bound.RootAt(0)).Child);
        var inner = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        var original = inner.Width;
        var (_, text, _) = Assert.Single(bound.SizedBlocks);
        Assert.NotNull(picture);
        picture.SizeFor(300, 15, new(Files.RasterFormat.Png, 100, 500, 0, 0, 100, 500));
        var width = TableLayout.For(text)!.Measure(text);
        Assert.True(width < original && width > 300);
        bound.SizedBlocks[0] = (0, text, width);
        bound.FitBlocks(300, null);
        Assert.Same(inner, host.Content);
        Assert.Equal(width, inner.Width);
        Assert.Equal(width, inner.Document.PageWidth);
        Assert.Equal(width, inner.Document.ColumnWidth);
        Assert.True(picture.Width < 10);
        Assert.True(picture.SizeFor(300, 15, null, PictureState.Missing));
        picture.Show(null, PictureState.Missing);
        Assert.True(picture.Width >= 96 && picture.Height >= 22);
    });

    [Theory]
    [InlineData(100)]
    [InlineData(560)]
    public void TableImageHalvesAndEmptyCellsOwnTheirEndpoints(double width) => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 左 | 图 | 空 | 右 |\n|---|---|---|---|\n| 甲 | ![示意图](a.png) | | 乙 |");
        Border? picture = null;
        var view = ReadingDocumentView.Build(model, new(null, (_, mark) =>
            picture = new Border { Tag = mark, Background = System.Windows.Media.Brushes.Teal, Width = 48, Height = 22 }));
        view.FitBlocks(width, null);
        var parameters = new System.Windows.Interop.HwndSourceParameters("Glancy table edges", 840, 480)
        {
            WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080
        };
        parameters.SetPosition(-16384, -16384);
        using var surface = new System.Windows.Interop.HwndSource(parameters);
        var reader = new FlowDocumentScrollViewer { Document = view.Document, IsToolBarVisible = false };
        surface.RootVisual = reader;
        reader.UpdateLayout();
        Assert.NotNull(picture);
        var owner = view.RootAt(0) is BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer local } }
            ? local : reader;
        var marker = (ReadingMark)picture.Tag;
        var a = SelectionHit.At(owner, picture.TranslatePoint(new(5, 11), owner));
        var b = SelectionHit.At(owner, picture.TranslatePoint(new(43, 11), owner));
        Assert.Equal(new ReadingPoint(0, marker.Offset), a);
        Assert.Equal(new ReadingPoint(0, marker.Offset + 3), b);
        Assert.Equal("示意图", new ReadingRange(b!.Value, a!.Value).Text(model));
        var grid = Assert.IsType<Table>(Assert.Single(view.SizedBlocks).Text);
        var empty = grid.RowGroups[0].Rows[1].Cells[2];
        var slot = (Paragraph)empty.Blocks.FirstBlock!;
        var tag = Assert.IsType<ReadingMark>(slot.Tag);
        Assert.Equal(0, tag.Length);
        var rect = slot.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        var point = new System.Windows.Point(rect.X, rect.Top + rect.Height * .5);
        Assert.Equal(new ReadingPoint(0, tag.Offset), owner == reader ?
            SelectionHit.Nearest(view, point) : SelectionHit.LocalEdge(owner, point));
    });

    [Fact]
    public void FallbackForOver256ColumnsAllowsAMissingImageToSizeJustItsOwnRow() => StaTest.RunSta(() =>
    {
        static string Row(string cell, string extra) =>
            "| " + cell + " | " + string.Join(" | ", Enumerable.Repeat(extra, 256)) + " |";
        var model = MarkdownReader.Parse(Row("图", "x") + "\n" + Row("---", "---") +
            "\n" + Row("![备用底片](missing.png)", "1"));
        ImageSite? slot = null;
        var bound = ReadingDocumentView.Build(model, new(null, (span, mark) =>
            slot = new ImageSite(span, mark, @"D:\book\plan.md", _ => { })));
        var (_, text, _) = Assert.Single(bound.SizedBlocks);
        var paragraph = Assert.IsType<Paragraph>(text);
        Assert.NotNull(slot);
        var layout = TableLayout.For(text)!;
        slot.SizeFor(704, 15, null, PictureState.Missing);
        slot.Show(null, PictureState.Missing);
        layout.Measure(text);
        var gaps = paragraph.Inlines.OfType<InlineUIContainer>().Select(i => i.Child).OfType<Border>().ToArray();
        Assert.Equal(514, gaps.Length);
        Assert.True(slot.DesiredSize.Height >= 84);
        Assert.True(gaps[0].Height < slot.DesiredSize.Height);
        Assert.True(gaps[257].Height > slot.DesiredSize.Height);
    });

    [Fact]
    public void MissingThumbnailKeepsItsReasonSeparateAndUnclippedInsideTheTable() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 图件 |\n| --- |\n| ![备用底片](missing.png) |");
        ImageSite? slot = null;
        var bound = ReadingDocumentView.Build(model, new(null, (span, mark) =>
            slot = new ImageSite(span, mark, @"D:\book\plan.md", _ => { })));
        var (_, text, _) = Assert.Single(bound.SizedBlocks);
        Assert.NotNull(slot);
        Assert.Equal(42, slot.Height);
        foreach (var status in new[] { PictureState.Missing, PictureState.Off, PictureState.Permission })
        {
            slot.SizeFor(320, 15, null, status);
            slot.Show(null, status);
            TableLayout.For(text)!.Measure(text);
            Assert.True(slot.DesiredSize.Height >= 84);
            Assert.True(slot.DesiredSize.Width >= 150);
            var frame = Assert.Single(slot.Children.OfType<Border>());
            var body = Assert.IsType<DockPanel>(frame.Child);
            var title = Assert.IsType<TextBlock>(body.Children[0]);
            var reason = Assert.IsType<TextBlock>(body.Children[1]);
            Assert.Equal("备用底片", title.Text);
            Assert.NotEmpty(reason.Text);
            Assert.Equal(System.Windows.TextTrimming.None, reason.TextTrimming);
            Assert.Equal(System.Windows.TextWrapping.Wrap, reason.TextWrapping);
            Assert.Equal(status != PictureState.Off, slot.Children.OfType<Button>().Any());
        }
    });

    [Fact]
    public void RetryAndImageShareTheSameLogicalAltAndLink() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("[![湖畔](../lake.jpg \"照片\")](next.md)");
        ImageSite? retried = null;
        var view = ReadingDocumentView.Build(model, new(null,
            (span, mark) => new ImageSite(span, mark, @"D:\book\text\readme.md", s => retried = s)));
        var text = Assert.IsType<Paragraph>(Assert.Single(view.BlockRoots));
        var inline = Assert.IsType<InlineUIContainer>(text.Inlines.FirstInline);
        var slot = Assert.IsType<ImageSite>(inline.Child);
        Assert.Equal(@"D:\book\lake.jpg", slot.Address.Value);
        var mark = Assert.IsType<ReadingMark>(slot.Tag);
        Assert.Equal("next.md", mark.Link);
        Assert.Same(inline.Tag, slot.Tag);
        Assert.Equal("湖畔", ReadingPlain.BlockText(model.Blocks[0]));
        slot.Show(null, PictureState.Missing);
        var retry = Assert.IsType<Button>(slot.Children[0]);
        // InputHitTest deliberately skips any visual outside a presentation
        // source, even after Measure/Arrange. Give the real document a host
        // without activating a window, taking input or adding a taskbar item.
        var parameters = new System.Windows.Interop.HwndSourceParameters("Glancy image hit test", 840, 480)
        {
            WindowStyle = unchecked((int)0x90000000), // WS_POPUP | WS_VISIBLE
            ExtendedWindowStyle = 0x08000080 // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
        };
        parameters.SetPosition(-16384, -16384);
        using var surface = new System.Windows.Interop.HwndSource(parameters);
        var viewer = new FlowDocumentScrollViewer { Document = view.Document, IsToolBarVisible = false };
        surface.RootVisual = viewer;
        viewer.UpdateLayout();
        Assert.True(slot.IsVisible && slot.IsArrangeValid);
        Assert.Same(surface, System.Windows.PresentationSource.FromVisual(slot));
        Assert.Same(slot, slot.InputHitTest(new(15, slot.Height / 2)));
        Assert.True(retry.TranslatePoint(default, slot).X >= slot.Width - 24);
        var inside = slot.InputHitTest(new(slot.Width - 12, slot.Height / 2));
        Assert.NotNull(inside);
        Assert.True(inside == retry || retry.IsAncestorOf((System.Windows.DependencyObject)inside));
        retry.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
        Assert.Same(slot, retried);
        var pixels = System.Windows.Media.Imaging.BitmapSource.Create(2, 1, 96, 96,
            System.Windows.Media.PixelFormats.Pbgra32, null, new byte[8], 8);
        slot.Show(pixels, PictureState.Ready);
        Assert.Same(pixels, Assert.IsType<Image>(slot.Children[0]).Source);
        Assert.Equal("照片", slot.ToolTip);
        Assert.Same(slot, inline.Child);
        Assert.Same(inline, InlineMap.Of(text).At(1));
    });

    [Theory]
    [InlineData(".bmp")]
    [InlineData(".tiff")]
    [InlineData(".png")]
    public async Task ImageAttachmentNeedsARecognizedFrame(string extension)
    {
        using var stream = new MemoryStream();
        StaTest.RunSta(() =>
        {
            System.Windows.Media.Imaging.BitmapEncoder encoder = extension switch
            {
                ".bmp" => new System.Windows.Media.Imaging.BmpBitmapEncoder(),
                ".tiff" => new System.Windows.Media.Imaging.TiffBitmapEncoder(),
                _ => new System.Windows.Media.Imaging.PngBitmapEncoder()
            };
            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(8, 4, 96, 96,
                System.Windows.Media.PixelFormats.Bgr24, null, new byte[8 * 4 * 3], 8 * 3);
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            encoder.Save(stream);
        });
        var bytes = stream.ToArray();
        Assert.Equal(Files.AttachmentAction.CheckImage, Files.LocalAttachment.Evaluate(extension, bytes.Length, bytes));
        Assert.Equal(Files.AttachmentAction.Open, await RasterDecoder.CheckAttachment(extension, bytes, default));
        Assert.Equal(Files.AttachmentAction.Reject, await RasterDecoder.CheckAttachment(extension, bytes[..12], default));
        if (extension == ".bmp")
            Assert.Equal(Files.AttachmentAction.Reject, await RasterDecoder.CheckAttachment(extension, bytes[..^8], default));
    }

    [Fact]
    public async Task StaticFirstFramesRespectBoundedDecodeAndPhysicalPlacement()
    {
        byte[] block = [0x2c, 3, 0, 6, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        byte[] gif = [.. "GIF89a"u8, 8, 0, 8, 0, 128, 0, 0, 0, 64, 0, 255, 0, 0, .. block, .. block, 0x3b];
        var frame = await RasterDecoder.Decode(gif, Files.RasterInfo.Read(gif)!, 8, default);
        Assert.NotNull(frame);
        Assert.True(frame.IsFrozen);
        var data = new byte[8 * 8 * 4];
        frame.CopyPixels(data, 32, 0);
        Assert.Equal(255, data[(6 * 8 + 3) * 4 + 3]);
        Assert.Single(data.Where((b, i) => i % 4 == 3 && b != 0));
        using var stream = new MemoryStream();
        StaTest.RunSta(() =>
        {
            var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder();
            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(1200, 800, 96, 96,
                System.Windows.Media.PixelFormats.Bgr24, null, new byte[1200 * 800 * 3], 1200 * 3);
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            encoder.Save(stream);
        });
        var bytes = stream.ToArray();
        var photo = await RasterDecoder.Decode(bytes, Files.RasterInfo.Read(bytes)!, 300, default);
        Assert.NotNull(photo);
        Assert.True(photo.IsFrozen);
        Assert.Equal((300, 200), (photo.PixelWidth, photo.PixelHeight));
    }

    [Fact]
    public async Task SharesOneFrozenBitmapAcrossReferencesAndKeepsAltOnFailure()
    {
        var dir = Directory.CreateTempSubdirectory("glancy-png-");
        try
        {
            var md = Path.Combine(dir.FullName, "note.md");
            var png = Path.Combine(dir.FullName, "pixel.png");
            var damaged = LocalImageTests.Pixel();
            damaged[42] ^= 1;
            File.WriteAllBytes(png, LocalImageTests.Pixel());
            File.WriteAllBytes(Path.Combine(dir.FullName, "broken.png"), damaged);
            File.WriteAllText(md, "![甲](pixel.png)\n\n![乙](pixel.png)\n\n![缺图](broken.png)");
            var loaded = ReadingSession.LoadMarkdown(md, 1, default);
            var session = Assert.IsType<SessionDocument>(loaded.Document);
            var images = await Task.Run(() => LocalImageLoader.Load(session, default));
            var bitmap = Assert.Single(images).Value;
            Assert.True(bitmap.IsFrozen);
            Assert.Equal((1, 1), (bitmap.PixelWidth, bitmap.PixelHeight));
            File.Delete(png);

            StaTest.RunSta(() =>
            {
                var view = ReadingDocumentView.Create(session.Document, images);
                Inline InlineAt(int index) => Assert.IsType<Paragraph>(view.BlockRoots[index]).Inlines.FirstInline!;
                for (var i = 0; i < 2; i++)
                {
                    var container = Assert.IsType<InlineUIContainer>(InlineAt(i));
                    Assert.Same(bitmap, Assert.IsType<Image>(container.Child).Source);
                }
                Assert.Equal("缺图", Assert.IsType<Run>(InlineAt(2)).Text);
            });

            Assert.Empty(LocalImageLoader.Load(session, default));
            Assert.Throws<OperationCanceledException>(() => LocalImageLoader.Load(session, new CancellationToken(true)));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
