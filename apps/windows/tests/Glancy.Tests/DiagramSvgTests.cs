using System.Text;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class DiagramSvgTests
{
    private const string Header = "<svg xmlns=\"http://www.w3.org/2000/svg\" aria-roledescription=\"flowchart\" viewBox=\"0 0 300 200\">";
    private const string Body = "<rect x=\"1\" width=\"8\" height=\"8\"/>";
    private static DiagramSvg? Parse(string extra) => DiagramSvg.Read(Encoding.UTF8.GetBytes(Header + Body + extra + "</svg>"));

    [Theory]
    [InlineData("mermaid", true)]
    [InlineData("MERMAID", true)]
    [InlineData("MerMaid", true)]
    [InlineData("graph", false)]
    [InlineData("html", false)]
    [InlineData("", false)]
    public void OnlyTheMarkedLanguageIsEligible(string label, bool enabled)
    {
        var model = MarkdownReader.Parse("~~~" + label + "\ngraph TD\nA --> B\n~~~");
        Assert.Equal(enabled, DiagramSvg.IsDiagram(Assert.Single(model.Blocks)));
        Assert.False(DiagramSvg.IsDiagram(Assert.Single(MarkdownReader.Parse("graph TD\nA --> B").Blocks)));
    }

    [Fact]
    public void KeepsLiteralLabelsAndStaticGeometry()
    {
        var drawing = Parse("<g transform='translate(14.5,-7) rotate(90)'>" +
            "<path d='M1,2L2 3Q3,4,5,6C4 5 6 7 8 9A2 3 0 0 1 4 5Z' stroke='#fff'/>" +
            "<text text-anchor='middle'><tspan x='1' y='3'>甲 &amp; &lt;path&gt; 📖</tspan></text></g>");
        Assert.NotNull(drawing);
        Assert.Equal("flowchart", drawing.Kind);
        Assert.Equal("甲 & <path> 📖", drawing.Root.Value);
        Assert.Equal(new double[] { 0, 0, 300, 200 }, drawing.Box);
        Assert.Single(drawing.Root.Descendants("path"));
    }

    [Theory]
    [InlineData("<script/>")]
    [InlineData("<image href='local.png'/>")]
    [InlineData("<use href='#a'/>")]
    [InlineData("<foreignObject/>")]
    [InlineData("<style/>")]
    [InlineData("<g onclick='a'/>")]
    [InlineData("<g fill='url(#a)'/>")]
    [InlineData("<g stroke='currentColor'/>")]
    [InlineData("<g style='fill:#abc'/>")]
    [InlineData("<g xmlns='urn:bad'/>")]
    [InlineData("<text x='0' y='0'><image/></text>")]
    [InlineData("<g transform='matrix(1,0,0,1,0,1)'/>")]
    [InlineData("<g transform='scale(2,1)'/>")]
    [InlineData("<path d='M0 0A1 1 0 2 1 0 0'/>")]
    [InlineData("<path d='M0 0L1 2 3'/>")]
    [InlineData("<path d='M0 0Zx'/>")]
    [InlineData("<path d='M0 0L1 16001'/>")]
    [InlineData("<path d='M0 NaN'/>")]
    [InlineData("<rect width='1' height='1' rx='-1'/>")]
    [InlineData("<line stroke-dasharray='0 0'/>")]
    [InlineData("<g opacity='1.1'/>")]
    [InlineData("<text x='9' y='3' font-size='0'>A</text>")]
    [InlineData("<svg/>")]
    [InlineData("<!--comment-->")]
    [InlineData("<?xml-stylesheet href='x'?>")]
    public void RejectsTheEntireDrawingWhenOneElementIsUnsafe(string extra) => Assert.Null(Parse(extra));

    [Fact]
    public void RejectsExpansionAndOversizedOrTruncatedDrawings()
    {
        Assert.Null(Parse(string.Concat(Enumerable.Repeat("<g/>", 3499))));
        Assert.Null(Parse(string.Concat(Enumerable.Repeat("<g>", 48)) + string.Concat(Enumerable.Repeat("</g>", 48))));
        Assert.Null(Parse(new string(' ', DiagramSvg.MaxBytes)));
        Assert.Null(DiagramSvg.Read(Encoding.UTF8.GetBytes(Header + Body)));
        Assert.Null(DiagramSvg.Read(Encoding.UTF8.GetBytes(Header.Replace("300 200", "3000 3000") + Body + "</svg>")));
        Assert.Null(DiagramSvg.Read(Encoding.UTF8.GetBytes("<!DOCTYPE svg [<!ENTITY x 'a'>]>" + Header + Body + "</svg>")));
        Assert.Null(DiagramSvg.Read([0xff, 0xf4]));
        Assert.Equal(DiagramFailure.Unsafe, DiagramReply.Read("<svg bad"u8.ToArray()).Error);
        Assert.Equal(DiagramFailure.Limit, DiagramReply.Read("limit"u8.ToArray()).Error);
        Assert.Equal(DiagramFailure.Syntax, DiagramReply.Read("syntax"u8.ToArray()).Error);
        Assert.Equal(DiagramFailure.Unsupported, DiagramReply.Read("unsupported"u8.ToArray()).Error);
        Assert.Equal(DiagramFailure.Failed, DiagramReply.Read([]).Error);
    }
}
