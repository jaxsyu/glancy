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
    private long _firstReadableMs = -1;
    private string _lastMatch = string.Empty;
    private CancellationTokenSource? _diagCts;

    internal void StartDiagnostics()
    {
        _diagCts = new CancellationTokenSource();
        var name = "glancy-w31-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        TitleLabel.ToolTip = name;
        _ = Task.Run(() => DiagLoop(name, _diagCts.Token));
    }

    partial void DiagOnPresented()
    {
        if (_firstReadableMs < 0)
        {
            _firstReadableMs = _diagClock.ElapsedMilliseconds;
        }
    }

    partial void DiagOnMatch(string kind, string reason)
    {
        _lastMatch = kind + " " + reason;
    }

    private void DiagLoop(string name, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    var reply = Dispatcher.Invoke(() => DiagCommand(line));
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
            "anchor" => DiagAnchor(),
            "map" => DiagMap(),
            "feedback" => "ok text=" + Escape(FeedbackText.Text) + " visible=" + (FeedbackBar.Visibility == Visibility.Visible),
            "char" => parts.Length == 2 ? DiagChar(parts[1]) : "err",
            _ => "err unknown",
        };
    }

    private string DiagMetrics()
    {
        var viewer = FindScrollViewer();
        var source = PresentationSource.FromVisual(this);
        var dpi = source?.CompositionTarget?.TransformToDevice.M11 * 96 ?? 96;
        var remain = viewer is null ? -1 : viewer.ExtentHeight - viewer.ViewportHeight - viewer.VerticalOffset;
        return string.Join(' ',
            "ok",
            "version=" + _contentVersion,
            "blocks=" + (_reading?.Blocks.Count ?? 0),
            "path=" + Escape(_documentPath ?? string.Empty),
            "extent=" + (viewer?.ExtentHeight ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "viewport=" + (viewer?.ViewportHeight ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "offset=" + (viewer?.VerticalOffset ?? -1).ToString("G17", CultureInfo.InvariantCulture),
            "scrollable=" + (viewer is null ? -1 : Math.Max(0, viewer.ExtentHeight - viewer.ViewportHeight)).ToString("G17", CultureInfo.InvariantCulture),
            "remain=" + remain.ToString("G17", CultureInfo.InvariantCulture),
            "dpi=" + dpi.ToString("G17", CultureInfo.InvariantCulture),
            "line=" + ReadingTheme.BodyLineHeight.ToString("G17", CultureInfo.InvariantCulture),
            "width=" + ReaderView.Width.ToString("G17", CultureInfo.InvariantCulture),
            "host=" + ReaderHost.ActualWidth.ToString("G17", CultureInfo.InvariantCulture),
            "firstMs=" + _firstReadableMs.ToString(CultureInfo.InvariantCulture),
            "endIntent=" + _endIntent,
            "match=" + Escape(_lastMatch),
            "clock=" + _diagClock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
    }

    private string DiagAnchor()
    {
        if (_lastValid is null)
        {
            return "ok missing=1";
        }

        var a = _lastValid;
        return string.Join(' ',
            "ok",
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
        if (selection is null || selection.IsEmpty)
        {
            return "ok empty=1 mapped=";
        }

        SelectionCopy.TryMap(selection.Start, out var start);
        SelectionCopy.TryMap(selection.End, out var end, isEnd: true);
        var mapped = SelectionCopy.FromSelection(_reading, selection);
        return string.Join(' ',
            "ok",
            "empty=0",
            "owner=" + (_selectionOwner == ReaderView ? "main" : "local"),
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

        var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
        var screen = ReaderView.PointToScreen(new Point(rect.X, rect.Y));
        var text = ReadingPlain.BlockText(_reading.Blocks[block]);
        var ch = offset >= 0 && offset < text.Length ? text[offset].ToString() : string.Empty;
        return string.Join(' ',
            "ok",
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
