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
    private var diagram = ""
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
            diagram = attrs["aria-roledescription"] ?? ""
            guard let values = Self.numbers(box), values.count == 4,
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
        // CoreSVG does not consistently honour dominant-baseline. XY text is
        // positioned at the local origin before its rotation and translation.
        var baseline: Double?
        if let alignment = attrs["dominant-baseline"] {
            guard diagram == "xychart", tag == "text", attrs["y"] == "0",
                  let font = Double(attrs["font-size"] ?? ""), font > 0, font <= 16000,
                  let offset = ["middle": 0.34, "text-before-edge": 0.88][alignment] else {
                parser.abortParsing(); return
            }
            baseline = offset * font
        }
        let arrow = kind == "marker" || kind == "arrowhead"
        if tag == "rect", attrs["rx"] == nil { output += " rx=\"6\"" }
        if ["rect", "polygon", "line", "path", "circle", "ellipse"].contains(tag) { shapes += 1 }
        for (key, value) in attrs {
            if Self.ignored.contains(key) || key.hasPrefix("data-") { continue }
            if tag == "svg" && (key == "xmlns" || (key == "width" && value == "100%")) { continue }
            if key == "dominant-baseline" { continue }
            if key == "style", tag == "svg", matches(value, #"^max-width:[0-9.]+px$"#) { continue }
            var safe = value
            switch key {
            case "fill", "stroke":
                if value != "none" {
                    guard allowedColor(value) else { parser.abortParsing(); return }
                    if tag == "text" || tag == "tspan" || kind == "nodes" { safe = "@ink" }
                    else if key == "fill" && !arrow { safe = value == "#fcfcfc" ? "@group" : "@node" }
                    else if kind == "actor-line" || tag == "rect" || (tag == "polygon" && !arrow) ||
                                (tag == "path" && attrs["fill"] != "none" && !arrow) { safe = "@border" }
                    else { safe = "@line" }
                }
            case "transform":
                guard Self.validTransform(value) else {
                    parser.abortParsing(); return
                }
            case "d":
                guard tag == "path", Self.validPath(value) else { parser.abortParsing(); return }
            case "id":
                guard matches(value, #"^[a-zA-Z0-9_-]+$"#) else { parser.abortParsing(); return }
            case "clip-path", "marker-start", "marker-end":
                guard matches(value, #"^url\(#[a-zA-Z0-9_-]+\)$"#) else { parser.abortParsing(); return }
            case "stroke-linecap", "stroke-linejoin", "text-anchor", "orient", "font-weight", "font-style":
                guard matches(value, #"^[a-zA-Z0-9-]+$"#) else { parser.abortParsing(); return }
            default:
                guard Self.validNumber(key, value) else { parser.abortParsing(); return }
                if key == "y", let baseline { safe = String(baseline) }
                if kind == "actor-line" && key == "stroke-width" { safe = "1.2" }
                if kind == "messageLine1" && key == "stroke-dasharray" { safe = "7,5" }
            }
            output += " \(key)=\"\(safe)\""
        }
        if name == "text" && attrs["fill"] == nil { output += " fill=\"@ink\"" }
        output += ">"
    }

    // Only literals from the neutral theme. All are replaced by local
    // colours below. No CSS functions, paint servers or document styles.
    private func allowedColor(_ value: String) -> Bool {
        if value.first == "#" {
            return [4, 7].contains(value.utf8.count) && value.dropFirst().allSatisfy { $0.isHexDigit && $0.isASCII }
        }
        switch diagram {
        case "gitGraph": return value == "white"
        case "pie": return value == "black"
        case "gantt": return ["lightgrey", "grey", "white", "red"].contains(value)
        default: return false
        }
    }

    private static func numbers(_ value: String) -> [Double]? {
        guard !value.isEmpty, value.first != ",", value.last != ",", !value.contains(",,") else { return nil }
        var result: [Double] = []
        for field in value.split(whereSeparator: { $0 == " " || $0 == "," }) {
            guard field.utf8.allSatisfy({ (48...57).contains($0) || $0 == 45 || $0 == 46 }),
                  let number = Double(field), abs(number) <= 16000 else { return nil }
            result.append(number)
        }
        return result
    }

    private static func validNumber(_ key: String, _ value: String) -> Bool {
        guard numeric.contains(key), let values = numbers(value), let n = values.first else { return false }
        switch key {
        case "viewBox": return values.count == 4 && values[2] > 0 && values[3] > 0
        case "points": return values.count >= 4 && values.count.isMultiple(of: 2)
        case "stroke-dasharray": return values.allSatisfy { $0 >= 0 } && values.contains { $0 > 0 }
        default: break
        }
        guard values.count == 1 else { return false }
        switch key {
        case "opacity", "fill-opacity", "stroke-opacity": return (0...1).contains(n)
        case "width", "height", "rx", "ry", "r", "stroke-width", "markerWidth", "markerHeight": return n >= 0
        case "font-size": return n > 0
        default: return true
        }
    }

    // Match the pinned SVG writer's absolute commands, including arcs for
    // pie slices and rounded corners. A character whitelist alone accepts
    // malformed flags, missing operands and unbounded coordinates.
    private static func validPath(_ value: String) -> Bool {
        guard value.first == "M" else { return false }
        var rest = value[...]
        while let command = rest.popFirst() {
            let args = rest.prefix { !$0.isLetter }
            rest = rest[args.endIndex...]
            if command == "Z" && args.isEmpty { continue }
            guard let v = numbers(String(args)) else { return false }
            switch command {
            case "M", "L": guard v.count == 2 else { return false }
            case "C": guard v.count == 6 else { return false }
            case "Q": guard v.count == 4 else { return false }
            case "A":
                guard v.count == 7, v[0] >= 0, v[1] >= 0,
                      [0, 1].contains(v[3]), [0, 1].contains(v[4]) else { return false }
            default: return false
            }
        }
        return true
    }

    private static func validTransform(_ value: String) -> Bool {
        let parts = value.split(separator: " ")
        guard (1...4).contains(parts.count) else { return false }
        for part in parts {
            guard part.last == ")", let i = part.firstIndex(of: "("),
                  let args = numbers(String(part[part.index(after: i)...].dropLast())) else { return false }
            switch part[..<i] {
            case "translate": guard args.count == 2 else { return false }
            case "rotate": guard args.count == 1 || args.count == 3 else { return false }
            case "scale": guard args.count == 2, args.allSatisfy({ $0 > 0 && $0 <= 1 }) else { return false }
            default: return false
            }
        }
        return true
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
