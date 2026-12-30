using System.Windows;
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
    public void CollapsedHtmlHasNoAttachmentsAndExpansionPreservesTheFocusedControl() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("<details><summary>摘要</summary><p><img src='a.png' alt='图'></p>" +
            "<pre>123</pre></details>\n\n尾部");
        var folds = new HtmlFolds();
        int created = 0;
        var images = new InlineResources(null, (_, _) => { created++; return new Border(); }, folds,
            (group, text) => new DisclosureButton(group, text, folds.Expanded(group)));
        var bound = ReadingDocumentView.Build(model, images);
        var group = model.Blocks[0].Html!.Summary!;
        var summary = Assert.IsType<Paragraph>(bound.RootAt(0));
        var slot = Assert.IsType<InlineUIContainer>(summary.Inlines.FirstInline);
        var button = Assert.IsType<DisclosureButton>(slot.Child);
        Assert.Equal("摘要", System.Windows.Automation.AutomationProperties.GetName(button));
        Assert.Equal(0, created);
        Assert.Empty(bound.SizedBlocks);
        Assert.Equal("摘要\n尾部", ReadingRange.Entire(model).Text(model, folds));
        var tail = bound.RootAt(3);
        foreach (var open in new[] { true, false, true })
        {
            folds.Set(group, open);
            Assert.True(bound.UpdateVisibility(model, images));
            Assert.False(bound.UpdateVisibility(model, images));
            Assert.Equal(open ? 1 : 0, bound.SizedBlocks.Count);
            Assert.Same(summary, bound.RootAt(0));
            Assert.Same(button, slot.Child);
            Assert.Same(tail, bound.RootAt(3));
            Assert.Equal(open ? "摘要\n图\n123\n尾部" : "摘要\n尾部", ReadingRange.Entire(model).Text(model, folds));
        }
        Assert.Equal(2, created);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectionFollowsTheMovingEndpointAcrossTheViewport(bool reverse) => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("中文开始 Alpha\n\n~~~\nif (ok) {\n    return 42;\n}\n~~~\n\nBeta 中文结束");
        var bound = ReadingDocumentView.Create(model, null);
        // RichTextBox exposes the moving endpoint of the same native
        // TextSelection used by a FlowDocumentScrollViewer.
        var editor = new RichTextBox(bound.Document) { IsReadOnly = true };
        var first = SelectionCopy.PointerAt(bound.RootAt(0), 1)!;
        var last = SelectionCopy.PointerAt(bound.RootAt(2), 5)!;
        SelectionHit.Select(editor.Selection, first, last, reverse);
        Assert.Equal(0, editor.CaretPosition.CompareTo(reverse ? first : last));
        Assert.Equal("文开始 Alpha\nif (ok) {\n    return 42;\n}\nBeta ", SelectionCopy.FromSelection(model, editor.Selection));
    });

    [Fact]
    public void EscapeClearsANativeReverseSelectionBeforeSelectingCodeAgain() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("中文开始\n\n~~~\nif (ok) {\n\treturn 42;\n}\n~~~\n\nBeta 中文结束");
        var bound = ReadingDocumentView.Create(model, null);
        var editor = new RichTextBox(bound.Document) { IsReadOnly = true };
        var selection = editor.Selection;
        selection.Select(SelectionCopy.PointerAt(bound.RootAt(2), 5)!,
            SelectionCopy.PointerAt(bound.RootAt(0), 0)!);
        Assert.Contains("中文开始", SelectionCopy.FromSelection(model, selection));
        Assert.True(SelectionHit.Collapse(selection));
        Assert.True(selection.IsEmpty);
        Assert.False(SelectionHit.Collapse(selection));
        Assert.False(SelectionHit.Collapse(null));

        var code = bound.RootAt(1);
        var offset = "if (ok) {\n\t".Length;
        selection.Select(SelectionCopy.PointerAt(code, offset)!,
            SelectionCopy.PointerAt(code, offset + "return 42".Length)!);
        Assert.Equal("return 42", SelectionCopy.FromSelection(model, selection));
    });

    [Theory]
    [InlineData(0, 12)]
    [InlineData(8, 20)]
    [InlineData(20, 32)]
    public void APartialDocumentMustNotMoveTheCaretToASyntheticEdge(int first, int limit) => StaTest.RunSta(() =>
    {
        var lines = Enumerable.Range(0, 32).Select(i => $"Section {i:D2}").ToArray();
        var model = MarkdownReader.Parse(string.Join("\n\n", lines));
        var bound = SegmentBlocks.CreateRange(model, null, first, limit);
        var reader = new FlowDocumentScrollViewer { Document = bound.Document, IsToolBarVisible = false };
        reader.Measure(new Size(580, 320));
        reader.Arrange(new Rect(0, 0, 580, 320));
        reader.UpdateLayout();

        var local = new ReadingRange(new(first + 1, 0), new(first + 1, 7));
        Assert.True(SelectionHit.Paint(reader, bound, local));
        Assert.False(reader.Selection.IsEmpty);
        var all = ReadingRange.Entire(model);
        Assert.True(SelectionHit.Paint(reader, bound, all, local));
        Assert.True(reader.Selection.IsEmpty);
        Assert.Equal(string.Join('\n', lines), all.Text(model));
        Assert.True(SelectionHit.Paint(reader, bound, local, all));
        Assert.Equal("Section", SelectionCopy.FromSelection(model, reader.Selection));
    });

    [Fact]
    public void ProjectionHidesTheNativeHighlightAndKeepsTheCodeSelection() => StaTest.RunSta(() =>
    {
        const string value = " title: string; pages: number";
        var model = MarkdownReader.Parse("~~~ts\ninterface Book {" + value + " }\n~~~\n\nbookmark");
        var bound = ReadingDocumentView.Create(model, null);
        var reader = new FlowDocumentScrollViewer { Document = bound.Document, IsToolBarVisible = false };
        reader.Measure(new Size(580, 320));
        reader.Arrange(new Rect(0, 0, 580, 320));
        reader.UpdateLayout();
        var code = bound.RootAt(0);
        int start = "interface Book {".Length;
        var range = new ReadingRange(new(0, start), new(0, start + value.Length));
        reader.Selection.Select(SelectionHit.Boundary(code, start, false),
            SelectionHit.Boundary(code, range.End.Offset, true));
        Assert.True(SelectionHit.Paint(reader, bound, range));
        Assert.Equal(0, reader.SelectionOpacity);
        Assert.Equal(value, SelectionCopy.FromSelection(model, reader.Selection));
        Assert.Equal(value, range.Text(model));
        Assert.True(SelectionHit.Paint(reader, bound, default, range));
        Assert.True(reader.Selection.IsEmpty);
        Assert.Equal(.36, reader.SelectionOpacity);
    });

    [Theory]
    [InlineData("<table><tr><td>A</td><td>longer column</td></tr></table>")]
    [InlineData("<pre>if (ready) return 42;</pre>")]
    public void HorizontalOverflowUsesTheSpaceInsideTheContainer(string content) => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("<div style='padding:24px'>" + content + "</div>");
        var view = ReadingDocumentView.Create(model, null);
        var (index, text, natural) = Assert.Single(view.SizedBlocks);
        Assert.Equal(152, view.InnerWidth(index, 200));
        view.FitBlocks(natural + 32, null);
        Assert.IsType<BlockUIContainer>(view.RootAt(index));
        Assert.Equal(152, view.InnerWidth(index, 200));
        view.FitBlocks(natural + 56, null);
        Assert.Same(text, view.RootAt(index));
    });

    [Fact]
    public void CollapsedSummaryKeepsThePanelBottomPadding() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("<details style='padding:32px'><summary>A</summary><p>B</p></details>\n\nC");
        var folds = new HtmlFolds();
        var resources = new InlineResources(null, Folds: folds);
        var view = ReadingDocumentView.Build(model, resources);
        Assert.Equal(32, view.RootAt(0).Margin.Bottom);
        folds.Set(model.Blocks[0].Html!.Summary!, true);
        Assert.True(view.UpdateVisibility(model, resources));
        Assert.Equal(0, view.RootAt(0).Margin.Bottom);
        Assert.Equal(32, view.RootAt(1).Margin.Bottom);
    });

    [Fact]
    public void WideTextInterceptsFocusAndInactiveCaretRequestsBeforeTheScrollHost() => StaTest.RunSta(() =>
    {
        var root = Assert.IsType<BlockUIContainer>(ReadingDocumentView.Overflow(
            new Paragraph(new Run(new string('W', 240))), 1800));
        var host = Assert.IsType<ScrollViewer>(root.Child);
        var viewer = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        Assert.Null(viewer.ReadLocalValue(FrameworkElement.ContextMenuProperty));
        var handled = new List<(DependencyObject Target, bool Handled)>();
        viewer.AddHandler(FrameworkElement.RequestBringIntoViewEvent,
            new RequestBringIntoViewEventHandler((_, e) => handled.Add((e.TargetObject, e.Handled))), true);
        viewer.BringIntoView();
        viewer.SelectionOpacity = 0;
        viewer.BringIntoView(new Rect(0, 8, 1, 18));
        viewer.SelectionOpacity = .36;
        viewer.BringIntoView(new Rect(0, 8, 1, 18));
        var block = viewer.Document.Blocks.FirstBlock!;
        block.BringIntoView();
        // FlowDocumentScrollViewer forwards the paragraph request as a
        // nested viewer request before its instance handlers see the original.
        Assert.Equal(new (DependencyObject, bool)[]
        {
            (viewer, true), (viewer, true), (viewer, true),
            (viewer, true), (block, true),
        }, handled);
    });

    [Fact]
    public void MarkLookupSkipsThousandsOfUnrelatedLinesAndHits() => StaTest.RunSta(() =>
    {
        var source = string.Join("\n", Enumerable.Repeat("find", 10000));
        var model = MarkdownReader.Parse("~~~\n" + source + "\n~~~");
        var block = Assert.Single(ReadingDocumentView.Create(model, null).BlockRoots);
        var paragraph = Assert.IsType<Paragraph>(block);
        var map = InlineMap.Of(paragraph);
        Assert.Equal(10000, map.Count);
        Assert.Same(map[9000].Inline, map.At(45000));
        Assert.Null(map.At(45004));
        var matches = Glancy.Reading.TextSearch.Find(model, "find");
        Assert.Equal(9000, TextMarks.FirstMatch(matches, new(0, 45000)));
        Assert.Equal(9001, TextMarks.FirstMatch(matches, new(0, 45004)));
        Assert.Equal(10000, TextMarks.FirstMatch(matches, new(1, 0)));
        InlineMap.Invalidate(paragraph);
        Assert.NotSame(map, InlineMap.Of(paragraph));
    });

    [Fact]
    public void ALongSingleCodeLineClipsOccurrencesAtBothHorizontalEdges() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("~~~\n" + new string('a', 6000) + "\n~~~");
        var bound = ReadingDocumentView.Create(model, null);
        bound.FitBlocks(320, null);
        var host = Assert.IsType<ScrollViewer>(Assert.IsType<BlockUIContainer>(bound.RootAt(0)).Child);
        var local = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        local.Measure(new System.Windows.Size(local.Width, 320));
        local.Arrange(new System.Windows.Rect(0, 0, local.Width, local.DesiredSize.Height));
        local.UpdateLayout();
        var run = Assert.Single(Assert.IsType<Paragraph>(local.Document.Blocks.FirstBlock).Inlines.OfType<Run>());
        var middle = run.ContentStart.GetPositionAtOffset(3000)!.GetCharacterRect(LogicalDirection.Forward);
        var clip = new System.Windows.Rect(middle.X - 160, 0, 320, 320);
        Assert.InRange(TextMarks.VisibleEdge(run, 6000, clip, false), 2900, 2999);
        Assert.InRange(TextMarks.VisibleEdge(run, 6000, clip, true), 3001, 3100);
    });

    [Fact]
    public void SourcePanelHasOneLogicalCopyAndRestoresTheExactSearchableCode() => StaTest.RunSta(() =>
    {
        const string source = "graph LR\n    A[北岸] --> B";
        var model = MarkdownReader.Parse("前文\n\n~~~mermaid\n" + source + "\n~~~\n\n后文");
        var bound = ReadingDocumentView.Build(model, new(null, Panel: (b, i) => new SourcePanel(b, i)));
        var panel = Assert.IsType<SourcePanel>(Assert.IsType<BlockUIContainer>(bound.RootAt(1)).Child);
        var range = new TextRange(bound.RootAt(0).ContentStart, bound.RootAt(2).ContentEnd);
        var before = SelectionCopy.FromSelection(model, range);
        Assert.Contains(source, before);
        Assert.Equal(before.IndexOf("graph", StringComparison.Ordinal), before.LastIndexOf("graph", StringComparison.Ordinal));
        Assert.Null(SourcePanel.Horizontal(bound.RootAt(1)));
        panel.UseSource(true);
        var host = SourcePanel.Horizontal(bound.RootAt(1));
        var viewer = Assert.IsType<FlowDocumentScrollViewer>(host!.Content);
        bound.FitBlocks(120, null);
        Assert.Equal(120, panel.Width);
        Assert.True(viewer.Width > 120);
        var code = viewer.Document.Blocks.FirstBlock!;
        var a = SelectionCopy.PointerAt(code, source.IndexOf("北岸"))!;
        var b = a.GetPositionAtOffset(2)!;
        Assert.Equal("北岸", SelectionCopy.FromSelection(model, new TextRange(a, b)));
        bound.FitBlocks(704, null);
        Assert.Equal(704, panel.Width);
        Assert.Same(host, SourcePanel.Horizontal(bound.RootAt(1)));
        Assert.Equal(704, viewer.Width);
        Assert.Equal(source, SelectionCopy.FromSelection(model, new TextRange(code.ContentStart, code.ContentEnd)));
        Assert.Equal(before, SelectionCopy.FromSelection(model, range));
        panel.UseSource(false);
        Assert.Equal(before, SelectionCopy.FromSelection(model, range));
        Assert.Null(panel.Source);
        panel.UseSource(true);
        Assert.NotSame(host, SourcePanel.Horizontal(bound.RootAt(1)));
    });

    [Fact]
    public void DenseMatchEdgesAgreeWithWpfBeforeAndAfterWrapping() => StaTest.RunSta(() =>
    {
        var text = new Run("001 " + string.Concat(Enumerable.Repeat("甲乙甲丙", 18)));
        var view = new FlowDocumentScrollViewer
        {
            Document = new FlowDocument(new Paragraph(text))
            {
                FontFamily = ReadingTheme.BodyFont, FontSize = 17, PagePadding = new Thickness(12)
            },
            IsToolBarVisible = false
        };
        foreach (int width in new[] { 704, 350 })
        {
            view.Measure(new(width, 320));
            view.Arrange(new(0, 0, width, 320));
            view.UpdateLayout();
            new RenderTargetBitmap(width, 320, 96, 96, PixelFormats.Pbgra32).Render(view);
            var ink = new MatchInk(view, new(0, 0, width, 320));
            var line = Assert.IsType<MatchInk.Advances>(ink.Measure(text, 4));
            Assert.InRange(line.Edges.Length, 9, 46);
            for (int i = 4; i < line.Start + line.Edges.Length - 1; i++)
            {
                var original = Assert.Single(TextMarks.LineBoxes(text, i, i + 1, 0, 320));
                Assert.True(line.Box(i, i + 1, out var hit));
                Assert.InRange(Math.Abs(hit.X - original.X), 0, .05);
                Assert.InRange(Math.Abs(hit.Width - original.Width), 0, .05);
                Assert.Equal(original.Y, hit.Y);
                Assert.Equal(original.Height, hit.Height);
            }
            Assert.False(line.Box(4, text.Text.Length, out _));
        }
    });

    [Fact]
    public void MatchesKeepTheDifferenceBetweenRevokedAndCurrentText() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("~~作废报价~~ 作废报价");
        Assert.Equal(2, Glancy.Reading.TextSearch.Find(model, "作废报价").Count);
        var paragraph = Assert.IsType<Paragraph>(ReadingDocumentView.Create(model, null).RootAt(0));
        var runs = paragraph.Inlines.OfType<Run>().Where(r => r.Text.Contains("作废报价")).ToArray();
        Assert.Equal(2, runs.Length);
        Assert.Contains(runs[0].TextDecorations, d => d.Location == TextDecorationLocation.Strikethrough);
        Assert.False(TextMarks.CanRepaint(runs[0]));
        Assert.True(TextMarks.CanRepaint(runs[1]));
        Assert.False(TextMarks.CanRepaint(new Run("下划线") { TextDecorations = TextDecorations.Underline }));
        Assert.False(TextMarks.CanRepaint(new Run("2") { BaselineAlignment = BaselineAlignment.Superscript }));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SearchReusesTheVisibleLineInsteadOfTintingWhiteTableText(bool dark) => StaTest.RunSta(() =>
    {
        var theme = ReaderAppearance.Palette(dark, false);
        var background = Assert.IsType<SolidColorBrush>(theme["PickBrush"]);
        var foreground = Assert.IsType<SolidColorBrush>(theme["PickInkBrush"]);
        Assert.Equal(Color.FromRgb(0x23, 0x18, 0x0b), foreground.Color);
        var view = new FlowDocumentScrollViewer
        {
            Document = new FlowDocument(new Paragraph(new Run("S-208") { Foreground = Brushes.White }))
            {
                FontFamily = ReadingTheme.BodyFont, FontSize = 17,
                Background = Brushes.Maroon, PagePadding = new Thickness(12)
            },
            IsToolBarVisible = false
        };
        view.Measure(new(320, 140));
        view.Arrange(new(0, 0, 320, 140));
        view.UpdateLayout();
        var run = Assert.IsType<Run>(((Paragraph)view.Document.Blocks.FirstBlock!).Inlines.FirstInline);
        var box = Assert.Single(TextMarks.LineBoxes(run, 0, 5, 0, 140));
        var bitmap = new RenderTargetBitmap(320, 140, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var ink = new MatchInk(view, new(0, 0, 320, 140));
        var overlay = new DrawingVisual();
        using (var dc = overlay.RenderOpen())
        {
            var target = Rect.Offset(box, 25, 17);
            Assert.True(ink.Paint(dc, target, new(25, 17), box.Top + box.Height / 2, background, foreground));
            var clipped = new Rect(box.Left + 158, box.Top, box.Width / 2, box.Height);
            Assert.True(ink.Paint(dc, clipped, new(158, 0), box.Top + box.Height / 2, background, foreground));
            Assert.False(ink.Paint(dc, new(0, 0, 300, 20), default, 10, background, foreground));
            Assert.False(ink.Paint(dc, new(0, 110, 300, 20), default, 120, background, foreground));
        }
        var output = new RenderTargetBitmap(320, 140, 96, 96, PixelFormats.Pbgra32);
        output.Render(overlay);
        var pixels = new byte[320 * 140 * 4];
        output.CopyPixels(pixels, 320 * 4, 0);
        int letters = 0, fill = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 250) continue;
            Assert.True(i / 4 % 320 < box.Left + 158 + box.Width / 2 + 1);
            if (pixels[i + 2] < 120) letters++;
            if (pixels[i + 2] > 245) fill++;
        }
        Assert.True(letters >= 20 && fill >= 120, $"letters={letters}, fill={fill}");
        Assert.Equal("S-208", run.Text);
        Assert.Same(Brushes.White, run.Foreground);
        Assert.Equal(box, Assert.Single(TextMarks.LineBoxes(run, 0, 5, 0, 140)));
        Assert.Same(SystemColors.HighlightTextBrush, ReaderAppearance.Palette(dark, true)["PickInkBrush"]);
    });

    [Fact]
    public void DecodedHtmlHitStartsAfterMarkupAndCoversTheVisibleAmpersand() => StaTest.RunSta(() =>
    {
        const string query = "可读 & 完整";
        var model = MarkdownReader.Parse("<span style='font-weight:700'>浅蓝底与强调</span>，" +
            "<X-note title='A &amp; B'>可读 &amp; 完整</X-note>。");
        var hit = Assert.Single(Glancy.Reading.TextSearch.Find(model, query));
        var view = ReadingDocumentView.Create(model, null);
        var viewer = new FlowDocumentScrollViewer { Document = view.Document, IsToolBarVisible = false };
        viewer.Measure(new(920, 320));
        viewer.Arrange(new(0, 0, 920, 320));
        viewer.UpdateLayout();
        var text = view.RootAt(hit.Start.Block);
        var a = SelectionCopy.PointerAt(text, hit.Start.Offset)!;
        var b = SelectionHit.Boundary(text, hit.End.Offset, true);
        Assert.Equal(query, new TextRange(a, b).Text);
        var parts = InlineMap.Of(text);
        double width = 0;
        for (int i = parts.FirstVisible(0); i < parts.Count; i++)
        {
            var (inline, mark) = parts[i];
            int first = Math.Max(0, hit.Start.Offset - mark.Offset);
            int last = Math.Min(mark.Length, hit.End.Offset - mark.Offset);
            if (last <= first) continue;
            var box = Assert.Single(TextMarks.LineBoxes((Run)inline, first, last, 0, 320));
            width += box.Width;
        }
        Assert.True(width > 60);
        Assert.Equal(b.GetCharacterRect(LogicalDirection.Backward).X -
            a.GetCharacterRect(LogicalDirection.Forward).X, width, 1);
    });

    [Fact]
    public void WideBlockRightPaddingExtendsToEndOfTheActualLine() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("前文\n\n```csv\nhead,first\nlong second row,NIGHT-ROW-END\n```");
        var bound = ReadingDocumentView.Create(model, null);
        bound.FitBlocks(60, null);
        var host = Assert.IsType<ScrollViewer>(Assert.IsType<BlockUIContainer>(bound.RootAt(1)).Child);
        var local = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        local.Measure(new System.Windows.Size(local.Width, 320));
        local.Arrange(new System.Windows.Rect(0, 0, local.Width, local.DesiredSize.Height));
        local.UpdateLayout();
        var runs = Assert.IsType<Paragraph>(local.Document.Blocks.FirstBlock).Inlines.OfType<Run>().ToArray();
        Assert.Equal(2, runs.Length);
        foreach (var run in runs)
        {
            var rect = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            Assert.False(rect.IsEmpty);
            var mark = Assert.IsType<ReadingMark>(run.Tag);
            var end = new ReadingPoint(mark.BlockIndex, mark.Offset + mark.Length);
            var box = Assert.Single(TextMarks.LineBoxes(run, 0, mark.Length, 0, 320));
            Assert.True(box.Width > 10 && box.Height > 5);
            Assert.Equal(rect.X, box.Right, 1);
            Assert.Empty(TextMarks.LineBoxes(run, 0, mark.Length, 500, 600));
            foreach (var dy in new[] { .20, .44, .62 })
            {
                var padding = new System.Windows.Point(rect.X + 13, rect.Y + dy * rect.Height);
                Assert.Equal(end, SelectionHit.LocalEdge(local, padding));
                var start = Assert.IsType<ReadingPoint>(SelectionHit.DragPoint(local, padding, nested: true));
                Assert.Equal(end, start);
                var reverse = new ReadingRange(start, new(0, 0));
                Assert.Equal(new ReadingPoint(0, 0), reverse.Start);
                Assert.Equal(end, reverse.End);
            }
        }
    });

    [Fact]
    public void LocalInsertionBoundariesRemainInTheirOwnTextContainers() => StaTest.RunSta(() =>
    {
        var source = "| one | two |\n| --- | --- |\n| 123 | NB-2049 |\n\n正文\n\n```csv\n  a,b\n\tNIGHT-ROW-END\n```";
        var model = MarkdownReader.Parse(source);
        var bound = ReadingDocumentView.Create(model, null);
        bound.FitBlocks(42, null);
        foreach (var (index, text, _) in bound.SizedBlocks)
        {
            var literal = ReadingPlain.BlockText(model.Blocks[index]);
            Assert.IsType<BlockUIContainer>(bound.RootAt(index));
            var start = literal.IndexOf(index == 0 ? "NB" : "NIGHT", StringComparison.Ordinal);
            var a = SelectionHit.Boundary(text, start, false);
            var b = SelectionHit.Boundary(text, literal.Length, true);
            Assert.Equal(literal[start..], SelectionCopy.FromSelection(model, new TextRange(a, b)));
            Assert.Equal(literal[start..], SelectionCopy.FromSelection(model, new TextRange(b, a)));
        }
    });

    [Fact]
    public void EmptyCodeLineHasItsOwnInsertionPointWhenDraggingFromProse() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("前文\n\n```\na\n\nLONG_NEXT_LINE_IN_A_WIDE_BLOCK\n```");
        var bound = ReadingDocumentView.Create(model, null);
        bound.FitBlocks(60, null);
        var host = Assert.IsType<ScrollViewer>(Assert.IsType<BlockUIContainer>(bound.RootAt(1)).Child);
        var local = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        local.Measure(new System.Windows.Size(local.Width, 320));
        local.Arrange(new System.Windows.Rect(0, 0, local.Width, local.DesiredSize.Height));
        local.UpdateLayout();
        var middle = Assert.IsType<Paragraph>(local.Document.Blocks.FirstBlock).Inlines.OfType<Run>().ElementAt(1);
        Assert.Empty(middle.Text);
        var rect = middle.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Assert.False(rect.IsEmpty);
        foreach (var ratio in new[] { .25, .75 })
        {
            var hit = SelectionHit.LocalEdge(local, new(local.Width - 10, rect.Y + rect.Height * ratio));
            Assert.Equal(new ReadingPoint(1, 2), hit);
            Assert.DoesNotContain("LONG", new ReadingRange(default, hit!.Value).Text(model));
        }
    });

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
        Assert.Same(image, InlineMap.Of(body).At(3));
        Assert.IsType<Run>(InlineMap.Of(body).At(6));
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

    [Fact]
    public void HundredsOfUnbrokenIdentifiersFitThePageBudgetAtMaximumTypeSize() => StaTest.RunSta(() =>
    {
        static string Row(string cell) => "| " + string.Join(" | ", Enumerable.Repeat(cell, 256)) + " |";
        var model = MarkdownReader.Parse(Row("ID") + "\n" + Row("---") + "\n" + Row(new string('W', 96)));
        var view = ReadingDocumentView.Create(model, null);
        view.FitBlocks(480, null);
        foreach (var size in new[] { 32d, 12d, 17d })
        {
            view.ApplyType(model, ReadingType.Default with { Size = size }, 480);
            view.FitBlocks(480, null);
            var item = Assert.Single(view.SizedBlocks);
            var table = Assert.IsType<Table>(item.Text);
            Assert.True(ReadingDocumentView.ValidPage(item.Width));
            Assert.True(table.Columns.Sum(c => c.Width.Value) <= item.Width);
            Assert.Equal(256 * 96, TableLayout.Content(table).OfType<Run>().Sum(run => run.Text.Count(c => c == 'W')));
        }
    });

    [Fact]
    public void ExtremelyWideDiagonalCellsKeepTheirFullTextOnAValidPage() => StaTest.RunSta(() =>
    {
        string Row(Func<int, string> cell) => "| " + string.Join(" | ", Enumerable.Range(0, 32).Select(cell)) + " |";
        var source = Row(_ => "列") + "\n" + Row(_ => "---") + "\n" +
            string.Join("\n", Enumerable.Range(0, 32).Select(r => Row(c => r == c ? new string('宽', 3000) : "1")));
        var document = MarkdownReader.Parse(source);
        var view = ReadingDocumentView.Create(document, null);
        var sized = Assert.Single(view.SizedBlocks);
        Assert.True(FlowDocument.PageWidthProperty.IsValidValue(sized.Width));
        Assert.True(FlowDocument.ColumnWidthProperty.IsValidValue(sized.Width));
        Assert.True(sized.Width <= 100000);
        view.FitBlocks(320, null);
        var text = SelectionCopy.FromSelection(document, new TextRange(sized.Text.ContentStart, sized.Text.ContentEnd));
        Assert.Equal(96000, text.Count(c => c == '宽'));
        Assert.Equal(ReadingPlain.BlockText(document.Blocks[0]), text);
    });

    [Fact]
    public void NativeCellsReflowIndependentlyWithoutChangingExplicitBreaksOrOffsets() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 观测日期 | 交接说明 | 航次 |\n| --- | --- | ---: |\n" +
            "| 2026-10-08 | " + new string('海', 45) + " | 去程<br>返程 |\n" +
            "| W-17 | [海湾观测日志](#返程记录) | 9 |");
        var view = ReadingDocumentView.Create(model, null);
        var table = Assert.IsType<Table>(view.RootAt(0));
        var text = model.Blocks[0].Literal!;
        var rows = table.RowGroups[0].Rows;
        Assert.Equal(3, rows.Count);
        var alt = (Paragraph)rows[1].Cells[2].Blocks.FirstBlock!;
        Assert.Single(alt.Inlines.OfType<LineBreak>());
        Assert.Equal(TextAlignment.Right, alt.TextAlignment);
        var mark = Assert.IsType<ReadingMark>(InlineMap.Of(table).At(text.IndexOf("海湾"))!.Tag);
        Assert.Equal("#返程记录", mark.Link);
        var viewer = new FlowDocumentScrollViewer { Document = view.Document, IsToolBarVisible = false };
        view.Document.PagePadding = new(0);
        var start = SelectionCopy.PointerAt(table, text.IndexOf("海海"))!;
        var finish = SelectionCopy.PointerAt(table, text.IndexOf("海海") + 44)!;
        // A TextPointer belongs to one TextContainer. Moving a Table
        // into the horizontal viewer removes it from that container.
        var originalRun = Assert.IsType<Run>(start.Parent);
        Assert.Same(originalRun, finish.Parent);
        double narrow = 0;
        foreach (var width in new[] { 420d, 704d })
        {
            view.Document.ColumnWidth = width;
            view.FitBlocks(width, null);
            Assert.Same(table, view.RootAt(0));
            viewer.Measure(new(width, 720));
            viewer.Arrange(new(0, 0, width, 720));
            viewer.UpdateLayout();
            var first = start.GetCharacterRect(LogicalDirection.Forward);
            var last = finish.GetCharacterRect(LogicalDirection.Forward);
            var date = SelectionCopy.PointerAt(table, text.IndexOf("2026"))!;
            Assert.False(first.IsEmpty);
            Assert.True(last.Top > first.Top);
            Assert.Equal(date.GetCharacterRect(LogicalDirection.Forward).Top,
                date.GetPositionAtOffset(9)!.GetCharacterRect(LogicalDirection.Forward).Top, 1);
            if (width == 420) narrow = last.Top - first.Top;
            else Assert.True(last.Top - first.Top < narrow);
            Assert.Equal(new string('海', 44), SelectionCopy.FromSelection(model, new TextRange(start, finish)));
            Assert.Equal("去程\n返程", SelectionCopy.FromSelection(model, new TextRange(alt.ContentStart, alt.ContentEnd)));
        }
        view.FitBlocks(125, null);
        Assert.IsType<BlockUIContainer>(view.RootAt(0));
        Assert.Same(originalRun, SelectionCopy.PointerAt(table, text.IndexOf("海海"))!.Parent);
        Assert.Equal(text, SelectionCopy.FromSelection(model, new TextRange(table.ContentStart, table.ContentEnd)));
        view.FitBlocks(600, null);
        Assert.Same(table, view.RootAt(0));
        Assert.Same(originalRun, SelectionCopy.PointerAt(table, text.IndexOf("海海"))!.Parent);
        Assert.Equal(text, SelectionCopy.FromSelection(model, new TextRange(table.ContentStart, table.ContentEnd)));
    });

    [Fact]
    public void ResizingMeasuredCellsKeepsNativeTextAndLogicalSeparators() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 时刻 | 座位 | 用途 |\n| :--- | ---: | --- |\n"
            + "| 19:30 | 1 | **北**窗 |\n| 20:30 | 24 |  |\n");
        var view = ReadingDocumentView.Create(model, null);
        view.FitBlocks(530, null);
        var paragraph = Assert.IsType<Paragraph>(view.RootAt(0));
        Assert.IsType<DrawingBrush>(paragraph.Background);
        var runs = paragraph.Inlines.OfType<Run>().ToArray();
        var time = Assert.Single(runs, r => r.Text == "19:30");
        var last = Assert.Single(runs, r => r.Text == "24");
        var range = new TextRange(time.ContentStart, last.ContentEnd);
        Assert.Equal("19:30\t1\t北窗\n20:30\t24", SelectionCopy.FromSelection(model, range));
        var gaps = paragraph.Inlines.OfType<InlineUIContainer>().ToArray();
        Assert.Equal(9, gaps.Length);
        double Width(int cell) => Assert.IsType<Border>(gaps[cell].Child).Width;
        Assert.True(Width(4) > Width(7));
        var initial = Width(4);
        view.FitBlocks(704, null);
        Assert.True(Width(4) > initial);
        Assert.Same(time, SelectionCopy.PointerAt(paragraph, 9)?.Parent);
        Assert.Equal("19:30\t1\t北窗\n20:30\t24", SelectionCopy.FromSelection(model, range));
    });

    [Theory]
    [InlineData(12)]
    [InlineData(17)]
    [InlineData(32)]
    public void ShortTableTextIsCenteredInPaintedRows(double size) => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 量 | X |\n| --- | --- |\n| 距离 | X |");
        var bound = ReadingDocumentView.Create(model, null);
        bound.ApplyType(model, ReadingType.Default with { Size = size }, 704);
        bound.FitBlocks(620, null);
        var paragraph = Assert.IsType<Paragraph>(bound.RootAt(0));
        foreach (var run in paragraph.Inlines.OfType<Run>()) run.Foreground = Brushes.Red;
        var viewer = new FlowDocumentScrollViewer { Document = bound.Document, IsToolBarVisible = false };
        viewer.Measure(new(704, 440));
        viewer.Arrange(new(0, 0, 704, 440));
        viewer.UpdateLayout();
        var photo = new RenderTargetBitmap(704, 440, 96, 96, PixelFormats.Pbgra32);
        photo.Render(viewer);
        var pixels = new uint[704 * 440];
        photo.CopyPixels(pixels, 704 * 4, 0);
        var gap = Assert.IsType<Border>(paragraph.Inlines.OfType<InlineUIContainer>().First().Child);
        double top = gap.TranslatePoint(new Point(), viewer).Y;
        double height = .88 * size * 2.88;
        Assert.InRange(Math.Abs(gap.ActualHeight - height), 0, 1);
        for (int r = 0; r < 2; ++r)
        {
            var center = top + (r + .5) * height;
            var ink = new List<int>();
            for (int y = (int)Math.Ceiling(center - height / 2); y < center + height / 2; ++y)
                for (int x = 0; x < 704; ++x)
                {
                    var p = pixels[y * 704 + x];
                    if (((p >> 16) & 255) <= (p & 255) + 40) continue;
                    ink.Add(y);
                    break;
                }
            Assert.NotEmpty(ink);
            Assert.InRange(Math.Abs((ink[0] + ink[^1] + 1) / 2d - center), 0, .13 * size + 1);
        }
    });

    [Fact]
    public void EmptyFirstCellsDoNotExpandPointerWorkToTheEndOfTheTable() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("| 站 | 记录 |\n| --- | --- |\n" +
            string.Join("\n", Enumerable.Range(0, 100).Select(i => "| | 去程<br>返程 " + i + " |")));
        var bound = ReadingDocumentView.Create(model, null);
        var table = Assert.IsType<Table>(bound.RootAt(0));
        var viewer = new FlowDocumentScrollViewer { Document = bound.Document, IsToolBarVisible = false };
        viewer.Measure(new(704, 720));
        viewer.Arrange(new(0, 0, 704, 720));
        viewer.UpdateLayout();
        var items = InlineMap.Of(table);
        var anchor = items[8].Inline.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        Assert.False(anchor.IsEmpty);
        var top = items.FirstVisible(anchor.Top);
        var end = items.VisibleLimit(anchor.Bottom);
        Assert.InRange(8, top, end - 1);
        Assert.InRange(end - top, 2, 8);
        Assert.True(items.Count >= 200);
    });

    [Fact]
    public void FixedColumnPaintsTheLeftPixelsOfTheScrolledVisual() => StaTest.RunSta(() =>
    {
        var content = new Canvas { Width = 840, Height = 80, Background = Brushes.Red };
        var green = new Border { Width = 90, Height = 40, Background = Brushes.Lime };
        Canvas.SetTop(green, 35);
        content.Children.Add(green);
        var host = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content
        };
        host.Measure(new(500, 128));
        host.Arrange(new(0, 0, 500, 128));
        host.UpdateLayout();
        host.ScrollToHorizontalOffset(230);
        host.UpdateLayout();
        Assert.True(host.HorizontalOffset > 200);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
            dc.DrawRectangle(TableLayout.FixedSurface(content, new(0, 30, 110, 40)), null, new(0, 0, 110, 40));
        var image = new RenderTargetBitmap(110, 40, 96, 96, PixelFormats.Pbgra32);
        image.Render(drawing);
        var pixels = new uint[110 * 40];
        image.CopyPixels(pixels, 110 * 4, 0);
        Assert.Equal(0xFFFF0000u, pixels[110 * 2 + 22]);
        Assert.Equal(0xFF00FF00u, pixels[110 * 16 + 22]);
        Assert.Equal(0xFFFF0000u, pixels[110 * 16 + 105]);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixedColumnLinkIsRestrictedToItsActualText(bool multiline) => StaTest.RunSta(() =>
    {
        string Row(string name, string value) => "| " + name + " | " +
            string.Join(" | ", Enumerable.Repeat(value, 14)) + " |";
        var model = MarkdownReader.Parse(Row("站点", "项目") + "\n" + Row("---", "---") + "\n" +
            Row("[西岸联络站](#返程记录)", multiline ? "去程<br>返程" : "2026-10-08"));
        var bound = ReadingDocumentView.Create(model, null);
        bound.FitBlocks(580, null);
        var host = Assert.IsType<ScrollViewer>(Assert.IsType<BlockUIContainer>(bound.RootAt(0)).Child);
        var viewer = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        host.Measure(new(580, 320));
        host.Arrange(new(0, 0, 580, 320));
        host.UpdateLayout();
        host.ScrollToHorizontalOffset(275);
        host.UpdateLayout();
        Assert.True(TableLayout.Pinned(viewer) > 0);
        var block = viewer.Document.Blocks.FirstBlock!;
        Assert.Equal(multiline, block is Table);
        var run = Assert.Single(TableLayout.Content(block).OfType<Run>(), r => r.Text == "西岸联络站");
        var rect = Assert.Single(TextMarks.LineBoxes(run, 0, run.Text.Length, 0, 320));
        var point = new Point(rect.X + rect.Width / 2 + host.HorizontalOffset, rect.Y + rect.Height / 2);
        Assert.Same(run.Tag, TextMarks.FixedLink(viewer, TableLayout.SourcePoint(viewer, point)));
        Assert.Null(TextMarks.FixedLink(viewer, new Point(2, point.Y)));
        // Both halves of a projected click must identify the very same
        // link, even when the real glyph has scrolled out of the clip.
        var down = TextMarks.FixedLink(viewer, TableLayout.SourcePoint(viewer, point));
        Assert.NotNull(down);
        Assert.Equal("#返程记录", down.Link);
        var edge = SelectionHit.DragPoint(viewer, TableLayout.SourcePoint(viewer, point), true);
        Assert.NotNull(edge);
        Assert.Same(down, TextMarks.FixedLink(viewer, TableLayout.SourcePoint(viewer, point + new Vector(1, 0))));
        Assert.Null(TextMarks.FixedLink(viewer, TableLayout.SourcePoint(viewer, new(host.HorizontalOffset + 2, point.Y))));
    });

    [Theory]
    [InlineData(479, false)]
    [InlineData(580, true)]
    public void PinnedHitMappingMovesOnlyTheFirstColumn(double width, bool pinned) => StaTest.RunSta(() =>
    {
        string Row(string cell) => "| ID | " + string.Join(" | ", Enumerable.Repeat(cell, 14)) + " |";
        var model = MarkdownReader.Parse(Row("项目") + "\n" + Row("---").Replace("ID", "---") + "\n" + Row("2026-10-08"));
        var bound = ReadingDocumentView.Create(model, null);
        bound.FitBlocks(width, null);
        var host = Assert.IsType<ScrollViewer>(Assert.IsType<BlockUIContainer>(bound.RootAt(0)).Child);
        var viewer = Assert.IsType<FlowDocumentScrollViewer>(host.Content);
        host.Measure(new(width, 300));
        host.Arrange(new(0, 0, width, 300));
        host.UpdateLayout();
        host.ScrollToHorizontalOffset(275);
        host.UpdateLayout();
        Assert.True(host.HorizontalOffset > 200);
        var first = TableLayout.For(viewer.Document.Blocks.FirstBlock!)!.FirstWidth;
        Assert.InRange(first, 20, 160);
        Assert.Equal(pinned ? first : 0, TableLayout.Pinned(viewer));
        var left = new Point(12 + host.HorizontalOffset, 25);
        var middle = new Point(first + 22 + host.HorizontalOffset, 25);
        Assert.Equal(pinned ? new Point(12, 25) : left, TableLayout.SourcePoint(viewer, left));
        Assert.Equal(middle, TableLayout.SourcePoint(viewer, middle));
    });

    [Fact]
    public void TableAndCodeBecomeSeparateTextContainersOnlyWhenTheyOverflow() => StaTest.RunSta(() =>
    {
        var document = MarkdownReader.Parse("| a | b | c | d |\n| --- | --- | --- | --- |\n"
            + "| x | y | z | NB-2049 |\n\n中间\n\n```csv\n    a,b,NIGHT-ROW-END\n```");
        var view = ReadingDocumentView.Create(document, null);
        view.FitBlocks(750, null);
        var table = Assert.IsType<Paragraph>(view.BlockRoots[0]);
        var code = Assert.IsType<Paragraph>(view.BlockRoots[2]);
        var text = "a\tb\tc\td\nx\ty\tz\tNB-2049";
        var left = text.Length - "NB-2049".Length;
        var start = SelectionCopy.PointerAt(table, left)!;
        Assert.Equal("NB-2049\n中间\n    a,b,NIGHT-ROW-END", SelectionCopy.FromSelection(document,
            new TextRange(code.ContentEnd, start)));

        view.FitBlocks(90, null);
        Assert.IsType<BlockUIContainer>(view.BlockRoots[0]);
        Assert.IsType<BlockUIContainer>(view.BlockRoots[2]);
        var localStart = SelectionCopy.PointerAt(table, left)!;
        Assert.Equal("NB-2049", SelectionCopy.FromSelection(document, new TextRange(localStart, table.ContentEnd)));
        Assert.Throws<ArgumentException>(() => new TextRange(localStart, code.ContentEnd));
    });
}
