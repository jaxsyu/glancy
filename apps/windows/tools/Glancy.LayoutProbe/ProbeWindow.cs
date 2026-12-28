using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.View;
using static Glancy.LayoutProbe.Program;

namespace Glancy.LayoutProbe;

internal sealed class ProbeWindow : Window
{
    private readonly Grid _host = new();
    private readonly FlowDocumentScrollViewer _reader = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        IsToolBarVisible = false,
        IsSelectionEnabled = true,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Padding = new Thickness(0),
        Background = Brushes.White,
    };
    private readonly CancellationTokenSource _stop = new();
    private ScrollViewer? _scroll;
    private BlockWindow _slice = null!;
    private BoundReadingView _view = null!;
    private ReadingAnchor _target = null!;
    private Frame? _baseline;
    private Frame? _previous;
    private Change? _current;
    private bool _watchFrame;

    public List<object> Events { get; } = new();
    public bool Failed { get; private set; }

    public ProbeWindow(string folder)
    {
        Title = "LayoutProbe · loading";
        Width = 860;
        Height = 710;
        MinWidth = 360;
        MinHeight = 320;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = ReadingTheme.BodyFont;
        Content = _host;
        _host.Children.Add(_reader);
        Loaded += Open;

        async void Open(object sender, RoutedEventArgs e)
        {
            Loaded -= Open;
            var token = _stop.Token;
            try
            {
                var sample = await Task.Run(() => Load(folder, token), token);
                if (token.IsCancellationRequested)
                    return;
                Events.Add(sample.Report);
                _slice = sample.Slice;
                _target = sample.Seed;
                var buildMs = Now;
                _view = ReadingDocumentView.Create(_slice.Local, sample.Images);
                _reader.Document = _view.Document;
                Events.Add(new { kind = "tree", buildMs, builtMs = Now, roots = _view.BlockRoots.Count });
                _scroll = _reader.Template?.FindName("PART_ContentHost", _reader) as ScrollViewer
                    ?? throw new InvalidOperationException("No scroll host.");
                _scroll.ScrollChanged += ScrollChanged;
                _host.SizeChanged += HostChanged;
                _reader.LayoutUpdated += LayoutReady;
                _reader.PreviewMouseDown += (_, _) => Cancel("pointer");
                _reader.PreviewMouseWheel += (_, _) => Cancel("wheel");
                _reader.PreviewKeyDown += (_, _) => Cancel("key");
                ApplyWidth();
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    Cancel(ex.Message, failed: true);
            }
        }
    }

    private void Cancel(string reason, bool failed = false)
    {
        if (_stop.IsCancellationRequested)
            return;
        _stop.Cancel();
        Failed = failed;
        EndChange(reason);
        if (_scroll != null)
            _scroll.ScrollChanged -= ScrollChanged;
        _host.SizeChanged -= HostChanged;
        _reader.LayoutUpdated -= LayoutReady;
        Events.Add(new { kind = "stop", ms = Now, reason, failed });
        if (reason != "closed")
            Title = "LayoutProbe · stopped · " + reason;
    }

    protected override void OnClosed(EventArgs e)
    {
        Cancel("closed");
        _stop.Dispose();
        base.OnClosed(e);
    }

    private void HostChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
            ApplyWidth();
    }

    private void ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != _scroll)
            return;
        if (e.ViewportWidthChange != 0)
            ApplyWidth();
        if (_current != null)
            WatchFrame();
    }

    private void ApplyWidth()
    {
        var widthMs = Now;
        var width = ViewportLayout.CappedReaderWidth(_host.ActualWidth);
        if (width <= 0)
            return;
        var inset = _scroll is { ViewportWidth: > 0 }
            ? Math.Max(0, _reader.ActualWidth - _scroll.ViewportWidth) : 0;
        _reader.Width = width;
        var doc = _view.Document;
        var oldColumn = doc.ColumnWidth;
        if (!ViewportLayout.TryApply(doc, width - inset))
            return;
        EndChange("next-width");
        _current = new Change
        {
            Kind = _baseline != null ? "resize" : "seed", State = WindowState.ToString(),
            WidthMs = widthMs, RequestMs = Now, Host = _host.ActualWidth,
            OldColumn = oldColumn, Page = doc.PageWidth, Column = doc.ColumnWidth,
        };
        Events.Add(_current);
        _view.FitBlocks(doc.ColumnWidth, _reader);
        WatchFrame();
    }

    // One row per effective width, including widths overtaken before a usable layout.
    private sealed class Change
    {
        public string Kind = "", State = "", End = "";
        public double WidthMs, RequestMs, Host, OldColumn, Page, Column, EndMs;
        public double? ReadyMs, VisibleMs, OffscreenMs, RangeMissMs, FirstMoveMs, FineMoveMs;
        public double? FirstFrameMs, UnknownFrameMs, LostFrameMs, DriftFrameMs, WithinMs;
        public double? InitialY, RequestedOffset, LastFrameMs;
        public string? FirstUnavailable;
        public bool? ChangedFromA, ChangedFromPrevious;
        public Frame? Last;
    }

    private sealed record Frame(double Ms, double Width, double Height, double Column,
        double Offset, double Maximum, double X, double Y, double Error, bool Visible,
        int? LineStart, int? NextLine)
    {
        public bool? ChangedFrom(Frame? other)
        {
            if (LineStart == null || other?.LineStart == null)
                return null;
            if (LineStart != other.LineStart)
                return true;
            return NextLine != null && other.NextLine != null ? NextLine != other.NextLine : null;
        }
    }

    private Frame Measure(double ms, ReadingViewport v, TextPointer p, Rect rect, double error)
    {
        var padding = _view.Document.PagePadding;
        var start = p.GetLineStartPosition(0);
        var next = p.GetLineStartPosition(1, out var moved);
        int? Symbol(TextPointer? line) => line != null && p.Paragraph is { } para && line.Paragraph == para
            ? para.ContentStart.GetOffsetToPosition(line) : null;
        return new Frame(ms, v.Width, v.Height, v.Width - padding.Left - padding.Right,
            v.Offset, v.Maximum, rect.X, rect.Y, error, v.Visible(rect), Symbol(start),
            moved == 1 ? Symbol(next) : null);
    }

    private void EndChange(string reason)
    {
        if (_current != null)
        {
            _current.End = reason;
            _current.EndMs = Now;
            if (_baseline != null && _current.Last is { } last)
                _previous = last;
            _current = null;
        }
        if (_watchFrame)
        {
            CompositionTarget.Rendering -= BeforeRender;
            _watchFrame = false;
        }
    }

    private void WatchFrame()
    {
        if (_watchFrame)
            return;
        _watchFrame = true;
        CompositionTarget.Rendering += BeforeRender;
    }

    private void LayoutReady(object? sender, EventArgs e)
    {
        if (_current is { WithinMs: null } change)
        {
            WatchFrame();
            Check(change, frame: false);
        }
    }

    private void BeforeRender(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= BeforeRender;
        _watchFrame = false;
        if (_current is { } change)
        {
            change.LastFrameMs = Now;
            change.FirstFrameMs ??= change.LastFrameMs;
            Check(change, frame: true);
        }
    }

    private void Check(Change change, bool frame)
    {
        var v = ReadingViewport.Ready(_reader, _scroll);
        var p = SelectionCopy.PointerAt(_view.BlockRoots[_target.BlockIndex], _target.CharOffset);
        if (v == null || v.Offset < 0 || v.Offset > v.Maximum || Math.Abs(v.Width - change.Page) >= 1
            || p == null || !ReadingViewport.SameCharacter(p, _target) || !v.TryRect(p, out var rect))
        {
            change.FirstUnavailable ??= v == null ? "viewport"
                : v.Offset < 0 || v.Offset > v.Maximum ? "range"
                : Math.Abs(v.Width - change.Page) >= 1 ? "width" : "character";
            if (frame)
            {
                change.UnknownFrameMs ??= Now;
                change.Last = null;
                change.ChangedFromA = change.ChangedFromPrevious = null;
            }
            return;
        }

        var ms = Now;
        var visible = v.Visible(rect);
        var goal = _baseline != null ? _target.ViewportY : v.Height / 4 - rect.Height / 2;
        var error = rect.Y - goal;
        change.ReadyMs ??= ms;
        change.InitialY ??= rect.Y;
        if (visible)
            change.VisibleMs ??= ms;
        else
            change.OffscreenMs ??= ms;

        if (frame)
        {
            // Observe before any write. Geometry can first become valid here, after LayoutUpdated.
            change.Last = Measure(ms, v, p, rect, error);
            change.ChangedFromA = change.Last.ChangedFrom(_baseline);
            change.ChangedFromPrevious = change.Last.ChangedFrom(_previous);
            if (!visible)
                change.LostFrameMs ??= ms;
            else if (Math.Abs(error) > (_baseline != null ? _target.LineHeight : 1))
                change.DriftFrameMs ??= ms;
            else
            {
                change.WithinMs ??= ms;
                if (_baseline == null)
                    LockA(v);
                return;
            }
        }

        // No late pull after takeover or success. Only fine-tune once the first move has landed.
        if (_current != change || change.WithinMs != null || change.FineMoveMs != null || Math.Abs(error) <= 0.5)
            return;
        var offset = v.Offset + error;
        if (!double.IsFinite(offset) || offset < 0 || offset > v.Maximum)
        {
            change.RangeMissMs ??= ms;
            return;
        }
        if (change.RequestedOffset == null)
            change.FirstMoveMs = Now;
        else if (Math.Abs(v.Offset - change.RequestedOffset.Value) <= 1 && Math.Abs(error) <= v.Height)
            change.FineMoveMs = Now;
        else
            return;
        change.RequestedOffset = offset;
        WatchFrame();
        v.MoveTo(offset);
    }

    private void LockA(ReadingViewport v)
    {
        var a = v.Capture(_view, _slice.Local, 1);
        if (a == null || a.Kind != ReadingBlockKind.Paragraph || !double.IsFinite(a.LineHeight)
            || a.LineHeight <= 0 || SelectionCopy.PointerAt(_view.BlockRoots[a.BlockIndex], a.CharOffset) is not { } p
            || !ReadingViewport.SameCharacter(p, a) || !v.TryRect(p, out var rect) || !v.Visible(rect))
        {
            Cancel("No measurable body hit", failed: true);
            return;
        }
        EndChange("anchored");
        _target = a;
        _previous = _baseline = Measure(Now, v, p, rect, 0);
        var global = _slice.ToGlobal(a.BlockIndex);
        var text = StringInfo.GetNextTextElement(a.BlockText, a.CharOffset);
        Events.Add(new
        {
            kind = "A", global, local = a.BlockIndex, a.CharOffset, text, a.BlockText, a.Prefix, a.Suffix,
            source = _slice.Full.Blocks[global].Source, a.ViewportY, a.LineHeight,
            baseline = _baseline,
        });
        Title = $"LayoutProbe · A {global}@{a.CharOffset} 「{text}」 Y={a.ViewportY:F1} X={rect.X:F1}";
    }
}
