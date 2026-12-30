using System.Security.Cryptography;
using System.Text;
using Glancy.Bench;
using Xunit;

namespace Glancy.Tests;

public sealed class BenchTests
{
    [Theory]
    [InlineData("cold-md", true, true)]
    [InlineData("warm-md", true, true)]
    [InlineData("cold-pdf", true, false)]
    [InlineData("cycle-md", false, true)]
    [InlineData("cycle-pdf", true, false)]
    [InlineData("cycle", false, false)]
    public void OnlyKnownModesAndFixturesAreAccepted(string mode, bool plain, bool withSample)
    {
        string[] args = ["--isolated-desktop", mode, "full", "app", "exe", "dll", "folder"];
        Assert.Equal(plain, Timings.ValidArguments(args));
        Assert.Equal(withSample, Timings.ValidArguments([.. args, "sample"]));
        Assert.False(Timings.ValidArguments(args[1..]));
        Assert.False(Timings.ValidArguments(["test", .. args[1..]]));
        Assert.False(Timings.ValidArguments([.. args, "sample", "extra"]));
    }

    [Fact]
    public void OnlyFullSuccessfulSeriesHaveAPercentile()
    {
        var values = Enumerable.Range(1, 30).Reverse().Select(x => x * 3.5).ToArray();
        Assert.Equal((101.5, 105d), Timings.Summary(values));
        Assert.Throws<ArgumentException>(() => Timings.Summary(values[..29]));
        Assert.Throws<ArgumentException>(() => Timings.Summary(values.Append(25)));
        foreach (var invalid in new[] { 0d, double.PositiveInfinity, -1d, double.NaN })
            Assert.Throws<ArgumentException>(() => Timings.Summary([.. values[..29], invalid]));
    }

    [Fact]
    public void SampleIsReproducibleMixedUtf8WithoutTrailingPadding()
    {
        var bytes = Timings.Markdown();
        Assert.Equal(102400, bytes.Length);
        Assert.Equal("3C9ABFFDCA60B0D1B9DD0E59A1C2B4CCB91127AF155DBC8CCC6DD934AEA813C9",
            Convert.ToHexString(SHA256.HashData(bytes)));
        Assert.Equal(bytes, Timings.Markdown());
        var text = new UTF8Encoding(false, true).GetString(bytes);
        Assert.StartsWith("# 北岸海图 · Coastal notes", text);
        Assert.Contains("第 0300 站", text);
        Assert.EndsWith("\r\n\r\nCoast-100-END\r\n", text);
        Assert.DoesNotContain('\0', text);
    }
}
