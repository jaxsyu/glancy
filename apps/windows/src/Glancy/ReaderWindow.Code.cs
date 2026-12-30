using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private static readonly DependencyProperty SyntaxPalette = DependencyProperty.Register(
        "SyntaxPalette", typeof(SyntaxPaint), typeof(ReaderWindow),
        new PropertyMetadata(null, (window, _) => ((ReaderWindow)window).QueueFences()));

    private Dictionary<int, SyntaxRun[]>? _tokens;
    private Queue<int>? _tokenOrder;
    private CancellationTokenSource? _tokenizing;
    private DispatcherOperation? _fenceCheck;

    private void HookFences()
    {
        SetResourceReference(SyntaxPalette, SyntaxPaint.Key);
        SetResourceReference(ChartPalette, DiagramPalette.Key);
        ReaderView.IsVisibleChanged += (_, _) => { if (ReaderView.IsVisible) QueueFences(); };
        Closed += (_, _) =>
        {
            EndFences();
            BeginDiagrams();
        };
    }

    private void EndFences()
    {
        _fenceCheck?.Abort();
        _fenceCheck = null;
        _tokenizing?.Cancel();
        _tokenizing = null;
        _tokens = null;
        _tokenOrder = null;
    }

    private void QueueFences()
    {
        if (_fenceCheck != null || _bound == null ||
            (!_bound.HasFences && _math == null && _shownDiagrams == null && _diagramWindows is not { Count: > 0 }) || !Alive) return;
        _fenceCheck = Dispatcher.InvokeAsync(VisitFences, DispatcherPriority.Background);
    }

    private void VisitFences()
    {
        _fenceCheck = null;
        if (!Alive || _bound is not { } view || _reading == null ||
            !ReaderView.IsVisible || !ReaderView.IsArrangeValid || ReaderView.ActualHeight <= 0 ||
            view.BlockRoots.Count == 0 || GetValue(SyntaxPalette) is not SyntaxPaint palette) return;

        double height = ReaderView.ActualHeight;
        int first = view.First + SelectionHit.BlockAt(view, -height * .65);
        int top = view.First + SelectionHit.BlockAt(view, 0);
        int last = view.First + SelectionHit.BlockAt(view, height * 1.65);
        VisitDiagrams(first, top, last);
        VisitFormulas(first, top, last);
        // Work down from the visible top, then prepare the previous screen.
        // At most one new job per reader, even during a long thumb drag.
        int remaining = 64;
        for (int i = top; remaining > 0 && i <= last; ++i) Visit(i);
        for (int i = top - 1; remaining > 0 && i >= first; --i) Visit(i);

        void Visit(int index)
        {
            if (_reading.Blocks[index] is not
                { Kind: ReadingBlockKind.FencedCode, Language: { Length: > 0 } label, Literal: { } text }) return;
            var paragraph = FenceSource(view, index);
            if (paragraph?.Tag is not ReadingMark) return;
            remaining--;
            if (_tokens?.TryGetValue(index, out var runs) == true) palette.Apply(paragraph, runs);
            else if (_tokenizing == null && CodeSyntax.Language(label, text) is { } lang)
                Tokenize(index, lang, text);
        }
    }

    private static Paragraph? FenceSource(BoundReadingView view, int index) => view.RootAt(index) switch
    {
        Paragraph direct => direct,
        BlockUIContainer { Child: ScrollViewer { Content: FlowDocumentScrollViewer inner } } =>
            inner.Document?.Blocks.FirstBlock as Paragraph,
        _ => null
    };

    private async void Tokenize(int index, string language, string source)
    {
        using var request = new CancellationTokenSource();
        _tokenizing = request;
        SyntaxRun[] tokens;
        try
        {
            var reply = await Host.Renderer.Submit(language, source, request.Token);
            tokens = CodeSyntax.Parse(reply, source);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (Exception) { tokens = []; } // Keep source readable if the helper is unavailable.
        if (!Alive || _tokenizing != request) return;
        _tokenizing = null;
        _tokens ??= [];
        _tokenOrder ??= new Queue<int>();
        if (_tokens.Count == 64)
        {
            var retired = _tokenOrder.Dequeue();
            _tokens.Remove(retired);
            // Evict WPF effects too. Do not keep a palette or an old
            // symbol offset on screen while the block is being retokenized.
            if (_bound is { } view && view.Contains(retired) && FenceSource(view, retired) is { } old)
                SyntaxPaint.Clear(old);
        }
        _tokens[index] = tokens;
        _tokenOrder.Enqueue(index);
        QueueFences();
    }
}
