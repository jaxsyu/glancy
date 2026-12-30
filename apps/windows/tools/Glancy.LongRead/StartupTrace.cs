using System.Diagnostics;
using System.Windows.Media;

namespace Glancy;

// Only linked into the dedicated startup measurement build. Store a bounded
// timeline on the dispatcher. Write once on exit, after all pixel checks.
internal static class StartupTrace
{
    private static readonly Dictionary<string, long> Steps = new(48);
    private static bool _drawn;

    internal static void Add(string phase)
    {
        if (_drawn) return;
        if (Steps.TryAdd(phase, Stopwatch.GetTimestamp()) && phase == "commit")
            CompositionTarget.Rendering += Drawing;
    }

    private static void Drawing(object? sender, EventArgs args)
    {
        CompositionTarget.Rendering -= Drawing;
        Add("render");
        _drawn = true;
    }

    internal static void Report()
    {
        CompositionTarget.Rendering -= Drawing;
        if (Console.IsOutputRedirected)
            foreach (var (name, tick) in Steps)
                Console.WriteLine(FormattableString.Invariant($"{name} {tick}"));
    }
}

internal static partial class ReaderLaunch
{
    static partial void TraceStartup(string phase) => StartupTrace.Add(phase);
}

public partial class App
{
    static partial void TraceStartup(string phase) => StartupTrace.Add(phase);
    static partial void ReportStartup() => StartupTrace.Report();
}

public partial class ReaderWindow
{
    static partial void TraceStartup(string phase) => StartupTrace.Add(phase);

    protected override void OnSourceInitialized(EventArgs e)
    {
        StartupTrace.Add("source");
        base.OnSourceInitialized(e);
        StartupTrace.Add("sourceReady");
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size availableSize)
    {
        bool paper = _hasDocument;
        StartupTrace.Add(paper ? "paperMeasure" : "shellMeasure");
        var result = base.MeasureOverride(availableSize);
        StartupTrace.Add(paper ? "paperMeasured" : "shellMeasured");
        return result;
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size finalSize)
    {
        bool paper = _hasDocument;
        StartupTrace.Add(paper ? "paperArrange" : "shellArrange");
        var result = base.ArrangeOverride(finalSize);
        StartupTrace.Add(paper ? "paperArranged" : "shellArranged");
        return result;
    }

    partial void DiagOnQueue() => StartupTrace.Add("restoreQueued");
    partial void DiagOnFinish() => StartupTrace.Add("restored");

    partial void DiagOnOpeningStep(int id, string stage)
    {
        if (id == 1) StartupTrace.Add(stage);
    }
}
