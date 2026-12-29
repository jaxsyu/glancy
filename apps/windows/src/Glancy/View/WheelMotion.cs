namespace Glancy.View;

// WPF can invalidate arrange between two precision-wheel messages. While the
// same scroll client still reports its old offset, integrate from our target.
internal sealed class WheelMotion
{
    private object? _client;
    private double _origin;
    private double _target;

    internal double Next(object client, bool arranged, double offset, double maximum, double delta)
    {
        var start = !arranged && ReferenceEquals(client, _client) && offset == _origin ? _target : offset;
        _client = client;
        _origin = offset;
        return _target = Math.Clamp(start + delta, 0, Math.Max(0, maximum));
    }

    internal void Reset() => _client = null;
}
