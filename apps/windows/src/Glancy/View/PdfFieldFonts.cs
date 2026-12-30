using System.IO;
using System.Windows;
using System.Windows.Media;
using Glancy.Pdf;

namespace Glancy.View;

// Populate on a background thread while validating the snapshot. The UI draws
// exactly the same frozen outlines whose bounds were checked against the field.
internal sealed class PdfFieldFonts
{
    private const double Em = 1024;
    private readonly Dictionary<char, (PdfMetric Metric, Geometry Shape)> _shapes = [];
    private GlyphTypeface[]? _faces;

    private static IEnumerable<GlyphTypeface> Candidates()
    {
        foreach (var family in new[] { "Arial", "Microsoft YaHei", "SimSun", "Microsoft JhengHei", "Yu Gothic" })
            if (new Typeface(family).TryGetGlyphTypeface(out var face))
                yield return face;
    }

    internal PdfMetric? Measure(char value)
    {
        if (_shapes.TryGetValue(value, out var known)) return known.Metric;
        if (_shapes.Count >= 4096) return null;
        try
        {
            foreach (var face in _faces ??= Candidates().ToArray())
            {
                if (!face.CharacterToGlyphMap.TryGetValue(value, out var glyph) || glyph == 0) continue;
                var shape = face.GetGlyphOutline(glyph, Em, Em);
                if (!shape.CanFreeze) return null;
                shape.Freeze();
                var box = shape.Bounds;
                if (box.IsEmpty && !char.IsWhiteSpace(value)) continue;
                var ink = box.IsEmpty ? default : new PdfRect(box.Left / Em, box.Top / Em, box.Right / Em, box.Bottom / Em);
                var metric = new PdfMetric(face.AdvanceWidths[glyph], face.Baseline, face.Height - face.Baseline, ink);
                _shapes.Add(value, (metric, shape));
                return metric;
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        return null;
    }

    internal Drawing Draw(PdfField field)
    {
        var clip = field.Clip;
        var brush = new SolidColorBrush(Color.FromRgb(field.Color.Red, field.Color.Green, field.Color.Blue));
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(clip.Left, clip.Top, clip.Width, clip.Height)) };
        using (var dc = drawing.Open())
        {
            var scale = field.FontSize / Em;
            for (int i = 0; i < field.Glyphs.Length; i++)
            {
                var shape = _shapes[field.Value[i]].Shape;
                dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, field.Glyphs[i].Box.Left, field.Baseline));
                dc.DrawGeometry(brush, null, shape);
                dc.Pop();
            }
        }
        drawing.Freeze();
        return drawing;
    }
}
