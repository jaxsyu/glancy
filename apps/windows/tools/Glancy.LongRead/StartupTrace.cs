using System.Diagnostics;
using System.Windows.Media;

namespace Glancy;

// Only linked into the dedicated startup measurement build. Store a bounded
// timeline on the dispatcher. Write once on exit, after all pixel checks.
internal static class StartupTrace
{
    private static readonly Dictionary<string, long> Steps = new(32);

    internal static void Add(string phase)
    {
        if (Steps.TryAdd(phase, Stopwatch.GetTimestamp()) && phase == "commit")
            CompositionTarget.Rendering += Drawing;
    }

    private static void Drawing(object? sender, EventArgs args)
    {
        CompositionTarget.Rendering -= Drawing;
        Add("render");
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

    partial void DiagOnOpeningStep(int id, string stage)
    {
        if (id == 1) StartupTrace.Add(stage);
    }
}
