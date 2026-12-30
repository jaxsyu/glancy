using System.Text;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class CodeSyntaxTests
{
    [Theory]
    [InlineData("ObJ-C", "objectivec")]
    [InlineData("MTS", "typescript")]
    [InlineData("C#", "csharp")]
    [InlineData("react-jsx", "jsx")]
    [InlineData("SVG", "markup")]
    [InlineData("XML", "xml")]
    [InlineData("rss", "xml")]
    [InlineData("PWSH", "powershell")]
    [InlineData("Dockerfile", "docker")]
    public void GrammarUsesCanonicalHookNames(string tag, string grammar) =>
        Assert.Equal(grammar, CodeSyntax.Language(tag, "42"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("js ")]
    [InlineData("text")]
    [InlineData("plaintext")]
    [InlineData("constructor")]
    [InlineData("../javascript")]
    [InlineData("mermaid")]
    [InlineData("math")]
    [InlineData("未知未知未知未知未知未知未知未知未知")]
    public void NoGuessing(string? label) => Assert.Null(CodeSyntax.Language(label, "const n = 42;"));

    [Fact]
    public void LimitsCountBytesAndResetAtEitherLineEnding()
    {
        var full = new string('读', 170) + "ab";
        Assert.Equal("python", CodeSyntax.Language("PY", full + "\r" + full + "\n" + full));
        Assert.Null(CodeSyntax.Language("py", full + "x"));
        Assert.Null(CodeSyntax.Language("py", ""));
        var page = string.Concat(Enumerable.Repeat(new string('x', 511) + "\n", 32));
        Assert.Equal("python", CodeSyntax.Language("py3", page));
        Assert.Null(CodeSyntax.Language("py3", page + "\n"));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[0,1,2]")]
    [InlineData("[1,1,3]")]
    [InlineData("[0,3,2,2,1,1]")]
    [InlineData("[0,2,3,2,2,5]")]
    [InlineData("[0,2,3,2,0,5]")]
    [InlineData("[0,2,3,2,1,6]")]
    [InlineData("[0,2,3,2,2147483647,1]")]
    [InlineData("[0,2,3,-1,1,2]")]
    [InlineData("[0,2,3,2,1]")]
    [InlineData("[0,2,3]{}")]
    [InlineData("[0,2,3,2,1.2,1]")]
    [InlineData("[0,2,\"1\"]")]
    [InlineData("null")]
    public void DiscardWholeBadResponse(string json) =>
        Assert.Empty(CodeSyntax.Parse(Encoding.UTF8.GetBytes(json), "📖x"));

    [Fact]
    public void OnlyAcceptCompleteBoundedUtf16Triples()
    {
        Assert.Equal([new SyntaxRun(0, 2, SyntaxInk.String), new SyntaxRun(2, 1, SyntaxInk.Number)],
            CodeSyntax.Parse("[0,2,3,2,1,4]"u8, "📖1"));
        byte[] Reply(int count) => Encoding.ASCII.GetBytes("[" +
            string.Join(',', Enumerable.Range(0, count).Select(i => $"{i},1,2")) + "]");
        var source = new string('a', 1537);
        Assert.Equal(1536, CodeSyntax.Parse(Reply(1536), source).Length);
        Assert.Empty(CodeSyntax.Parse(Reply(1537), source));
        Assert.Empty(CodeSyntax.Parse(Encoding.UTF8.GetBytes("[0,1,1]".PadRight(32769)), source));
    }
}
