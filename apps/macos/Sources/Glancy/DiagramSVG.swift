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
    private var stack: [(name: String, series: Int?)] = []
    private var slices: [Data: Int] = [:]
    private var fragments: [(String, Paint)] = []
    private var bytes = 0
    private var output = ""
    private var shapes = 0
    private var elements = 0
    private(set) var size = NSSize.zero
    #if GLANCY_BENCH
    var requested: UInt64 = 0
    var returned: UInt64 = 0
    var decoded: UInt64 = 0
    #endif
    var cost: Int { (bytes + output.utf8.count) * 3 + elements * 1024 }

    init?(_ svg: String) {
        super.init()
        guard svg.utf8.count <= 262144, !svg.contains("<!"), !svg.contains("<?") else { return nil }
        let parser = XMLParser(data: Data(svg.utf8))
        parser.shouldResolveExternalEntities = false
        parser.externalEntityResolvingPolicy = .never
        parser.delegate = self
        guard parser.parse(), parser.parserError == nil, shapes > 0, stack.isEmpty, size.width > 0,
              bytes + output.utf8.count <= 262144 else { return nil }
        slices.removeAll()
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
            // Git metadata uses 10-unit labels. Give them 11 pt at 100%.
            let scale = diagram == "gitGraph" ? 1.1 : 13.0 / 16
            size = NSSize(width: values[2] * scale, height: values[3] * scale)
        }
        // CoreSVG collapses tspan baselines. Keep Mermaid's explicit line
        // positions as separate text objects under the same group.
        var name = tag
        if tag == "text", attrs["x"] == nil { name = "g" }
        if tag == "tspan" {
            guard stack.last?.name == "g", attrs["x"] != nil, attrs["y"] != nil else { parser.abortParsing(); return }
            name = "text"
        }
        let kind = attrs["class"] ?? ""
        let index = series(kind, id: attrs["data-id"])
        stack.append((name, index))
        if let path = attrs["d"] {
            guard tag == "path", Self.validPath(path) else { parser.abortParsing(); return }
            // Keep a line legible even when it crosses a bar of similar luminance.
            if diagram == "xychart", index != nil {
                elements += 1
                guard elements <= 3500 else { parser.abortParsing(); return }
                output += "<path fill=\"none\" stroke-width=\"6\" d=\"\(path)\""
                attribute("stroke", .paper)
                output += "/>"
            }
        }
        output += "<" + name
        if tag == "svg" { output += " xmlns=\"http://www.w3.org/2000/svg\" font-family=\"Helvetica Neue, PingFang SC, sans-serif\"" }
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
        if tag == "rect", attrs["rx"] == nil, diagram == "flowchart" || diagram == "sequence" {
            output += " rx=\"6\""
        }
        if diagram == "gantt", kind.hasPrefix("task active"), attrs["stroke-dasharray"] == nil {
            output += " stroke-dasharray=\"6,3\""
        }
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
                    let color = paint(tag, kind: kind, series: index, key: key, value: value, fill: attrs["fill"])
                    attribute(key, color)
                    continue
                }
            case "transform":
                guard Self.validTransform(value) else {
                    parser.abortParsing(); return
                }
            case "d": break // Checked before emitting either stroke.
            case "id":
                guard matches(value, #"^[a-zA-Z0-9_-]+$"#) else { parser.abortParsing(); return }
            case "clip-path", "marker-start", "marker-end":
                guard matches(value, #"^url\(#[a-zA-Z0-9_-]+\)$"#) else { parser.abortParsing(); return }
            case "stroke-linecap", "stroke-linejoin", "text-anchor", "orient", "font-weight", "font-style":
                guard matches(value, #"^[a-zA-Z0-9-]+$"#) else { parser.abortParsing(); return }
            default:
                guard Self.validNumber(key, value) else { parser.abortParsing(); return }
                if key == "opacity", kind == "pieCircle" || kind == "commit-label-bkg" { safe = "1" }
                if diagram == "xychart", key == "stroke-width", index != nil, tag == "path" { safe = "3" }
                if key == "y", let baseline { safe = String(baseline) }
                if kind == "actor-line" && key == "stroke-width" { safe = "1.2" }
                if kind == "messageLine1" && key == "stroke-dasharray" { safe = "7,5" }
            }
            output += " \(key)=\"\(safe)\""
        }
        if name == "text" && attrs["fill"] == nil { attribute("fill", .ink) }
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
        if let name = stack.popLast()?.name { output += "</\(name)>" }
    }

    // Labels never participate in substitution. Keep the validated XML
    // between colour attributes and assemble just one variant per appearance.
    private func attribute(_ key: String, _ paint: Paint) {
        output += " \(key)=\"#"
        bytes += output.utf8.count + 6
        fragments.append((output, paint))
        output = "\""
    }

    private var image: NSImage?
    private var appearance: Palette?
    func image(dark: Bool, contrast: Bool) -> NSImage? {
        let colors = Palette(dark: dark, contrast: contrast)
        if colors == appearance { return image }
        var svg = ""
        svg.reserveCapacity(bytes + output.utf8.count)
        for (part, role) in fragments {
            svg += part
            svg += colors.color(role)
        }
        svg += output
        guard let value = NSImage(data: Data(svg.utf8)), value.size.width > 0, value.size.height > 0 else { return nil }
        value.cacheMode = .never
        image = value
        appearance = colors
        return value
    }
}

private extension DiagramSVG {
    enum Paint {
        case ink, node, border, line, group, paper
        case series(Int), tint(Int)
    }

    // Use the pinned plugins' identifiers, never the neutral theme's greys:
    // two unrelated series may have exactly the same original fill.
    func series(_ kind: String, id: String?) -> Int? {
        switch diagram {
        case "pie":
            if let id, id.hasPrefix("slice:") {
                let key = Data(id.utf8)
                if slices[key] == nil { slices[key] = slices.count }
                return slices[key]
            }
        case "xychart":
            if let id, id.hasPrefix("plot:"), let i = Int(id.dropFirst(5)), (1...96).contains(i) { return i - 1 }
        case "gitGraph", "mindmap", "timeline":
            for token in kind.split(separator: " ") {
                let digits = token.reversed().prefix { $0.isNumber }
                guard let i = Int(String(digits.reversed())), (0...96).contains(i) else { continue }
                if diagram == "gitGraph" { return i }
                if token.hasPrefix("section--") { return diagram == "timeline" ? 0 : nil }
                if token.hasPrefix("section-") { return diagram == "timeline" ? i + 1 : i }
            }
        default: return nil
        }
        return stack.last?.series
    }

    func paint(_ tag: String, kind: String, series: Int?, key: String, value: String, fill: String?) -> Paint {
        if tag == "text" || tag == "tspan" || kind == "nodes" { return kind == "slice" ? .paper : .ink }
        let filling = key == "fill"
        switch diagram {
        case "pie":
            if kind == "pieCircle" && !filling { return .paper }
            if let series { return .series(series) }
        case "xychart":
            if kind == "background" { return .paper }
            if let series { return .series(series) }
        case "gitGraph":
            if kind == "commit commit-cherry-pick" { return value == "#000000" ? .ink : .paper }
            if kind == "tag-hole" { return .line }
            if kind.contains("commit-merge") || kind.contains("commit-reverse") ||
               kind.contains("highlight-inner") { return .paper }
            if let series { return kind.hasPrefix("branchLabelBkg") ? .tint(series) : .series(series) }
        case "mindmap", "timeline":
            if let series { return filling ? .tint(series) : .series(series) }
            if kind.contains("node-bkg") { return .node }
        case "gantt":
            if kind == "today" { return .series(5) }
            if kind.hasPrefix("task ") {
                let status = kind.lowercased()
                if status.contains("crit") && !filling { return .series(5) }
                let i = status.contains("milestone") ? 3 : status.contains("done") ? 1 :
                    status.contains("active") ? 0 : status.contains("crit") ? 5 : nil
                if let i { return filling ? .tint(i) : .series(i) }
                return filling ? .node : .line
            }
            if kind.hasPrefix("section ") { return kind.hasSuffix("0") ? .border : .group }
            if tag == "line" { return .border }
        case "stateDiagram":
            if kind == "state-start" || kind == "end-state-inner" { return .ink }
            if kind == "inner" { return filling ? .group : .border }
        case "classDiagram", "er":
            if kind.hasPrefix("marker ") { return .line }
        default: break
        }
        let arrow = kind == "marker" || kind == "arrowhead"
        if filling && !arrow { return value == "#fcfcfc" ? .group : .node }
        if kind == "actor-line" || tag == "rect" || (tag == "polygon" && !arrow) ||
            (tag == "path" && fill != "none" && !arrow && diagram != "er") { return .border }
        return .line
    }

    struct Palette: Equatable {
        let dark: Bool
        let contrast: Bool

        // White on dark accents in light mode, dark ink on pale accents in
        // dark mode. Tints always take the normal text colour.
        static let light = ["356BA6", "227650", "AD561D", "7752A0", "10747B", "AE434B",
                            "5362AD", "796020", "964470", "4D713B", "356782", "835548"]
        static let deep = ["8EBFF6", "73D4A5", "F3AE73", "C5A3F3", "62CFDA", "FA9296",
                           "A7B2FE", "E1C375", "E69EC7", "A3CE81", "87BED7", "D8A591"]
        static let highLight = ["175692", "075E3E", "8A3B05", "603789", "005F65", "99313A"]
        static let highDark = ["ACCFFF", "90EDBE", "FFC18A", "D9BBFF", "84E7EF", "FFADB2"]
        static let lightTints = ["D7E8FB", "D0ECDC", "FBE3CB", "EADBFA", "CCECEF", "FAD6D9"]
        static let darkTints = ["243F61", "204B3A", "573920", "463158", "19434A", "5C2932"]

        func color(_ role: Paint) -> String {
            switch role {
            case .ink: return dark ? (contrast ? "FFFFFF" : "F3F4F6") : (contrast ? "08080A" : "17181A")
            case .node: return dark ? "34363B" : "F2F2F3"
            case .border: return dark ? (contrast ? "D1D5DD" : "81858E") : (contrast ? "646770" : "B9BBC0")
            case .line: return dark ? (contrast ? "FFFFFF" : "C3C7CF") : (contrast ? "303136" : "75777B")
            case .group: return dark ? "27292D" : "FAFAFB"
            case .paper: return dark ? (contrast ? "000000" : "18191C") : "FFFFFF"
            case .series(let i):
                let colors = dark ? Self.deep : Self.light
                let high = dark ? Self.highDark : Self.highLight
                let slot = i % colors.count
                return contrast && slot < high.count ? high[slot] : colors[slot]
            case .tint(let i):
                let colors = dark ? Self.darkTints : Self.lightTints
                return colors[i % colors.count]
            }
        }
    }
}
