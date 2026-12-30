using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using Glancy.Reading;

namespace Glancy.View;

// Static WPF vectors, built off the UI thread. Pan and zoom only transform
// this drawing, even for an architecture diagram at 400%.
internal sealed record DiagramDrawing(DrawingGroup Vector, Size Size, DiagramPalette Palette)
{
    internal static DiagramDrawing Create(DiagramSvg svg, DiagramPalette palette, CancellationToken token = default)
    {
        var drawing = new DrawingGroup();
        double unit = svg.Kind == "gitGraph" ? 1.1 : .875;
        var view = svg.Box;
        using (var dc = drawing.Open())
        {
            dc.PushTransform(new MatrixTransform(unit, 0, 0, unit, -view[0] * unit, -view[1] * unit));
            new Painter(svg, palette, dc, token).Draw(svg.Root, new(palette.Ink));
            dc.Pop();
        }
        drawing.Freeze();
        return new(drawing, new(view[2] * unit, view[3] * unit), palette);
    }

    internal static Matrix Transform(string raw)
    {
        var matrix = Matrix.Identity;
        foreach (var command in raw.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var start = command.IndexOf('(');
            var args = DiagramNumbers.Values(command[(start + 1)..^1])!;
            switch (command[..start])
            {
                case "translate": matrix.TranslatePrepend(args[0], args[1]); break;
                case "scale": matrix.ScalePrepend(args[0], args[1]); break;
                case "rotate" when args.Length == 3: matrix.RotateAtPrepend(args[0], args[1], args[2]); break;
                case "rotate": matrix.RotatePrepend(args[0]); break;
            }
        }
        return matrix;
    }

    private readonly record struct Style(int? Fill, int? Stroke = null, int? Series = null,
        double Width = 1, PenLineCap Cap = PenLineCap.Flat, PenLineJoin Join = PenLineJoin.Miter,
        string? Dash = null, double Em = 16, bool Bold = false, bool Italic = false,
        string? Anchor = null, double FillOpacity = 1, double StrokeOpacity = 1);

    private sealed class Painter(DiagramSvg svg, DiagramPalette palette, DrawingContext dc, CancellationToken token)
    {
        private readonly DiagramColors _colors = new(svg.Kind, palette);
        private readonly Dictionary<int, Brush> _brushes = [];
        private readonly FontFamily _family = new("Arial, Microsoft YaHei UI, Microsoft YaHei, Global Sans Serif");

        private Brush? BrushFor(int? color, double opacity = 1)
        {
            if (color == null || opacity == 0) return null;
            if (!_brushes.TryGetValue(color.Value, out var brush))
                _brushes[color.Value] = brush = ReadingTheme.Solid(color.Value);
            if (opacity == 1) return brush;
            var copy = brush.Clone();
            copy.Opacity = opacity;
            return copy;
        }

        private Pen? Outline(Style s)
        {
            if (s.Width <= 0 || BrushFor(s.Stroke, s.StrokeOpacity) is not { } ink) return null;
            var pen = new Pen(ink, s.Width) { StartLineCap = s.Cap, EndLineCap = s.Cap, LineJoin = s.Join };
            if (s.Dash != null)
            {
                var values = DiagramNumbers.Values(s.Dash)!;
                // SVG lengths are absolute. WPF dash units are pen widths.
                var dashes = values.Select(n => n / s.Width).ToArray();
                pen.DashStyle = new(dashes.Length % 2 == 0 ? dashes : dashes.Concat(dashes), 0);
                pen.DashCap = s.Cap;
            }
            return pen;
        }

        internal void Draw(XElement element, Style parent)
        {
            token.ThrowIfCancellationRequested();
            string? Get(string key) => (string?)element.Attribute(key);
            double N(string key, double fallback = 0) =>
                Get(key) is { } raw && DiagramNumbers.Number(raw, out double n) ? n : fallback;
            var tag = element.Name.LocalName;
            if (tag is "title" or "desc") return;
            var kind = Get("class") ?? "";
            int? series = _colors.Series(element, parent.Series);
            var width = kind == "actor-line" ? 1.2 : N("stroke-width", parent.Width);
            bool traced = svg.Kind == "xychart" && series.HasValue && tag == "path";
            var dash = kind == "messageLine1" ? "7,5" : Get("stroke-dasharray") ?? parent.Dash;
            if (svg.Kind == "gantt" && kind.StartsWith("task active", StringComparison.Ordinal)) dash ??= "6,3";
            var s = new Style(
                _colors.Color(element, series, true, parent.Fill),
                _colors.Color(element, series, false, parent.Stroke),
                series, traced ? 3 : width,
                Get("stroke-linecap") switch
                {
                    "butt" => PenLineCap.Flat, "round" => PenLineCap.Round, "square" => PenLineCap.Square, _ => parent.Cap
                },
                Get("stroke-linejoin") switch
                {
                    "miter" => PenLineJoin.Miter, "round" => PenLineJoin.Round, "bevel" => PenLineJoin.Bevel, _ => parent.Join
                },
                dash, N("font-size", parent.Em),
                Get("font-weight") is { } bold ? bold is "bold" or "700" : parent.Bold,
                Get("font-style") is { } style ? style == "italic" : parent.Italic,
                Get("text-anchor") ?? parent.Anchor,
                N("fill-opacity", parent.FillOpacity), N("stroke-opacity", parent.StrokeOpacity));
            int pushes = 0;
            if (Get("transform") is { } command)
            {
                dc.PushTransform(new MatrixTransform(Transform(command)));
                pushes++;
            }
            if (kind is not ("pieCircle" or "commit-label-bkg") && N("opacity", 1) < 1)
            {
                dc.PushOpacity(N("opacity"));
                pushes++;
            }

            if (element.HasElements)
            {
                foreach (var child in element.Elements()) Draw(child, s);
            }
            else if (tag is "text" or "tspan")
            {
                if (element.Value.Length != 0 && BrushFor(s.Fill, s.FillOpacity) is { } brush)
                {
                    var face = new Typeface(_family, s.Italic ? FontStyles.Italic : FontStyles.Normal,
                        s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                    var text = new FormattedText(element.Value, CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, face, s.Em, brush, 1);
                    var x = N("x") - text.WidthIncludingTrailingWhitespace *
                        (s.Anchor == "middle" ? .5 : s.Anchor == "end" ? 1 : 0);
                    var y = N("y") + s.Em * (Get("dominant-baseline") switch
                        { "middle" => .34, "text-before-edge" => .88, _ => 0d });
                    dc.DrawText(text, new(x, y - text.Baseline));
                }
            }
            else
            {
                var brush = BrushFor(s.Fill, s.FillOpacity);
                var pen = Outline(s);
                switch (tag)
                {
                    case "rect":
                        var rx = N("rx", N("ry", svg.Kind is "flowchart" or "sequence" ? 6 : 0));
                        dc.DrawRoundedRectangle(brush, pen, new(N("x"), N("y"), N("width"), N("height")), rx, N("ry", rx));
                        break;
                    case "circle": case "ellipse":
                        dc.DrawEllipse(brush, pen, new(N("cx"), N("cy")), N("rx", N("r")), N("ry", N("r")));
                        break;
                    case "line":
                        if (pen != null) dc.DrawLine(pen, new(N("x1"), N("y1")), new(N("x2"), N("y2")));
                        break;
                    case "path":
                        var path = Geometry.Parse("F1 " + Get("d"));
                        if (traced) dc.DrawGeometry(null, new Pen(BrushFor(palette.Paper), 6), path);
                        dc.DrawGeometry(brush, pen, path);
                        break;
                    case "polygon": case "polyline":
                        var p = DiagramNumbers.Values(Get("points")!)!;
                        var polygon = new StreamGeometry { FillRule = FillRule.Nonzero };
                        using (var context = polygon.Open())
                        {
                            context.BeginFigure(new(p[0], p[1]), brush != null, tag == "polygon");
                            for (int i = 2; i < p.Length; i += 2) context.LineTo(new(p[i], p[i + 1]), true, false);
                        }
                        dc.DrawGeometry(brush, pen, polygon);
                        break;
                }
            }
            while (pushes-- > 0) dc.Pop();
        }
    }
}
