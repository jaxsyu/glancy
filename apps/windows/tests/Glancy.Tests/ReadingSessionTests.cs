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
