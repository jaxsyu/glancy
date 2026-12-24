import Foundation
import Markdown

enum HTMLFailure: Error { case invalid }

/// A fragment is either completely validated or entirely inert. Intermediate
/// nodes have no side effects and never reach the image or navigation queues.
struct HTMLNode {
    var name = ""
    var text = ""
    var attributes: [String: String] = [:]
    var style = HTMLStyle()
    var children: [HTMLNode] = []
    var markdown: [Markup] = []
    var display: String?
    var inline: InlineText?
    var image: HTMLImage?
    var isBlock: Bool { Self.blocks.contains(name) || name == "#markdown" }
    static let blocks: Set<String> = ["div", "p", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote",
        "ul", "ol", "li", "pre", "hr", "center", "table", "details", "summary", "article", "section",
        "header", "footer", "aside", "figure", "figcaption", "main", "address"]
    static let void: Set<String> = ["br", "hr", "img", "wbr", "source", "track", "input", "area",
                                    "base", "col", "embed", "link", "meta", "param"]
    static let cells: Set<String> = ["th", "td"]
    private static let active: Set<String> = ["script", "style", "iframe", "object", "embed", "applet", "form",
        "button", "input", "select", "option", "textarea", "link", "meta", "base", "svg", "math", "canvas",
        "template", "noscript", "frame", "frameset", "portal", "area", "map", "picture", "source", "track"]
    private static let containers: Set<String> = ["div", "center", "blockquote", "li", "details", "article",
        "section", "header", "footer", "aside", "figure", "figcaption", "main", "address"]
    private static let structural: Set<String> = ["table", "thead", "tbody", "tfoot", "tr", "ol", "ul"]
    private static let inlineTags: Set<String> = ["b", "strong", "i", "em", "u", "s", "del", "mark", "sub",
        "sup", "kbd", "small", "span", "code", "br", "a", "img"]

    mutating func validate() throws {
        guard !Self.active.contains(name) else { throw HTMLFailure.invalid }
        let keys = Set(attributes.keys)
        var allowed: Set<String> = ["title"]
        if name == "img" {
            allowed.formUnion(["src", "alt", "width", "height"])
            guard let value = HTMLImage(attributes) else { throw HTMLFailure.invalid }
            image = value
        } else {
            if isBlock || Self.cells.contains(name) { allowed.insert("align") }
            if isBlock || Self.cells.contains(name) || Self.inlineTags.contains(name) { allowed.insert("style") }
            if name == "details" { allowed.insert("open") }
            if name == "a" {
                allowed.insert("href")
                guard let href = attributes["href"], href.utf8.count <= 8192,
                      MarkdownLink(href) != .unsupported else { throw HTMLFailure.invalid }
            }
            style = try HTMLStyle(attributes, block: isBlock || Self.cells.contains(name))
        }
        guard keys.isSubset(of: allowed) else { throw HTMLFailure.invalid }
        switch name {
        case "b", "strong": style.styles.append(.bold)
        case "em", "i": style.styles.append(.emphasis)
        case "u": style.styles.append(.underline)
        case "s", "del": style.styles.append(.strikethrough)
        case "mark": style.styles.append(.mark)
        case "kbd": style.styles.append(.key)
        case "sub": style.styles.append(.subscriptText)
        case "sup": style.styles.append(.superscriptText)
        case "small": style.styles.append(.small)
        case "code": style.styles.append(.mono)
        case "a": style.styles.append(.link(attributes["href"]!))
        case "center": style.alignment = .center
        default: break
        }
    }

    private static let required: [String: Set<String>] = ["tr": ["table", "thead", "tbody", "tfoot"],
            "td": ["tr"], "th": ["tr"], "thead": ["table"], "tbody": ["table"], "tfoot": ["table"],
            "summary": ["details"], "li": ["ul", "ol"]]

    func check(parent: String, ancestors: Set<String>) throws {
        if let parents = Self.required[name] {
            guard parents.contains(parent) else { throw HTMLFailure.invalid }
        } else if Self.structural.contains(parent) { throw HTMLFailure.invalid }
        // br uses U+2028 inside a cell. Literal code must not inject structural tabs or rows.
        if !ancestors.isDisjoint(with: Self.cells), name == "code",
           text.contains(where: { $0.isNewline || $0 == "\t" }) { throw HTMLFailure.invalid }
        if isBlock, parent != "", !Self.containers.contains(parent), name != "li" { throw HTMLFailure.invalid }
        if name == "table" && ancestors.contains("table") || name == "a" && ancestors.contains("a") {
            throw HTMLFailure.invalid
        }
        let resource = inline?.spans.contains { _, style in
            switch style {
            case .image, .link: return true
            default: return false
            }
        } ?? false
        if (resource || name == "img" || name == "a"), !ancestors.allSatisfy({
            Self.blocks.contains($0) || Self.inlineTags.contains($0) || Self.structural.contains($0) || Self.cells.contains($0)
        }) { throw HTMLFailure.invalid }
    }

    var blank: Bool { name.isEmpty && inline == nil && text.allSatisfy(\.isWhitespace) }
    var content: [HTMLNode] { children.filter { !$0.blank } }

    func finish() throws {
        switch name {
        case "details":
            guard content.first?.name == "summary", content.dropFirst().allSatisfy({ $0.name != "summary" }),
                  content.first?.content.isEmpty == false else { throw HTMLFailure.invalid }
        case "table":
            let rows = tableRows
            guard let count = rows.first?.content.count, (1...64).contains(count), rows.count <= 512,
                  rows.allSatisfy({ $0.content.count == count }) else { throw HTMLFailure.invalid }
        default: break
        }
    }

    var tableRows: [HTMLNode] { content.flatMap { $0.name == "tr" ? [$0] : $0.content } }
}

/// Delimiters are read before decoding entities. A decoded '<' is always text.
private struct HTMLScanner {
    let scanner: Scanner
    static let space = CharacterSet(charactersIn: " \t\r\n")
    static let names = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-")
    static let stop = space.union(CharacterSet(charactersIn: "\"'`=<>"))
    init(_ raw: String) {
        scanner = Scanner(string: raw)
        scanner.charactersToBeSkipped = nil
    }

    func tag() throws -> (node: HTMLNode, closing: Bool, empty: Bool) {
        guard scanner.scanString("<") != nil else { throw HTMLFailure.invalid }
        let closing = scanner.scanString("/") != nil
        guard let name = scanner.scanCharacters(from: Self.names)?.lowercased(),
              name.utf8.count <= 64, name.first?.isLetter == true else { throw HTMLFailure.invalid }
        var values: [String: String] = [:]
        while true {
            let space = scanner.scanCharacters(from: Self.space)
            if scanner.scanString(">") != nil { break }
            if !closing, HTMLNode.void.contains(name), scanner.scanString("/>") != nil { break }
            guard space != nil, !closing, values.count < 12,
                  let key = scanner.scanCharacters(from: Self.names)?.lowercased(), values[key] == nil
            else { throw HTMLFailure.invalid }
            let end = scanner.currentIndex
            _ = scanner.scanCharacters(from: Self.space)
            if scanner.scanString("=") == nil {
                guard key == "open" else { throw HTMLFailure.invalid }
                scanner.currentIndex = end
                values[key] = ""
                continue
            }
            _ = scanner.scanCharacters(from: Self.space)
            let value: String
            if let quote = scanner.scanString("\"") ?? scanner.scanString("'") {
                value = scanner.scanUpToString(quote) ?? ""
                guard scanner.scanString(quote) != nil, !value.contains("<") else { throw HTMLFailure.invalid }
            } else {
                guard let raw = scanner.scanUpToCharacters(from: Self.stop) else { throw HTMLFailure.invalid }
                value = raw
            }
            guard value.utf8.count <= 8192 else { throw HTMLFailure.invalid }
            values[key] = Self.decode(value)
        }
        return (HTMLNode(name: name, attributes: values), closing, HTMLNode.void.contains(name))
    }

    private static let named = ["amp": "&", "quot": "\"", "apos": "'", "lt": "<", "gt": ">", "nbsp": "\u{a0}",
        "copy": "©", "reg": "®", "mdash": "—", "ndash": "–", "hellip": "…", "middot": "·", "colon": ":"]
    static func decode(_ value: String) -> String {
        guard value.contains("&") else { return value }
        var remaining = value[...], output = ""
        while let amp = remaining.firstIndex(of: "&") {
            output += remaining[..<amp]
            remaining = remaining[remaining.index(after: amp)...]
            if let end = remaining.prefix(12).firstIndex(of: ";") {
                let key = String(remaining[..<end])
                var replacement = named[key]
                if key.hasPrefix("#") {
                    let hex = key.lowercased().hasPrefix("#x")
                    let digits = key.dropFirst(hex ? 2 : 1)
                    if digits.allSatisfy({ $0.isASCII && $0.isHexDigit }),
                       let code = UInt32(digits, radix: hex ? 16 : 10), let scalar = UnicodeScalar(code) {
                        replacement = String(scalar)
                    }
                }
                if let replacement {
                    output += replacement
                    remaining = remaining[remaining.index(after: end)...]
                    continue
                }
            }
            output += "&"
        }
        return output + remaining
    }
}

struct HTMLFragment {
    static let limit = 256 * 1024
    private var stack = [HTMLNode()]
    private var count = 0

    mutating func append(_ child: HTMLNode) throws {
        count += 1
        guard count <= 4096 else { throw HTMLFailure.invalid }
        let parent = stack.last!.name
        if !child.blank { try child.check(parent: parent, ancestors: Set(stack.dropFirst().map(\.name))) }
        stack[stack.count - 1].children.append(child)
    }

    // Only this element is literal. Parsing the whole run again would turn
    // neighbouring backtick examples and escaped tags into active images.
    mutating func readInlineCode(_ first: InlineHTML, through last: Markup, source: LiteralSource) throws -> Bool {
        let opening = first.rawHTML
        guard opening.prefix(5).lowercased() == "<code" else { return false }
        var node = try HTMLScanner(opening).tag().node
        guard node.name == "code" else { return false }
        guard let closing = (last as? InlineHTML)?.rawHTML, closing.lowercased() == "</code>",
              let raw = source.original(first, through: last), raw.hasPrefix(opening), raw.hasSuffix(closing)
        else { throw HTMLFailure.invalid }
        try node.validate()
        let body = raw.dropFirst(opening.count).dropLast(closing.count)
        node.text = HTMLScanner.decode(String(body)).replacingOccurrences(of: "\r\n", with: "\n")
        try append(node)
        return true
    }

    mutating func read(_ raw: String) throws {
        guard raw.utf8.count <= Self.limit, !raw.utf8.contains(0) else { throw HTMLFailure.invalid }
        let input = HTMLScanner(raw)
        let scanner = input.scanner
        while !scanner.isAtEnd {
            if let text = scanner.scanUpToString("<") {
                try append(HTMLNode(text: HTMLScanner.decode(text)))
                continue
            }
            var (node, closing, empty) = try input.tag()
            if closing {
                guard stack.count > 1, stack.last?.name == node.name else { throw HTMLFailure.invalid }
                node = stack.removeLast()
                try node.finish()
                try append(node)
                continue
            }
            try node.validate()
            if empty {
                try append(node)
            } else if node.name == "pre" || node.name == "code" {
                let close = "</" + node.name + ">"
                var body = scanner.scanUpToString(close) ?? ""
                guard scanner.scanString(close) != nil else { throw HTMLFailure.invalid }
                if node.name == "pre", body.lowercased().hasPrefix("<code>"), body.lowercased().hasSuffix("</code>") {
                    body = String(body.dropFirst(6).dropLast(7))
                }
                node.text = HTMLScanner.decode(body).replacingOccurrences(of: "\r\n", with: "\n")
                try append(node)
            } else {
                guard stack.count <= 32 else { throw HTMLFailure.invalid }
                stack.append(node)
            }
        }
    }

    func finish() throws -> [HTMLNode] {
        guard stack.count == 1 else { throw HTMLFailure.invalid }
        return stack[0].children
    }
}

// Match only real HTML boundaries. Markdown fences, backticks and quoted
// attribute values cannot terminate a wrapper across a blank line.
extension HTMLFragment {
    static func groups(_ children: [Markup], inline: Bool) -> [Int: Int] {
        var opened: [String: [Int]] = [:]
        var pairs: [Int: Int] = [:]
        for (i, child) in children.enumerated() {
            guard let raw = inline ? (child as? InlineHTML)?.rawHTML : (child as? HTMLBlock)?.rawHTML else { continue }
            let input = HTMLScanner(raw)
            while !input.scanner.isAtEnd {
                _ = input.scanner.scanUpToString("<")
                guard !input.scanner.isAtEnd else { break }
                let start = input.scanner.currentIndex
                let name: String, closing: Bool
                if !inline, let tag = try? input.tag() {
                    name = tag.node.name
                    closing = tag.closing
                } else {
                    // Still quarantine the entire pair if its attributes are invalid.
                    input.scanner.currentIndex = start
                    _ = input.scanner.scanString("<")
                    closing = input.scanner.scanString("/") != nil
                    guard let key = input.scanner.scanCharacters(from: HTMLScanner.names) else { continue }
                    name = key.lowercased()
                }
                if !inline && !closing && ["pre", "code", "script", "style"].contains(name) {
                    let close = "</" + name + ">"
                    _ = input.scanner.scanUpToString(close)
                    if input.scanner.scanString(close) != nil { continue }
                }
                if closing, let from = opened[name]?.popLast() {
                    pairs[from] = max(i, pairs[from] ?? i)
                } else if !closing && !HTMLNode.void.contains(name) {
                    opened[name, default: []].append(i)
                }
                if inline { break }
            }
        }
        if inline {
            for indices in opened.values {
                for i in indices { pairs[i] = children.count - 1 }
            }
        }
        return pairs
    }
}
