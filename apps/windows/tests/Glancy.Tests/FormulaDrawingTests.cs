using Glancy.Reading;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class FormulaDrawingTests
{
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
