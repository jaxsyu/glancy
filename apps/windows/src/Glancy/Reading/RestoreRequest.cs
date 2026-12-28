namespace Glancy.Reading;

internal enum Destination { Character, Start, End }
internal enum EndStep { Wait, Move, Visible }

// A queued check belongs to a committed document and a user action, not to
// the transient extent reported when it was enqueued.
internal sealed class RestoreRequest
{
    private readonly int _version;
    private readonly long _user;
    private bool _queued;
    private double _sentMaximum = double.NaN;
    private bool _sentWithTail;

    public RestoreRequest(ReadingPosition position, Destination destination, ReadingAnchor? anchor = null)
    {
        _version = position.Version;
        _user = position.UserSequence;
        Destination = destination;
        Anchor = anchor;
    }

    public Destination Destination { get; }
    public ReadingAnchor? Anchor { get; }
    public int Moves { get; set; }

    public bool TryQueue()
    {
        if (_queued)
        {
            return false;
        }
        _queued = true;
        return true;
    }

    public void CancelCheck() => _queued = false;

    public bool TryEnter(ReadingPosition position, bool alive)
    {
        var queued = _queued;
        _queued = false;
        return queued && alive && position.Version == _version && position.UserSequence == _user
            && (Destination != Destination.End || position.EndTarget == this);
    }

    public EndStep CheckEnd(double offset, double maximum, bool laidOut, bool visible)
    {
        if (!double.IsFinite(offset) || !double.IsFinite(maximum) || maximum < 0)
        {
            return EndStep.Wait;
        }
        if (Math.Abs(offset - maximum) < 0.5)
        {
            // A reflow may shrink the range and then grow back to the same
            // final limit. A reached limit must not suppress that later move.
            if (laidOut && visible || Math.Abs(maximum - _sentMaximum) >= 0.5)
            {
                _sentMaximum = double.NaN;
            }
            return laidOut && visible ? EndStep.Visible : EndStep.Wait;
        }

        // At most one placement per distinct limit. If a transient placement
        // was displaced, allow one last placement once the tail actually exists.
        if (Math.Abs(maximum - _sentMaximum) < 0.5 && (!laidOut || _sentWithTail))
        {
            return EndStep.Wait;
        }
        _sentMaximum = maximum;
        _sentWithTail = laidOut;
        Moves++;
        return EndStep.Move;
    }
}
