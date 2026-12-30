using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class FormulaDrawingTests
{
    [Fact]
    public void ExactRevisionsKeepTheDrawingOffsetSeparateFromSourceAndRetryFailure()
    {
        var mode = new FormulaState { Height = 92, Failed = true };
        Assert.Null(mode.Preserve());
        mode.Left = 215;
        var next = mode.Preserve();
        Assert.NotNull(next);
        Assert.False(next.ShowCode);
        Assert.Equal(92, next.Height);
        Assert.Equal(215, next.Left);
        next.Toggle();
        var source = next.Preserve();
        Assert.NotNull(source);
        Assert.True(source.ShowCode);
        Assert.Equal(215, source.Left);
        mode.Left = 40;
        Assert.Equal(215, next.Left);
    }

    [Fact]
    public void ManuallyShowingSourceSurvivesTheEndOfATemporarySearch()
    {
        var mode = new FormulaState { Temporary = true };
        Assert.True(mode.ShowCode);
        mode.Toggle();
        Assert.False(mode.ShowCode);
        Assert.False(mode.Temporary);
        mode.Toggle();
        mode.Temporary = false;
        Assert.True(mode.Manual);
        Assert.True(mode.ShowCode);
        mode.Toggle();
        Assert.False(mode.ShowCode);
        mode.Failed = true;
        Assert.True(mode.ShowCode);
    }

    [Fact]
    public void OneInlineObjectCopiesWithDelimitersAndRestoresSearchableSource() => StaTest.RunSta(() =>
    {
        var model = MarkdownReader.Parse("🙂 质能关系为 $E = mc^2$。");
        var bound = ReadingDocumentView.Create(model, null);
        var paragraph = Assert.IsType<Paragraph>(bound.RootAt(0));
        var run = Assert.Single(paragraph.Inlines.OfType<Run>(), r => r.Text.StartsWith('$'));
        var equation = new InlineEquation(run, "E = mc^2");
        int at = equation.Mark.Offset;
        var drawing = FormulaDrawing.Create(equation.Source, false);
        Assert.NotNull(drawing);
        for (int i = 0; i < 2; ++i)
        {
            Assert.Same(run, InlineMap.Of(paragraph).At(at + 2));
            equation.Present(paragraph, drawing, 17);
            var attachment = Assert.IsType<InlineUIContainer>(InlineMap.Of(paragraph).At(at + 2));
            var glyph = Assert.IsType<FormulaGlyph>(attachment.Child);
            Assert.InRange(TextBlock.GetBaselineOffset(glyph), 1, glyph.Height - .01);
            Assert.Equal("$E = mc^2$", SelectionCopy.FromSelection(model,
                new TextRange(attachment.ContentStart, attachment.ContentEnd)));
            Assert.Equal("🙂 质能关系为 $E = mc^2$。", SelectionCopy.FromSelection(model,
                new TextRange(paragraph.ContentStart, paragraph.ContentEnd)));
            double width = glyph.Width;
            equation.Present(paragraph, drawing, 34);
            Assert.Equal(2 * width, glyph.Width, 5);
            glyph.Show(null, 0);
            Assert.Equal(2 * width, glyph.Width, 5);
            Assert.Null(glyph.Drawing);
            equation.Present(paragraph, null, 17);
            Assert.Same(run, InlineMap.Of(paragraph).At(at + 2));
            Assert.Equal("E = mc^2", equation.Source);
        }
    });

    [Fact]
    public void NarrowColumnStopsRequeueingEvenAfterAllDrawingsAreEvicted() => StaTest.RunSta(() =>
    {
        var symbols = new string('x', 100);
        var model = MarkdownReader.Parse(string.Join(" ", Enumerable.Range(0, 129)
            .Select(i => "$" + symbols + i + "$")));
        var paragraph = Assert.IsType<Paragraph>(ReadingDocumentView.Create(model, null).RootAt(0));
        var sites = paragraph.Inlines.OfType<Run>().Where(r => r.Text.StartsWith('$'))
            .Select(r => new InlineEquation(r, r.Text[1..^1])).ToList();
        Assert.Equal(129, sites.Select(s => s.Source).Distinct().Count());
        var drawing = FormulaDrawing.Create(sites[0].Source, false);
        Assert.NotNull(drawing);
        int requests = 0;
        for (int tick = 0; tick < 300; tick++)
        {
            var next = sites.FirstOrDefault(s => s.Fits(17, 320));
            if (next == null) break;
            ++requests;
            next.Measure(drawing);
        }
        Assert.Equal(129, requests);
        Assert.DoesNotContain(sites, s => s.Fits(17, 320));
        Assert.All(sites, s => Assert.True(s.Fits(17, drawing.Width * drawing.Scale(17) + 1)));
        Assert.All(sites, s => Assert.True(s.Fits(8, drawing.Width * drawing.Scale(10))));
    });

    [Fact]
    public async Task ProducesFrozenVectorsForInlineAndBlockFormulasOnAWorker()
    {
        var model = FormulaMarkupTests.Sample();
        var formulas = model.Blocks.Select(FormulaMarkup.Source).OfType<string>().Take(12)
            .Select(text => (text, display: true))
            .Concat(FormulaMarkupTests.Inlines(model).Where(t => FormulaSyntax.Parse(t) != null)
                .Select(text => (text, display: false)));
        int count = 0;
        foreach (var (source, display) in formulas)
        {
            var drawing = await Task.Run(() => FormulaDrawing.Create(source, display));
            Assert.True(drawing != null, source);
            Assert.True(drawing.Ink.IsFrozen);
            Assert.True(drawing.Ink.Bounds.Width > 1 && drawing.Ink.Bounds.Height > 1, source);
            Assert.InRange(drawing.Baseline, 1, drawing.Height - 1);
            if (source == "E = mc^2")
                Assert.InRange(drawing.Height * drawing.Scale(17), 8, 27.2);
            if (source.StartsWith("F(x)"))
                Assert.True(drawing.Width * drawing.Scale(16) > 360);
            ++count;
        }
        Assert.True(count >= 28);
        Assert.Null(FormulaDrawing.Create(@"\frac{x}", true));
        Assert.Null(FormulaDrawing.Create(@"\input{bad}", true));
        Assert.Null(FormulaDrawing.Create(new string('x', 2048), true));
    }
}
