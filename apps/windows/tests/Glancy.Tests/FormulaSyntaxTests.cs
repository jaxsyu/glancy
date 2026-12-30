using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class FormulaSyntaxTests
{
    [Fact]
    public void ReadsTheReferenceSampleAndPreservesOnlyItsDeliberateErrors()
    {
        var model = FormulaMarkupTests.Sample();
        var displays = model.Blocks.Select(FormulaMarkup.Source).OfType<string>().ToArray();
        Assert.Equal(14, displays.Length);
        foreach (var source in displays[..12])
            Assert.True(FormulaSyntax.Parse(source) != null, source);
        Assert.Null(FormulaSyntax.Parse(displays[12]));
        Assert.Null(FormulaSyntax.Parse(displays[13]));
        var inline = FormulaMarkupTests.Inlines(model).ToArray();
        Assert.True(inline.Length >= 18);
        Assert.Equal(new[] { @"\unknown{x}", @"\sqrt{a" }, inline.Where(item => FormulaSyntax.Parse(item) == null));
    }

    [Fact]
    public void PreservesBothLimitsFractionDirectionAndMatrixPositions()
    {
        var integral = FormulaSyntax.Parse(@"\int_0^1 x^2 \, dx = \frac{1}{3}")!;
        var op = Assert.IsType<MathScripts>(integral.Parts[0]);
        Assert.Equal(new MathSymbol("∫", MathRole.Integral), op.Body);
        Assert.Equal(new MathSymbol("0"), op.Below);
        Assert.Equal(new MathSymbol("1"), op.Above);
        var fraction = Assert.IsType<MathFraction>(integral.Parts[^1]);
        Assert.Equal(new MathSymbol("1"), Assert.Single(Assert.IsType<MathRow>(fraction.Top).Parts));
        Assert.Equal(new MathSymbol("3"), Assert.Single(Assert.IsType<MathRow>(fraction.Bottom).Parts));
        var grid = Assert.IsType<MathGrid>(Assert.Single(
            FormulaSyntax.Parse(@"\begin{bmatrix}1 & 2 \\ 3 & 4\end{bmatrix}")!.Parts));
        Assert.Equal(2, grid.Rows.Count);
        Assert.Equal(new[] { "1", "2", "3", "4" }, grid.Rows.SelectMany(r => r)
            .Select(cell => Assert.IsType<MathSymbol>(Assert.Single(cell.Parts)).Text));
    }

    [Theory]
    [InlineData(@"\sqrt[3]{x_1^2} \pm \binom{n}{k} \ne \infty")]
    [InlineData(@"\vec{v}=\left\langle\alpha,\beta\right\rangle\quad\hat f")]
    [InlineData(@"\sum^n_{j=0} \left[\log_2 x - \cos(\pi x)\right]")]
    [InlineData(@"\lim_{h\to 0}\frac{f(x+h)-f(x)}{h}")]
    [InlineData(@"\text{费用 \& 税金}=\$5.40 \quad 3\% \, \#\_\{\}")]
    [InlineData(@"\left.\frac{\partial f}{\partial x}\right|_{x=0}")]
    [InlineData(@"\begin{aligned}a &= b \\ c &= \sin a\end{aligned}")]
    public void AdmitsSupportedExpressions(string value) => Assert.NotNull(FormulaSyntax.Parse(value));

    [Theory]
    [InlineData("")]
    [InlineData(@"\frac{x}")]
    [InlineData(@"\frac{}{x}")]
    [InlineData(@"\sqrt[3]")]
    [InlineData(@"x_{")]
    [InlineData(@"x^")]
    [InlineData(@"x^1^2")]
    [InlineData(@"x_1_2")]
    [InlineData(@"\left(x")]
    [InlineData(@"\right)")]
    [InlineData(@"\begin{matrix}a&b\end{aligned}")]
    [InlineData(@"\begin{array}\end{array}")]
    [InlineData(@"\input{a}")]
    [InlineData(@"\text{\include{path}}")]
    [InlineData(@"\newcommand{\x}{x}")]
    [InlineData(@"\usepackage{file}")]
    [InlineData(@"\rule{1cm}{2cm}")]
    [InlineData(@"\href{https://example.invalid}{a}")]
    [InlineData("a\u0000b")]
    [InlineData(@"a%b")]
    [InlineData(@"a$b")]
    public void RejectsInvalidOrActiveSource(string value) => Assert.Null(FormulaSyntax.Parse(value));

    [Fact]
    public void EnforcesTheSharedBudgetsBeforeLayout()
    {
        Assert.NotNull(FormulaSyntax.Parse(new string('汉', 1365) + "x"));
        Assert.Null(FormulaSyntax.Parse(new string('汉', 1366)));
        string Repeat(string text, int times) => string.Concat(Enumerable.Repeat(text, times));
        Assert.NotNull(FormulaSyntax.Parse(Repeat(@"\pi", 256)));
        Assert.Null(FormulaSyntax.Parse(Repeat(@"\pi", 257)));
        Assert.NotNull(FormulaSyntax.Parse(Repeat("{", 24) + "a" + Repeat("}", 24)));
        Assert.Null(FormulaSyntax.Parse(Repeat("{", 25) + "a" + Repeat("}", 25)));
        Assert.Null(FormulaSyntax.Parse(Repeat(@"\sqrt", 200) + "x"));
        string Grid(int rows, int cols) => @"\begin{matrix}" +
            string.Join(@"\\", Enumerable.Repeat(string.Join("&", Enumerable.Repeat("x", cols)), rows)) +
            @"\end{matrix}";
        MathRow? Matrix(int rows, int cols) => FormulaSyntax.Parse(Grid(rows, cols));
        Assert.NotNull(FormulaSyntax.Parse(Grid(8, 8) + Grid(8, 8)));
        Assert.Null(FormulaSyntax.Parse(Grid(16, 1) + Grid(1, 1)));
        Assert.Null(FormulaSyntax.Parse(Grid(8, 16) + Grid(1, 1)));
        Assert.NotNull(Matrix(16, 8));
        Assert.Null(Matrix(17, 1));
        Assert.Null(Matrix(1, 17));
        Assert.Null(Matrix(16, 9));
        Assert.NotNull(FormulaSyntax.Parse("y=x+1"));
    }
}
