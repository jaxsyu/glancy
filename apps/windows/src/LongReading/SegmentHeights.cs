using Glancy.View;

namespace Glancy.Reading;

// Global distances between block tops, excluding the document's page padding.
// Only the initial estimates read text. Width changes reuse the compact metrics.
internal sealed class SegmentHeights
{
    private readonly record struct Layout(double Width, double Em, double LineHeight, BodyFace Face);

    private readonly record struct Metrics(double Advance, int Lines, ReadingBlockKind Kind, int InitialHeight = 0, int ExtraLinesBefore = 0)
    {
        public double Estimate(Layout page) =>
            ContentHeight(page) + ReadingBlock.ExtraGap(ExtraLinesBefore, page.LineHeight);

        private double ContentHeight(Layout page)
        {
            var em = page.Em;
            var width = page.Width;
            if (InitialHeight > 0) return InitialHeight + em * .83;
            return Kind switch
            {
                ReadingBlockKind.FencedCode or ReadingBlockKind.IndentedCode
                    => 39 + 15 + em * (.88 * 1.64 * Lines + .83),
                ReadingBlockKind.Html => 12 + 16 + em * (.88 * 1.64 * Lines + .83),
                ReadingBlockKind.Table => em * (.88 * 2.88 * Lines + .83),
                ReadingBlockKind.Heading => em * (1.86 * Math.Max(Lines, Math.Ceiling(Advance * em * 1.37 / width)) + 1.67),
                ReadingBlockKind.Image => 120 + em,
                _ => Math.Max(Lines, Math.Ceiling(Advance * em / width)) * page.LineHeight + em * .83,
            };
        }

        public static Metrics Read(ReadingBlock block)
        {
            // Match the space actually reserved before the near-screen
            // drawing arrives. A large graph is not a page of code.
            if (DiagramSvg.IsDiagram(block)) return new(0, 0, block.Kind, 212);
            if (block.Kind == ReadingBlockKind.Formula || FormulaMarkup.Source(block) != null)
                return new(0, 0, block.Kind, 72);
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
    private readonly List<(int Index, Disclosure Owner)>? _folds;
    private readonly bool[]? _hidden;
    private readonly bool[] _measured;
    // Complete binary tree. Each internal node sums the heights of its two children.
    private readonly double[] _sums;
    private readonly int _leaves = 1;
    private Layout _page, _requested;
    private bool _frozen;
    private HtmlFolds? _pendingFolds;

    public static SegmentHeights? Prepare(ReadingDocument document, CancellationToken token) =>
        SegmentRange.BenefitsFromWindow(document.Blocks.Count, document.SourceText.Length)
            ? new SegmentHeights(document, token) : null;

    public SegmentHeights(ReadingDocument document, CancellationToken token = default)
    {
        _metrics = new Metrics[document.Blocks.Count];
        for (var i = 0; i < _metrics.Length; ++i)
        {
            token.ThrowIfCancellationRequested();
            var block = document.Blocks[i];
            _metrics[i] = Metrics.Read(block) with { ExtraLinesBefore = block.ExtraLinesBefore };
            if (block.Html?.Owner is { } group)
                (_folds ??= []).Add((i, group));
        }
        _measured = new bool[_metrics.Length];
        if (_folds != null)
        {
            _hidden = new bool[_metrics.Length];
            foreach (var (i, owner) in _folds) _hidden[i] = owner.InitiallyHidden;
        }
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

    // A folded body has no scroll distance. Keep its source indices so
    // search and selection can continue to address the immutable document.
    public void ApplyFolds(HtmlFolds folds)
    {
        if (_folds == null) return;
        if (_frozen) { _pendingFolds = folds; return; }
        foreach (var (i, owner) in _folds)
        {
            var hide = folds.Hidden(owner);
            if (_hidden![i] == hide) continue;
            _hidden[i] = hide;
            if (_measured[i]) MeasuredCount--;
            _measured[i] = false;
            Update(_leaves + i, hide ? 0 : _metrics[i].Estimate(_page));
        }
    }

    public void Freeze() => _frozen = true;

    public void Thaw()
    {
        _frozen = false;
        Apply(_requested);
        if (_pendingFolds is { } folds)
        {
            _pendingFolds = null;
            ApplyFolds(folds);
        }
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
            _sums[_leaves + i] = _hidden?[i] == true ? 0 : _metrics[i].Estimate(_page);
        for (var node = _leaves - 1; node > 0; node--)
            _sums[node] = _sums[node * 2] + _sums[node * 2 + 1];
        return true;
    }

    // Each estimate includes its own leading gap. A live WPF text or
    // object top is below that gap, even on the first mounted block.
    public double LayoutTop(int index, double contentTop, double lineHeight) =>
        contentTop - ReadingBlock.ExtraGap(_metrics[index].ExtraLinesBefore, lineHeight);

    public bool Measure(int index, double height)
    {
        if (_frozen || (uint)index >= (uint)_metrics.Length || _hidden?[index] == true || !double.IsFinite(height) || height <= 0)
            return false;
        var node = _leaves + index;
        if (_measured[index] && Math.Abs(_sums[node] - height) < 0.01)
            return false;

        if (!_measured[index])
            MeasuredCount++;
        _measured[index] = true;
        Update(node, height);
        return true;
    }

    private void Update(int node, double height)
    {
        _sums[node] = height;
        while ((node /= 2) > 0)
            _sums[node] = _sums[node * 2] + _sums[node * 2 + 1];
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
        int index = Math.Min(node - _leaves, _metrics.Length - 1);
        while (index > 0 && _hidden?[index] == true) --index;
        return index;
    }
}
