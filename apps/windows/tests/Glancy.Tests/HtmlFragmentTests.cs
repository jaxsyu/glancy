using System.IO;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class HtmlFragmentTests
{
    private static List<HtmlNode> Parse(string source)
    {
        HtmlFragment.CheckSize(source);
        var parser = new HtmlFragment(new(0, source.Length - 1));
        parser.Read(source);
        return parser.Finish();
    }

    [Fact]
    public void ColorAndSimpleFormattingHaveOnlyTypedValues()
    {
        var item = Assert.Single(Parse("<div align='center' style='margin:12px 0;padding:8px;border:1px solid #9ca3af;" +
            "border-radius:8px;background-color:#e0f2fe;color:#9cf;font-weight:700'><mark>a &lt; b</mark></div>"));
        var style = item.Style!;
        Assert.Equal(CellAlignment.Center, style.Align);
        Assert.Equal((12, 0, 8, 1, 8), (style.Margin, style.Side, style.Padding, style.Border, style.Radius));
        Assert.Equal(0x9ca3af, style.BorderColor);
        Assert.Equal(0xe0f2fe, style.Background);
        Assert.Equal(0x99ccff, style.Color);
        Assert.Equal(InlineStyle.Strong, style.Flags);
        Assert.Equal(InlineStyle.Mark, item.Children.Single().Style!.Flags);
        Assert.Equal("a < b", item.Children.Single().Children.Single().Text);
    }

    [Fact]
    public void ImageDimensionsAreNumbersAndAttributesDecodeExactlyOnce()
    {
        var node = Parse("<p><a href='x%23.md'><img src='a&amp;b.png' width=40 height='21' title='A &amp;lt;' alt='x'></a></p>")
            .Single().Children.Single();
        Assert.Equal("x%23.md", node.Link);
        var image = node.Children.Single().Inline!;
        Assert.Equal("a&b.png", image.ImageUrl);
        Assert.Equal("A &lt;", image.Title);
        Assert.Equal(40, image.Width);
        Assert.Equal(21, image.Height);
        Assert.Equal("ok.png", Assert.Single(Parse("<img src='ok.png'/>")).Inline!.ImageUrl);
    }

    [Theory]
    [InlineData("<img /src='photo.png'>")]
    [InlineData("<img src='photo.png' /title='x'>")]
    [InlineData("<script>bad</script>")]
    [InlineData("<p onmouseover='x'>a</p>")]
    [InlineData("<form><button>x</button></form>")]
    [InlineData("<meta http-equiv='refresh'>")]
    [InlineData("<video src='x'></video>")]
    [InlineData("<iframe src='x'></iframe>")]
    [InlineData("<a href='javascript&colon;bad'>x</a>")]
    [InlineData("<a href='data&#58;x'>x</a>")]
    [InlineData("<a href='file:///C:/x.md'>x</a>")]
    [InlineData("<a href='x'><a href='y'>y</a></a>")]
    [InlineData("<img src='data:image/png;base64,ABC'>")]
    [InlineData("<img src='x.gif' width='16385'>")]
    [InlineData("<img src='x.jpg' style='color:red'>")]
    [InlineData("<img src='x.jpg' SRC='x.jpg'>")]
    [InlineData("<details open><p>missing</p></details>")]
    [InlineData("<details><summary>A</summary><summary>B</summary></details>")]
    [InlineData("<div style='color:red;color:blue'>x</div>")]
    [InlineData("<span style='font-family:serif'>x</span>")]
    [InlineData("<p style='margin:33px'>x</p>")]
    [InlineData("<div style='border:5px solid teal'>x</div>")]
    [InlineData("<span style='background:url(x)'>x</span>")]
    [InlineData("<div style='position:fixed'>x</div>")]
    [InlineData("<X-Note><img src='x.png'></X-Note>")]
    [InlineData("<table><tr></tr></table>")]
    [InlineData("<table><tr><td colspan=2>x</td></tr></table>")]
    [InlineData("<table><tr><td>1</td></tr><tr><td>2</td><td>3</td></tr></table>")]
    [InlineData("<table><tr><td><table><tr><td>x</td></tr></table></td></tr></table>")]
    [InlineData("<div><b>x</div></b>")]
    [InlineData("<details><summary>A</summary>")]
    public void WholeFragmentIsRejected(string raw) => Assert.Throws<InvalidDataException>(() => Parse(raw));

    [Fact]
    public void EnforcesTreeAndSourceBudgets()
    {
        Assert.Throws<InvalidDataException>(() => Parse(new string('文', 100000)));
        Assert.Throws<InvalidDataException>(() => Parse(string.Concat(Enumerable.Repeat("<br>", 4097))));
        Assert.Throws<InvalidDataException>(() => Parse(string.Concat(Enumerable.Repeat("<div>", 33))));
        Assert.Throws<InvalidDataException>(() => Parse("<img src='" + new string('x', 8193) + "'>"));
        Assert.Throws<InvalidDataException>(() => Parse("<table><tr>" +
            string.Concat(Enumerable.Repeat("<td></td>", 65)) + "</tr></table>"));
    }
}
