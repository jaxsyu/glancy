using System.Globalization;
using System.IO;
using System.Text;

namespace Glancy.Reading;

// Only typed presentation properties reach the native view. No CSS engine,
// selectors, unsafe string conversion or URL values are involved.
internal sealed record HtmlInk(SourceRange? Original = null, int? Color = null, int? Background = null);

internal sealed record HtmlStyle
{
    internal InlineStyle Flags { get; private set; }
    internal CellAlignment Align { get; private set; }
    internal int? Color { get; private set; }
    internal int? Background { get; private set; }
    internal int? BorderColor { get; private set; }
    internal int Padding { get; private set; }
    internal int Margin { get; private set; }
    internal int Side { get; private set; }
    internal int Border { get; private set; }
    internal int Radius { get; private set; }
    internal bool HasBox => Padding + Margin + Side + Border > 0 || Background != null;

    private static int Rgb(string s)
    {
        if (s.Length is 4 or 7 && s[0] == '#' && s.AsSpan(1).IndexOfAnyExcept("0123456789abcdef") < 0)
        {
            int hex = int.Parse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return s.Length == 7 ? hex : ((hex & 0xf00) << 8 | (hex & 0xf0) << 4 | hex & 0xf) * 17;
        }
        return s switch
        {
            "blue" => 0x0000ff, "red" => 0xff0000, "green" => 0x008000, "black" => 0, "white" => 0xffffff,
            "gray" => 0x808080, "yellow" => 0xffff00, "orange" => 0xffa500, "purple" => 0x800080,
            "teal" => 0x008080, _ => throw new InvalidDataException()
        };
    }

    private static CellAlignment Alignment(string value) => value switch
    {
        "center" => CellAlignment.Center, "left" => CellAlignment.Left, "right" => CellAlignment.Right,
        _ => throw new InvalidDataException()
    };

    private static int Size(string value, int limit = 32)
    {
        var digits = value.EndsWith("px", StringComparison.Ordinal) || value.EndsWith("pt", StringComparison.Ordinal)
            ? value.AsSpan(0, value.Length - 2) : value.AsSpan();
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n <= limit
            ? n : throw new InvalidDataException();
    }

    internal HtmlStyle(string name, string? align, string? style, bool block)
    {
        Flags = name switch
        {
            "strong" or "b" => InlineStyle.Strong,
            "em" or "i" => InlineStyle.Emphasis,
            "u" => InlineStyle.Underline, "s" or "del" => InlineStyle.Strikethrough,
            "sub" => InlineStyle.Sub, "sup" => InlineStyle.Sup,
            "kbd" => InlineStyle.Key, "mark" => InlineStyle.Mark,
            "small" => InlineStyle.Small, "code" => InlineStyle.Code,
            _ => InlineStyle.None
        };
        if (align != null) Align = Alignment(align.ToLowerInvariant());
        if (style != null)
        {
            if (Encoding.UTF8.GetByteCount(style) > 1024) throw new InvalidDataException();
            HashSet<string> assigned = [];
            foreach (var entry in style.ToLowerInvariant().Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split(':', StringSplitOptions.TrimEntries);
                if (parts.Length != 2 || !assigned.Add(parts[0])) throw new InvalidDataException();
                var value = parts[1];
                switch (parts[0])
                {
                    case "color": Color = Rgb(value); break;
                    case "background-color": Background = Rgb(value); break;
                    case "font-weight" when value is "bold" or "600" or "700" or "800" or "900":
                        Flags |= InlineStyle.Strong; break;
                    case "font-style" when value == "italic": Flags |= InlineStyle.Emphasis; break;
                    case "text-decoration" when value == "underline": Flags |= InlineStyle.Underline; break;
                    case "text-decoration" when value == "line-through": Flags |= InlineStyle.Strikethrough; break;
                    case "font-weight" when value is "400" or "normal":
                    case "font-style" when value == "normal":
                    case "text-decoration" when value == "none": break;
                    case "text-align" when block: Align = Alignment(value); break;
                    case "border-radius" when block: Radius = Size(value, 24); break;
                    case "padding" when block: Padding = Size(value); break;
                    case "margin" when block:
                        string[] gaps = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if (gaps.Length is < 1 or > 2) throw new InvalidDataException();
                        Margin = Size(gaps[0]);
                        Side = Size(gaps[^1]);
                        break;
                    case "border" when block:
                        if (value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                            is not [var thickness, "solid", var color]) throw new InvalidDataException();
                        Border = Size(thickness, 4);
                        BorderColor = Rgb(color);
                        break;
                    default: throw new InvalidDataException();
                }
            }
        }
        if (name == "center") Align = CellAlignment.Center;
    }
}
