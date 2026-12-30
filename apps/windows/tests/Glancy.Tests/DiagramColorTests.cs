using System.Xml.Linq;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class DiagramColorTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void LegendUsesPlotIdentityEvenWithTheSameNeutralStroke(bool dark, bool contrast)
    {
        var palette = new DiagramPalette(dark, contrast);
        var chart = new DiagramColors("xychart", palette);
        XElement Plot(int i) => new("path", new XAttribute("data-id", "plot:" + i), new XAttribute("stroke", "#333"));
        var colors = new HashSet<int>();
        for (int id = 1; id <= 12; id++)
        {
            var plot = Plot(id);
            int? series = chart.Series(plot, null);
            Assert.Equal(id - 1, series);
            Assert.True(colors.Add(chart.Color(plot, series, false, null)!.Value));
            var legend = Plot(id);
            Assert.Equal(chart.Color(plot, series, false, null), chart.Color(legend, chart.Series(legend, null), false, null));
        }
        Assert.Null(chart.Series(Plot(0), null));
        Assert.Null(chart.Series(Plot(97), null));
        Assert.Equal(palette.Ink, chart.Color(new XElement("text", "#333"), 3, true, palette.Node));
        var pie = new DiagramColors("pie", palette);
        XElement Slice(string name) => new("path", new XAttribute("data-id", "slice:" + name));
        Assert.Equal(0, pie.Series(Slice("睡前"), null));
        Assert.Equal(1, pie.Series(Slice("通勤"), null));
        Assert.Equal(0, pie.Series(Slice("睡前"), null));
        Assert.Equal(palette.Paper, pie.Color(new XElement("text", new XAttribute("class", "slice")), 1, true, null));
    }

    [Theory]
    [InlineData(0x000000, 0xFFFFFF, true)]
    [InlineData(0xFFFFFF, 0x08080A, false)]
    [InlineData(0x172237, 0xEBDE8C, true)]
    public void SystemCanvasDrivesContrastEvenWithALightAppTheme(int paper, int ink, bool dark)
    {
        var palette = DiagramPalette.SystemContrast(paper, ink);
        Assert.True(palette.Contrast);
        Assert.Equal(dark, palette.Dark);
        Assert.Equal(paper, palette.Paper);
        Assert.Equal(ink, palette.Ink);
        Assert.Equal(ink, palette.Line);
        Assert.NotEqual(palette, DiagramPalette.SystemContrast(paper, ink ^ 1));
    }

    [Fact]
    public void PreserveOpenAndFilledArrowheadsAndGanttState()
    {
        var palette = new DiagramPalette(false, false);
        var classes = new DiagramColors("classDiagram", palette);
        var open = XElement.Parse("<path class='marker aggregation' fill='none' stroke='#666'/>");
        Assert.Null(classes.Color(open, null, true, null));
        Assert.Equal(palette.Line, classes.Color(open, null, false, null));
        var closed = XElement.Parse("<path class='marker composition' fill='#666' stroke='#666'/>");
        Assert.Equal(palette.Line, classes.Color(closed, null, true, null));
        var gantt = new DiagramColors("gantt", palette);
        var critical = XElement.Parse("<rect class='task activeCrit' fill='#666' stroke='#666'/>");
        Assert.Equal(palette.Tint(0), gantt.Color(critical, null, true, null));
        Assert.Equal(palette.Accent(5), gantt.Color(critical, null, false, null));
    }
}
