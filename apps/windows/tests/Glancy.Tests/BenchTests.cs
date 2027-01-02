using System.IO;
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
    [InlineData("cancel-find-md", false, true)]
    [InlineData("cancel-launch-md", false, true)]
    [InlineData("cancel-open-md", false, true)]
    [InlineData("cancel-update-md", false, true)]
    [InlineData("depth-md", false, true)]
    [InlineData("retention-md", false, true)]
    [InlineData("deep-md", false, true)]
    [InlineData("select-md", false, true)]
    [InlineData("trace-md", false, true)]
    [InlineData("wheel-md", false, true)]
    [InlineData("cycle-pdf", true, false)]
    [InlineData("save-md", true, false)]
    [InlineData("boundary-md", true, false)]
    [InlineData("readonly-md", true, false)]
    [InlineData("matches-md", false, true)]
    [InlineData("marks-md", true, false)]
    [InlineData("arrivals-md", true, false)]
    [InlineData("panels-md", true, false)]
    [InlineData("privacy-md", false, false)]
    [InlineData("positions-md", false, false)]
    [InlineData("gaps-md", true, false)]
    [InlineData("pair-md", false, false)]
    [InlineData("recent-pair", false, false)]
    [InlineData("shell-md", false, false)]
    [InlineData("explorer-md", false, true)]
    [InlineData("seed-md", false, false)]
    [InlineData("seed-pdf", false, false)]
    [InlineData("resume-md", false, false)]
    [InlineData("tables-md", false, true)]
    [InlineData("architecture-md", false, true)]
    [InlineData("quotes-md", false, true)]
    [InlineData("colors-md", false, true)]
    [InlineData("chapters-md", true, false)]
    [InlineData("readonly-pdf", true, false)]
    [InlineData("overlays-pdf", true, false)]
    [InlineData("find-md", false, true)]
    [InlineData("picker-md", false, true)]
    [InlineData("relocate-md", false, true)]
    [InlineData("relocate-load-md", false, true)]
    [InlineData("frame-md", false, true)]
    [InlineData("size-md", false, true)]
    [InlineData("multi-md", false, true)]
    [InlineData("drop-md", false, true)]
    [InlineData("keyboard-md", false, true)]
    [InlineData("long-path-md", false, true)]
    [InlineData("keyboard-pdf", false, true)]
    [InlineData("compact-md", false, true)]
    [InlineData("compact-pdf", false, true)]
    [InlineData("views-md", false, true)]
    [InlineData("fresh-md", false, true)]
    [InlineData("handler-md", false, true)]
    [InlineData("language-md", false, true)]
    [InlineData("pointer-language-md", false, true)]
    [InlineData("layout-md", false, true)]
    [InlineData("layout-pair-md", false, true)]
    [InlineData("hold-md", false, true)]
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

    [Theory]
    [InlineData("depth-md")]
    [InlineData("retention-md")]
    public void ResourceChecksRequireDiagnosticFullRun(string mode)
    {
        string[] args = ["--isolated-desktop", mode, "pilot", "app", "exe", "dll", "folder", "sample"];
        Assert.False(Timings.ValidArguments(args));
        Assert.True(Timings.ValidReader(mode, "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.LongRead.exe"));
    }

    [Fact]
    public void PassivePdfChecksRequireFullRunOnTheOrdinaryReader()
    {
        string[] args = ["--isolated-desktop", "overlays-pdf", "pilot", "app", "exe", "dll", "folder"];
        Assert.False(Timings.ValidArguments(args));
        Assert.True(Timings.ValidReader("overlays-pdf", "Glancy.exe"));
        Assert.False(Timings.ValidReader("overlays-pdf", "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("overlays-pdf", "Glancy.LongRead.exe"));
    }

    [Fact]
    public void SpacingFixturesDifferOnlyInSixMoreLineBreaks()
    {
        string[] args = ["--isolated-desktop", "gaps-md", "pilot", "app", "exe", "dll", "folder"];
        Assert.False(Timings.ValidArguments(args));
        Assert.True(Timings.ValidReader("gaps-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("gaps-md", "Glancy.Diag.exe"));
        Assert.Equal("1. 北岸\n2. 夜读\n\n下一段文字", Encoding.UTF8.GetString(Timings.Gaps(1)));
        Assert.Equal("1. 北岸\n2. 夜读" + new string('\n', 8) + "下一段文字", Encoding.UTF8.GetString(Timings.Gaps(7)));
    }

    [Fact]
    public void DiagnosticDepthRequiresGlobalValuesInRange()
    {
        Assert.True(Timings.ValidDepth("globalOffset=1428.0 globalMax=2040"));
        Assert.False(Timings.ValidDepth("offset=1428 globalMax=2040"));
        Assert.False(Timings.ValidDepth("globalOffset=0 globalMax=0"));
        Assert.False(Timings.ValidDepth("globalOffset=1428 globalMax=1800"));
        Assert.False(Timings.ValidDepth("globalOffset=NaN globalMax=2040"));
    }

    [Fact]
    public void ResourceCheckRequiresTheWatchedPairAndAllWeakSamples()
    {
        const string opened = "ok readers=3 watches=3 images=1 pdf=1 snapshots=1 closed=0";
        const string settled = "ok readers=1 watches=1 images=0 attachedJobs=0 imageJobs=0 bitmaps=0 heldBytes=0 " +
            "pdf=0 snapshots=0 pdfWaiting=0 pdfWorker=False loading=0 tiles=0 tileBytes=0 layers=0 " +
            "closed=2 collectedThrough=2 samples=2 readerAlive=0/2 modelAlive=0/1 queryAlive=0/2 " +
            "flowAlive=0/1 displayAlive=0/1 bitmapAlive=0/1 bookAlive=0/1 recheckedThrough=2 survivingReaders=";
        Assert.True(Timings.ReleasedPair(opened, settled));
        Assert.False(Timings.ReleasedPair(settled, settled));
        Assert.False(Timings.ReleasedPair(opened, settled.Replace("watches=1", "watches=10")));
        Assert.False(Timings.ReleasedPair(opened, settled.Replace("bitmapAlive=0/1", "")));
        Assert.False(Timings.ReleasedPair(opened, settled.Replace("bookAlive=0", "bookAlive=1")));
        Assert.False(Timings.ReleasedPair(opened, settled + "pdf3"));
    }

    [Fact]
    public void LongDocumentSpansSeveralValidComponentsInsideTheFixture()
    {
        var file = Timings.LongDocument("test");
        Assert.True(file.Length > 260);
        Assert.Equal(Timings.PickerFile, Path.GetFileName(file));
        var folder = Path.GetDirectoryName(file)!;
        Assert.Equal("test", Path.GetDirectoryName(Path.GetDirectoryName(folder)));
        Assert.All(file.Split(Path.DirectorySeparatorChar), name => Assert.InRange(name.Length, 1, 255));
        Assert.True(Timings.ValidReader("layout-pair-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("layout-pair-md", "Glancy.Diag.exe"));
        Assert.True(Timings.ValidReader("layout-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("layout-md", "Glancy.Diag.exe"));
        Assert.True(Timings.ValidReader("long-path-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("long-path-md", "Glancy.Diag.exe"));
    }

    [Fact]
    public void HandlerTrialRequiresAnExplicitFullRun()
    {
        string[] args = ["--isolated-desktop", "handler-md", "pilot", "app", "exe", "dll", "folder", "sample"];
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("handler-md", "Glancy.Startup.exe"));
        args[1] = "explorer-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("explorer-md", "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("explorer-md", "Glancy.LongRead.exe"));
        args[1] = "relocate-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("relocate-md", "Glancy.Startup.exe"));
        args[1] = "relocate-load-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("relocate-load-md", "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("relocate-load-md", "Glancy.LongRead.exe"));
        args[1] = "frame-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("frame-md", "Glancy.Diag.exe"));
        args[1] = "drop-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("drop-md", "Glancy.Diag.exe"));
        foreach (var mode in new[] { "long-path-md", "pointer-language-md", "layout-md", "layout-pair-md", "compact-md", "compact-pdf", "cancel-find-md", "cancel-launch-md", "cancel-open-md", "cancel-update-md" })
        {
            args[1] = mode;
            Assert.False(Timings.ValidArguments(args));
            Assert.False(Timings.ValidReader(mode, "Glancy.LongRead.exe"));
        }
        args[1] = "multi-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("multi-md", "Glancy.Diag.exe"));
        args[1] = "size-md";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader("size-md", "Glancy.LongRead.exe"));
    }

    [Fact]
    public void MaximizedCaptureAllowsOnlyTheInvisibleSystemBorder()
    {
        var work = new System.Drawing.Rectangle(0, 0, 1024, 728);
        Assert.True(Timings.MaximizedBounds(work, work));
        Assert.True(Timings.MaximizedBounds(work, new(-8, -8, 1040, 744)));
        Assert.False(Timings.MaximizedBounds(work, new(1, 0, 1024, 728)));
        Assert.False(Timings.MaximizedBounds(work, new(0, 0, 1024, 727)));
        Assert.False(Timings.MaximizedBounds(work, new(0, 0, 1024, 768)));
        Assert.False(Timings.MaximizedBounds(work, new(-25, 0, 1049, 728)));
    }

    [Theory]
    [InlineData(1, 191)]
    [InlineData(2, 192)]
    [InlineData(3, 191)]
    public void LayoutBoundaryChangesOnlyOneParagraphAndTheRevision(int phase, int count)
    {
        var model = Reading.MarkdownReader.Parse(Encoding.UTF8.GetString(Timings.Boundary(phase)));
        Assert.Equal(count, model.Blocks.Count);
        Assert.True(model.SourceText.Length < 64 * 1024);
        var text = model.Blocks.Select(Reading.ReadingPlain.BlockText).ToArray();
        Assert.Single(text, s => s.StartsWith("Coast-0096", StringComparison.Ordinal));
        Assert.StartsWith($"Revision-{phase} · Coast-0097", text[count - 94]);
    }

    [Theory]
    [InlineData("Glancy - 1 running window", 1074790400, true)]
    [InlineData("Glancy - 1 running window", 1074790400 | 0x80, true)]
    [InlineData("Glancy - 1 running window", 1074823168, false)]
    [InlineData("Glancy - 1 running window", 1074790400 | 0x10000, false)]
    [InlineData("Glancy - 1 running window", 1074790401, false)]
    [InlineData("Glancy - 1 running window", 1048576, false)]
    [InlineData("Glancy - 2 running windows", 1074790400, false)]
    [InlineData("Other Glancy - 1 running window", 1074790400, false)]
    [InlineData(null, 1074790400, false)]
    public void ClassicTaskNeedsTheObservedSingleVisibleReader(string? caption, int state, bool expected) =>
        Assert.Equal(expected, Timings.VisibleGlancyTask(caption, state));

    [Fact]
    public void LinkedPairRequiresItsOwnConsentAndOrdinaryReader()
    {
        string[] args = ["--isolated-desktop", "pair-md", "full", "app", "exe", "dll", "folder"];
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-history"]));
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-upgrade"]));
        Assert.True(Timings.ValidArguments([.. args, "--synthetic-pair"]));
        Assert.True(Timings.ValidReader("pair-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("pair-md", "Glancy.Diag.exe"));
        args[2] = "pilot";
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-pair"]));
    }

    [Fact]
    public void FirstRecentSwitchRequiresAnIsolatedPairAndOrdinaryReader()
    {
        string[] args = ["--isolated-desktop", "recent-pair", "full", "app", "exe", "dll", "folder"];
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-history"]));
        Assert.True(Timings.ValidArguments([.. args, "--synthetic-pair"]));
        Assert.True(Timings.ValidReader("recent-pair", "Glancy.exe"));
        Assert.False(Timings.ValidReader("recent-pair", "Glancy.Diag.exe"));
        args[2] = "pilot";
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-pair"]));
    }

    [Fact]
    public void ShellTrialRequiresExplicitSyntheticUpgrade()
    {
        string[] args = ["--isolated-desktop", "shell-md", "full", "app", "exe", "dll", "folder"];
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-history"]));
        Assert.True(Timings.ValidArguments([.. args, "--synthetic-upgrade"]));
        Assert.True(Timings.ValidReader("shell-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("shell-md", "Glancy.Diag.exe"));
        args[2] = "pilot";
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-upgrade"]));
    }

    [Theory]
    [InlineData("seed-md")]
    [InlineData("seed-pdf")]
    [InlineData("resume-md")]
    public void UpgradeRequiresSyntheticProfileAndOrdinaryReader(string mode)
    {
        string[] args = ["--isolated-desktop", mode, "full", "app", "exe", "dll", "folder", "--synthetic-history"];
        Assert.True(Timings.ValidArguments(args));
        Assert.False(Timings.ValidArguments([.. args[..7], "--coastal"]));
        Assert.True(Timings.ValidReader(mode, "Glancy.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.LongRead.exe"));
        args[2] = "pilot";
        Assert.False(Timings.ValidArguments(args));
        var scope = Path.Combine(Path.GetTempPath(), "bench");
        var output = Path.Combine(scope, "H2", "open");
        var previous = Path.Combine(scope, "H1", "cold", "trial.md");
        Assert.False(Timings.BenchCopy(previous, output));
        Assert.True(Timings.BenchCopy(previous, output, true));
        Assert.False(Timings.BenchCopy(previous.Replace("H1", "Home"), output, true));
        Assert.False(Timings.BenchCopy(Path.Combine(scope, "H1", "..", "open", "notes.md"), output, true));
    }

    [Fact]
    public void PrivacyTrialRequiresAnExplicitSyntheticProfileAndKnownRunLayout()
    {
        string[] args = ["--isolated-desktop", "privacy-md", "full", "app", "exe", "dll", "folder"];
        Assert.True(Timings.ValidArguments([.. args, "--synthetic-history"]));
        Assert.False(Timings.ValidReader("privacy-md", "Glancy.Diag.exe"));
        args[1] = "positions-md";
        Assert.True(Timings.ValidArguments([.. args, "--synthetic-history"]));
        Assert.False(Timings.ValidReader("positions-md", "Glancy.Startup.exe"));
        args[2] = "pilot";
        Assert.False(Timings.ValidArguments([.. args, "--synthetic-history"]));
        string family = Path.Combine(Path.GetTempPath(), "bench");
        string output = Path.Combine(family, "G12", "ui");
        string file = Path.Combine(family, "G9", "copy", "方案.md");
        Assert.True(Timings.BenchCopy(file, output));
        Assert.True(Timings.BenchCopy(Path.Combine(family, "G15", "picker", Timings.PickerFile), output));
        Assert.False(Timings.BenchCopy(Path.ChangeExtension(file, "MarkDown"), output));
        Assert.False(Timings.BenchCopy(Path.Combine(family, "private", "picker", Timings.PickerFile), output));
        Assert.False(Timings.BenchCopy(file.Replace("G9", "user"), output));
        Assert.False(Timings.BenchCopy(file.Replace("bench", "other"), output));
        Assert.False(Timings.BenchCopy(Path.Combine(family, "G8", "..", "G9", "trial", "doc.md"), output));
        Assert.False(Timings.BenchCopy(Path.ChangeExtension(file, "txt"), output));
        Assert.False(Timings.BenchCopy("doc.md", output));
    }

    [Fact]
    public void DenseSearchIncludesTwoDifferentlyDecoratedTermsAndManySingleCharacterHits()
    {
        var model = Reading.MarkdownReader.Parse(Encoding.UTF8.GetString(Timings.Marks()));
        Assert.Equal(2, Reading.TextSearch.Find(model, "作废报价").Count);
        Assert.Equal(2592, Reading.TextSearch.Find(model, "甲").Count);
        Assert.Equal("作废报价 作废报价", Reading.ReadingPlain.BlockText(model.Blocks[1]));
    }

    [Fact]
    public void ReplacementAndSectionLossAreDistinguishableInTheLiveFixture()
    {
        var versions = Enumerable.Range(1, 5).Select(Timings.Chapters).ToArray();
        var text = versions.Select(bytes => Encoding.UTF8.GetString(bytes)).ToArray();
        Assert.EndsWith(text[0].Replace("Revision-1", "Revision-2"), text[1]);
        Assert.Equal(versions[1].Length, versions[2].Length);
        Assert.Equal(text[1].Replace("Revision-2", "Revision-3"), text[2]);
        Assert.Contains("Tide-03-17", text[2]);
        Assert.DoesNotContain("Tide-03-", text[3]);
        Assert.Contains("第 3 节", text[3]);
        Assert.DoesNotContain("第 3 节", text[4]);
        Assert.Equal(new[] { 210, 280, 280, 280, 245 },
            text.Select(s => Reading.MarkdownReader.Parse(s).Blocks.Count));
    }

    [Theory]
    [InlineData("startup-md", true)]
    [InlineData("startup-pdf", false)]
    public void StartupTimelineRequiresSeparateBuildAndPilot(string mode, bool fixture)
    {
        string[] args = ["--isolated-desktop", mode, "pilot", "exe", "hash", "hash", "out"];
        Assert.Equal(!fixture, Timings.ValidArguments(args));
        Assert.Equal(fixture, Timings.ValidArguments([.. args, "sample"]));
        args[2] = "full";
        Assert.False(Timings.ValidArguments(args));
        Assert.False(Timings.ValidArguments([.. args, "sample"]));
        Assert.True(Timings.ValidReader(mode, "Glancy.Startup.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.LongRead.exe"));
        Assert.False(Timings.ValidReader(mode, "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("cold-md", "Glancy.Startup.exe"));
    }

    [Fact]
    public void FullWheelTraceCanUseTheExactGeneratedReleaseFixture()
    {
        string[] args = ["--isolated-desktop", "wheel-md", "full", "app", "exe", "dll", "folder", "--coastal"];
        Assert.True(Timings.ValidArguments(args));
        Assert.False(Timings.ValidReader(args[1], "Glancy.exe"));
        Assert.True(Timings.ValidReader(args[1], "Glancy.Diag.exe"));
        Assert.Equal("3C9ABFFDCA60B0D1B9DD0E59A1C2B4CCB91127AF155DBC8CCC6DD934AEA813C9",
            Convert.ToHexString(SHA256.HashData(Timings.Markdown())));
    }

    [Fact]
    public void GeneratedTimelineChoiceIsExplicitAndIsolated()
    {
        string[] args = ["--isolated-desktop", "startup-md", "pilot", "exe", "hash", "hash", "out", "--coastal"];
        Assert.True(Timings.ValidArguments(args));
        args[2] = "full";
        Assert.False(Timings.ValidArguments(args));
        args[2] = "pilot";
        foreach (var mode in new[] { "startup-pdf", "cold-md", "warm-md", "wheel-md", "fresh-md" })
        {
            args[1] = mode;
            Assert.False(Timings.ValidArguments(args));
        }
    }

    [Fact]
    public void OnlyLongReadingChecksAcceptAnIndependentReader()
    {
        Assert.True(Timings.ValidReader("deep-md", "Glancy.LongRead.exe"));
        Assert.True(Timings.ValidReader("deep-md", "Glancy.exe"));
        Assert.True(Timings.ValidReader("select-md", "Glancy.LongRead.exe"));
        Assert.True(Timings.ValidReader("wheel-md", "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("wheel-md", "Glancy.LongRead.exe"));
        Assert.False(Timings.ValidReader("wheel-md", "Glancy.exe"));
        Assert.True(Timings.ValidReader("trace-md", "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("trace-md", "Glancy.LongRead.exe"));
        Assert.False(Timings.ValidReader("trace-md", "Glancy.exe"));
        Assert.False(Timings.ValidReader("select-md", "Glancy.Diag.exe"));
        Assert.False(Timings.ValidReader("cycle-md", "Glancy.LongRead.exe"));
        Assert.False(Timings.ValidReader("warm-md", "Glancy.LongRead.exe"));
        Assert.False(Timings.ValidReader("views-md", "Glancy.LongRead.exe"));
        Assert.False(Timings.ValidReader("deep-md", "Glancy.Diag.exe"));
    }

    [Fact]
    public void BothDeepEditsAddSixteenDistinctParagraphsBeforeTheUntouchedBytes()
    {
        byte[] original = "原字 cafe\u0301 🌿\r\n\r\n相邻段落"u8.ToArray();
        var first = Timings.Prepend(original, 1);
        var second = Timings.Prepend(first, 2);
        Assert.True(first.AsSpan().EndsWith(original));
        Assert.True(second.AsSpan().EndsWith(first));
        var rows = Encoding.UTF8.GetString(second).Split("\r\n\r\n");
        Assert.Equal(34, rows.Length);
        Assert.Equal(34, rows.Distinct().Count());
        for (int i = 0; i < 32; i++)
            Assert.StartsWith($"R31-INSERT-{2 - i / 16}-{i % 16 + 1:D2} ", rows[i]);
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
    public void SaveBurstKeepsTheOriginalParagraphAndChangesItsVisibleNeighbor()
    {
        var utf8 = new UTF8Encoding(false, true);
        var origin = utf8.GetString(Timings.Markdown());
        var anchor = Assert.Single(origin.Split("\r\n\r\n"), s => s.Contains("Field note 0300"));
        for (int i = 1; i <= 6; i++)
        {
            var bytes = Timings.Markdown(i);
            Assert.Equal(102400, bytes.Length);
            var text = utf8.GetString(bytes);
            Assert.Equal(16 * i / 6, text.Split("前插段落 ").Length - 1);
            Assert.Contains(anchor + "\r\n\r\n## 观测区段 0301\r\n\r\n" +
                FormattableString.Invariant($"Revision-{i:D2} · 第 0301 站"), text);
            Assert.Equal(2, text.Split("Field note 0300").Length);
            Assert.EndsWith("Coast-100-END\r\n", text);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => Timings.Markdown(7));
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
