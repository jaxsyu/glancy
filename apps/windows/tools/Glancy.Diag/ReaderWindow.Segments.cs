using System.Globalization;
using System.Windows;
using Glancy.Reading;
using Glancy.View;

namespace Glancy;

public partial class ReaderWindow
{
    private sealed partial class SegmentState
    {
        public double Requested = double.NaN, RequestedMax = double.NaN;
        public int Peak, Changes, Retired;
        public long ReleaseMs = -1, InputMs = -1;
        public bool? TailAtRelease;
    }

    partial void DiagSegmentInput(SegmentState state) => state.InputMs = _diagClock.ElapsedMilliseconds;

    partial void DiagSegmentRelease(SegmentState state)
    {
        state.ReleaseMs = _diagClock.ElapsedMilliseconds;
        state.TailAtRelease = ObserveTail(Viewport(), out _);
    }

    partial void DiagSegmentRequest(SegmentState state, double value, double maximum)
    {
        state.Requested = value;
        state.RequestedMax = maximum;
    }

    partial void DiagSegmentMount(SegmentState state, SegmentRange old, SegmentRange next)
    {
        state.Peak = Math.Max(state.Peak, next.Count);
        if (old.Count == 0)
            return;
        state.Retired += old.Count - Math.Max(0, Math.Min(old.Limit, next.Limit) - Math.Max(old.First, next.First));
        state.Changes++;
    }

    private bool? ObserveTail(ReadingViewport? v, out Rect rect)
    {
        var tail = TailVisible(v, out rect);
        if (_segments.Range.Count == 0 || _segments.Range.Limit != _reading?.Blocks.Count)
            return false;
        return v == null || rect.IsEmpty ? null : tail;
    }

    private string SegmentMetrics()
    {
        if (_globalBar is not { } bar || _segments == null)
            return string.Empty;
        var s = _segments;
        var h = s.Heights;
        var visible = ObserveTail(Viewport(), out var rect)?.ToString() ?? "unknown";
        var mounted = s.Range.Count > 0 && s.Range.Limit == _reading?.Blocks.Count;
        return string.Create(CultureInfo.InvariantCulture,
            $" segmented=1 first={s.Range.First} limit={s.Range.Limit} mounted={s.Range.Count} peak={s.Peak}" +
            $" changes={s.Changes} retired={s.Retired} pinned={s.Pinned} tracking={s.Tracking}" +
            $" measured={h.MeasuredCount} estimatedTotal={h.Total} estimatedOffset={s.Estimate}" +
            $" globalOffset={bar.Value} globalMax={bar.Maximum} requested={s.Requested} requestedMax={s.RequestedMax}" +
            $" targetBlock={s.Target.Block} fraction={s.Target.Fraction} inputMs={s.InputMs} releaseMs={s.ReleaseMs}" +
            $" tailAtRelease={s.TailAtRelease?.ToString() ?? "unknown"} tailMounted={mounted}" +
            $" tailVisible={visible} tailY={(rect.IsEmpty ? double.NaN : rect.Top)}");
    }
}
