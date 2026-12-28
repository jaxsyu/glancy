using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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
        if (args.Length != 1 || args[0] is not ("forward" or "reverse"))
        {
            Console.Error.WriteLine("Glancy.SelectionProbe.exe forward|reverse");
            return 2;
        }
        return new Application().Run(new Probe(args[0] == "forward"));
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

    private Probe(bool forward)
    {
        _forward = forward;
        Title = forward ? "A → B   追加" : "B → A   前插";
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
        panel.Children.Add(Note("按住左键越过正文边缘，起点离屏后继续拖。仅松手一次，再按 Ctrl+C。"));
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
        _reader.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, _) => Trace("lost")), true);
        selection.Changed += OnSelectionChanged;
        _scroll.ScrollChanged += (_, change) =>
        {
            if (change.OriginalSource == _scroll)
            {
                Trace(change.ExtentHeightChange != 0 ? "extent" : "scroll", measure: true);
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

    private bool AtEdge()
    {
        if (_downs != 1 || _released || _attempted || Mouse.LeftButton != MouseButtonState.Pressed
            || !_reader.IsMouseCaptured || _reader.Selection is not { IsEmpty: false })
        {
            return false;
        }
        var y = Mouse.GetPosition(_viewport).Y;
        return _forward
            ? _scroll.ScrollableHeight - _scroll.VerticalOffset <= 30 && y >= _viewport.ActualHeight - 45
            : _scroll.VerticalOffset <= 30 && y <= 45;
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
            Trace("before", measure: true);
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
                Trace("rejected-" + ex.GetType().Name);
                Console.Error.WriteLine(ex.Message);
                return;
            }
            Trace(_forward ? "appended-B" : "prepended-A");
        }, DispatcherPriority.Input);
    }

    private static string Position(TextPointer p) => p.Parent is Run run
        ? $"{run.Tag}@{run.ContentStart.GetOffsetToPosition(p)}"
        : $"?{p.Parent?.GetType().Name}";

    private string OriginBounds()
    {
        if (!_viewport.IsArrangeValid || !_reader.IsArrangeValid || _origin is not { HasValidLayout: true } p)
        {
            return "?";
        }
        var rect = p.GetCharacterRect(_forward ? LogicalDirection.Forward : LogicalDirection.Backward);
        if (rect.IsEmpty || rect.Height <= 0)
        {
            return "?";
        }
        var top = _reader.TranslatePoint(rect.Location, _viewport).Y;
        return FormattableString.Invariant($"{Position(p)}[{top:F1}..{top + rect.Height:F1}]");
    }

    private void Trace(string phase, bool measure = false)
    {
        var s = _reader.Selection;
        var cap = Mouse.Captured == _reader ? "reader" : Mouse.Captured?.GetType().Name ?? "-";
        var range = s is null ? "missing" : s.IsEmpty ? "empty" : $"{Position(s.Start)}..{Position(s.End)}";
        var origin = measure ? OriginBounds() : "-";
        var scroll = FormattableString.Invariant($"offset={_scroll.VerticalOffset:F1}/{_scroll.ScrollableHeight:F1}");
        var pointer = FormattableString.Invariant($"h={_viewport.ActualHeight:F1} y={Mouse.GetPosition(_viewport).Y:F1}");
        Console.WriteLine($"{_clock.ElapsedMilliseconds} {phase} n={_downs} left={Mouse.LeftButton} cap={cap} " +
            $"parts={_document.Blocks.Count} same={ReferenceEquals(s, _initialSelection)} " +
            $"{scroll} {pointer} origin={origin} range={range}");
    }
}
