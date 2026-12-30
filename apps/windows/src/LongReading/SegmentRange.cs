namespace Glancy.Reading;

// The viewport starts at (Block, Fraction) in the height index. This is a
// navigation address only, never a character anchor or evidence of visibility.
internal readonly record struct SegmentTarget(int Block, double Fraction)
{
    public static SegmentTarget At(SegmentHeights heights, double distance)
    {
        var block = heights.Find(distance);
        return block < 0 ? new SegmentTarget(-1, 0) : new SegmentTarget(block,
            Math.Clamp((distance - heights.Top(block)) / heights.Height(block), 0, 1));
    }
}

internal readonly record struct SegmentRange(int First, int Limit)
{
    public const int SideLimit = 48;

    // Small files fit in a single native document. Keep a margin above a full
    // window unless the text alone already exceeds 64 Ki UTF-16 code units.
    public static bool BenefitsFromWindow(int blocks, int characters) =>
        blocks >= 4 * SideLimit || (blocks >= 2 * SideLimit && characters >= 64 * 1024);
    public int Count => Limit - First;
    public bool Contains(int index) => First <= index && index < Limit;
    public bool ShowsEnd(int total, bool atMaximum, bool lastVisible) =>
        Count > 0 && Limit == total && atMaximum && lastVisible;

    // Hysteresis: grow to four pages of spare content on each side, but
    // don't slide the interval again until the reader is within 1.5 pages.
    public static SegmentRange Around(SegmentHeights heights, int total, int center, double viewport)
    {
        if (total == 0)
            return default;
        center = Math.Clamp(center, 0, total - 1);
        int first = center, limit = center + 1;
        var top = heights.Top(center);
        var bottom = top + heights.Height(center);
        // Do not exhaust the viewport's allowance on hidden rows.
        int before = 0, after = 0;
        while (first > 0 && before < SideLimit && (before < 6 || top - heights.Top(first) < 4 * viewport))
            if (heights.Height(--first) > 0) before++;
        while (limit < total && after < SideLimit && (after < 6 || heights.Top(limit) - bottom < 5 * viewport))
            if (heights.Height(limit++) > 0) after++;
        return new SegmentRange(first, limit);
    }

    public SegmentRange ForNavigation(SegmentHeights heights, int total, int index, double viewport)
    {
        // An offscreen hit can already belong to the local document but
        // have too little leading/trailing text to reach the requested Y.
        // Use the same spare distance as scrolling, ignoring hidden rows.
        if (Contains(index) &&
            (First == 0 || heights.Top(index) - heights.Top(First) >= 1.5 * viewport) &&
            (Limit == total || heights.Top(Limit) - heights.Top(index + 1) >= 1.5 * viewport))
            return this;
        return Around(heights, total, index, viewport);
    }

    public bool NearEdge(int total, double offset, double maximum, double viewport) =>
        (First > 0 && offset < 1.5 * viewport) ||
        (Limit < total && maximum - offset < 1.5 * viewport);

    public SegmentRange Retain(SegmentRange current, bool pinned) => !pinned ? this :
        new SegmentRange(Math.Min(First, current.First), Math.Max(Limit, current.Limit));
}
