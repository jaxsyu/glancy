using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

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

    private Canvas? _headerLayer;
    private readonly Dictionary<int, CodeHeader> _codeHeaders = [];
    private DispatcherOperation? _headerCheck;

    private void QueueCodeHeaders()
    {
        if (_headerCheck != null || !Alive || (_bound?.HasCode != true && _codeHeaders.Count == 0)) return;
        _headerCheck = Dispatcher.InvokeAsync(PlaceCodeHeaders, DispatcherPriority.Loaded);
    }

    private void PlaceCodeHeaders()
    {
        _headerCheck = null;
        var view = _bound;
        var model = _reading;
        if (!Alive || view == null || model == null || !ReaderView.IsVisible || view.BlockRoots.Count == 0)
        {
            ClearCodeHeaders();
            return;
        }
        if (!ReaderView.IsArrangeValid || ReaderView.Document != view.Document) return;
        double height = ReaderView.ActualHeight;
        int first = view.First + Math.Max(0, SelectionHit.BlockAt(view, 0) - 1);
        int limit = Math.Min(view.Limit, view.First + SelectionHit.BlockAt(view, height) + 2);
        var origin = ReaderView.TranslatePoint(default, ReaderHost);
        foreach (var (i, header) in _codeHeaders)
        {
            if (i >= first && i < limit && ReferenceEquals(model.Blocks[i], header.Block) && Visible(i, out _))
                continue;
            if (header.IsKeyboardFocusWithin) FocusBody();
            _headerLayer!.Children.Remove(header);
            _codeHeaders.Remove(i);
        }
        for (int i = first; i < limit; ++i)
        {
            if (!Visible(i, out var box)) continue;
            if (_headerLayer == null)
            {
                _headerLayer = new Canvas { ClipToBounds = true };
                ReaderHost.Children.Add(_headerLayer);
            }
            if (!_codeHeaders.TryGetValue(i, out var header))
            {
                _codeHeaders[i] = header = new CodeHeader(model.Blocks[i], i, CopyCode);
                header.PreviewKeyDown += HeaderKey;
                _headerLayer.Children.Add(header);
            }
            box.Offset(origin.X, origin.Y);
            header.Place(box);
        }

        bool Visible(int index, out Rect box)
        {
            box = HtmlPanels.CodeBox(view, index, ReaderView);
            return !box.IsEmpty && box.Width >= 53 && box.Top + 32 > 0 && box.Top + 4 < height;
        }
    }

    private void HeaderKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.PageDown or Key.PageUp or Key.Home or Key.End) ||
            Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
        FocusBody();
        OnUserKeyInput(sender, e);
        if (!e.Handled && e.Key is Key.Home or Key.End && Viewport() is { } view)
        {
#if GLANCY_LONG_READING
            if (Segmented) NavigateEdge(e.Key == Key.End);
            else
#endif
                view.MoveTo(e.Key == Key.Home ? 0 : view.Maximum);
            e.Handled = true;
        }
    }

    private void CopyCode(CodeHeader header)
    {
        int index = header.Index;
        if (!Alive || _bound == null || _reading == null || !_bound.Contains(index) ||
            !ReferenceEquals(_reading.Blocks[index], header.Block) ||
            _codeHeaders.GetValueOrDefault(index) != header || _bound.RootAt(index).Tag is Disclosure) return;
        if (Copy(header.Block.Literal ?? "")) header.Copied();
        else ShowFeedback("复制失败，请重试。", "Could not copy. Try again.");
    }

    private void ClearCodeHeaders()
    {
        _headerCheck?.Abort();
        _headerCheck = null;
        _headerLayer?.Children.Clear();
        _codeHeaders.Clear();
    }

    private void HookFences()
    {
        SetResourceReference(SyntaxPalette, SyntaxPaint.Key);
        SetResourceReference(ChartPalette, DiagramPalette.Key);
        // Moving a capped column may leave the ScrollViewer extent and
        // viewport unchanged. Re-anchor headers after the outer resize.
        ReaderView.SizeChanged += (_, _) => QueueCodeHeaders();
        ReaderView.IsVisibleChanged += (_, _) =>
        {
            if (ReaderView.IsVisible) QueueFences();
            QueueCodeHeaders();
        };
        Closed += (_, _) =>
        {
            EndFences();
            BeginDiagrams();
        };
    }

    private void EndFences()
    {
        ClearCodeHeaders();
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
