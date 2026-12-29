using Glancy.View;

namespace Glancy.Reading;

// Global distances between block tops, excluding the document's page padding.
// Only the initial estimates read text. Width changes reuse the compact metrics.
internal sealed class SegmentHeights
{
    private readonly record struct Layout(double Width, double Em, double LineHeight, BodyFace Face);

    private readonly record struct Metrics(double Advance, int Lines, ReadingBlockKind Kind)
    {
        public double Estimate(Layout page)
        {
            var em = page.Em;
            var width = page.Width;
            return Kind switch
            {
                ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode or ReadingBlockKind.Html
                    => em * (.88 * 1.64 * Lines + 2.47),
                ReadingBlockKind.Table => em * (.88 * 2.88 * Lines + .83),
                ReadingBlockKind.Heading => em * (1.86 * Math.Max(Lines, Math.Ceiling(Advance * em * 1.37 / width)) + 1.67),
                ReadingBlockKind.Image => 120 + em,
                _ => Math.Max(Lines, Math.Ceiling(Advance * em / width)) * page.LineHeight + em * .83,
            };
        }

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

            return new Metrics(em, lines, block.Kind);
        }
    }

    private readonly Metrics[] _metrics;
    private readonly bool[] _measured;
    // Complete binary tree. Each internal node sums the heights of its two children.
    private readonly double[] _sums;
    private readonly int _leaves = 1;
    private Layout _page, _requested;
    private bool _frozen;

    public static SegmentHeights? Prepare(ReadingDocument document, CancellationToken token) =>
        SegmentRange.BenefitsFromWindow(document.Blocks.Count, document.SourceText.Length)
            ? new SegmentHeights(document, token) : null;

    public SegmentHeights(ReadingDocument document, CancellationToken token = default)
    {
        _metrics = new Metrics[document.Blocks.Count];
        for (var i = 0; i < _metrics.Length; ++i)
        {
            token.ThrowIfCancellationRequested();
            _metrics[i] = Metrics.Read(document.Blocks[i]);
        }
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
        Apply(_requested);
    }

    public bool SetWidth(double column, double em = 17, double lineHeight = 17 * 1.79, BodyFace face = BodyFace.System)
    {
        if (!double.IsFinite(column) || column <= 0 || !double.IsFinite(em) || em <= 0 ||
            !double.IsFinite(lineHeight) || lineHeight <= 0)
            return false;
        _requested = new Layout(Math.Max(1, column), em, lineHeight, face);
        return !_frozen && Apply(_requested);
    }

    private bool Apply(Layout layout)
    {
        if (layout == _page)
            return false;
        _page = layout;
        MeasuredCount = 0;
        Array.Clear(_measured);
        for (var i = 0; i < _metrics.Length; i++)
            _sums[_leaves + i] = _metrics[i].Estimate(_page);
        for (var node = _leaves - 1; node > 0; node--)
            _sums[node] = _sums[node * 2] + _sums[node * 2 + 1];
        return true;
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
