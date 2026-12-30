using System.IO;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class FormulaMarkupTests
{
    internal static ReadingDocument Sample(string name = "数学公式综合测试.md") =>
        MarkdownReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name)));

    internal static IEnumerable<string> Inlines(ReadingDocument model) => model.Blocks
        .SelectMany(b => b.Inlines).Select(FormulaMarkup.Source).OfType<string>();

    [Fact]
    public void PreservesAllDelimitersAndCountsEachExpressionOnce()
    {
        var model = Sample();
        var display = model.Blocks.Select(FormulaMarkup.Source).OfType<string>().ToArray();
        Assert.Equal(14, display.Length);
        Assert.Equal("\n\\int_0^1 x^2 \\, dx = \\frac{1}{3}\n", display[0]);
        Assert.Equal("\n\\begin{bmatrix}\n1 & 2 \\\\\n3 & 4\n\\end{bmatrix}\n", display[1]);
        Assert.Equal("\n\\frac{19}{24} \\times 100\\% \\approx 79.2\\%\n", display[2]);
        Assert.Contains(display[2], Sample("排版测试.md").Blocks.Select(FormulaMarkup.Source));
        Assert.Contains(@"\begin{cases}", display[3]);
        Assert.Equal("  \\sum_{i=1}^{n} i = \\frac{n(n+1)}{2}\n", display[7]);
        Assert.Equal(@"\input{no-file}", display[^1]);
        var copy = ReadingRange.Entire(model).Text(model);
        Assert.Contains("$E = mc^2$", copy);
        Assert.Contains("$$" + display[1] + "$$", copy);
        Assert.Contains(@"\[" + display[3] + @"\]", copy);
        Assert.Contains("距离\t$s=vt$", copy);
        Assert.Contains(@"$5 和 $10", copy);
        Assert.Contains("$$$错误$$$", copy);
        Assert.DoesNotContain('\uFFFC', copy);
        Assert.Equal(3, TextSearch.Find(model, "x_1").Count);
        Assert.Equal(2, TextSearch.Find(model, "bmatrix").Count);
        var expressions = Inlines(model).ToArray();
        Assert.Contains("E = mc^2", expressions);
        Assert.Contains("x_1 + x_2", expressions);
        Assert.Contains("a", expressions);
        Assert.Contains("b", expressions);
        Assert.Contains(@"\bar{x}", expressions);
        Assert.Contains("y=x+1", expressions);
        Assert.Contains("v=s/t", expressions);
        Assert.DoesNotContain("s=vt", expressions);
        Assert.DoesNotContain("not_math", expressions);
    }

    [Theory]
    [InlineData(@"$5 和 $10，\$12 与 \$13，$2$3")]
    [InlineData(@"$ $ $$ $$$x$$$ $incomplete")]
    [InlineData(@"C:\folder\(v2\)\report /tmp/$tax$/a")]
    [InlineData(@"# $a^2$ 和 \(a_b\)")]
    [InlineData(@"`$code$` [$x$](./$y$.md) ![$z$](picture.png)")]
    [InlineData("<img src='a.png' alt='$ignored$'>")]
    [InlineData(@"a $x <b>text</b> y$")]
    [InlineData("~~~text\n$not_math$\n~~~")]
    public void DoesNotInterpretCurrencyDestinationsOrOtherSyntax(string source)
    {
        var model = MarkdownReader.Parse(source);
        Assert.Empty(Inlines(model));
        Assert.All(model.Blocks, b => Assert.Null(FormulaMarkup.Source(b)));
    }

    [Theory]
    [InlineData("$$\n\n<form>\n\n$$")]
    [InlineData("$$\na <form>\n$$")]
    [InlineData("$$\n\n> a <form>\n\n$$")]
    [InlineData("before $x<form title='LONG'>$ after")]
    [InlineData("before $x<form title='LONG $'> after")]
    public void DoesNotBreakOpaqueHtmlBoundaries(string prefix)
    {
        string input = prefix.Replace("LONG", new string('a', 1024)) +
            "\n\n![alt](local.png)\n\n[title](paper.md)\n\n</form>";
        var model = MarkdownReader.Parse(input);
        Assert.DoesNotContain(model.Blocks, b => b.Kind == ReadingBlockKind.Image);
        Assert.DoesNotContain(model.Blocks.SelectMany(b => b.Inlines), s => s.Link != null);
        Assert.Empty(Inlines(model));
        Assert.All(model.Blocks, b => Assert.Null(FormulaMarkup.Source(b)));
    }

    [Fact]
    public void TracksActualFenceEndingsAndConsecutiveBackslashExpressions()
    {
        var model = MarkdownReader.Parse("\\(a\\)和\\(b\\)\r\n\r\n~~~MATH\r\n  f(x)\r\n\r\n~~~\r\n\r\n~~~math\nf(x)");
        Assert.Equal(new[] { "a", "b" }, Inlines(model));
        Assert.Equal(new[] { "  f(x)\n\n", "f(x)" }, model.Blocks.Select(FormulaMarkup.Source).OfType<string>());
    }

    [Fact]
    public void HandlesDifferentLineEndingsAndDoesNotEatTheNextStandaloneExpression()
    {
        var model = MarkdownReader.Parse("$$\n\n前文\r\n\r\n$$x$$\r\n\r\n\\[\r\na+b\r\n\r\n- c\r\n\r\n\\]\n\n后文");
        Assert.Equal(new[] { "x", "\na+b\n\n- c\n\n" }, model.Blocks.Select(FormulaMarkup.Source).OfType<string>());
        Assert.Contains("前文", ReadingRange.Entire(model).Text(model));
        Assert.Equal("后文", ReadingPlain.BlockText(model.Blocks[^1]));
    }

    [Fact]
    public void RecognizesAdjacentAndRepeatedTermsWithoutChangingTheirSourceOffsets()
    {
        const string source = "🙂 $a$$b$，\\(x_1\\) 后 **粗体** $x_1$。\n\n- $x_i$\n\n> $y_i$";
        var model = MarkdownReader.Parse(source);
        Assert.Equal(new[] { "a", "b", "x_1", "x_1", "x_i", "y_i" }, Inlines(model));
        foreach (var span in model.Blocks.SelectMany(b => b.Inlines).Where(s => FormulaMarkup.Source(s) != null))
            Assert.Equal(span.Text, source.Substring(span.Source.Start, span.Source.Length));
    }
}
