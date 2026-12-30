using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class DiagramRevisionTests
{
    private const string Chart = "~~~mermaid\nflowchart TD\nA --> B\nB --> C\nC --> D\n~~~";
    private const string Section = "## 目录\n\n";
    private const string Original = Section + Chart;

    [Fact]
    public void FollowsUniqueDiagramOrMajorityEditInsideTheSameSection()
    {
        var before = MarkdownReader.Parse(Original);
        int Match(string source) => new ReadingRevision(before, MarkdownReader.Parse(source)).Diagram(1);
        Assert.Equal(2, Match("前言\n\n" + Original));
        Assert.Equal(1, Match(Original.Replace("C --> D", "C --> E")));
        Assert.Equal(1, Match(Original.Replace("A --> B", "%% 说明\n  A --> B   ")));
        Assert.Equal(1, Match(Original + "\n\n" + Chart.Replace("flowchart", "graph")));
        Assert.Equal(-1, Match(Original.Replace("flowchart TD", "flowchart LR")));
        Assert.Equal(-1, Match(Original.Replace("B --> C\nC --> D", "B --> F\nF --> G")));
        Assert.Equal(-1, Match(Original.Replace("mermaid", "text")));
        Assert.Equal(-1, Match(Original.Replace("目录", "正文")));
        Assert.Equal(-1, Match(Original + "\n\n" + Chart));
        Assert.Equal(-1, Match(Section));
        Assert.Equal(-1, new ReadingRevision(MarkdownReader.Parse(Chart),
            MarkdownReader.Parse(Chart.Replace("C --> D", "C --> E"))).Diagram(0));
    }

    [Fact]
    public void NeitherIdenticalDuplicateMayClaimTheSurvivingWindow()
    {
        var before = MarkdownReader.Parse(Original + "\n\n" + Chart);
        var change = new ReadingRevision(before, MarkdownReader.Parse(Original));
        Assert.Equal(-1, change.Diagram(1));
        Assert.Equal(-1, change.Diagram(2));
    }
}
