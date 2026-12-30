using System.IO;
using System.Text;
using Glancy.Files;
using Glancy.Reading;
using Xunit;

namespace Glancy.Tests;

public sealed class ReadingSessionTests
{
    [Fact]
    public void NestedQuoteParseFailureThenSuccessfulReload()
    {
        var nested = new string('>', 200) + " 过深引用\n";
        var failPath = WriteTemp(nested);
        var okPath = WriteTemp("# 港口灯塔夜记\n\n可读正文。\n");
        try
        {
            var failed = ReadingSession.LoadMarkdown(failPath, loadId: 3, CancellationToken.None);
            Assert.False(failed.Succeeded);
            Assert.Equal(3, failed.LoadId);
            Assert.Equal("无法解析这份 Markdown。", failed.Feedback);
            Assert.DoesNotContain(failPath, failed.Feedback);
            Assert.DoesNotContain("过深引用", failed.Feedback);

            var ok = ReadingSession.LoadMarkdown(okPath, loadId: 4, CancellationToken.None);
            Assert.True(ok.Succeeded);
            Assert.Equal(4, ok.LoadId);
            Assert.NotNull(ok.Document);
            var heading = ok.Document.Document.Blocks.First(block => block.Kind == ReadingBlockKind.Heading);
            Assert.Contains("港口灯塔夜记", string.Concat(heading.Inlines.Select(span => span.Text)));
        }
        finally
        {
            File.Delete(failPath);
            File.Delete(okPath);
        }
    }

    [Fact]
    public void NetworkSharePathsFailWithoutOpening()
    {
        foreach (var path in new[]
        {
            @"\\fileserver\library\方案.md",
            "//fileserver/library/方案.md",
            @"\\?\UNC\fileserver\library\方案.md",
            @"//?/UNC/fileserver/library/夜读.markdown",
        })
        {
            var result = ReadingSession.LoadMarkdown(path, loadId: 8, CancellationToken.None);
            Assert.False(result.Succeeded);
            Assert.Equal(8, result.LoadId);
            Assert.Equal("不能打开网络共享上的文件。", result.Feedback);
            Assert.DoesNotContain(path, result.Feedback);
        }
    }

    [Fact]
    public void ColdLaunchOnlyPreparesOneValidatedLocalMarkdownRequest()
    {
        var single = new LaunchBatch([@"C:\CON\example.md"], 0);
        Assert.Null(ReadingSession.PrepareFirst(single));
        Assert.Null(ReadingSession.PrepareFirst(new([], 0)));
        Assert.Null(ReadingSession.PrepareFirst(new([@"\\share\reader\example.md"], 0)));
        Assert.Null(ReadingSession.PrepareFirst(new(["example.md"], 0)));
        Assert.Null(ReadingSession.PrepareFirst(new([@"C:\one.pdf"], 0)));
        Assert.Null(ReadingSession.PrepareFirst(new([@"C:\one.md", @"C:\two.md"], 0)));
        Assert.Null(ReadingSession.PrepareFirst(new([@"C:\one.md"], 1)));
    }

    [Fact]
    public async Task AnInitialMarkdownRequestIsClaimedOnlyOnce()
    {
        var path = WriteTemp("# 北窗\n\nInitial");
        try
        {
            using var session = new ReadingSession(path, null);
            var token = session.Token;
            int id = session.BeginLoad(path, null, out var first);
            Assert.NotNull(first);
            var result = await first;
            Assert.True(result.Succeeded);
            Assert.Equal(id, result.LoadId);
            Assert.Equal("# 北窗\n\nInitial", result.Document!.Document.SourceText);
            Assert.True(session.IsCurrent(id));
            Assert.False(token.IsCancellationRequested);
            Assert.NotEqual(id, session.BeginLoad(path, null, out var repeated));
            Assert.Null(repeated);
            Assert.True(token.IsCancellationRequested);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InitialLoadsNeverCrossAPathOrIdentityChange(bool changePath)
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        using var session = new ReadingSession(missing, null);
        var token = session.Token;
        var version = session.CurrentLoadId;
        var next = session.BeginLoad(changePath ? missing + ".md" : missing,
            changePath ? null : default(FileRevision), out var old);
        Assert.Null(old);
        Assert.True(token.IsCancellationRequested);
        Assert.False(session.IsCurrent(version));
        Assert.True(session.IsCurrent(next));
    }

    [Fact]
    public void EarlyReadingCanBeClosedBeforeTheFirstWindowIsVisible()
    {
        using var pdf = new ReadingSession("plain.pdf", null);
        Assert.Equal(0, pdf.CurrentLoadId);
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        using var session = new ReadingSession(missing, null);
        var token = session.Token;
        session.Dispose();
        Assert.True(token.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => session.BeginLoad(missing, null, out _));
    }

    [Fact]
    public void BeginLoadCancelsPreviousRequestId()
    {
        using var session = new ReadingSession();
        var first = session.BeginLoad();
        var token = session.Token;
        var second = session.BeginLoad();
        Assert.NotEqual(first, second);
        Assert.False(session.IsCurrent(first));
        Assert.True(session.IsCurrent(second));
        Assert.True(token.IsCancellationRequested);
        Assert.False(session.Token.IsCancellationRequested);
    }

    [Fact]
    public void CancelledTokenDoesNotReportFailure()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            ReadingSession.LoadMarkdown(@"C:\阅读 计划\方案.md", loadId: 9, cts.Token));
    }

    private static string WriteTemp(string text)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }
}
