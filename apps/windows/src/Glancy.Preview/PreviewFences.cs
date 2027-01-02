using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.Rendering;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy.Preview;

// Source is readable immediately. A single bounded queue feeds the same
// verified offline worker as the reader, inside the preview's outer job.
internal sealed class PreviewFences(FrameworkElement owner, CancellationToken lifetime)
{
    private sealed class Fence(SourcePanel panel, string? language, TextBlock? notice)
    {
        internal readonly SourcePanel Panel = panel;
        internal readonly string? Language = language;
        internal readonly TextBlock? Notice = notice;
        internal SyntaxRun[]? Runs;
        internal DiagramSvg? Vector;
        internal bool Done;
    }

    private readonly List<Fence> _items = [];
    private RenderWorker? _worker;
    private int _cost;
    private bool _running;

    internal SourcePanel? Panel(ReadingBlock block, int index)
    {
        if (block is not { Kind: ReadingBlockKind.FencedCode, Literal: { } text, Language: { } label })
            return null;
        bool diagram = DiagramSvg.IsDiagram(block);
        var language = diagram ? null : CodeSyntax.Language(label, text);
        if (!diagram && language == null) return null;
        var panel = new SourcePanel(block, index);
        TextBlock? notice = null;
        if (diagram)
        {
            notice = Label(T("正在绘制图表…", "Rendering diagram…"), 12, "MutedBrush");
            notice.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(notice, Dock.Top);
            panel.Children.Add(notice);
        }
        panel.UseSource(true);
        if (_items.Count >= 64 || !RenderWorker.Valid(language, text))
        {
            if (notice != null) notice.Text = Reason(DiagramFailure.Limit);
            return panel;
        }
        var item = new Fence(panel, language, notice);
        _items.Add(item);
        panel.Unloaded += (_, _) =>
        {
            if (panel.Parent is BlockUIContainer { Parent: not null }) return;
            if (_items.Remove(item)) _cost -= item.Vector?.Cost ?? 0;
        };
        panel.Loaded += (_, _) => Update();
        panel.IsVisibleChanged += (_, _) => Update();
        return panel;
    }

    private static string Reason(DiagramFailure failure) => failure switch
    {
        DiagramFailure.Limit => T("图表超出预览限制，显示源码。", "Preview limit reached. Showing source."),
        DiagramFailure.Syntax => T("图表语法有误，显示源码。", "Diagram syntax error. Showing source."),
        DiagramFailure.Unsupported => T("暂不支持此图表，显示源码。", "Unsupported diagram. Showing source."),
        DiagramFailure.Unsafe => T("图表未通过安全检查，显示源码。", "Diagram blocked. Showing source."),
        _ => T("未能绘制图表，显示源码。", "Diagram unavailable. Showing source.")
    };

    internal void Repaint()
    {
        foreach (var item in _items)
        {
            if (item.Runs != null) Paint(item);
            if (item.Vector != null) item.Done = false;
        }
        Update();
    }

    private void Paint(Fence item)
    {
        if (item.Panel.Source?.Content is FlowDocumentScrollViewer viewer &&
            viewer.Document?.Blocks.FirstBlock is Paragraph paragraph &&
            owner.TryFindResource(SyntaxPaint.Key) is SyntaxPaint paint)
            paint.Apply(paragraph, item.Runs!);
    }

    internal async void Update()
    {
        if (_running || lifetime.IsCancellationRequested) return;
        _running = true;
        try
        {
            while (!lifetime.IsCancellationRequested &&
                _items.FirstOrDefault(i => !i.Done && i.Panel.IsLoaded && i.Panel.IsVisible) is { } item)
            {
                item.Done = true;
                var panel = item.Panel;
                var text = panel.Block.Literal!;
                try
                {
                    if (_worker == null)
                    {
                        _worker = new RenderWorker();
                        lifetime.Register(_worker.Dispose);
                    }
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    var token = timeout.Token;
                    if (item.Language != null)
                    {
                        var bytes = await _worker.Submit(item.Language, text, token);
                        token.ThrowIfCancellationRequested();
                        item.Runs = CodeSyntax.Parse(bytes, text);
                        Paint(item);
                        continue;
                    }
                    if (item.Vector == null)
                    {
                        var bytes = await _worker.Submit(null, text, token);
                        var reply = await Task.Run(() => DiagramReply.Read(bytes), token);
                        token.ThrowIfCancellationRequested();
                        if (!_items.Contains(item)) continue;
                        if (reply.Drawing == null || reply.Drawing.Cost > 4 * 1024 * 1024 - _cost)
                        {
                            item.Notice!.Text = Reason(reply.Drawing == null ? reply.Error : DiagramFailure.Limit);
                            continue;
                        }
                        item.Vector = reply.Drawing;
                        _cost += item.Vector.Cost;
                    }
                    var palette = (DiagramPalette)owner.FindResource(DiagramPalette.Key);
                    var ink = await Task.Run(() => DiagramDrawing.Create(item.Vector, palette, token), token);
                    token.ThrowIfCancellationRequested();
                    var image = new Image { Source = new DrawingImage(ink.Vector), Stretch = Stretch.Uniform,
                        MaxHeight = 560, MaxWidth = Math.Max(1, ink.Size.Width), Margin = new Thickness(0, 8, 0, 8) };
                    AutomationProperties.SetName(image, T("Mermaid 图表", "Mermaid diagram"));
                    panel.UseSource(false);
                    panel.Children.Clear();
                    panel.Children.Add(image);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (item.Notice != null)
                        item.Notice.Text = Reason(ex is TimeoutException or OperationCanceledException ?
                            DiagramFailure.Limit : DiagramFailure.Failed);
                }
            }
        }
        finally { _running = false; }
    }
}
