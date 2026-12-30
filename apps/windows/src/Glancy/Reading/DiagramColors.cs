using System.Globalization;
using System.Xml.Linq;

namespace Glancy.Reading;

// Use semantic series IDs, never the original neutral gray (which is
// identical for several different plots). Labels never become colors.
internal sealed record DiagramPalette(bool Dark, bool Contrast, bool Warm = false)
{
    internal const string Key = "DiagramPalette";
    internal int Ink { get; private init; } = Contrast ? Dark ? 0xFFFFFF : 0x08080A :
        Dark ? 0xF3F4F6 : Warm ? 0x31291F : 0x17181A;
    internal int Paper { get; private init; } = Contrast ? Dark ? 0x000000 : 0xFFFFFF :
        Dark ? 0x202225 : Warm ? 0xFCF7EC : 0xFFFFFF;

    internal static DiagramPalette SystemContrast(int paper, int ink)
    {
        static int Luma(int rgb) => (rgb >> 16) * 299 + (rgb >> 8 & 255) * 587 + (rgb & 255) * 114;
        return new(Luma(paper) < Luma(ink), true) { Ink = ink, Paper = paper };
    }

    internal int Node => Dark ? 0x34363B : Warm ? 0xF4EBDD : 0xF2F2F3;
    internal int Group => Dark ? 0x27292D : Warm ? 0xFBF5E9 : 0xFAFAFB;
    internal int Border => Dark ? Contrast ? 0xD1D5DD : 0x81858E : Contrast ? 0x646770 : 0xB9BBC0;
    internal int Line => Contrast ? Ink : Dark ? 0xC3C7CF : 0x686C73;

    private static readonly int[] Light = [0x356BA6, 0x227650, 0xAD561D, 0x7752A0, 0x10747B, 0xAE434B,
        0x5362AD, 0x796020, 0x964470, 0x4D713B, 0x356782, 0x835548];
    private static readonly int[] Deep = [0x8EBFF6, 0x73D4A5, 0xF3AE73, 0xC5A3F3, 0x62CFDA, 0xFA9296,
        0xA7B2FE, 0xE1C375, 0xE69EC7, 0xA3CE81, 0x87BED7, 0xD8A591];
    private static readonly int[] HighLight = [0x175692, 0x075E3E, 0x8A3B05, 0x603789, 0x005F65, 0x99313A];
    private static readonly int[] HighDark = [0xACCFFF, 0x90EDBE, 0xFFC18A, 0xD9BBFF, 0x84E7EF, 0xFFADB2];
    private static readonly int[] LightTints = [0xD7E8FB, 0xD0ECDC, 0xFBE3CB, 0xEADBFA, 0xCCECEF, 0xFAD6D9];
    private static readonly int[] DarkTints = [0x243F61, 0x204B3A, 0x573920, 0x463158, 0x19434A, 0x5C2932];

    internal int Accent(int slot) => (Contrast && slot % 12 < 6 ? Dark ? HighDark : HighLight : Dark ? Deep : Light)[slot % 12];
    internal int Tint(int slot) => (Dark ? DarkTints : LightTints)[slot % 6];
}

internal sealed class DiagramColors(string diagram, DiagramPalette palette)
{
    private Dictionary<string, int>? _slices;
    private static bool Index(ReadOnlySpan<char> suffix, out int i) =>
        int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out i) && i is >= 0 and <= 96;

    internal int? Series(XElement element, int? parent)
    {
        var id = (string?)element.Attribute("data-id");
        if (diagram == "pie" && id?.StartsWith("slice:", StringComparison.Ordinal) == true)
        {
            _slices ??= new(StringComparer.Ordinal);
            if (!_slices.TryGetValue(id, out int index)) _slices[id] = index = _slices.Count;
            return index;
        }
        if (diagram == "xychart" && id?.StartsWith("plot:", StringComparison.Ordinal) == true &&
            Index(id.AsSpan(5), out var slot) && slot > 0) return slot - 1;
        if (diagram is "gitGraph" or "mindmap" or "timeline" && element.Attribute("class") is { } kind)
        {
            foreach (var token in kind.Value.Split(' '))
            {
                int at = token.Length;
                while (at > 0 && char.IsAsciiDigit(token[at - 1])) at--;
                if (!Index(token.AsSpan(at), out var i)) continue;
                if (diagram == "gitGraph") return i;
                if (token.StartsWith("section--", StringComparison.Ordinal)) return diagram == "timeline" ? 0 : null;
                if (token.StartsWith("section-", StringComparison.Ordinal)) return diagram == "timeline" ? i + 1 : i;
            }
        }
        return parent;
    }

    internal int? Color(XElement element, int? series, bool fill, int? inherited)
    {
        string tag = element.Name.LocalName;
        string kind = (string?)element.Attribute("class") ?? "";
        var value = (string?)element.Attribute(fill ? "fill" : "stroke");
        if (value == "none") return null;
        if (tag is "text" or "tspan") return fill ? kind == "slice" ? palette.Paper : palette.Ink : null;
        if (value == null) return inherited;
        if (kind == "nodes") return palette.Ink;
        switch (diagram)
        {
            case "pie":
                if (kind == "pieCircle" && !fill) return palette.Paper;
                if (series.HasValue) return palette.Accent(series.Value);
                break;
            case "xychart":
                if (kind == "background") return palette.Paper;
                if (series.HasValue) return palette.Accent(series.Value);
                break;
            case "gitGraph":
                if (kind == "commit commit-cherry-pick") return value == "#000000" ? palette.Ink : palette.Paper;
                if (kind == "tag-hole") return palette.Line;
                if (kind.Contains("commit-merge") || kind.Contains("commit-reverse") || kind.Contains("highlight-inner"))
                    return palette.Paper;
                if (series.HasValue) return kind.StartsWith("branchLabelBkg", StringComparison.Ordinal)
                    ? palette.Tint(series.Value) : palette.Accent(series.Value);
                break;
            case "timeline": case "mindmap":
                if (series.HasValue) return fill ? palette.Tint(series.Value) : palette.Accent(series.Value);
                if (kind.Contains("node-bkg")) return palette.Node;
                break;
            case "gantt":
                if (kind == "today") return palette.Accent(5);
                if (kind.StartsWith("task ", StringComparison.Ordinal))
                {
                    var state = kind.ToLowerInvariant();
                    if (!fill && state.Contains("crit")) return palette.Accent(5);
                    int index = state.Contains("milestone") ? 3 : state.Contains("done") ? 1 :
                        state.Contains("active") ? 0 : state.Contains("crit") ? 5 : -1;
                    if (index >= 0) return fill ? palette.Tint(index) : palette.Accent(index);
                    return fill ? palette.Node : palette.Line;
                }
                if (kind.StartsWith("section ", StringComparison.Ordinal)) return kind.EndsWith('0') ? palette.Border : palette.Group;
                if (tag == "line") return palette.Border;
                break;
            case "stateDiagram":
                if (kind is "state-start" or "end-state-inner") return palette.Ink;
                if (kind == "inner") return fill ? palette.Group : palette.Border;
                break;
            case "classDiagram": case "er":
                if (kind.StartsWith("marker ", StringComparison.Ordinal))
                    return fill && value == "#ffffff" ? palette.Paper : palette.Line;
                break;
        }
        var arrow = kind is "marker" or "arrowhead";
        if (fill && !arrow) return value == "#fcfcfc" ? palette.Group : palette.Node;
        if (kind == "actor-line" || tag == "rect" || tag == "polygon" && !arrow ||
            tag == "path" && (string?)element.Attribute("fill") != "none" && !arrow && diagram != "er")
            return palette.Border;
        return palette.Line;
    }
}
