namespace Glancy.Reading;

// A request may finish after the reader has moved. Its content may still
// commit, but neither a cached position nor a queued correction may survive.
internal sealed class ReadingPosition
{
    public int Version { get; private set; }
    public long UserSequence { get; private set; }
    public ReadingAnchor? Cached { get; private set; }
    public ReadingAnchor? ResizeOrigin { get; private set; }
    public ReadingAnchor? HeadingTarget { get; private set; }
    public RestoreRequest? EndTarget { get; private set; }
    public bool FollowEnd => EndTarget is not null;
    private bool _dragging;
    private bool _requestedEnd;

    public static double ReadingLine(double height) => height * .25;

    // When the reading line is inside a placeholder, try the first visible
    // line below it. Only a live character hit can then become an anchor.
    public static double? BelowPicture(double height, double top, double bottom, double lineHeight)
    {
        double y = ReadingLine(height);
        return top <= y && y < bottom && lineHeight > 0 && bottom + lineHeight <= height
            ? bottom + lineHeight : null;
    }

    public void Intervene()
    {
        UserSequence++;
        Cached = ResizeOrigin = HeadingTarget = null;
        EndTarget = null;
        _dragging = _requestedEnd = false;
    }

    public void Store(ReadingAnchor? hit, long sequence)
    {
        if (sequence == UserSequence && hit?.ContentVersion == Version)
        {
            Cached = hit;
        }
    }

    public void Moved(bool external = false)
    {
        Cached = null;
        if (external && !_dragging && (ResizeOrigin is not null || HeadingTarget is not null || FollowEnd))
        {
            Intervene();
        }
    }

    // A chapter jump requests the heading itself, even if a later idle
    // capture finds a paragraph whose line breaks change with the sidebar.
    public void FollowHeading(ReadingAnchor heading)
    {
        if (heading.ContentVersion == Version && heading is { Kind: ReadingBlockKind.Heading, CharOffset: 0 })
            HeadingTarget = heading;
    }

    public ReadingAnchor? BeforeResize(ReadingAnchor? live) =>
        ResizeOrigin ??= HeadingTarget ?? Cached ?? Current(live);

    public ReadingAnchor? Commit(bool samePath, ReadingAnchor? live, RestoreRequest? pending = null) =>
        Commit(samePath, live, pending, out _);

    public ReadingAnchor? Commit(bool samePath, ReadingAnchor? live, RestoreRequest? pending, out double? progress)
    {
        progress = samePath && pending is { Destination: Destination.Progress } && pending.IsCurrent(this)
            ? pending.Fraction : null;
        // Until the reader intervenes, a temporary clamped view during reflow
        // must not replace the still-pending character on a second reload.
        var active = pending is { Anchor: { } anchor } && pending.IsCurrent(this) ? anchor : null;
        var target = samePath && progress == null ? Current(active ?? live) : null;
        Version++;
        Cached = ResizeOrigin = HeadingTarget = null;
        _dragging = _requestedEnd = false;
        EndTarget = samePath && FollowEnd ? new RestoreRequest(this, Destination.End) : null;
        return target;
    }

    private ReadingAnchor? Current(ReadingAnchor? live) =>
        live?.ContentVersion == Version ? live : Cached;

    // Initial placement may span the document. After a new measurement
    // allow at most one adjustment, no larger than one viewport.
    public static double? NextOffset(int moves, double current, double maximum, double height, double delta)
    {
        if (moves >= 2 || !double.IsFinite(delta) || !double.IsFinite(current)
            || !double.IsFinite(maximum) || maximum <= 0 || !double.IsFinite(height) || height <= 0
            || (moves == 1 && Math.Abs(delta) > height))
        {
            return null;
        }
        var offset = Math.Clamp(current + delta, 0, maximum);
        return Math.Abs(offset - current) < 0.5 ? null : offset;
    }

    public void BeginVerticalDrag()
    {
        Intervene();
        _dragging = true;
    }

    public void TrackVerticalDrag(double requested, double maximum)
    {
        if (_dragging)
        {
            // Record against the range at the time of the command, not the
            // potentially larger one observed after the next arrange pass.
            _requestedEnd = maximum > 0 && requested >= maximum;
        }
    }

    public void EndVerticalDrag(bool canceled)
    {
        if (_dragging && !canceled && _requestedEnd)
            RequestEnd();
        else
            EndTarget = null;
        _dragging = _requestedEnd = false;
    }

    public RestoreRequest RequestEnd() => EndTarget = new RestoreRequest(this, Destination.End);
}
