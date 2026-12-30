using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class FormulaLayoutTests
{
    // Deterministic metrics test geometry only. The real font and vector
    // drawing path is exercised separately on Windows.
    private static MathMeasure Measure(MathSymbol symbol) => new(.57 * symbol.Text.Length, .74, .15);
    private static FormulaLayout? Layout(string tex, bool display = true) =>
        FormulaLayout.Create(FormulaSyntax.Parse(tex)!, display, Measure);

    [Fact]
    public void TheReferenceEquationsFitAndHaveBoundedPositions()
    {
        var model = FormulaMarkupTests.Sample();
        foreach (var source in model.Blocks.Select(FormulaMarkup.Source).OfType<string>().Take(12))
        {
            var box = Layout(source);
            Assert.NotNull(box);
            foreach (var mark in box.Stamps)
            {
                Assert.InRange(mark.X, 0, box.Width + .0001);
                Assert.InRange(mark.Y, -box.Up - .0001, box.Down + .0001);
                if (mark.Symbol != null)
                {
                    Assert.InRange(mark.XScale, .01, 10);
                    Assert.InRange(mark.YScale, .01, 10);
                }
            }
        }
    }

    [Fact]
    public void TheFractionSeparatesBothArgumentsAndUsesTheMathAxis()
    {
        var box = Layout(@"\frac{19}{24} \times 100\% \approx 79.2\%")!;
        var marks = box.Stamps;
        var bar = Assert.Single(marks, m => m.Symbol == null);
        Assert.Equal(-.25, bar.Y, 4);
        Assert.True(bar.XScale >= 2 * .57);
        Assert.True(marks[0].Y + .15 < bar.Y && marks[2].Y - .74 > bar.Y);
        Assert.Equal(marks[0].X, marks[2].X, 4);
        Assert.Equal("1924×100%≈79.2%", string.Concat(marks.Select(m => m.Symbol?.Text)));
        Assert.True(Layout("x_1^2", false)!.Down > .15);
        Assert.True(Layout("x_1^2", false)!.Up > .74);
    }

    [Fact]
    public void MatrixColumnsStayAlignedAndBracketBothRows()
    {
        var box = Layout(@"\begin{bmatrix}1&2\\3&4\end{bmatrix}")!;
        var marks = box.Stamps;
        Assert.Equal("[1234]", string.Concat(marks.Select(m => m.Symbol?.Text)));
        Assert.Equal(marks[1].Y, marks[2].Y);
        Assert.Equal(marks[1].X, marks[3].X);
        Assert.True(marks[3].Y - marks[1].Y > 1);
        Assert.True(marks[0].YScale > 2 && marks[^1].YScale == marks[0].YScale);
        var aligned = Layout(@"\begin{aligned}x &= a \\ xxx &= b\end{aligned}")!;
        var equals = aligned.Stamps.Where(m => m.Symbol?.Text == "=").ToArray();
        Assert.Equal(2, equals.Length);
        Assert.Equal(equals[0].X, equals[1].X, 6);
    }

    [Fact]
    public void LimitsAreCenteredInDisplayStyleAndMoveToTheSideInline()
    {
        var display = Layout(@"\sum_{i=1}^n")!;
        var inline = Layout(@"\sum_{i=1}^n", false)!;
        Assert.True(display.Height > inline.Height);
        Assert.True(display.Stamps[1].Y < display.Stamps[0].Y);
        Assert.True(display.Stamps[2].Y > display.Stamps[0].Y);
        Assert.True(inline.Stamps[2].X > inline.Stamps[0].X);
        Assert.True(Layout(@"\sqrt{\frac{x}{y}}")!.Height > Layout(@"\frac{x}{y}")!.Height);
    }

    [Fact]
    public void RejectsOversizeInkAndStopsWhenCancelled()
    {
        Assert.Null(Layout(new string('x', 1500)));
        Assert.Null(Layout(@"\quad"));
        var source = FormulaSyntax.Parse("x")!;
        Assert.Throws<OperationCanceledException>(() => FormulaLayout.Create(source, false, Measure, new(true)));
        Assert.Null(FormulaLayout.Create(source, false, _ => new(80, 5, 5)));
        Assert.Null(FormulaLayout.Create(source, false, _ => new(double.NaN, 1, 0)));
    }
}
