using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;
using Glancy.Rendering;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private sealed record CachedChart(DiagramSvg Source, DiagramDrawing Drawing);

    private Dictionary<int, DiagramState>? _diagrams;
    private Dictionary<DiagramWindow, int>? _diagramWindows;
    private List<DiagramPanel>? _shownDiagrams;
    private Dictionary<string, CachedChart>? _diagramCache;
    private CancellationTokenSource? _drawing;
    private int _drawingCost;
    private int _diagramHit = -1;

    private static readonly DependencyProperty ChartPalette = DependencyProperty.Register(
        "ChartPalette", typeof(DiagramPalette), typeof(ReaderWindow),
        new PropertyMetadata(null, (window, _) => ((ReaderWindow)window).QueueFences()));

    private void BeginDiagrams(ReadingDocument? next = null, ReadingRevision? revision = null)
    {
        BeginFormulas(revision);
        _drawing?.Cancel();
        _drawing = null;
        _diagramCache = null;
        _drawingCost = 0;
        _diagramHit = -1;
        _shownDiagrams = null;
        var previous = _diagrams;
        _diagrams = null;
        if (revision != null && next != null && previous != null)
        {
            foreach (var (index, state) in previous)
            {
                var target = revision.Diagram(index);
                if (target < 0) continue;
                state.Error = DiagramFailure.None;
                if (state.Temporary) _diagramHit = target;
                (_diagrams ??= [])[target] = state;
            }
        }
        if (_diagramWindows == null) return;
        foreach (var (window, index) in _diagramWindows.ToArray())
        {
            if (next == null)
            {
                if (window.IsLoaded) window.Close();
                continue;
            }
            if (index < 0) continue;
            var target = revision?.Diagram(index) ?? -1;
            _diagramWindows[window] = target;
            var text = target >= 0 ? next.Blocks[target].Literal : null;
            window.Display(text, target >= 0 ? DiagramTitle(next, target) : "",
                text != null && _reading?.Blocks[index].Literal == text ? window.Drawing : null);
        }
    }

    private SourcePanel? CreatePanel(ReadingBlock block, int index)
    {
        if (FormulaMarkup.Source(block) is { } tex) return CreateFormula(block, index, tex);
        if (!DiagramSvg.IsDiagram(block)) return null;
        var panel = new DiagramPanel(block, index, DiagramAt(index))
        {
            Toggle = SwitchDiagram,
            Open = OpenDiagram,
            Copy = item =>
            {
                if (CurrentPanel(item.Index) == item && !Copy(item.Block.Literal ?? ""))
                    ShowFeedback("复制失败，请重试。", "Could not copy. Try again.");
            }
        };
        panel.Loaded += (_, _) => QueueFences();
        panel.IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is false) QueueFences(); };
        panel.IsMouseCaptureWithinChanged += (_, e) => { if (e.NewValue is false) QueueFences(); };
        return panel;
    }

    private DiagramState DiagramAt(int index)
    {
        _diagrams ??= [];
        if (!_diagrams.TryGetValue(index, out var state))
            _diagrams[index] = state = new();
        return state;
    }

    private DiagramPanel? CurrentPanel(int index) =>
        _bound != null && _bound.Contains(index) && _bound.RootAt(index) is BlockUIContainer
            { Child: DiagramPanel panel } ? panel : null;

    private string DiagramTitle(ReadingDocument model, int index)
    {
        for (int i = index - 1; i >= 0; --i)
            if (model.Blocks[i] is { Kind: ReadingBlockKind.Heading } heading)
                return ReadingPlain.BlockText(heading);
        return _fileName;
    }

    private void OpenDiagram(DiagramPanel panel)
    {
        if (_reading == null || panel.Drawing == null || CurrentPanel(panel.Index) != panel) return;
        _diagramWindows ??= [];
        foreach (var (existing, index) in _diagramWindows)
        {
            if (index != panel.Index) continue;
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = new DiagramWindow(this, _appearance);
        _diagramWindows[window] = panel.Index;
        window.Closed += (_, _) => _diagramWindows.Remove(window);
        window.Display(panel.Block.Literal, DiagramTitle(_reading, panel.Index), panel.Drawing);
        window.Show();
    }

    private void DiagramLanguage()
    {
        if (_diagramWindows != null)
            foreach (var window in _diagramWindows.Keys) window.RefreshLanguage();
        if (_diagrams == null) return;
        foreach (var index in _diagrams.Keys)
            if (CurrentPanel(index) is { Tools: not null } panel) panel.Present(panel.Drawing);
    }

    private void SwitchDiagram(DiagramPanel panel)
    {
        if (CurrentPanel(panel.Index) != panel) return;
        UserIntervened();
        var state = panel.State;
        state.Source = !state.ShowCode;
        state.Temporary = false;
        if (_diagramHit == panel.Index) _diagramHit = -1;
        state.Error = DiagramFailure.None;
        PresentDiagram(panel, Cached(panel.Block.Literal!), keep: true);
        QueueFences();
    }

    private void RevealSource(int index)
    {
        RevealFormula(index);
        if (_reading == null) return;
        if (_diagramHit >= 0 && _diagramHit != index)
        {
            int old = _diagramHit;
            _diagramHit = -1;
            if (_diagrams?.TryGetValue(old, out var former) == true)
            {
                former.Temporary = false;
                if (CurrentPanel(old) is { } previous)
                    PresentDiagram(previous, Cached(previous.Block.Literal!), keep: index < 0);
            }
        }
        if (index < 0 || !DiagramSvg.IsDiagram(_reading.Blocks[index])) return;
        var state = DiagramAt(index);
        if (state.Source || state.Error != DiagramFailure.None) return;
        state.Temporary = true;
        _diagramHit = index;
        if (CurrentPanel(index) is { } panel) PresentDiagram(panel, null, keep: false);
    }

    private DiagramDrawing? Cached(string source)
    {
        if (_diagramCache?.TryGetValue(source, out var hit) == true &&
            hit.Drawing.Palette == (DiagramPalette)GetValue(ChartPalette)) return hit.Drawing;
        return null;
    }

    private void PresentDiagram(DiagramPanel panel, DiagramDrawing? drawing, bool keep)
    {
        if (_bound == null || !panel.NeedsDisplay(drawing)) return;
        var anchor = BeforePanelChange(panel, keep);
        if (!panel.State.ShowCode) PreserveSourceSelection(panel);
        panel.Present(drawing);
        AfterPanelChange(anchor);
    }

    private void PreserveSourceSelection(SourcePanel panel)
    {
        if (panel.Source?.Content is not FlowDocumentScrollViewer active || _selectionOwner != active) return;
        if (_joined == null && SelectionRange() is { IsEmpty: false } range) SetJoined(range);
        SetSelectionOwner(ReaderView);
    }

    private ReadingAnchor? BeforePanelChange(SourcePanel? panel, bool keep)
    {
        var anchor = keep && _pending == null && !_position.FollowEnd &&
            (_bound is { First: > 0 } || _documentScroll is { VerticalOffset: > .5 }) ? CaptureVisible() : null;
        // The toolbar itself must stay where the user switched views.
        if (anchor != null && panel != null && anchor.BlockIndex >= panel.Index && panel.IsArrangeValid &&
            ReaderView.IsAncestorOf(panel) && panel.TranslatePoint(default, ReaderView).Y >= 0)
            return null;
        return anchor;
    }

    private void AfterPanelChange(ReadingAnchor? anchor)
    {
        ProjectSelection();
        RefreshPanels();
        if (anchor != null) RestoreCharacter(anchor);
        else if (_pending != null || _position.FollowEnd) RestoreAfterResize();
        else RequestCapture();
        QueueFindReveal();
        QueueImages();
#if GLANCY_LONG_READING
        if (Segmented)
        {
            _segments.Measure = true;
            WatchSegmentFrame();
        }
#endif
    }

    // One outstanding request per window. Prioritize open charts, then
    // visible content, then the small prefetch band on either side.
    private void VisitDiagrams(int first, int top, int last)
    {
        if (_diagrams == null || _reading == null || _dragStart != null ||
            GetValue(ChartPalette) is not DiagramPalette palette) return;
        if (_diagramWindows is { Count: > 0 })
        {
            foreach (var (window, index) in _diagramWindows)
            {
                if (index < 0 || window.Drawing?.Palette == palette) continue;
                var text = _reading.Blocks[index].Literal!;
                if (Cached(text) is { } chart)
                    window.Display(text, DiagramTitle(_reading, index), chart);
                else if (_drawing == null)
                    DrawDiagram(index, text, palette);
            }
        }
        List<DiagramPanel>? near = null;
        for (int i = top; i <= last; ++i) Visit(i);
        for (int i = top - 1; i >= first; --i) Visit(i);
        if (_shownDiagrams != null)
            foreach (var old in _shownDiagrams)
                if (near?.Contains(old) != true && CurrentPanel(old.Index) == old && !old.TryRelease())
                    (near ??= []).Add(old);
        _shownDiagrams = near;

        void Visit(int index)
        {
            if (CurrentPanel(index) is not { } panel) return;
            (near ??= []).Add(panel);
            var text = panel.Block.Literal!;
            if (panel.State.ShowCode)
            {
                PresentDiagram(panel, null, keep: true);
                return;
            }
            if (panel.Drawing?.Palette == palette) return;
            var drawing = Cached(text);
            if (drawing != null || panel.Drawing == null)
                PresentDiagram(panel, drawing, keep: true);
            if (drawing == null && _drawing == null)
                DrawDiagram(index, text, palette);
        }
    }

    private async void DrawDiagram(int index, string text, DiagramPalette palette)
    {
        using var request = new CancellationTokenSource();
        _drawing = request;
        var token = request.Token;
        _diagramCache ??= new(StringComparer.Ordinal);
        _diagramCache.TryGetValue(text, out var previous);
        DiagramFailure failure = DiagramFailure.None;
        CachedChart? result = null;
        try
        {
            if (!RenderWorker.Valid(null, text)) failure = DiagramFailure.Limit;
            else
            {
                var bytes = previous == null ? await Host.Renderer.Submit(null, text, token) : null;
                result = await Task.Run(() =>
                {
                    var reply = previous == null ? DiagramReply.Read(bytes!) : new(previous.Source, DiagramFailure.None);
                    failure = reply.Error;
                    if (reply.Drawing == null) return null;
                    return new CachedChart(reply.Drawing, DiagramDrawing.Create(reply.Drawing, palette, token));
                }, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (TimeoutException) { failure = DiagramFailure.Limit; }
        catch (Exception) { failure = DiagramFailure.Failed; }
        if (!Alive || _drawing != request) return;
        _drawing = null;
        if (result != null)
        {
            if (previous != null)
            {
                _diagramCache.Remove(text);
                _drawingCost -= previous.Source.Cost;
            }
            while (_diagramCache.Count > 0 && (_drawingCost + result.Source.Cost > 8 * 1024 * 1024 ||
                _diagramCache.Count >= 32))
            {
                var old = _diagramCache.First();
                _drawingCost -= old.Value.Source.Cost;
                _diagramCache.Remove(old.Key);
            }
            _diagramCache.Add(text, result);
            _drawingCost += result.Source.Cost;
        }
        else
        {
            DiagramAt(index).Error = failure == DiagramFailure.None ? DiagramFailure.Failed : failure;
            if (_diagramWindows != null)
            {
                foreach (var (window, slot) in _diagramWindows.ToArray())
                {
                    if (slot != index) continue;
                    _diagramWindows[window] = -1;
                    window.Display(null, "", null);
                }
            }
        }
        QueueFences();
    }
}
