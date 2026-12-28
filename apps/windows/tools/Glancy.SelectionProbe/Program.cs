using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Glancy.SelectionProbe;

internal sealed class Probe : Window
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 1 || args[0] is not ("forward" or "reverse" or "reverse-stable"))
        {
            Console.Error.WriteLine("Glancy.SelectionProbe.exe forward|reverse|reverse-stable");
            return 2;
        }
        return new Application().Run(new Probe(args[0] == "forward", args[0] == "reverse-stable"));
    }

    private readonly bool _forward;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly FlowDocument _document = new()
    {
        PagePadding = new Thickness(20, 10, 20, 10),
        FontFamily = new FontFamily("Microsoft YaHei UI"),
        FontSize = 18,
        LineHeight = 30,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        TextAlignment = TextAlignment.Left,
    };
    private readonly FlowDocumentScrollViewer _reader = new()
    {
        Height = 350,
        IsToolBarVisible = false,
        IsSelectionEnabled = true,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
        Background = Brushes.White,
    };
    private ScrollViewer _scroll = null!;
    private ScrollContentPresenter _viewport = null!;
    private TextSelection _initialSelection = null!;
    private TextPointer? _origin;
    private (string? Fixed, object? Row) _lastRange;
    private int _downs;
    private bool _released;
    private bool _queued;
    private bool _attempted;

    private sealed record Sample(Run Run, int Column, IScrollInfo Client, double Height,
        double Offset, double Maximum, Rect Bounds);

    private readonly bool _stable;
    private Sample? _before;
    private double _target = double.NaN;
    private int _moves;

    private Probe(bool forward, bool stable)
    {
        _forward = forward;
        _stable = stable;
        Title = forward ? "A → B   追加" : stable ? "B → A   前插 · 单次校正" : "B → A   前插";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _document.Blocks.Add(ReadSection(forward ? "A" : "B"));
        _reader.Document = _document;
        var panel = new StackPanel { Width = 700, Background = Brushes.WhiteSmoke };
        panel.Children.Add(Note(forward
            ? "A19「山」前按下，向下拖到 B08「舟」后。两侧 ◆ 不选。"
            : "B08「舟」后按下，向上拖到 A19「山」前。两侧 ◆ 不选。"));
        panel.Children.Add(_reader);
        panel.Children.Add(Note(stable
            ? "先在正文顶边内侧停住，保持按下。再向上越界，起点离屏后继续拖。"
            : "按住左键越过正文边缘，起点离屏后继续拖。仅松手一次，再按 Ctrl+C。"));
        Content = panel;
        Loaded += OnLoaded;
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 16, Padding = new Thickness(20, 14, 20, 14),
    };

    private static Section ReadSection(string name)
    {
        using var stream = typeof(Probe).Assembly.GetManifestResourceStream(name + ".txt")
            ?? throw new InvalidOperationException(name);
        using var input = new StreamReader(stream, Encoding.UTF8);
        var section = new Section { Margin = new Thickness(0) };
        var row = 0;
        while (input.ReadLine() is { } line)
        {
            var run = new Run(line) { Tag = $"{name}{++row:00}" };
            section.Blocks.Add(new Paragraph(run) { Margin = new Thickness(0) });
        }
        return section;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_reader.Template?.FindName("PART_ContentHost", _reader) is not ScrollViewer scroll
            || scroll.Template?.FindName("PART_ScrollContentPresenter", scroll) is not ScrollContentPresenter viewport
            || _reader.Selection is not { } selection)
        {
            Console.Error.WriteLine("No native viewport or selection. Test unavailable.");
            Application.Current.Shutdown(3);
            return;
        }
        _scroll = scroll;
        _viewport = viewport;
        _initialSelection = selection;
        _reader.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnDown), true);
        _reader.AddHandler(Mouse.MouseMoveEvent, new MouseEventHandler((_, _) => TryQueue()), true);
        _reader.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(OnUp), true);
        _reader.AddHandler(Mouse.GotMouseCaptureEvent, new MouseEventHandler((_, _) => Trace("got")), true);
        _reader.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, capture) =>
        {
            Trace("lost");
            if (capture.OriginalSource == _reader)
            {
                Cancel("lost-capture");
            }
        }), true);
        selection.Changed += OnSelectionChanged;
        if (_stable)
        {
            PreviewMouseWheel += (_, _) =>
            {
                Trace("wheel");
                Cancel("wheel");
            };
            PreviewKeyDown += (_, _) => Cancel("key");
            PreviewMouseDown += (_, _) => Cancel("new-press");
            PreviewMouseUp += (_, _) => Cancel("release");
            PreviewMouseMove += (_, _) =>
            {
                if (_before is not null && !InsideTopEdge())
                {
                    Cancel("left-edge-zone");
                }
            };
            Deactivated += (_, _) => Cancel("deactivated");
            Closed += (_, _) => Cancel("closed");
        }
        _scroll.ScrollChanged += (_, change) =>
        {
            if (change.OriginalSource == _scroll)
            {
                if (_stable && _moves == 0 && change.VerticalChange != 0 && change.ExtentHeightChange == 0)
                {
                    Cancel("intervening-scroll");
                }
                var upward = _stable && _attempted && _before is null && !_released
                    && _reader.IsMouseCaptured && change.VerticalChange < 0;
                Trace(change.ExtentHeightChange != 0 ? "extent" : upward ? "post-up" : "scroll", measure: true);
                TryQueue();
            }
        };
        Trace(_forward ? "initial-A" : "initial-B");
        if (_forward)
        {
            _scroll.ScrollToEnd(); // Once at startup, before any gesture.
        }
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _downs++;
            Trace("down");
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            _released = true;
            Trace("up", measure: true);
            // The native range itself, independent of the subsequent clipboard read.
            if (_reader.Selection is { } selection)
            {
                Console.WriteLine("selection64=" + Convert.ToBase64String(Encoding.Unicode.GetBytes(selection.Text)));
            }
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (_downs != 1 || _released)
        {
            return;
        }
        var selection = _initialSelection;
        if (_before is not null && !SameEnd())
        {
            Cancel("selection-changed");
        }
        if (selection.IsEmpty)
        {
            _lastRange = default;
            Trace("empty");
            return;
        }

        // Log a moving endpoint once per row, but never hide an anchor change.
        var fixedEnd = _forward ? selection.Start : selection.End;
        var movingEnd = _forward ? selection.End : selection.Start;
        _origin ??= fixedEnd;
        var key = (Position(fixedEnd), movingEnd.Parent);
        if (_lastRange != key)
        {
            _lastRange = key;
            Trace("range");
        }
    }

    private const double EdgeZone = 45;

    private bool AtEdge()
    {
        if (_downs != 1 || _released || _attempted || Mouse.LeftButton != MouseButtonState.Pressed
            || !_reader.IsMouseCaptured || _reader.Selection is not { IsEmpty: false })
        {
            return false;
        }
        var y = Mouse.GetPosition(_viewport).Y;
        return _forward
            ? _scroll.ScrollableHeight - _scroll.VerticalOffset <= 30 && y >= _viewport.ActualHeight - EdgeZone
            : _scroll.VerticalOffset <= 30 && y <= EdgeZone;
    }

    private void TryQueue()
    {
        if (_queued || !AtEdge())
        {
            return;
        }
        _queued = true;
        Trace("edge");
        // Let WPF finish the current input or layout event before editing Blocks.
        Dispatcher.InvokeAsync(() =>
        {
            _queued = false;
            if (!AtEdge())
            {
                Trace("skipped");
                return;
            }
            _attempted = true;
            if (_stable)
            {
                _before = MeasureEnd();
                if (_before is { } sample)
                {
                    Report("before", sample);
                }
            }
            else
            {
                Trace("before", measure: true);
            }
            try
            {
                if (_forward)
                {
                    _document.Blocks.Add(ReadSection("B"));
                }
                else
                {
                    _document.Blocks.InsertBefore(_document.Blocks.FirstBlock!, ReadSection("A"));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Cancel("insertion-failed");
                Trace("rejected-" + ex.GetType().Name);
                Console.Error.WriteLine(ex.Message);
                return;
            }
            Trace(_forward ? "appended-B" : "prepended-A");
            if (_before is not null)
            {
                CompositionTarget.Rendering += OnFirstFrame;
            }
        }, DispatcherPriority.Input);
    }

    private static string Position(TextPointer p) => p.Parent is Run run
        ? $"{run.Tag}@{run.ContentStart.GetOffsetToPosition(p)}"
        : $"?{p.Parent?.GetType().Name}";

    private Rect CharacterBounds(TextPointer? p)
    {
        if (!_viewport.IsArrangeValid || !_reader.IsArrangeValid || p is not { HasValidLayout: true }
            || (_stable && !p.IsAtInsertionPosition))
        {
            return Rect.Empty;
        }
        var rect = p.GetCharacterRect(_forward ? LogicalDirection.Forward : LogicalDirection.Backward);
        if (rect.IsEmpty || !double.IsFinite(rect.Height) || rect.Height <= 0)
        {
            return Rect.Empty;
        }
        var point = _reader.TranslatePoint(rect.Location, _viewport);
        return double.IsFinite(point.X) && double.IsFinite(point.Y) ? new Rect(point, rect.Size) : Rect.Empty;
    }

    private string OriginBounds(Rect? measured)
    {
        var rect = measured ?? CharacterBounds(_origin);
        if (rect.IsEmpty || _origin is null)
        {
            return "?";
        }
        return _stable
            ? FormattableString.Invariant($"{Position(_origin)}[{rect.Top:R}..{rect.Bottom:R}]")
            : FormattableString.Invariant($"{Position(_origin)}[{rect.Top:F1}..{rect.Bottom:F1}]");
    }

    private bool InsideTopEdge()
    {
        var point = Mouse.GetPosition(_viewport);
        return point.X >= 0 && point.X < _viewport.ActualWidth && point.Y is >= 0 and <= EdgeZone;
    }

    private bool SameEnd()
    {
        if (_reader.Selection != _initialSelection || _initialSelection.IsEmpty || _origin is null)
        {
            return false;
        }
        var end = _initialSelection.End;
        return end.Parent is Run run && _origin.Parent == run && _origin.CompareTo(end) == 0
            && end.GetPointerContext(LogicalDirection.Backward) == TextPointerContext.Text
            && (_before is null || (_before.Run == run && run.ContentStart.GetOffsetToPosition(end) == _before.Column));
    }

    private Sample? MeasureEnd()
    {
        if (!IsActive || _downs != 1 || _released || Mouse.LeftButton != MouseButtonState.Pressed
            || !_reader.IsMouseCaptured || !InsideTopEdge())
        {
            return Stop("gesture-ended");
        }
        if (!SameEnd())
        {
            return Stop("selection-changed");
        }

        // Sample the scroll client that actually arranged the page. ScrollViewer's
        // public offset can still describe the previous layout during LayoutUpdated.
        var client = _scroll.Content is IScrollInfo info && info.ScrollOwner == _scroll
            ? info : (IScrollInfo)_viewport;
        var maximum = client.ExtentHeight - client.ViewportHeight;
        var offset = client.VerticalOffset;
        if (!_reader.IsMeasureValid || !_viewport.IsMeasureValid || !_scroll.IsArrangeValid
            || client.ScrollOwner != _scroll || !client.CanVerticallyScroll
            || client is not UIElement { IsMeasureValid: true, IsArrangeValid: true }
            || !double.IsFinite(maximum) || !double.IsFinite(offset) || offset < 0 || offset > maximum
            || !double.IsFinite(client.ViewportHeight) || client.ViewportHeight <= 0)
        {
            return Stop("invalid-viewport");
        }
        var end = _initialSelection.End;
        var bounds = CharacterBounds(end);
        if (bounds.IsEmpty || (_before is null && (bounds.Top < 0 || bounds.Bottom > _viewport.ActualHeight
            || bounds.Left < 0 || bounds.Left >= _viewport.ActualWidth)))
        {
            return Stop("invalid-character");
        }
        var run = (Run)end.Parent;
        return new Sample(run, run.ContentStart.GetOffsetToPosition(end), client, client.ViewportHeight,
            offset, maximum, bounds);
    }

    private void OnFirstFrame(object? sender, EventArgs e)
    {
        // One chance after layout and before composition. Never carry a write
        // over to a later frame, even if this frame has no usable geometry.
        CompositionTarget.Rendering -= OnFirstFrame;
        if (_before is not { } before || MeasureEnd() is not { } now)
        {
            return;
        }
        var delta = now.Bounds.Top - before.Bounds.Top;
        _target = now.Offset + delta;
        Report("new-layout", now);
        if (now.Client != before.Client || now.Height != before.Height || now.Maximum <= before.Maximum)
        {
            Stop("range-not-ready");
            return;
        }
        if (Math.Abs(delta) < 0.001) // Ignore floating-point noise, still report the actual residual.
        {
            Report("already-stable", now);
            _before = null;
            return;
        }

        if (!double.IsFinite(_target) || _target < 0 || _target > now.Maximum)
        {
            Stop("unsafe-offset");
            return;
        }
        if (!ReferenceEquals(before, _before) || _moves != 0)
        {
            return; // An intervening cancellation has already been recorded.
        }
        _moves++;
        now.Client.SetVerticalOffset(_target);
        Report("sent");
        if (_before is not null)
        {
            _reader.LayoutUpdated += OnCorrectedLayout;
        }
    }

    private void OnCorrectedLayout(object? sender, EventArgs e)
    {
        _reader.LayoutUpdated -= OnCorrectedLayout;
        if (_before is not { } before || MeasureEnd() is not { } actual)
        {
            return;
        }
        if (actual.Client != before.Client || actual.Height != before.Height || actual.Maximum <= before.Maximum)
        {
            Stop("range-changed");
            return;
        }
        // Only the post-arrange sample can establish the resulting offset.
        // The residual and the captured frames still need independent review.
        var error = actual.Offset - _target;
        Report(FormattableString.Invariant($"observed offsetError={error:R}"), actual);
        _before = null;
    }

    private void Cancel(string reason)
    {
        if (_stable && (_queued || _before is not null))
        {
            _attempted = true;
            _queued = false;
            Stop(reason);
        }
    }

    private Sample? Stop(string reason)
    {
        CompositionTarget.Rendering -= OnFirstFrame;
        _reader.LayoutUpdated -= OnCorrectedLayout;
        Report("cancel-" + reason);
        _before = null;
        return null;
    }

    private void Report(string phase, Sample? sample = null)
    {
        var state = FormattableString.Invariant($"moves={_moves} target={_target:R}");
        if (sample is not null && _before is not null)
        {
            var residual = sample.Bounds.Top - _before.Bounds.Top;
            state += FormattableString.Invariant($" client={sample.Offset:R}/{sample.Maximum:R}");
            state += FormattableString.Invariant($" fixedY={sample.Bounds.Top:R} residual={residual:R}");
        }
        Trace($"{phase} {state}", bounds: sample?.Bounds);
    }

    private void Trace(string phase, bool measure = false, Rect? bounds = null)
    {
        var s = _reader.Selection;
        var cap = Mouse.Captured == _reader ? "reader" : Mouse.Captured?.GetType().Name ?? "-";
        var range = s is null ? "missing" : s.IsEmpty ? "empty" : $"{Position(s.Start)}..{Position(s.End)}";
        var origin = measure || bounds.HasValue ? OriginBounds(bounds) : "-";
        var scroll = FormattableString.Invariant($"offset={_scroll.VerticalOffset:F1}/{_scroll.ScrollableHeight:F1}");
        var pointer = FormattableString.Invariant($"h={_viewport.ActualHeight:F1} y={Mouse.GetPosition(_viewport).Y:F1}");
        Console.WriteLine($"{_clock.ElapsedMilliseconds} {phase} n={_downs} left={Mouse.LeftButton} cap={cap} " +
            $"parts={_document.Blocks.Count} same={ReferenceEquals(s, _initialSelection)} " +
            $"{scroll} {pointer} origin={origin} range={range}");
    }
}
