namespace Glancy.Reading;

// All measurements are in body ems with y=0 on the text baseline, positive
// downward. A symbol stamp positions a measured glyph at its baseline.
// For a rule the last two coordinates are the vector from start to end.
internal readonly record struct MathMeasure(double Width, double Up, double Down);
internal readonly record struct MathStamp(MathSymbol? Symbol, double X, double Y, double XScale, double YScale,
    double Stroke = 0);

internal sealed class FormulaLayout
{
    internal double Width { get; private set; }
    internal double Up { get; private set; }
    internal double Down { get; private set; }
    internal double Height => Up + Down;
    internal List<MathStamp> Stamps { get; } = [];

    internal static FormulaLayout? Create(MathRow source, bool display, Func<MathSymbol, MathMeasure> measure,
        CancellationToken token = default)
    {
        var box = new Typesetter(measure, token).Arrange(source, 1, display);
        // Allow room for overhangs and apply the same extent and area
        // budgets as the reference at 72 samples per em, before drawing.
        double w = Math.Ceiling(box.Width * 72) + 12, h = Math.Ceiling(box.Height * 72) + 8;
        return box.Stamps.Count > 0 && box.Width > 0 && box.Height > 0 &&
            w <= 16384 && h <= 4096 && w * h <= 2_000_000 ? box : null;
    }

    private void Add(FormulaLayout other, double x, double y)
    {
        foreach (var stamp in other.Stamps)
            Stamps.Add(stamp with { X = x + stamp.X, Y = y + stamp.Y });
        Width = Math.Max(Width, x + other.Width);
        Up = Math.Max(Up, other.Up - y);
        Down = Math.Max(Down, other.Down + y);
    }

    private void Center(FormulaLayout other, double at, double y) => Add(other, at - other.Width / 2, y);

    private void Rule(double x, double y, double toX, double toY, double weight)
    {
        Stamps.Add(new(null, x, y, toX - x, toY - y, weight));
        Up = Math.Max(Up, -Math.Min(y, toY) + weight / 2);
        Down = Math.Max(Down, Math.Max(y, toY) + weight / 2);
        Width = Math.Max(Width, Math.Max(x, toX));
    }

    private sealed class Typesetter(Func<MathSymbol, MathMeasure> measure, CancellationToken token)
    {
        internal FormulaLayout Arrange(Formula item, double size, bool display)
        {
            token.ThrowIfCancellationRequested();
            return item switch
            {
                MathRow row => Line(row, size, display),
                MathSpace space => new() { Width = space.Width * size },
                MathSymbol glyph => Symbol(glyph, size, display),
                MathFraction fraction => Fraction(fraction, size, display),
                MathRoot root => Radical(root, size, display),
                MathFence fence => Bracket(Arrange(fence.Body, size, display), fence.Left, fence.Right, size),
                MathGrid grid => Grid(grid, size),
                MathScripts scripts => Scripts(scripts, size, display),
                MathAccent accent => Accent(accent, size, display),
                _ => throw new ArgumentException(nameof(item)),
            };
        }

        private static MathRole Role(Formula item) => item switch
        {
            MathSymbol glyph => glyph.Role,
            MathScripts scripts => Role(scripts.Body),
            _ => MathRole.Plain
        };

        private static double Gap(MathRole before, MathRole after)
        {
            if (before == MathRole.Open || after is MathRole.Close or MathRole.Punctuation) return 0;
            if (before == MathRole.Relation || after == MathRole.Relation) return .26;
            if (before == MathRole.Binary || after == MathRole.Binary) return .20;
            if (before is MathRole.Operator or MathRole.Integral or MathRole.Punctuation or MathRole.Large or
                MathRole.Limit || after is MathRole.Operator or MathRole.Limit) return .14;
            return 0;
        }

        private FormulaLayout Line(MathRow row, double size, bool display)
        {
            var result = new FormulaLayout();
            double x = 0;
            MathRole? last = null;
            foreach (var item in row.Parts)
            {
                var part = Arrange(item, size, display);
                if (item is MathSpace) { x += part.Width; continue; }
                var role = Role(item);
                if (role == MathRole.Binary && last is null or MathRole.Open or MathRole.Relation or MathRole.Binary)
                    role = MathRole.Plain;
                if (last != null) x += size * Gap(last.Value, role);
                x = Math.Max(0, x);
                result.Add(part, x, 0);
                x += part.Width;
                last = role;
            }
            result.Width = Math.Max(x, result.Width);
            return result;
        }

        private FormulaLayout Symbol(MathSymbol symbol, double size, bool display)
        {
            var m = measure(symbol);
            var scale = symbol.Role switch
            {
                MathRole.Integral => display ? 1.66 : 1.15,
                MathRole.Large => display ? 1.38 : 1.0,
                _ => 1.0
            } * size;
            return Glyph(symbol, m, scale, scale);
        }

        private static FormulaLayout Glyph(MathSymbol symbol, MathMeasure metrics, double sx, double sy)
        {
            var b = new FormulaLayout { Width = metrics.Width * sx, Up = metrics.Up * sy, Down = metrics.Down * sy };
            b.Stamps.Add(new(symbol, 0, 0, sx, sy));
            return b;
        }

        private static double Small(double size) => Math.Max(.45, size * .72);

        private FormulaLayout Scripts(MathScripts scripts, double size, bool display)
        {
            var body = Arrange(scripts.Body, size, display);
            var sub = scripts.Below == null ? null : Arrange(scripts.Below, Small(size), false);
            var sup = scripts.Above == null ? null : Arrange(scripts.Above, Small(size), false);
            var role = Role(scripts.Body);
            var result = new FormulaLayout();
            if (display && role is MathRole.Large or MathRole.Limit)
            {
                double center = Math.Max(body.Width, Math.Max(sup?.Width ?? 0, sub?.Width ?? 0)) / 2;
                result.Center(body, center, 0);
                if (sup != null) result.Center(sup, center, -body.Up - .12 * size - sup.Down);
                if (sub != null) result.Center(sub, center, body.Down + .12 * size + sub.Up);
                return result;
            }
            result.Add(body, 0, 0);
            double x = body.Width + .03 * size;
            double above = Math.Max(.44 * size, body.Up - .27 * size);
            double below = Math.Max(.24 * size, body.Down + .14 * size);
            if (sup != null && sub != null)
                below = Math.Max(below, sub.Up + sup.Down + .13 * size - above);
            if (sup != null) result.Add(sup, x, -above);
            if (sub != null)
                result.Add(sub, role == MathRole.Integral ? Math.Max(0, x - .13 * size) : x, below);
            return result;
        }

        private FormulaLayout Fraction(MathFraction fraction, double size, bool display)
        {
            double child = display ? size : Math.Max(.48, size * .81);
            var top = Arrange(fraction.Top, child, false);
            var bottom = Arrange(fraction.Bottom, child, false);
            var result = new FormulaLayout();
            double width = Math.Max(top.Width, bottom.Width) + .30 * size;
            double axis = -.25 * size, gap = (display ? .20 : .15) * size;
            result.Center(top, width / 2, axis - gap - top.Down);
            result.Center(bottom, width / 2, axis + gap + bottom.Up);
            if (fraction.Bar) result.Rule(.05 * size, axis, width - .05 * size, axis, .053 * size);
            result.Width = width;
            return result;
        }

        private FormulaLayout Radical(MathRoot root, double size, bool display)
        {
            var body = Arrange(root.Radicand, size, display);
            var result = new FormulaLayout();
            double y = -Math.Max(.62 * size, body.Up) - .12 * size, d = body.Down + .06 * size;
            double x = 0;
            if (root.Index != null)
            {
                var index = Arrange(root.Index, Math.Max(.42, size * .56), false);
                x = Math.Max(0, index.Width - .30 * size);
                result.Add(index, 0, y * .64 - index.Down);
            }
            result.Add(body, x + .82 * size, 0);
            var join = d - .38 * size;
            result.Rule(x, join + .06 * size, x + .17 * size, join, .05 * size);
            result.Rule(x + .15 * size, join, x + .36 * size, d, .085 * size);
            result.Rule(x + .35 * size, d, x + .74 * size, y - .012 * size, .052 * size);
            result.Rule(x + .72 * size, y, result.Width + .06 * size, y, .05 * size);
            return result;
        }

        private FormulaLayout Bracket(FormulaLayout body, string left, string right, double size)
        {
            var result = new FormulaLayout();
            double center = (body.Down - body.Up) / 2;
            if (left != "") Side(left, MathRole.Open);
            result.Add(body, result.Width + (left == "" ? 0 : .09 * size), 0);
            if (right != "")
            {
                result.Width += .09 * size;
                Side(right, MathRole.Close);
            }
            return result;

            void Side(string text, MathRole kind)
            {
                var symbol = new MathSymbol(text, kind);
                var m = measure(symbol);
                double height = Math.Max(size, (body.Height + .15 * size) / Math.Max(.1, m.Up + m.Down));
                double width = Math.Min(1.85 * size, Math.Sqrt(size * height));
                var mark = Glyph(symbol, m, width, height);
                result.Add(mark, result.Width, center + (mark.Up - mark.Down) / 2);
            }
        }

        private FormulaLayout Grid(MathGrid matrix, double size)
        {
            bool aligned = matrix.Name == "aligned", cases = matrix.Name == "cases";
            int count = matrix.Rows.Count, cols = matrix.Rows.Max(r => r.Count);
            var cells = new FormulaLayout[count, cols];
            var widths = new double[cols];
            var ascents = new double[count];
            var descents = new double[count];
            for (int r = 0; r < count; ++r)
            {
                ascents[r] = .70 * size;
                descents[r] = .18 * size;
                for (int c = 0; c < matrix.Rows[r].Count; ++c)
                {
                    var cell = cells[r, c] = Arrange(matrix.Rows[r][c], size, aligned);
                    widths[c] = Math.Max(cell.Width, widths[c]);
                    ascents[r] = Math.Max(cell.Up, ascents[r]);
                    descents[r] = Math.Max(cell.Down, descents[r]);
                }
            }
            var box = new FormulaLayout();
            double gap = .38 * size;
            double height = ascents.Sum() + descents.Sum() + (count - 1) * gap;
            box.Up = height / 2 + size * .25;
            box.Down = height - box.Up;
            double y = -box.Up;
            for (int r = 0; r < count; ++r)
            {
                double x = 0;
                y += ascents[r];
                for (int c = 0; c < cols; ++c)
                {
                    if (cells[r, c] is { } cell)
                    {
                        double slack = widths[c] - cell.Width;
                        double dx = aligned ? c % 2 == 0 ? slack : 0 : cases ? 0 : slack / 2;
                        box.Add(cell, x + dx, y);
                    }
                    x += widths[c] + (aligned && c % 2 == 0 ? .23 : .92) * size;
                }
                y += descents[r] + gap;
            }
            return matrix.Name switch
            {
                "cases" => Bracket(box, "{", "", size),
                "bmatrix" => Bracket(box, "[", "]", size),
                "Bmatrix" => Bracket(box, "{", "}", size),
                "pmatrix" => Bracket(box, "(", ")", size),
                "vmatrix" => Bracket(box, "|", "|", size),
                "Vmatrix" => Bracket(box, "‖", "‖", size),
                _ => box
            };
        }

        private FormulaLayout Accent(MathAccent accent, double size, bool display)
        {
            var body = Arrange(accent.Body, size, display);
            var box = new FormulaLayout();
            double w = Math.Max(.48 * size, body.Width);
            box.Center(body, w / 2, 0);
            double y = -body.Up - .12 * size, t = .052 * size;
            switch (accent.Kind)
            {
                case "underline":
                    y = body.Down + .12 * size;
                    box.Rule(0, y, w, y, t);
                    break;
                case "vec" or "overrightarrow":
                    y -= .06 * size;
                    box.Rule(0, y, w, y, t);
                    box.Rule(w - .17 * size, y - .10 * size, w, y, t);
                    box.Rule(w - .17 * size, y + .10 * size, w, y, t);
                    break;
                case "hat" or "widehat":
                    box.Rule(0, y, w / 2, y - .15 * size, t);
                    box.Rule(w / 2, y - .15 * size, w, y, t);
                    break;
                case "tilde" or "widetilde":
                    var symbol = new MathSymbol("∼");
                    var m = measure(symbol);
                    var wave = Glyph(symbol, m, w / Math.Max(.1, m.Width), .95 * size);
                    box.Center(wave, w / 2, y - wave.Down);
                    break;
                case "dot" or "ddot":
                    int n = accent.Kind == "dot" ? 1 : 2;
                    for (int i = 0; i < n; ++i)
                    {
                        double center = w / 2 + (i - (n - 1) * .5) * .22 * size;
                        box.Rule(center - t, y - t, center + t, y - t, 2 * t);
                    }
                    break;
                default: box.Rule(0, y, w, y, t); break;
            }
            box.Width = w;
            return box;
        }
    }
}
