using System.Globalization;
using Glancy.View;
using Xunit;

namespace Glancy.Tests;

public sealed class FileNameLabelTests
{
    [Theory]
    [InlineData("方案.md", 5, "方案.md")]
    [InlineData("北岸图书馆夜读计划.md", 8, "北岸…计划.md")]
    [InlineData("北岸图书馆夜读计划.markdown", 11, "…划.markdown")]
    [InlineData("👩‍💻实验室e\u0301.md", 6, "👩‍💻…e\u0301.md")]
    [InlineData("夜读计划.md", 4, "….md")]
    [InlineData("夜读计划.md", 1, "…")]
    [InlineData("夜读计划.md", 0.5, "")]
    public void PreservesTextElementsAndPrioritizesSuffix(string name, double width, string expected)
    {
        Assert.Equal(expected, FileNameLabel.Fit(name, width, s => StringInfo.ParseCombiningCharacters(s).Length));
    }

    [Fact]
    public void NarrowCaptionsAlsoHandleNamesWithoutAnExtension()
    {
        const string name = "北岸/计划";
        for (int width = 1; width <= name.Length; width++)
            Assert.InRange(FileNameLabel.Fit(name, width, s => s.Length, 1).Length, 1, width);
    }

    [Fact]
    public void UsesMeasuredWidthWithBoundedWork()
    {
        var calls = 0;
        double Measure(string s)
        {
            calls++;
            return s.Sum(c => c == '宽' ? 2 : 1);
        }

        var label = FileNameLabel.Fit(new string('宽', 240) + "v3.md", 10, Measure);
        Assert.Equal("宽宽…v3.md", label);
        Assert.InRange(calls, 1, 11);
    }
}
