using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Glancy.View;

// All symbols share a 24 DIP optical box. Keeping the original bearings
// matters for e.g. minus, restore and the file-name chevron.
public sealed class Glyph : Viewbox
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["panel"] = "M4.9 4h14.2a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4.9a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2ZM9 4v16",
        ["back"] = "M20 12H4m7-7-7 7 7 7",
        ["external"] = "M14 4h6v6m0-6L10 14m-1-9H5.5A1.5 1.5 0 0 0 4 6.5v12A1.5 1.5 0 0 0 5.5 20h12a1.5 1.5 0 0 0 1.5-1.5V15",
        ["search"] = "M17.4 10.4a7 7 0 1 1-14 0 7 7 0 0 1 14 0Zm-2 5 5.1 5.1",
        ["more"] = "M4.5 12h.05m7.4 0H12m7.45 0h.05",
        ["down"] = "m6 9 6 6 6-6",
        ["up"] = "m6 15 6-6 6 6",
        ["next"] = "m9 6 6 6-6 6",
        ["prev"] = "m15 6-6 6 6 6",
        ["min"] = "M5 12h14",
        ["max"] = "M5 5h14v14H5Z",
        ["restore"] = "M8.5 8.5v-4h11v11h-4M4.5 8.5h11v11h-11Z",
        ["x"] = "M5 5l14 14M19 5 5 19",
        ["folder"] = "M3 18V6a1 1 0 0 1 1-1h5l2 2h8a1 1 0 0 1 1 1v2M3 18l2.4-7h16.1l-2.3 7.3a1 1 0 0 1-1 .7H4a1 1 0 0 1-1-1Z",
        ["picture"] = "M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2ZM3 17l6-6 5 5 3-3 4 4M16 8.5a1 1 0 1 1-2 0 1 1 0 0 1 2 0Z",
        ["doc"] = "M6 3h8l5 5v13H5V3ZM14 3v5h5M9 12h6m-6 4h5",
        ["copy"] = "M9 8h10a1 1 0 0 1 1 1v11H9ZM5 16H4V4h11v1",
        ["locate"] = "M19 12a7 7 0 1 1-14 0 7 7 0 0 1 14 0ZM12 2v4m0 12v4M2 12h4m12 0h4m-11 0h2",
        ["moon"] = "M20.4 14.5a8.7 8.7 0 1 1-11-11 8 8 0 0 0 11 11Z",
        ["reset"] = "M4 4v5h5M4 9a8.5 8.5 0 1 1 0 6",
        ["plus"] = "M5 12h14M12 5v14",
        ["check"] = "m4 12 5.5 5.5L20 6.5",
        ["focus"] = "M8 4H4v4m12-4h4v4M4 16v4h4m8 0h4v-4",
        ["shrink"] = "M4 8h4V4m8 0v4h4M4 16h4v4m8 0v-4h4",
        ["info"] = "M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0ZM11 11h1v6m-1.3 0h2.8M12 7v.4",
        ["page"] = "M5 3h14v18H5Zm4 5h6m-6 4h6m-6 4h4",
        ["glance"] = "M2 12q10-15 20 0-10 15-20 0Zm13 0a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z",
        ["width"] = "M3 5v14M21 5v14M6 12h12M9 9l-3 3 3 3m6-6 3 3-3 3",
        ["fit"] = "M5 8V3h5m4 0h5v5M5 16v5h5m4 0h5v-5",
        ["restart"] = "M5 20V4m4 8 9-7v14Z",
        ["gear"] = "M9.6 3.8 10 2h4l.5 2.1 2 .95 2-.85 2.3 3.4-1.4 1.7.4 2.1 2 1-.9 3.95-2.15.05-1.5 1.65.4 2.05-3.65 1.8-1.45-1.65h-2.1L9 21.9l-3.5-1.95.45-2.1-1.45-1.68-2.05-.05L1.6 12l1.95-.9.55-2.05L2.8 7.3 5.3 4l2.1.94 2.2-1.14ZM15.5 12a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0Z",
        ["book"] = "M12 6C9.8 4.4 6 4 2.5 5v14C6 18 9.3 18.1 12 20c2.7-1.9 6-2 9.5-1V5c-3.5-1-7.3-.6-9.5 1Zm0 0v14",
        ["shield"] = "M12 2.5C9.8 4.1 6.8 5 4 5.5v5.9c0 4.4 3.7 8.2 8 10.1 4.3-1.9 8-5.7 8-10.1V5.5c-2.8-.5-5.8-1.4-8-3ZM8.6 11.9l2.4 2.4 4.6-5",
        ["lock"] = "M6.5 10h11a1.5 1.5 0 0 1 1.5 1.5v8A1.5 1.5 0 0 1 17.5 21h-11A1.5 1.5 0 0 1 5 19.5v-8A1.5 1.5 0 0 1 6.5 10ZM8 10V7a4 4 0 1 1 8 0v3m-4 4v3",
        ["history"] = "M3 10a9 9 0 1 1 1.3 7M3 5v5h5M12 7v5l3 2",
        ["diagonal"] = "M6 18 18 6H8m10 0v10",
    };

    internal static IEnumerable<string> Symbols => Paths.Keys;

    public Glyph()
    {
        Width = Height = 18;
        IsHitTestVisible = false;
    }

    public Glyph(string symbol, double size = 18) : this()
    {
        Width = Height = size;
        Symbol = symbol;
    }

    // Geometry is immutable and bounded by the built-in symbol set.
    // The stroke stays local so two windows can use different palettes.
    private static readonly ConcurrentDictionary<string, Geometry> Shapes = new();
    private static readonly Binding Stroke = new("Foreground")
    {
        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1),
    };

    public string Symbol
    {
        get => field;
        set
        {
            if (value == field) return;
            var data = Shapes.GetOrAdd(value, static name =>
            {
                var geometry = Geometry.Parse(Paths[name]);
                geometry.Freeze();
                return geometry;
            });
            if (Child is not System.Windows.Shapes.Path path)
            {
                path = new System.Windows.Shapes.Path
                {
                    Width = 24, Height = 24, Stretch = Stretch.None,
                    StrokeLineJoin = PenLineJoin.Round
                };
                path.SetBinding(Shape.StrokeProperty, Stroke);
                Child = path;
            }
            field = value;
            var caption = value is "min" or "max" or "restore" or "x";
            path.Data = data;
            path.StrokeThickness = caption ? 1.48 : value == "more" ? 3.7 : 1.65;
            path.StrokeStartLineCap = path.StrokeEndLineCap = caption ? PenLineCap.Square : PenLineCap.Round;
        }
    } = "";
}
