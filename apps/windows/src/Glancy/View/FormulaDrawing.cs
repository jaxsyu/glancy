using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Glancy.Reading;

namespace Glancy.View;

// The geometry is frozen on the layout worker. It has no embedded font,
// foreground or bitmap, so the same outline survives theme and DPI changes.
internal sealed record FormulaDrawing(Geometry Ink, double Width, double Height, double Baseline, int Cost)
{
    private const double Em = 72;
    private sealed record Glyph(Geometry Shape, double Origin, MathMeasure Measure);

    internal static FormulaDrawing? Create(string tex, bool display, CancellationToken token = default)
    {
        if (FormulaSyntax.Parse(tex) is not { } source) return null;
        Dictionary<MathSymbol, Glyph> glyphs = [];
        MathMeasure Measure(MathSymbol symbol)
        {
            if (!glyphs.TryGetValue(symbol, out var glyph))
            {
                token.ThrowIfCancellationRequested();
                glyphs[symbol] = glyph = Outline(symbol);
            }
            return glyph.Measure;
        }

        var box = FormulaLayout.Create(source, display, Measure, token);
        if (box == null) return null;
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        var strokes = new StreamGeometry { FillRule = FillRule.Nonzero };
        bool hasStrokes = false;
        using (var context = strokes.Open())
        {
            foreach (var stamp in box.Stamps)
            {
                token.ThrowIfCancellationRequested();
                double x = stamp.X * Em + 6, y = (stamp.Y + box.Up) * Em + 4;
                if (stamp.Symbol is { } symbol)
                {
                    var glyph = glyphs[symbol];
                    var instance = new GeometryGroup
                    {
                        Transform = new MatrixTransform(stamp.XScale, 0, 0, stamp.YScale,
                            x - glyph.Origin * stamp.XScale, y)
                    };
                    instance.Children.Add(glyph.Shape);
                    group.Children.Add(instance);
                }
                else
                {
                    hasStrokes = true;
                    // Draw each rule as a filled strip, including diagonals.
                    var start = new Point(x, y);
                    var advance = new Vector(stamp.XScale * Em, stamp.YScale * Em);
                    if (advance.Length == 0) continue;
                    var half = new Vector(-advance.Y, advance.X) * (.5 * stamp.Stroke * Em / advance.Length);
                    context.BeginFigure(start - half, true, true);
                    context.LineTo(start + advance - half, true, false);
                    context.LineTo(start + advance + half, true, false);
                    context.LineTo(start + half, true, false);
                }
            }
        }
        if (hasStrokes) group.Children.Add(strokes);
        group.Freeze();
        var bounds = group.Bounds;
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return null;
        double width = box.Width * Em + 12, height = box.Height * Em + 8;
        if (bounds.Left < -1 || bounds.Top < -1 || bounds.Right > width + 1 || bounds.Bottom > height + 1) return null;
        return new(group, width, height, box.Up * Em + 4, glyphs.Count * 8 + box.Stamps.Count + tex.Length);
    }

    internal double Scale(double em) => em / Em;

    private static Glyph Outline(MathSymbol symbol)
    {
        string family = symbol.Role switch
        {
            MathRole.Variable => "Cambria, Times New Roman, Cambria Math",
            MathRole.Text => "Segoe UI, Microsoft YaHei UI, Microsoft YaHei",
            _ => "Cambria Math, Cambria, Segoe UI Symbol, Microsoft YaHei"
        };
        var face = new Typeface(new FontFamily(family + ", Global Serif"),
            symbol.Role == MathRole.Variable ? FontStyles.Italic : FontStyles.Normal,
            symbol.Role == MathRole.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var text = new FormattedText(symbol.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            face, Em, Brushes.Black, 1);
        var outline = text.BuildGeometry(new Point(0, -text.Baseline));
        outline.Freeze();
        var bounds = outline.Bounds;
        if (bounds.IsEmpty)
            return new(outline, 0, new(text.WidthIncludingTrailingWhitespace / Em, 0, 0));
        double origin = Math.Min(0, bounds.Left);
        double width = Math.Max(text.WidthIncludingTrailingWhitespace, bounds.Right) - origin;
        return new(outline, origin, new(width / Em, Math.Max(0, -bounds.Top / Em), Math.Max(0, bounds.Bottom / Em)));
    }
}
