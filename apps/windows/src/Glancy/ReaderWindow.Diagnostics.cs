#if GLANCY_DIAG
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private readonly Stopwatch _diagClock = Stopwatch.StartNew();
    private long _firstPresentedMs = -1;
    private string _restore = "none";
    private long _restoreMs;
    private long _captureMs = -1;
    private long _matchMs = -1;
    private int _moves;
    private string _commitSource = "none";
    private bool _captureHit;
    private ReadingAnchor? _diagTarget;
    private double _observedY = double.NaN;
    private string _lastMatch = string.Empty;
    private CancellationTokenSource? _diagCts;

    internal void StartDiagnostics()
    {
        _diagCts = new CancellationTokenSource();
        var name = "glancy-w31-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        TitleLabel.ToolTip = name;
        var token = _diagCts.Token;
        _ = Task.Run(() => DiagLoop(name, token));
    }

    partial void DiagOnClosed()
    {
        _diagCts?.Cancel();
        _diagCts?.Dispose();
    }

    partial void DiagOnCapture(ReadingAnchor? hit)
    {
        _captureMs = _diagClock.ElapsedMilliseconds;
        _captureHit = hit is not null;
    }

    partial void DiagOnPresented(ReadingAnchor? live, ReadingAnchor? restore)
    {
        _commitSource = live is not null ? "live" : restore is not null ? "cache" : "none";
        _captureMs = _matchMs = -1;
        _captureHit = false;
        _lastMatch = string.Empty;
        if (_firstPresentedMs < 0)
        {
            _firstPresentedMs = _diagClock.ElapsedMilliseconds;
        }
    }

    partial void DiagOnRestore(string stage, ReadingAnchor? anchor, double y)
    {
        _restoreMs = _diagClock.ElapsedMilliseconds;
        _restore = stage;
        _moves = _pending?.Moves ?? 0;
        _diagTarget = anchor;
        _observedY = y;
    }

    partial void DiagOnMatch(string kind, string reason)
    {
        _lastMatch = kind + " " + reason;
        _matchMs = _diagClock.ElapsedMilliseconds;
    }

    private async Task DiagLoop(string name, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(token);
                using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                string? line;
                while ((line = await reader.ReadLineAsync(token)) is not null)
                {
                    var reply = await Dispatcher.InvokeAsync(() => DiagCommand(line), System.Windows.Threading.DispatcherPriority.Normal, token);
                    writer.WriteLine(reply);
                }
            }
            catch (Exception)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private string DiagCommand(string line)
    {
        var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var cmd = parts.Length == 0 ? string.Empty : parts[0];
        return cmd switch
        {
            "ping" => "ok",
            "metrics" => DiagMetrics(),
            "anchor" => DiagAnchor("cache", _position.Cached),
            "hit" => DiagAnchor("live", CaptureVisible()),
            "target" => DiagAnchor("target", _diagTarget),
            "map" => DiagMap(),
            "feedback" => "ok text=" + Escape(FeedbackText.Text) + " visible=" + (FeedbackBar.Visibility == Visibility.Visible),
            "char" => parts.Length == 2 ? DiagChar(parts[1]) : "err",
            _ => "err unknown",
        };
    }

    private string DiagMetrics()
    {
        var viewer = _documentScroll;
        var source = PresentationSource.FromVisual(this);
        var dpi = source?.CompositionTarget?.TransformToDevice.M11 * 96 ?? 96;
        var remain = viewer is null ? -1 : viewer.ExtentHeight - viewer.ViewportHeight - viewer.VerticalOffset;
        return string.Join(' ',
            "ok",
            "load=" + _session.CurrentLoadId,
            "version=" + _position.Version,
            "user=" + _position.UserSequence,
            "commitSource=" + _commitSource,
            "captureMs=" + _captureMs,
            "captureHit=" + _captureHit,
            "matchMs=" + _matchMs,
            "restore=" + _restore,
            "moves=" + _moves,
            "restoreMs=" + _restoreMs,
            "observedY=" + _observedY.ToString("G17", CultureInfo.InvariantCulture),
            "pending=" + (_pending is not null),
            "blocks=" + (_reading?.Blocks.Count ?? 0),
            "path=" + Escape(_documentPath ?? string.Empty),
            "extent=" + (viewer?.ExtentHeight ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "viewport=" + (viewer?.ViewportHeight ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "offset=" + (viewer?.VerticalOffset ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "scrollable=" + (viewer is null ? -1 : Math.Max(0, viewer.ExtentHeight - viewer.ViewportHeight)).ToString("G17", CultureInfo.InvariantCulture),
            "remain=" + remain.ToString("G17", CultureInfo.InvariantCulture),
            "dpi=" + dpi.ToString("G17", CultureInfo.InvariantCulture),
            "line=" + (_position.Cached?.LineHeight ?? double.NaN).ToString("G17", CultureInfo.InvariantCulture),
            "column=" + (_bound?.Document.ColumnWidth ?? double.NaN).ToString("G17", CultureInfo.InvariantCulture),
            "width=" + ReaderView.Width.ToString("G17", CultureInfo.InvariantCulture),
            "host=" + ReaderHost.ActualWidth.ToString("G17", CultureInfo.InvariantCulture),
            "firstMs=-1",
            "presentedMs=" + _firstPresentedMs.ToString(CultureInfo.InvariantCulture),
            "endIntent=" + _position.FollowEnd,
            "match=" + Escape(_lastMatch),
            "clock=" + _diagClock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
    }

    private string DiagAnchor(string source, ReadingAnchor? a)
    {
        var stamp = $"ok source={source} user={_position.UserSequence} clock={_diagClock.ElapsedMilliseconds}";
        if (a is null)
        {
            return stamp + " missing=1";
        }

        return string.Join(' ',
            stamp,
            "version=" + a.ContentVersion,
            "block=" + a.BlockIndex,
            "offset=" + a.CharOffset,
            "y=" + a.ViewportY.ToString("G17", CultureInfo.InvariantCulture),
            "line=" + a.LineHeight.ToString("G17", CultureInfo.InvariantCulture),
            "kind=" + a.Kind,
            "text=" + Escape(a.BlockText),
            "prefix=" + Escape(a.Prefix),
            "suffix=" + Escape(a.Suffix),
            "heading=" + Escape(a.Heading ?? string.Empty));
    }

    private string DiagMap()
    {
        if (_reading is null)
        {
            return "ok empty=1";
        }

        var selection = ActiveSelection();
        var owner = _selectionOwner == ReaderView ? "main" : "local";
        var ownerBlock = owner == "local" && _selectionOwner?.Document?.Blocks.FirstBlock?.Tag is ReadingMark tag
            ? tag.BlockIndex : -1;
        var scope = $"owner={owner} ownerBlock={ownerBlock} mainSelected={ReaderView.Selection is { IsEmpty: false }}";
        if (selection is null || selection.IsEmpty)
        {
            return $"ok empty=1 {scope} mapped=";
        }

        SelectionCopy.TryMap(selection.Start, out var start);
        SelectionCopy.TryMap(selection.End, out var end, isEnd: true);
        var mapped = SelectionCopy.FromSelection(_reading, selection);
        return string.Join(' ',
            "ok",
            "empty=0",
            scope,
            "startParent=" + selection.Start.Parent.GetType().Name,
            "endParent=" + selection.End.Parent.GetType().Name,
            "startNext=" + selection.Start.GetPointerContext(LogicalDirection.Forward),
            "endPrev=" + selection.End.GetPointerContext(LogicalDirection.Backward),
            "startBlock=" + (start?.BlockIndex ?? -1),
            "startOff=" + (start?.Offset ?? -1),
            "endBlock=" + (end?.BlockIndex ?? -1),
            "endOff=" + (end?.Offset ?? -1),
            "mapped64=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(mapped)),
            "mapped=" + Escape(mapped));
    }

    private string DiagChar(string spec)
    {
        if (_bound is null || _reading is null)
        {
            return "err";
        }

        var tokens = spec.Split(',');
        if (tokens.Length < 2
            || !int.TryParse(tokens[0], CultureInfo.InvariantCulture, out var block)
            || !int.TryParse(tokens[1], CultureInfo.InvariantCulture, out var offset)
            || block < 0
            || block >= _bound.BlockRoots.Count)
        {
            return "err";
        }

        var pointer = SelectionCopy.PointerAt(_bound.BlockRoots[block], offset);
        if (pointer is null)
        {
            return "err";
        }

        if (Viewport() is not { } viewport || !viewport.TryRect(pointer, out var rect))
        {
            return "err unmeasured";
        }
        var screen = viewport.Screen(rect.Location);
        var text = ReadingPlain.BlockText(_reading.Blocks[block]);
        var ch = offset >= 0 && offset < text.Length ? text[offset].ToString() : string.Empty;
        return string.Join(' ',
            "ok",
            "version=" + _position.Version,
            "user=" + _position.UserSequence,
            "visible=" + viewport.Visible(rect),
            "clock=" + _diagClock.ElapsedMilliseconds,
            "block=" + block,
            "offset=" + offset,
            "y=" + rect.Y.ToString("G17", CultureInfo.InvariantCulture),
            "h=" + rect.Height.ToString("G17", CultureInfo.InvariantCulture),
            "x=" + rect.X.ToString("G17", CultureInfo.InvariantCulture),
            "w=" + rect.Width.ToString("G17", CultureInfo.InvariantCulture),
            "screenX=" + screen.X.ToString("G17", CultureInfo.InvariantCulture),
            "screenY=" + screen.Y.ToString("G17", CultureInfo.InvariantCulture),
            "char=" + Escape(ch),
            "text=" + Escape(text));
    }

    private static string Escape(string value) =>
        value.Replace('\\', '/')
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace(' ', '·');
}
#endif
