using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class ReaderAppearanceTests
{
    [Fact]
    public void FilePanelCopiesOnlyTheActiveSelectionOtherwiseTheFullPath() => StaTest.RunSta(() =>
    {
        const string path = @"C:\资料 #2\夜读 (方案).md";
        var name = new TextBox { Text = "夜读 (方案).md", IsReadOnly = true };
        var folder = new TextBox { Text = @"C:\资料 #2", IsReadOnly = true };
        Assert.Equal((path, false), ReaderWindow.LocationCopy(name, folder, name, path));
        name.Select(4, 2);
        folder.Select(3, 5);
        Assert.Equal(("方案", true), ReaderWindow.LocationCopy(name, folder, name, path));
        Assert.Equal(("资料 #2", false), ReaderWindow.LocationCopy(name, folder, folder, path));
        Assert.Equal((path, false), ReaderWindow.LocationCopy(name, folder, new Button(), path));
        folder.Select(5, 0);
        Assert.Equal((path, false), ReaderWindow.LocationCopy(name, folder, folder, path));
    });

    [Fact]
    public void ExtraSpaceScalesWithTheBodyLineHeight() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("1. one\n2. two" + new string('\n', 8) + "Next");
        var view = ReadingDocumentView.Create(model, null);
        foreach (var type in new[] { ReadingType.Default, new ReadingType(BodyFace.System, 16, 2.02, 630) })
        {
            view.ApplyType(model, type, type.Width);
            Assert.Equal(.83 * type.Size + 6 * type.LineHeight, view.RootAt(2).Margin.Top, 6);
        }
        var sparse = MarkdownReader.Parse("A" + new string('\n', 100_000) + "B");
        var block = ReadingDocumentView.Create(sparse, null).RootAt(1);
        Assert.InRange(block.Margin.Top, 200_000, 1_000_000);
    });

    [Fact]
    public void ConfirmationExposesTheQuestionAndDialogState() => StaTest.RunSta(() =>
    {
        const string question = "清除所有阅读位置？";
        var card = new Confirmation.Card(question);
        var peer = UIElementAutomationPeer.CreatePeerForElement(card);
        Assert.NotNull(peer);
        Assert.True(peer.IsDialog());
        Assert.Equal(question, peer.GetName());
        Assert.Equal(AutomationControlType.Group, peer.GetAutomationControlType());
    });

    // Exercise WPF's physical pixel mapping without changing the desktop
    // settings. This is a component test, not a monitor transition.
    [Theory]
    [InlineData(1, 34, 32, false)]
    [InlineData(1.5, 34, 32, false)]
    [InlineData(1.5, 34, 32, true)]
    [InlineData(1, 34, 34, false)]
    [InlineData(1.5, 34, 34, true)]
    [InlineData(1, 30, 34, true)]
    [InlineData(1.5, 30, 34, false)]
    public void OutlineGlyphKeepsItsInkAndOpticalCenter(double scale, int width, int height, bool contrast) => StaTest.RunSta(() =>
    {
        var controls = (ResourceDictionary)Application.LoadComponent(
            new Uri("/Glancy;component/View/ReadingControls.xaml", UriKind.Relative));
        var mark = new Glyph("panel", 20);
        var action = new Button
        {
            Content = mark,
            Width = width, Height = height,
            Style = Assert.IsType<Style>(controls["QuietButton"]),
            Resources = ReaderAppearance.Palette(false, contrast)
        };
        // Build the template before simulating a DPI change. The test host
        // has no per-monitor HWND to propagate DPI to newly inserted visuals.
        action.Measure(new Size(width, height));
        action.Arrange(new Rect(0, 0, width, height));
        action.UpdateLayout();
        VisualTreeHelper.SetRootDpi(action, new DpiScale(scale, scale));
        Assert.Equal(scale, VisualTreeHelper.GetDpi(action).DpiScaleX);
        action.Measure(new Size(width, height));
        action.Arrange(new Rect(0, 0, width, height));
        action.UpdateLayout();
        Assert.Equal(scale, VisualTreeHelper.GetDpi(mark).PixelsPerDip);
        Assert.Same(action.Resources["InkBrush"], action.Foreground);
        if (contrast)
        {
            Assert.Same(SystemColors.WindowTextBrush, action.BorderBrush);
            Assert.Same(SystemColors.WindowTextBrush, action.Foreground);
        }
        var target = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(action);
        var pixels = new int[target.PixelWidth * target.PixelHeight];
        target.CopyPixels(pixels, target.PixelWidth * 4, 0);
        // Exclude the system contrast border. Only the icon is opaque here.
        var ink = new List<Point>();
        for (int y = 4; y < target.PixelHeight - 4; y++)
            for (int x = 4; x < target.PixelWidth - 4; x++)
                if ((pixels[y * target.PixelWidth + x] >>> 24) > 64)
                    ink.Add(new Point(x, y));
        Assert.NotEmpty(ink);
        double left = ink.Min(p => p.X), right = ink.Max(p => p.X) + 1;
        double top = ink.Min(p => p.Y), bottom = ink.Max(p => p.Y) + 1;
        Assert.InRange((right - left) / scale, 15, 19);
        Assert.InRange((bottom - top) / scale, 13, 17);
        Assert.InRange(Math.Abs(left + right - target.PixelWidth), 0, 2);
        Assert.InRange(Math.Abs(top + bottom - target.PixelHeight), 0, 2);
    });

    [Theory]
    [InlineData(17, 704)]
    [InlineData(16, 630)]
    public void ScaledTableKeepsTextInItsCellAcrossSystemContrast(double size, int width) => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 席位 | 电源 |\n|---|---|\n| North-12 | 接通 |");
        var view = ReadingDocumentView.Create(model, null);
        view.ApplyType(model, ReadingType.Default with { Size = size, Width = width }, width);
        view.FitBlocks(width, null);
        var row = Assert.IsType<Paragraph>(view.RootAt(0));
        var runs = row.Inlines.OfType<Run>().ToArray();
        var first = Assert.Single(runs, r => r.Text == "North-12");
        var last = Assert.Single(runs, r => r.Text == "接通");
        var selection = new TextRange(first.ContentStart, last.ContentEnd);
        var viewer = new FlowDocumentScrollViewer
        {
            Document = view.Document,
            IsToolBarVisible = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        view.Document.Resources = new ResourceDictionary();
        viewer.Measure(new Size(width, 260));
        viewer.Arrange(new Rect(0, 0, width, 260));
        viewer.UpdateLayout();
        foreach (var (scale, system) in new[] { (1d, false), (1.5, true), (1d, false) })
        {
            var palette = ReaderAppearance.Palette(false, system);
            view.Document.Resources.MergedDictionaries.Clear();
            view.Document.Resources.MergedDictionaries.Add(palette);
            VisualTreeHelper.SetRootDpi(viewer, new DpiScale(scale, scale));
            viewer.Measure(new Size(width, 260));
            viewer.Arrange(new Rect(0, 0, width, 260));
            viewer.UpdateLayout();
            var target = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)(width * scale), (int)(260 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            target.Render(viewer);
            Assert.Equal(scale, VisualTreeHelper.GetDpi(viewer).DpiScaleX);
            var presenter = Assert.IsAssignableFrom<Visual>(VisualTreeHelper.GetChild(viewer, 0));
            Assert.Equal(scale, VisualTreeHelper.GetDpi(presenter).DpiScaleX);
            Assert.Same(palette["BodyBrush"], view.Document.Foreground);
            var origin = first.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var cell = last.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var end = last.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            Assert.False(origin.IsEmpty || cell.IsEmpty || end.IsEmpty);
            Assert.InRange(Math.Abs(origin.Top - cell.Top), 0, 1.0);
            Assert.True(origin.Left < cell.Left && cell.Left < end.Right && end.Right <= width);
            Assert.Equal("North-12\t接通", SelectionCopy.FromSelection(model, selection));
        }
    });

    [Fact]
    public void SharedReaderControlsLoadWithoutStartingTheApplication() => StaTest.RunSta(() =>
    {
        var dictionary = (ResourceDictionary)Application.LoadComponent(
            new Uri("/Glancy;component/View/ReadingControls.xaml", UriKind.Relative));
        Assert.IsType<Style>(dictionary["QuietButton"]);
        Assert.IsType<Style>(dictionary["ReadingBar"]);
        Assert.IsType<Style>(dictionary["WideBar"]);
        Assert.IsType<ControlTemplate>(dictionary["ReaderScroller"]);
    });

    [Fact]
    public void MainDocumentUsesTheNativeContentHostWithoutAnotherToolbar() => StaTest.RunSta(() =>
    {
        var dictionary = (ResourceDictionary)Application.LoadComponent(
            new Uri("/Glancy;component/View/ReadingControls.xaml", UriKind.Relative));
        var template = Assert.IsType<ControlTemplate>(dictionary["ReaderSurface"]);
        var viewer = new FlowDocumentScrollViewer
        {
            Document = new FlowDocument(new Paragraph(new Run("A文档"))),
            Template = template,
            IsToolBarVisible = false,
            IsSelectionEnabled = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        viewer.ApplyTemplate();
        var host = Assert.IsType<ScrollViewer>(template.FindName("PART_ContentHost", viewer));
        Assert.Same(dictionary["ReaderScroller"], host.Template);
        Assert.Null(template.FindName("PART_ToolBarHost", viewer));
        Assert.True(host.CanContentScroll);
        Assert.False(host.Focusable);
        Assert.Equal(ScrollBarVisibility.Disabled, host.HorizontalScrollBarVisibility);
        Assert.Equal(ScrollBarVisibility.Auto, host.VerticalScrollBarVisibility);
        Assert.NotNull(host.Content);
        host.ApplyTemplate();
        Assert.IsType<ScrollContentPresenter>(host.Template.FindName("PART_ScrollContentPresenter", host));
        Assert.IsType<ScrollBar>(host.Template.FindName("PART_VerticalScrollBar", host));
        Assert.NotNull(viewer.Selection);
        viewer.Document = null;
    });

    [Fact]
    public void PreviewKeepsAlternativesAndTextWithoutActivationOrReservedButtons() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("[label](https://example.invalid/)\n\n" +
            "[![alt](x.png)](other.md)\n\n```mermaid\ngraph LR\nA-->B\n```");
        var resources = new InlineResources(null, Picture: (_, _) => throw new InvalidOperationException(),
            Preview: true);
        var view = ReadingDocumentView.Build(model, resources);
        Assert.Equal(3, view.BlockRoots.Count);
        foreach (var index in new[] { 0, 1 })
        {
            var block = Assert.IsType<Paragraph>(view.RootAt(index));
            var run = Assert.IsType<Run>(block.Inlines.FirstInline);
            Assert.Equal(index == 0 ? "label" : "alt", run.Text);
            Assert.Null(((ReadingMark)run.Tag).Link);
            Assert.Null(run.ToolTip);
            Assert.False(run.Focusable);
        }
        Assert.False(view.HasCode);
        var code = Assert.IsType<Paragraph>(view.RootAt(2));
        Assert.False(ReadingDocumentView.IsFramedCode(code));
        Assert.Contains("A-->B", new TextRange(code.ContentStart, code.ContentEnd).Text);
    });

    [Fact]
    public void PreviewResolvesOnlyThroughItsOwnImageSitesWithoutLinks() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("[![alt](images/x.png)](other.md)");
        var resources = new InlineResources(null, Picture: (_, _) => throw new InvalidOperationException(),
            Preview: true, PreviewPicture: (span, mark) =>
            {
                Assert.Equal("images/x.png", span.ImageUrl);
                Assert.Equal("alt", span.Text);
                Assert.Null(span.Link);
                Assert.Null(mark.Link);
                return new Border();
            });
        var block = Assert.IsType<Paragraph>(ReadingDocumentView.Build(model, resources).RootAt(0));
        var slot = Assert.IsType<InlineUIContainer>(block.Inlines.FirstInline);
        Assert.IsType<Border>(slot.Child);
        Assert.Null(((ReadingMark)slot.Tag).Link);
        Assert.Null(slot.ToolTip);
        Assert.False(slot.Focusable);
    });

    [Fact]
    public void PreviewGrantsAreLimitedToOneSnapshotAndItsRelativeImages() => StaTest.RunSta(() =>
    {
        var folder = Directory.CreateTempSubdirectory("glancy-preview-");
        string path = Path.Combine(folder.FullName, "sample.md");
        var bytes = "# Sample"u8.ToArray();
        File.WriteAllBytes(path, bytes);
        try
        {
            var snapshot = new Preview.Snapshot(0, 0, 0, [], path);
            Assert.Equal(bytes, snapshot.Read(default));
            Assert.True(snapshot.Current());
            var stream = new Preview.Snapshot(0, 0, 0, bytes, null);
            var images = new Preview.PreviewImages(new FlowDocumentScrollViewer(), stream, default, () => { });
            ImageSite Site(string source)
            {
                var block = Assert.Single(MarkdownReader.Parse($"![alt]({source})").Blocks);
                return Assert.IsType<ImageSite>(images.Create(Assert.Single(block.Inlines),
                    new ReadingMark(0, 0, 3, block.Kind, true, null)));
            }
            Assert.Equal(PictureState.NoFolder, Site("cover.png").State);
            images.Authorize(snapshot);
            Assert.Equal(PictureState.Waiting, Site("cover.png").State);
            Assert.Equal(PictureState.Waiting, Site("sub/picture.png").State);
            Assert.Equal(PictureState.Permission, Site("../outside.png").State);
            Assert.Equal(PictureState.Permission, Site("../side/picture.png").State);
            Assert.Equal(PictureState.Blocked, Site("file://share/picture.png").State);

            // Replacement with the same bytes is still a new file identity.
            string replacement = Path.Combine(folder.FullName, "replacement.md");
            File.WriteAllBytes(replacement, bytes);
            File.Move(replacement, path, true);
            Assert.False(snapshot.Current());
            Assert.Equal(bytes, stream.Read(default));
            using (var output = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.None))
                output.SetLength(PreviewDocument.ByteLimit + 128);
            Assert.Equal(PreviewDocument.ByteLimit + 1, snapshot.Read(default).Length);
        }
        finally
        {
            foreach (var file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }
    });

    [Fact]
    public void PreviewTypesetsPlainAndQuotedMathButLimitsRepeatedAttachments() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("One $x$.\n\n> Two $x$.\n\n" +
            string.Join(' ', Enumerable.Repeat("$x$", 200)));
        var math = Preview.Equations.Prepare(model, default);
        var view = ReadingDocumentView.Build(model, new InlineResources(null, Equation: math.Register, Preview: true));
        math.Fit(view);
        var counts = view.BlockRoots.Cast<Paragraph>().Select(p =>
            p.Inlines.OfType<InlineUIContainer>().Count(i => i.Child is FormulaGlyph)).ToArray();
        Assert.Equal(new[] { 1, 1, 94 }, counts);
        math.Fit(view);
        Assert.Equal(94, ((Paragraph)view.RootAt(2)).Inlines.OfType<InlineUIContainer>().Count());
    });

    [Fact]
    public void KeyboardContextMenuFollowsTheFocusedControlWithoutMovingMouseMenus() => StaTest.RunSta(() =>
    {
        var surface = new FlowDocumentScrollViewer();
        var control = new Button();
        var menu = new ContextMenu();
        ReaderWindow.PlaceCopyMenu(menu, surface, true, control);
        Assert.Same(control, menu.PlacementTarget);
        Assert.Equal(PlacementMode.Bottom, menu.Placement);
        ReaderWindow.PlaceCopyMenu(menu, surface, false, control);
        Assert.Same(surface, menu.PlacementTarget);
        Assert.Equal(PlacementMode.MousePoint, menu.Placement);
        ReaderWindow.PlaceCopyMenu(menu, surface, true, surface);
        Assert.Same(surface, menu.PlacementTarget);
        Assert.Equal(PlacementMode.Center, menu.Placement);
    });

    [Fact]
    public void MenuBoundaryKeysSkipHiddenUnavailableAndNonActionableRows() => StaTest.RunSta(() =>
    {
        var menu = new ContextMenu();
        var first = new MenuItem { Header = "System default" };
        var last = new MenuItem { Header = "English" };
        menu.Items.Add(new MenuItem { Header = "Loading", IsEnabled = false });
        menu.Items.Add(first);
        menu.Items.Add(new Separator());
        menu.Items.Add(last);
        menu.Items.Add(new MenuItem { Header = "Hidden", Visibility = Visibility.Collapsed });
        menu.Items.Add(new MenuItem { Header = "Info", Focusable = false });
        Assert.Same(first, Ui.MenuEdge(menu, System.Windows.Input.Key.Home));
        Assert.Same(last, Ui.MenuEdge(menu, System.Windows.Input.Key.End));
        Assert.Null(Ui.MenuEdge(menu, System.Windows.Input.Key.Down));
        first.IsEnabled = last.IsEnabled = false;
        Assert.Null(Ui.MenuEdge(menu, System.Windows.Input.Key.Home));
    });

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
        Assert.Equal(.1, Assert.IsType<double>(light["ExitRestOpacity"]));
        Assert.Equal(.1, Assert.IsType<double>(dark["ExitRestOpacity"]));
        Assert.Equal(1.0, Assert.IsType<double>(contrast["ExitRestOpacity"]));
        Assert.Equal(Colors.White, Assert.IsType<SolidColorBrush>(light["PaperBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x29, 0x2C, 0x32), Assert.IsType<SolidColorBrush>(light["BodyBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x20, 0x22, 0x25), Assert.IsType<SolidColorBrush>(dark["PaperBrush"]).Color);
        Assert.Equal(Color.FromRgb(0xDE, 0xDF, 0xE2), Assert.IsType<SolidColorBrush>(dark["BodyBrush"]).Color);
        var warm = ReaderAppearance.Palette(false, false, warm: true);
        Assert.Equal(Color.FromRgb(0xFC, 0xF7, 0xEC), Assert.IsType<SolidColorBrush>(warm["PaperBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x40, 0x37, 0x2E), Assert.IsType<SolidColorBrush>(warm["BodyBrush"]).Color);
        Assert.Equal(Color.FromRgb(0x96, 0x55, 0x22), Assert.IsType<SolidColorBrush>(warm["AccentBrush"]).Color);
        static int Rgb(Color c) => c.R << 16 | c.G << 8 | c.B;
        foreach (var colors in new[] { contrast, ReaderAppearance.Palette(false, true, warm: true) })
        {
            var system = Assert.IsType<DiagramPalette>(colors[DiagramPalette.Key]);
            Assert.Equal(Rgb(SystemColors.WindowBrush.Color), system.Paper);
            Assert.Equal(Rgb(SystemColors.WindowTextBrush.Color), system.Ink);
        }
        Assert.Same(SystemColors.WindowBrush, contrast["PaperBrush"]);
        Assert.Same(SystemColors.WindowTextBrush, contrast["BodyBrush"]);
        Assert.Same(SystemColors.HighlightTextBrush, contrast["HoverTextBrush"]);
    });

    [Fact]
    public void HorizontalCuesFadeToTheCurrentPaperAtOppositeEdges() => StaTest.RunSta(() =>
    {
        foreach (var (dark, warm) in new[] { (false, false), (false, true), (true, false) })
        {
            var colors = ReaderAppearance.Palette(dark, false, warm);
            var paper = Assert.IsType<SolidColorBrush>(colors["PaperBrush"]).Color;
            foreach (bool left in new[] { true, false })
            {
                var brush = Assert.IsType<LinearGradientBrush>(colors[left ? "TableEdgeLeft" : "TableEdgeRight"]);
                Assert.True(brush.IsFrozen);
                Assert.Equal(left, brush.StartPoint.X < brush.EndPoint.X);
                Assert.Equal(Color.FromArgb(235, paper.R, paper.G, paper.B), brush.GradientStops[0].Color);
                Assert.Equal(0, brush.GradientStops[1].Color.A);
            }
        }
    });

    [Fact]
    public void DiagramZoomKeepsPointerFocusAndClampsToScaledBounds()
    {
        var zoom = new DiagramZoom();
        zoom.Layout(new(800, 600), new(480, 300));
        Assert.Equal(50, zoom.Percent);
        Assert.False(zoom.CanPan);
        zoom.Scale(100, new(100, 50));
        Assert.Equal(new Vector(-100, -50), zoom.Pan);
        Assert.True(zoom.Move(new(900, -900)));
        Assert.Equal(new Vector(160, -150), zoom.Pan);
        zoom.Step(0, default);
        Assert.Equal(100, zoom.Percent);
        Assert.Equal(default, zoom.Pan);
        zoom.Scale(800, default);
        Assert.Equal(400, zoom.Percent);
        zoom.Step(-1, default);
        Assert.Equal(300, zoom.Percent);
        zoom.Scale(0, default);
        Assert.Equal(25, zoom.Percent);
        Assert.False(zoom.Move(new(42, 0)));
        Assert.Equal(100, new DiagramZoom().Percent);
    }

    [Fact]
    public void HighlightFollowsNativeRunsAndSelectionThroughReparenting() => StaTest.RunSta(() =>
    {
        const string source = "let a = 42;\n// 读📖";
        var model = MarkdownReader.Parse("前文\n\n~~~Swift\n" + source + "\n~~~");
        var view = ReadingDocumentView.Create(model, null);
        var code = Assert.IsType<Paragraph>(view.RootAt(1));
        var line = Assert.IsType<Run>(code.Inlines.FirstInline);
        var comment = Assert.IsType<Run>(code.Inlines.LastInline);
        var light = new SyntaxPaint(false, false, false);
        var dark = new SyntaxPaint(true, false, false);
        SyntaxRun[] tokens = [new(0, 3, SyntaxInk.Keyword), new(8, 2, SyntaxInk.Number),
            new(12, source.Length - 12, SyntaxInk.Comment)];
        var range = new TextRange(line.ContentStart, comment.ContentEnd);
        var before = range.Text;
        light.Apply(code, tokens);
        Assert.Equal(2, line.TextEffects.Count);
        Assert.Equal(line.ContentStart.DocumentStart.GetOffsetToPosition(line.ContentStart) + 8,
            line.TextEffects[1].PositionStart);
        var ink = line.TextEffects[0].Foreground;
        dark.Apply(code, tokens);
        Assert.NotEqual(((SolidColorBrush)ink).Color, ((SolidColorBrush)line.TextEffects[0].Foreground).Color);
        Assert.Equal(before, range.Text);
        Assert.Equal(3, code.Inlines.Count);
        Assert.True(SelectionCopy.TryMap(line.ContentStart.GetPositionAtOffset(8)!, out var mark));
        Assert.Equal((1, 8), (mark.BlockIndex, mark.Offset));

        var width = Assert.Single(view.SizedBlocks).Width;
        var oldPosition = line.TextEffects[0].PositionStart;
        view.FitBlocks(width - 1, null);
        Assert.IsType<BlockUIContainer>(view.RootAt(1));
        dark.Apply(code, tokens);
        Assert.NotEqual(oldPosition, line.TextEffects[0].PositionStart);
        Assert.Equal(comment.ContentStart.DocumentStart.GetOffsetToPosition(comment.ContentStart),
            Assert.Single(comment.TextEffects).PositionStart);
        view.FitBlocks(width + 1, null);
        dark.Apply(code, tokens);
        Assert.Same(code, view.RootAt(1));
        Assert.Same(line, code.Inlines.FirstInline);
        Assert.Equal(oldPosition, line.TextEffects[0].PositionStart);
        var restored = new TextRange(line.ContentStart, comment.ContentEnd);
        light.Apply(code, []);
        Assert.Same(DependencyProperty.UnsetValue, line.ReadLocalValue(TextElement.TextEffectsProperty));
        Assert.Same(DependencyProperty.UnsetValue, comment.ReadLocalValue(TextElement.TextEffectsProperty));
        dark.Apply(code, tokens);
        Assert.Equal(2, line.TextEffects.Count);
        Assert.Equal(oldPosition, line.TextEffects[0].PositionStart);
        Assert.Equal(before, restored.Text);
    });

    [Theory]
    [InlineData(22, 28, 167)]
    [InlineData(40, 28, 179)]
    [InlineData(22, double.NaN, 161)]
    public void QuoteBarIncludesTrailingSpaceWithoutClippingTallerInlines(double height, double line, double end)
    {
        var rect = new Rect(108, 140, 0, height);
        Assert.Equal(141, HtmlPanels.QuoteBarEdge(rect, line, false));
        Assert.Equal(end, HtmlPanels.QuoteBarEdge(rect, line, true));
    }

    [Fact]
    public void ToolbarTipCanFlipPastTheFinderAndReturnsToDefault() => StaTest.RunSta(() =>
    {
        var button = new Button { Width = 34, Height = 32, ToolTip = "阅读偏好" };
        button.Measure(new Size(34, 32));
        button.Arrange(new Rect(0, 0, 34, 32));
        var initial = ToolTipService.GetPlacement(button);
        ReaderWindow.PlaceToolbarTip(button, 86);
        Assert.Equal(PlacementMode.Top, ToolTipService.GetPlacement(button));
        Assert.Equal(new Rect(0, 0, 34, 90), ToolTipService.GetPlacementRectangle(button));
        ReaderWindow.PlaceToolbarTip(button, null);
        Assert.Equal(initial, ToolTipService.GetPlacement(button));
        Assert.Same(DependencyProperty.UnsetValue, button.ReadLocalValue(ToolTipService.PlacementRectangleProperty));
        Assert.Equal("阅读偏好", button.ToolTip);
    });

    [Fact]
    public void QuoteBarsFollowVisibleRunsWithoutChangingSelectedText() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("> 甲乙\n>\n> 丙丁\n\n> 戊己");
        var view = ReadingDocumentView.CreateEmpty();
        ReadingDocumentView.AppendTo(view, model, null, 1);
        Assert.True(view.HasPanels && view.HasQuotes);
        Assert.Equal(0, HtmlPanels.LastQuoteParagraph(view, model, 0, view.Limit));
        ReadingDocumentView.AppendTo(view, model, null, model.Blocks.Count);
        Assert.Equal(1, HtmlPanels.LastQuoteParagraph(view, model, 0, view.Limit));
        Assert.Equal(1, HtmlPanels.LastQuoteParagraph(view, model, 1, view.Limit));
        var range = new TextRange(SelectionCopy.PointerAt(view.RootAt(0), 1)!,
            SelectionCopy.PointerAt(view.RootAt(1), 1)!);
        Assert.Equal("乙\n丙", SelectionCopy.FromSelection(model, range));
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
