using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Glancy.Reading;

internal enum DiagramFailure { None, Syntax, Unsupported, Limit, Unsafe, Failed }

internal readonly record struct DiagramReply(DiagramSvg? Drawing, DiagramFailure Error)
{
    internal static DiagramReply Read(byte[] response)
    {
        if (response.Length > DiagramSvg.MaxBytes) return new(null, DiagramFailure.Limit);
        if (response.AsSpan().StartsWith("<svg "u8))
        {
            var svg = DiagramSvg.Read(response);
            return svg == null ? new(null, DiagramFailure.Unsafe) : new(svg, DiagramFailure.None);
        }
        if (response.Length > 11) return new(null, DiagramFailure.Failed);
        var error = Encoding.ASCII.GetString(response) switch
        {
            "unsafe" => DiagramFailure.Unsafe,
            "syntax" => DiagramFailure.Syntax,
            "unsupported" => DiagramFailure.Unsupported,
            "limit" => DiagramFailure.Limit,
            _ => DiagramFailure.Failed
        };
        return new(null, error);
    }
}

// Decode only the static vocabulary produced by the bundled plugins.
// No XAML loader, external fonts, resources, handlers or URI lookups.
internal sealed record DiagramSvg(string Kind, double[] Box, XElement Root, int Cost)
{
    internal const int MaxBytes = 262144;

    internal static bool IsDiagram(ReadingBlock block) =>
        block.Kind == ReadingBlockKind.FencedCode &&
        string.Equals(block.Language, "mermaid", StringComparison.OrdinalIgnoreCase);

    private const string Namespace = "http://www.w3.org/2000/svg";
    private static readonly UTF8Encoding Strict = new(false, true);

    internal static DiagramSvg? Read(byte[] bytes)
    {
        if (bytes.Length is 0 or > MaxBytes) return null;
        try
        {
            var xml = Strict.GetString(bytes);
            if (xml.Contains("<!", StringComparison.Ordinal) || xml.Contains("<?", StringComparison.Ordinal))
                return null;
            using var stream = new StringReader(xml);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = MaxBytes
            });
            string kind = "";
            int count = 0, shapes = 0;
            XElement? root = null, parent = null;
            double[]? box = null;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement)
                {
                    parent = parent?.Parent;
                    continue;
                }
                if (reader.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                {
                    if (parent?.Name.LocalName is "text" or "tspan" or "title" or "desc")
                        parent.Add(reader.Value);
                    else if (!string.IsNullOrWhiteSpace(reader.Value)) return null;
                    continue;
                }
                if (reader.NodeType != XmlNodeType.Element || ++count > 3500 || reader.Depth >= 48 ||
                    reader.NamespaceURI != Namespace || reader.Prefix.Length != 0)
                    return null;
                var tag = reader.LocalName;
                var container = parent?.Name.LocalName;
                if (tag == "svg")
                {
                    if (parent != null || root != null || reader.GetAttribute("xmlns") != Namespace ||
                        reader.GetAttribute("viewBox") is not { } view ||
                        DiagramNumbers.Values(view) is not { Length: 4 } bounds ||
                        bounds[2] <= 0 || bounds[3] <= 0 || bounds[2] * bounds[3] > 6_000_000)
                        return null;
                    box = bounds;
                    kind = reader.GetAttribute("aria-roledescription") ?? "";
                    if (kind is not ("flowchart" or "sequence" or "stateDiagram" or "classDiagram" or "er" or
                        "gitGraph" or "pie" or "mindmap" or "gantt" or "timeline" or "xychart")) return null;
                }
                else if (tag == "tspan")
                {
                    if (container != "text") return null;
                }
                else
                {
                    if (container is not ("g" or "svg")) return null;
                    if (tag is "rect" or "line" or "path" or "circle" or "ellipse" or "polygon" or "polyline")
                        shapes++;
                    else if (tag is not ("g" or "text" or "desc" or "title")) return null;
                }

                var node = new XElement(tag);
                if (reader.MoveToFirstAttribute())
                {
                    do
                    {
                        var name = reader.Name;
                        if (!Allowed(tag, name, reader.Value, kind)) return null;
                        // Retain only attributes used as geometry or local palette roles.
                        if (name is "xmlns" or "xml:space" or "style" or "font-family" or "role" or "id" ||
                            name.StartsWith("aria-", StringComparison.Ordinal) ||
                            name != "data-id" && name.StartsWith("data-", StringComparison.Ordinal)) continue;
                        node.SetAttributeValue(name, reader.Value);
                    } while (reader.MoveToNextAttribute());
                    reader.MoveToElement();
                }
                if (tag == "path" && node.Attribute("d") == null ||
                    tag is "polygon" or "polyline" && node.Attribute("points") == null ||
                    tag is "rect" && (node.Attribute("width") == null || node.Attribute("height") == null) ||
                    tag == "tspan" && (node.Attribute("x") == null || node.Attribute("y") == null))
                    return null;
                root ??= node;
                parent?.Add(node);
                if (!reader.IsEmptyElement) parent = node;
            }
            if (root == null || parent != null || box == null || shapes == 0) return null;
            foreach (var text in root.Descendants("text"))
            {
                if (text.HasElements)
                {
                    if (text.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value))) return null;
                }
                else if (text.Attribute("x") == null || text.Attribute("y") == null) return null;
            }
            return new(kind, box, root, bytes.Length * 4 + count * 1024);
        }
        catch (Exception error) when (error is XmlException or ArgumentException) { return null; }
    }

    private static bool Allowed(string tag, string key, string raw, string diagram)
    {
        switch (key)
        {
            case "xmlns": return tag == "svg" && raw == Namespace;
            case "xml:space": return raw is "preserve" or "default";
            case "role": case "class": case "font-family": case "aria-roledescription":
            case "aria-labelledby": case "aria-describedby": case "data-id": case "data-mermaid-version": return true;
            case "style": return tag == "svg" && raw.StartsWith("max-width:", StringComparison.Ordinal) &&
                raw.EndsWith("px", StringComparison.Ordinal) && raw.Length > 12 &&
                DiagramNumbers.Number(raw.AsSpan(10, raw.Length - 12), out var width) && width > 0;
            case "id": return raw.Length > 0 && raw.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
            case "fill": case "stroke":
                if (raw == "none" || raw.Length is 4 or 7 && raw[0] == '#' && raw.Skip(1).All(char.IsAsciiHexDigit))
                    return true;
                return diagram switch
                {
                    "gitGraph" => raw == "white",
                    "pie" => raw == "black",
                    "gantt" => raw is "lightgrey" or "grey" or "white" or "red",
                    _ => false
                };
            case "transform": return DiagramNumbers.Transform(raw);
            case "d": return tag == "path" && DiagramNumbers.Path(raw);
            case "stroke-linecap": return raw is "butt" or "round" or "square";
            case "stroke-linejoin": return raw is "miter" or "round" or "bevel";
            case "text-anchor": return raw is "start" or "middle" or "end";
            case "font-style": return raw is "normal" or "italic";
            case "font-weight": return raw is "normal" or "bold" or "400" or "700";
            case "dominant-baseline": return tag == "text" && diagram == "xychart" && raw is "middle" or "text-before-edge";
            case "viewBox": return tag == "svg";
            case "points": return tag is "polygon" or "polyline" &&
                DiagramNumbers.Values(raw) is { Length: >= 4 } pairs && pairs.Length % 2 == 0;
            case "stroke-dasharray": return DiagramNumbers.Values(raw) is { } dashes &&
                dashes.Min() >= 0 && dashes.Max() > 0;
            case "width" when tag == "svg" && raw == "100%": return true;
        }
        if (!DiagramNumbers.Number(raw, out var n)) return false;
        return key switch
        {
            "x" or "y" or "x1" or "x2" or "y1" or "y2" or "cx" or "cy" => true,
            "opacity" or "fill-opacity" or "stroke-opacity" => n is >= 0 and <= 1,
            "width" or "height" or "rx" or "ry" or "r" or "stroke-width" => n >= 0,
            "font-size" => n is >= 1 and <= 256,
            _ => false
        };
    }
}
