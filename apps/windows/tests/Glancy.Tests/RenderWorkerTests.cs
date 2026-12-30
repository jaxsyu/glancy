using System.Text;
using Glancy.Reading;
using Glancy.Rendering;
using Xunit;

namespace Glancy.Tests;

public sealed class RenderWorkerTests
{
    [Fact]
    public async Task ActualRendererCoversThirtyGroupsAndAliases()
    {
        using var worker = new RenderWorker();
        Assert.Equal(30, SyntaxSamples.Groups.Length);
        foreach (var (names, source) in SyntaxSamples.Groups)
        {
            SyntaxRun[]? expected = null;
            foreach (string alias in names.Split(' '))
            {
                var language = CodeSyntax.Language(alias.ToUpperInvariant(), source);
                Assert.NotNull(language);
                var reply = await worker.Submit(language, source, CancellationToken.None);
                var runs = CodeSyntax.Parse(reply, source);
                Assert.True(runs.Length != 0, alias);
                if (expected != null) Assert.Equal(expected, runs);
                expected = runs;
                bool Has(string value, SyntaxInk ink) => runs.Any(run => run.Ink == ink &&
                    source.Substring(run.Offset, run.Length).Contains(value, StringComparison.Ordinal));
                switch (language)
                {
                    case "typescript":
                        Assert.True(Has("interface", SyntaxInk.Keyword));
                        Assert.True(Has("Book", SyntaxInk.Function));
                        Assert.True(Has("📖 e\u0301", SyntaxInk.String));
                        Assert.True(Has("1", SyntaxInk.Number));
                        break;
                    case "python":
                        Assert.True(Has("# 生成一条书签", SyntaxInk.Comment));
                        Assert.True(Has("bookmark", SyntaxInk.Function));
                        break;
                    case "bash":
                        Assert.True(Has(@"%s\n", SyntaxInk.String));
                        break;
                    case "jsx": case "tsx":
                        Assert.False(Has("return", SyntaxInk.Keyword));
                        Assert.True(Has("getTitle", SyntaxInk.Function));
                        break;
                    case "php":
                        Assert.True(Has("<p>", SyntaxInk.Keyword));
                        Assert.True(Has("echo", SyntaxInk.Keyword));
                        break;
                }
            }
        }
        const string script = "<script>const x = 42;</script>";
        var html = await worker.Submit("markup", script, CancellationToken.None);
        var xml = await worker.Submit("xml", script, CancellationToken.None);
        Assert.Contains(CodeSyntax.Parse(html, script), r => r.Ink == SyntaxInk.Number);
        Assert.DoesNotContain(CodeSyntax.Parse(xml, script), r => r.Ink == SyntaxInk.Number);
    }

    [Fact]
    public async Task RejectsUnsafeDiagramAndStillRendersTheNextOne()
    {
        using var worker = new RenderWorker();
        async Task<string> Draw(string input) =>
            Encoding.UTF8.GetString(await worker.Submit(null, input, CancellationToken.None));
        Assert.Equal("unsafe", await Draw("graph TD\nA-->B\nclick B \"https://example.invalid/\""));
        Assert.Equal("unsafe", await Draw("%%{init:{}}%%\nflowchart LR\nC --> D"));
        Assert.Equal("unsupported", await Draw("unrecognized\nA --> B"));
        Assert.Equal("syntax", await Draw("flowchart LR\nA["));
        var svg = await Draw("flowchart LR\nA[阅读] --> B[查找]");
        Assert.StartsWith("<svg", svg);
        Assert.Contains("阅读", svg);
        Assert.Contains("查找", svg);
        Assert.DoesNotContain("example.invalid", svg);
    }

    [Fact]
    public async Task EnforcesLimitsAndClosesOutstandingWork()
    {
        using var worker = new RenderWorker();
        Assert.Empty(await worker.Submit("javascript", new string('甲', 6000), CancellationToken.None));
        Assert.Empty(await worker.Submit(new string('b', 25), "x", CancellationToken.None));
        using var stop = new CancellationTokenSource();
        var cancelled = worker.Submit(null, "graph LR\nA-->B", stop.Token);
        stop.Cancel();
        try { await cancelled; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        var source = "return 42;";
        var runs = CodeSyntax.Parse(await worker.Submit("javascript", source, CancellationToken.None), source);
        Assert.Contains(runs, r => r.Offset == 7 && r.Ink == SyntaxInk.Number);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.Submit(null, "x", stop.Token));
        var closing = worker.Submit(null, "graph LR\nA-->B", CancellationToken.None);
        worker.Dispose();
        await worker.Completion.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.True(closing.IsCompletedSuccessfully || closing.IsCanceled);
        Assert.Empty(await worker.Submit("javascript", source, CancellationToken.None));
    }
}
