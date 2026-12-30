using System.IO;
using System.Text;
using Glancy.View;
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
    public async Task DrawsTheFullReferenceSetWithNativeVectors()
    {
        string[] labels = ["标记 Dirty", "File System", "第一行 🌙", "最多三次", "首次读取成功", "支持 A & B",
            "jump()", "List<String>", "CARD", "reader_id", "定稿", "cherry-pick:测试", "40%", "2100.5",
            "随身", "开源社区", "03-07", "01-05", "交流读后感", "夜游鸭川", "5.5", "-4", "净增量",
            "打开协调", "原路径变化", "语法树"];
        using var worker = new RenderWorker();
        var kinds = new HashSet<string>();
        int i = 0;
        foreach (var file in new[] { "Mermaid 综合测试.md", "Glancy_架构设计.md" })
        {
            var model = MarkdownReader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)));
            var blocks = model.Blocks.Where(DiagramSvg.IsDiagram).ToArray();
            Assert.Equal(i == 0 ? 23 : 3, blocks.Length);
            foreach (var block in blocks)
            {
                var bytes = await worker.Submit(null, block.Literal!, CancellationToken.None);
                var reply = DiagramReply.Read(bytes);
                Assert.True(reply.Drawing != null, $"{file} #{i + 1} {reply.Error}");
                var svg = reply.Drawing;
                kinds.Add(svg.Kind);
                Assert.Contains(labels[i], svg.Root.Value);
                foreach (var theme in new[] { new DiagramPalette(false, false), new DiagramPalette(true, true) })
                {
                    var drawing = DiagramDrawing.Create(svg, theme);
                    Assert.True(drawing.Vector.IsFrozen);
                    Assert.True(drawing.Vector.Bounds.Width > 10 && drawing.Vector.Bounds.Height > 10);
                    Assert.True(drawing.Size.Width > 0 && drawing.Size.Height > 0);
                    Assert.InRange(drawing.Vector.Bounds.Left, -60, drawing.Size.Width);
                    Assert.InRange(drawing.Vector.Bounds.Right, 0, drawing.Size.Width + 60);
                }
                i++;
            }
        }
        Assert.Equal(labels.Length, i);
        Assert.Equal(11, kinds.Count);
    }

    [Fact]
    public void AppliesSvgRotationsBeforeOuterTranslation()
    {
        var transform = DiagramDrawing.Transform("translate(120,40) rotate(90)");
        var transformed = transform.Transform(new System.Windows.Point(4, 3));
        Assert.Equal(117, transformed.X, 6);
        Assert.Equal(44, transformed.Y, 6);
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
