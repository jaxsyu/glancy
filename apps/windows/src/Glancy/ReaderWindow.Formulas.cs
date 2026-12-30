using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Documents;
using Glancy.Reading;
using Glancy.View;
using static Glancy.View.Ui;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly record struct EquationKey(string Text, bool Display);

    private sealed class Equations
    {
        internal readonly Dictionary<int, FormulaState> Modes = [];
        internal readonly ConditionalWeakTable<Paragraph, List<InlineEquation>> Runs = new();
        internal readonly Dictionary<EquationKey, FormulaDrawing?> Cache = [];
        internal readonly Queue<EquationKey> Order = [];
        internal CancellationTokenSource? Pending;
        internal int Cost, Temporary = -1;
        internal List<FormulaPanel>? Panels;
        internal HashSet<InlineEquation>? Near;

        internal FormulaState At(int index)
        {
            if (!Modes.TryGetValue(index, out var mode)) Modes[index] = mode = new();
            return mode;
        }
    }

    private static readonly SemaphoreSlim Typesetting = new(1, 1);
    private Equations? _math;

    private void BeginFormulas(ReadingRevision? revision)
    {
        CloseEquation();
        var prior = _math;
        prior?.Pending?.Cancel();
        _math = null;
        if (prior == null || revision == null) return;
        foreach (var (index, mode) in prior.Modes)
        {
            if (!mode.Manual && !mode.Temporary) continue;
            int next = revision.ExactBlock(index);
            if (next < 0) continue;
            _math ??= new();
            _math.Modes[next] = new() { Manual = mode.Manual, Temporary = mode.Temporary, Height = mode.Height };
            if (mode.Temporary) _math.Temporary = next;
        }
    }

    private void RegisterEquation(Paragraph paragraph, Run run, string source)
    {
        _math ??= new();
        _math.Runs.GetValue(paragraph, static _ => []).Add(new(run, source));
    }

    private FormulaPanel CreateFormula(ReadingBlock block, int index, string tex)
    {
        _math ??= new();
        var panel = new FormulaPanel(block, index, _math.At(index), tex)
        {
            Toggle = SwitchFormula,
            CopySource = item =>
            {
                if (CurrentFormula(item.Index) != item) return;
                if (Copy(item.Tex)) item.Copied();
                else ShowFeedback("复制失败，请重试。", "Could not copy. Try again.");
            }
        };
        panel.Loaded += (_, _) => QueueFences();
        panel.IsKeyboardFocusWithinChanged += (_, e) => { if (e.NewValue is false) QueueFences(); };
        panel.IsMouseCaptureWithinChanged += (_, e) => { if (e.NewValue is false) QueueFences(); };
        return panel;
    }

    private FormulaPanel? CurrentFormula(int index) =>
        _bound != null && _bound.Contains(index) && _bound.RootAt(index) is BlockUIContainer
            { Child: FormulaPanel panel } ? panel : null;

    private void SwitchFormula(FormulaPanel panel)
    {
        if (_math == null || CurrentFormula(panel.Index) != panel) return;
        UserIntervened();
        panel.State.Toggle();
        if (_math.Temporary == panel.Index) _math.Temporary = -1;
        UpdateFormula(_math, panel, true);
        QueueFences();
    }

    private void RevealFormula(int index)
    {
        if (_math != null)
        {
            if (_math.Temporary >= 0 && index != _math.Temporary)
            {
                int old = _math.Temporary;
                _math.Temporary = -1;
                _math.At(old).Temporary = false;
                if (CurrentFormula(old) is { } former) UpdateFormula(_math, former, index < 0);
            }
            QueueFences();
        }
        if (_reading == null || index < 0 || FormulaMarkup.Source(_reading.Blocks[index]) == null) return;
        _math ??= new();
        var mode = _math.At(index);
        if (mode.ShowCode) return;
        mode.Temporary = true;
        _math.Temporary = index;
        if (CurrentFormula(index) is { } panel) UpdateFormula(_math, panel, false);
    }

    private void UpdateFormula(Equations session, FormulaPanel panel, bool keep)
    {
        var state = panel.State;
        FormulaDrawing? ink = null;
        if (!state.ShowCode)
        {
            if (panel.Drawing != null || !Known(session, new(panel.Tex, true), out ink)) return;
            if (ink == null) state.Failed = true;
        }
        if (state.ShowCode && panel.Source != null) return;

        var anchor = BeforePanelChange(panel, keep);
        if (panel.Source?.Content is FlowDocumentScrollViewer active && _selectionOwner == active)
            SetSelectionOwner(ReaderView);
        panel.Present(ink);
        AfterPanelChange(anchor);
    }

    private void VisitFormulas(int first, int top, int last)
    {
        if (_math is not { } session || _dragStart != null || _bound is not { } bound) return;
        List<FormulaPanel>? panels = null;
        HashSet<InlineEquation>? near = null;
        bool changed = false;
        ReadingAnchor? anchor = null;
        for (int i = top; i <= last; i++) Visit(i);
        for (int i = top - 1; i >= first; --i) Visit(i);
        if (session.Panels != null)
            foreach (var old in session.Panels)
                if (panels?.Contains(old) != true && CurrentFormula(old.Index) == old && !old.TryRelease())
                    (panels ??= []).Add(old);
        if (session.Near != null)
            foreach (var old in session.Near)
                if (near?.Contains(old) != true) old.Glyph?.Show(null, 0);
        session.Panels = panels;
        session.Near = near;
        if (changed)
        {
            ProjectSelection();
            AfterPanelChange(anchor);
        }

        void Visit(int index)
        {
            if (CurrentFormula(index) is { } panel)
            {
                (panels ??= []).Add(panel);
                UpdateFormula(session, panel, true);
                return;
            }
            if (bound.RootAt(index) is not Paragraph paragraph ||
                !session.Runs.TryGetValue(paragraph, out var sites)) return;
            double em = paragraph.FontSize;
            double limit = bound.InnerWidth(index, bound.Document.ColumnWidth);
            int from = 0, stop = sites.Count;
            if (sites.Count > 64)
            {
                double h = ReaderView.ActualHeight;
                from = Math.Max(0, InlineEquation.LowerBound(sites, -.65 * h) - 1);
                stop = Math.Min(stop, InlineEquation.LowerBound(sites, 1.65 * h) + 1);
            }
            for (int s = from; s < stop; s++)
            {
                var site = sites[s];
                if (site.Invalid || !site.Showing && !site.Fits(em, limit)) continue;
                var mark = site.Mark;
                int hit = TextMarks.FirstMatch(_marks.Matches, new(index, mark.Offset));
                bool reveal = hit < _marks.Matches.Count && _marks.Matches[hit].Start.CompareTo(
                    new(index, mark.Offset + mark.Length)) < 0;
                var ink = site.Glyph?.Drawing;
                if (reveal || !site.Fits(em, limit)) ink = null;
                else if (ink == null)
                {
                    if (!Known(session, new(site.Source, false), out ink)) continue;
                    if (ink == null) site.Invalid = true;
                    else
                    {
                        site.Measure(ink);
                        if (!site.Fits(em, limit)) ink = null;
                    }
                }
                if (ink != null) (near ??= []).Add(site);
                if (ink == null ? !site.Showing : site.Showing && site.Size == em && site.Glyph?.Drawing == ink)
                    continue;
                if (!changed)
                {
                    anchor = BeforePanelChange(null, true);
                    if (_joined == null && SelectionRange() is { IsEmpty: false } range) SetJoined(range);
                    changed = true;
                }
                site.Present(paragraph, ink, em);
            }
        }
    }

    private bool Known(Equations session, EquationKey key, out FormulaDrawing? drawing)
    {
        drawing = null;
        if (key.Text.Length > FormulaSyntax.ByteLimit || session.Cache.TryGetValue(key, out drawing)) return true;
        if (session.Pending == null) Typeset(session, key);
        return false;
    }

    private async void Typeset(Equations session, EquationKey key)
    {
        using var request = new CancellationTokenSource();
        session.Pending = request;
        var token = request.Token;
        FormulaDrawing? result = null;
        try
        {
            await Typesetting.WaitAsync(token);
            try
            {
                request.CancelAfter(1500);
                result = await Task.Run(() => FormulaDrawing.Create(key.Text, key.Display, token), token);
                token.ThrowIfCancellationRequested();
            }
            finally { Typesetting.Release(); }
        }
        catch (Exception)
        {
            // Unsupported glyphs, cancellation and timeouts all keep the literal.
            result = null;
        }
        if (!Alive || _math != session) return;
        session.Pending = null;
        int cost = result?.Cost ?? key.Text.Length;
        while (session.Order.Count > 0 && (session.Cost + cost > 32768 || session.Order.Count >= 128))
        {
            var old = session.Order.Dequeue();
            session.Cost -= session.Cache[old]?.Cost ?? old.Text.Length;
            session.Cache.Remove(old);
        }
        session.Cost += cost;
        session.Cache.Add(key, result);
        session.Order.Enqueue(key);
        QueueFences();
    }
}
