import AppKit

// Decode just the static drawing vocabulary emitted by the pinned plugins.
// Never submit the original document or the original SVG to an image loader.
final class DiagramSVG: NSObject, XMLParserDelegate {
    private static let tags: Set<String> = ["svg", "g", "text", "tspan", "rect", "path", "line",
        "circle", "ellipse", "polygon", "polyline", "defs", "clipPath", "marker", "title", "desc"]
    private static let numeric: Set<String> = ["x", "y", "x1", "x2", "y1", "y2", "width", "height",
        "rx", "ry", "cx", "cy", "r", "points", "viewBox", "stroke-width", "stroke-dasharray",
        "opacity", "fill-opacity", "stroke-opacity", "font-size", "refX", "refY", "markerWidth", "markerHeight"]
    private static let ignored: Set<String> = ["role", "class", "font-family", "aria-roledescription",
        "aria-labelledby", "aria-describedby", "xml:space"]
    private var stack: [String] = []
    private var output = ""
    private var shapes = 0
    private var elements = 0
    private(set) var size = NSSize.zero
    #if GLANCY_BENCH
    var requested: UInt64 = 0
    var returned: UInt64 = 0
    var decoded: UInt64 = 0
    #endif
    var cost: Int { output.utf8.count * 3 + elements * 1024 }

    init?(_ svg: String) {
        super.init()
        guard svg.utf8.count <= 262144, !svg.contains("<!"), !svg.contains("<?") else { return nil }
        let parser = XMLParser(data: Data(svg.utf8))
        parser.shouldResolveExternalEntities = false
        parser.externalEntityResolvingPolicy = .never
        parser.delegate = self
        guard parser.parse(), parser.parserError == nil, shapes > 0, stack.isEmpty, size.width > 0 else { return nil }
    }

    func parser(_ parser: XMLParser, didStartElement tag: String, namespaceURI: String?,
                qualifiedName: String?, attributes attrs: [String: String]) {
        elements += 1
        guard Self.tags.contains(tag), elements <= 3500, stack.count < 48,
              (tag == "svg") == stack.isEmpty else { parser.abortParsing(); return }
        if tag == "svg" {
            guard attrs["xmlns"] == "http://www.w3.org/2000/svg", let box = attrs["viewBox"] else {
                parser.abortParsing(); return
            }
            let values = box.split(separator: " ").compactMap { Double($0) }
            guard values.count == 4, values.allSatisfy({ abs($0) <= 16000 }),
                  values[2] > 0, values[3] > 0, values[2] * values[3] <= 6_000_000 else {
                parser.abortParsing(); return
            }
            // 16 SVG units for a label correspond to 13 points at 100%.
            size = NSSize(width: values[2] * 13 / 16, height: values[3] * 13 / 16)
        }
        // CoreSVG collapses tspan baselines. Keep Mermaid's explicit line
        // positions as separate text objects under the same group.
        var name = tag
        if tag == "text", attrs["x"] == nil { name = "g" }
        if tag == "tspan" {
            guard stack.last == "g", attrs["x"] != nil, attrs["y"] != nil else { parser.abortParsing(); return }
            name = "text"
        }
        stack.append(name)
        output += "<" + name
        if tag == "svg" { output += " xmlns=\"http://www.w3.org/2000/svg\" font-family=\"Helvetica Neue, PingFang SC, sans-serif\"" }
        let kind = attrs["class"] ?? ""
        let arrow = kind == "marker" || kind == "arrowhead"
        if tag == "rect", attrs["rx"] == nil { output += " rx=\"6\"" }
        if ["rect", "polygon", "line", "path", "circle", "ellipse"].contains(tag) { shapes += 1 }
        for (key, value) in attrs {
            if Self.ignored.contains(key) || key.hasPrefix("data-") { continue }
            if tag == "svg" && (key == "xmlns" || key == "width") { continue }
            if key == "style", tag == "svg", matches(value, #"^max-width:[0-9.]+px$"#) { continue }
            var safe = value
            switch key {
            case "fill", "stroke":
                if value != "none" {
                    guard matches(value, #"^#[\da-fA-F]{3,8}$"#) else { parser.abortParsing(); return }
                    if tag == "text" || tag == "tspan" || kind == "nodes" { safe = "@ink" }
                    else if key == "fill" && !arrow { safe = value == "#fcfcfc" ? "@group" : "@node" }
                    else if kind == "actor-line" || tag == "rect" || (tag == "polygon" && !arrow) ||
                                (tag == "path" && attrs["fill"] != "none" && !arrow) { safe = "@border" }
                    else { safe = "@line" }
                }
            case "transform":
                guard matches(value, #"^(?:(?:translate|rotate|scale|matrix)\([-0-9., ]+\) *)+$"#) else {
                    parser.abortParsing(); return
                }
            case "d":
                guard matches(value, #"^[-MmLlHhVvAaQqCcSsTtZz0-9., ]+$"#) else { parser.abortParsing(); return }
            case "id":
                guard matches(value, #"^[a-zA-Z0-9_-]+$"#) else { parser.abortParsing(); return }
            case "clip-path", "marker-start", "marker-end":
                guard matches(value, #"^url\(#[a-zA-Z0-9_-]+\)$"#) else { parser.abortParsing(); return }
            case "stroke-linecap", "stroke-linejoin", "text-anchor", "orient", "font-weight", "font-style":
                guard matches(value, #"^[a-zA-Z0-9-]+$"#) else { parser.abortParsing(); return }
            default:
                guard Self.numeric.contains(key), matches(value, #"^[-0-9., ]+$"#) else { parser.abortParsing(); return }
                if kind == "actor-line" && key == "stroke-width" { safe = "1.2" }
                if kind == "messageLine1" && key == "stroke-dasharray" { safe = "7,5" }
            }
            output += " \(key)=\"\(safe)\""
        }
        if name == "text" && attrs["fill"] == nil { output += " fill=\"@ink\"" }
        output += ">"
    }

    private func matches(_ text: String, _ pattern: String) -> Bool {
        text.range(of: pattern, options: .regularExpression) != nil
    }

    func parser(_ parser: XMLParser, foundCharacters string: String) {
        output += string.replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\"", with: "&quot;")
    }

    func parser(_ parser: XMLParser, didEndElement tag: String, namespaceURI: String?, qualifiedName: String?) {
        if let name = stack.popLast() { output += "</\(name)>" }
    }

    // Recolour only attributes produced above. Escaped label text cannot
    // collide with the quoted placeholders. At most one decoded variant.
    private var image: NSImage?
    private var palette: [String] = []
    func image(dark: Bool, contrast: Bool) -> NSImage? {
        let colors = dark
            ? [contrast ? "FFFFFF" : "F3F4F6", "34363B", contrast ? "D1D5DD" : "81858E",
               contrast ? "FFFFFF" : "C3C7CF", "27292D"]
            : [contrast ? "08080A" : "17181A", "F2F2F3", contrast ? "646770" : "B9BBC0",
               contrast ? "303136" : "75777B", "FAFAFB"]
        if colors == palette { return image }
        var svg = output
        for (role, color) in zip(["ink", "node", "border", "line", "group"], colors) {
            svg = svg.replacingOccurrences(of: "\"@\(role)\"", with: "\"#\(color)\"")
        }
        let value = NSImage(data: Data(svg.utf8))
        guard let value, value.size.width > 0, value.size.height > 0 else { return nil }
        value.cacheMode = .never
        image = value
        palette = colors
        return value
    }
}
