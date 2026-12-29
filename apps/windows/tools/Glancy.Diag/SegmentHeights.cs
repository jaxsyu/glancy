namespace Glancy.Reading;

// Global distances between block tops, excluding the document's page padding.
// Only the initial estimates read text. Width changes reuse the compact metrics.
internal sealed class SegmentHeights
{
    private readonly record struct Metrics(double Advance, int Lines, double LineHeight, double Spacing)
    {
        public double Estimate(double width) =>
            Math.Max(Lines, Math.Ceiling(Advance / width)) * LineHeight + Spacing;

        public static Metrics Read(ReadingBlock block)
        {
            var lines = 1;
            double em = 0;
            foreach (var ch in ReadingPlain.BlockText(block))
            {
                if (ch == '\n')
                    lines++;
                else if (!char.IsLowSurrogate(ch))
                    em += ch < 128 ? 0.5 : 1;
            }

            // Approximate the current typography without controls. Code and tables
            // overflow horizontally, so their explicit lines determine the estimate.
            return block.Kind switch
            {
                ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html
                    => new Metrics(0, lines, 24.53, 42),
                ReadingBlockKind.Table => new Metrics(0, lines, 23.94, 34),
                ReadingBlockKind.Heading => new Metrics(em * 23, lines, 31, 28),
                ReadingBlockKind.Image => new Metrics(0, 1, 120, 16),
                _ => new Metrics(em * 17, lines, 30.43, 14.11),
            };
        }
    }

    private readonly Metrics[] _metrics;
    private readonly bool[] _measured;
    // Complete binary tree. Each internal node sums the heights of its two children.
    private readonly double[] _sums;
    private readonly int _leaves = 1;
    private double _width;
    private double _requestedWidth;
    private bool _frozen;

    public SegmentHeights(ReadingDocument document)
    {
        _metrics = document.Blocks.Select(Metrics.Read).ToArray();
        _measured = new bool[_metrics.Length];
        while (_leaves < _metrics.Length)
            _leaves *= 2;
        _sums = new double[2 * _leaves];
        SetWidth(704);
    }

    public int MeasuredCount { get; private set; }
    public double Total => _sums[1];
    public bool IsMeasured(int index) => _measured[index];

    public double Height(int index) => (uint)index < (uint)_metrics.Length
        ? _sums[_leaves + index] : throw new ArgumentOutOfRangeException(nameof(index));

    public void Freeze() => _frozen = true;

    public void Thaw()
    {
        _frozen = false;
        SetWidth(_requestedWidth);
    }

    public void SetWidth(double column)
    {
        if (!double.IsFinite(column) || column <= 0)
            return;
        _requestedWidth = Math.Max(1, column);
        if (_frozen || _requestedWidth == _width)
            return;

        _width = _requestedWidth;
        MeasuredCount = 0;
        Array.Clear(_measured);
        for (var i = 0; i < _metrics.Length; i++)
            _sums[_leaves + i] = _metrics[i].Estimate(_width);
        for (var node = _leaves - 1; node > 0; node--)
            _sums[node] = _sums[node * 2] + _sums[node * 2 + 1];
    }

    public bool Measure(int index, double height)
    {
        if (_frozen || (uint)index >= (uint)_metrics.Length || !double.IsFinite(height) || height <= 0)
            return false;
        var node = _leaves + index;
        if (_measured[index] && Math.Abs(_sums[node] - height) < 0.01)
            return false;

        if (!_measured[index])
            MeasuredCount++;
        _measured[index] = true;
        _sums[node] = height;
        while ((node /= 2) > 0)
            _sums[node] = _sums[node * 2] + _sums[node * 2 + 1];
        return true;
    }

    // Descend in the same order as Find so a fractional Top(i) maps back to i.
    public double Top(int index)
    {
        if ((uint)index > (uint)_metrics.Length)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (index == _metrics.Length)
            return Total;

        var node = 1;
        double top = 0;
        for (var bit = _leaves / 2; bit > 0; bit /= 2)
        {
            node *= 2;
            if ((index & bit) != 0)
                top += _sums[node++];
        }
        return top;
    }

    public int Find(double distance)
    {
        if (_metrics.Length == 0)
            return -1;
        var node = 1;
        double top = 0;
        while (node < _leaves)
        {
            node *= 2;
            var middle = top + _sums[node];
            if (distance >= middle)
            {
                top = middle;
                node++;
            }
        }
        return Math.Min(node - _leaves, _metrics.Length - 1);
    }
}
