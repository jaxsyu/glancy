import Foundation
import Markdown

public struct HTMLSource {
    public let range: NSRange
    public let original: String
}

public struct HTMLDisclosure {
    public let summary: Int
    public let end: Int
    public let open: Bool
    public let range: NSRange
}

public final class HTMLLayout {
    public let source: String?
    public let fragments: [HTMLSource]
    let heading: Int?
    public internal(set) var alignment: Block.Alignment?
    public internal(set) var summary = false
    // Existing position records identify an automatically titled summary by this text.
    static let legacySummary = "详情"
    var generatedSummary = false
    public internal(set) var box: HTMLStyle?
    public internal(set) var first = false
    public internal(set) var last = false
    public internal(set) var cells: [[Block.Alignment]] = []
    public internal(set) var cellBackgrounds: [Int: [(column: Int, range: NSRange, color: Int)]] = [:]
    public internal(set) var header = false

    init(source: String?, fragments: [HTMLSource], heading: Int?) {
        self.source = source
        self.fragments = fragments
        self.heading = heading
    }

    public func original(at offset: Int) -> String? {
        fragments.first { NSLocationInRange(offset, $0.range) }?.original ?? source
    }
}

extension HTMLFragment {
    static func parse(_ raw: String) throws -> [HTMLNode] {
        var parser = Self()
        try parser.read(raw)
        return try parser.finish()
    }

    static func end(_ pairs: [Int: Int], from start: Int) -> Int {
        var i = start, last = start
        while i <= last {
            if let close = pairs[i] { last = max(last, close) }
            i += 1
        }
        return last
    }
}

extension InlineText {
    mutating func merge(_ other: InlineText, offset: Int) {
        func shifted(_ range: NSRange) -> NSRange { NSRange(location: range.location + offset, length: range.length) }
        text += other.text
        for (range, style) in other.spans { spans.append((shifted(range), style)) }
        for item in other.formulas { formulas.append(.init(range: shifted(item.range), delimiter: item.delimiter)) }
        for item in other.fragments { fragments.append(.init(range: shifted(item.range), original: item.original)) }
    }

    mutating func appendHTMLChildren(_ nodes: [Markup], source: LiteralSource, runs: [Int: LiteralSource.Run], dropping: Int) {
        let pairs = HTMLFragment.groups(nodes, inline: true)
        var i = 0
        while i < nodes.count {
            let start = i
            guard nodes[i] is InlineHTML else {
                while i < nodes.count && !(nodes[i] is InlineHTML) { i += 1 }
                appendChildren(nodes[start..<i], source: source, runs: runs, dropping: start == 0 ? dropping : 0,
                               baseIndex: start)
                continue
            }
            var end = HTMLFragment.end(pairs, from: i)
            // Adjacent images share one validation boundary even when separated by whitespace.
            while end + 1 < nodes.count {
                var next = end + 1
                if nodes[next] is SoftBreak || (nodes[next] as? Text)?.string.allSatisfy(\.isWhitespace) == true { next += 1 }
                guard next < nodes.count, nodes[next] is InlineHTML else { break }
                end = HTMLFragment.end(pairs, from: next)
            }
            i = end + 1
            guard let raw = source.original(nodes[start], through: nodes[end]), !raw.isEmpty else {
                text += source.originalLines(nodes[start], through: nodes[end])
                continue
            }
            do {
                guard raw.utf8.count <= HTMLFragment.limit else { throw HTMLFailure.invalid }
                var parser = HTMLFragment()
                var cursor = start
                while cursor <= end {
                    if let html = nodes[cursor] as? InlineHTML {
                        if let last = pairs[cursor], last > cursor,
                           try parser.readInlineCode(html, through: nodes[last], source: source) {
                            cursor = last + 1
                        } else {
                            try parser.read(html.rawHTML)
                            cursor += 1
                        }
                    } else {
                        let first = cursor
                        while cursor <= end && !(nodes[cursor] is InlineHTML) { cursor += 1 }
                        var value = InlineText()
                        value.appendChildren(nodes[first..<cursor], source: source, runs: runs, baseIndex: first)
                        try parser.append(HTMLNode(inline: value))
                    }
                }
                let elements = try parser.finish()
                guard !elements.contains(where: { $0.isBlock }) else { throw HTMLFailure.invalid }
                appendHTML(elements, raw: raw)
            } catch { text += raw }
        }
    }

    mutating func appendHTML(_ nodes: [HTMLNode], raw: String) {
        let start = text.utf16.count
        for node in nodes { append(node) }
        let length = text.utf16.count - start
        if length == 0 { text += raw }
        else { fragments.append(.init(range: NSRange(location: start, length: length), original: raw)) }
    }

    mutating func append(_ node: HTMLNode) {
        let start = text.utf16.count
        let firstSpan = spans.count
        if let value = node.inline {
            merge(value, offset: start)
        } else if let image = node.image {
            text += "\u{fffc}"
            spans.append((NSRange(location: start, length: 1),
                          .image(source: image.source, alt: image.alt, options: image.options)))
        } else if node.name == "br" {
            text += "\u{2028}"
        } else if node.name == "code" {
            text += node.text.replacingOccurrences(of: "\n", with: "\u{2028}")
        } else if node.name.isEmpty {
            for piece in node.text.split(omittingEmptySubsequences: false, whereSeparator: { $0 == " " || $0 == "\t" || $0.isNewline }).enumerated() {
                if piece.offset > 0 && !text.isEmpty && !text.hasSuffix(" ") { text += " " }
                text += piece.element
            }
        } else {
            var children = node.children[...]
            if node.name == "a" || node.name == "summary" {
                while children.first?.blank == true { children = children.dropFirst() }
                while children.last?.blank == true { children = children.dropLast() }
            }
            for child in children { append(child) }
        }
        let range = NSRange(location: start, length: text.utf16.count - start)
        if range.length > 0 {
            for style in node.style.styles {
                // Paint enclosing colours before child colours, marks and keycaps.
                switch style {
                case .background, .color, .link: spans.insert((range, style), at: firstSpan)
                default: spans.append((range, style))
                }
            }
        }
    }
}

extension Builder {
    mutating func visitHTMLBlocks(_ nodes: [Markup], displays: [Int: LiteralSource.Run]) {
        let pairs = HTMLFragment.groups(nodes, inline: false)
        var i = 0
        while i < nodes.count {
            let start = i
            if let display = displays[i] {
                preserveGap(before: nodes[i])
                add(.paragraph, InlineText(text: display.text), display: true)
                i = display.end
                continue
            }
            guard let first = nodes[i] as? HTMLBlock else { visit(nodes[i]); i += 1; continue }
            preserveGap(before: first)
            let end = HTMLFragment.end(pairs, from: i)
            i = end + 1
            guard let raw = start == end ? source.original(first) : source.original(first, through: nodes[end]) else {
                add(.paragraph, InlineText(text: source.originalLines(first, through: nodes[end])))
                continue
            }
            do {
                guard raw.utf8.count <= HTMLFragment.limit else { throw HTMLFailure.invalid }
                var parser = HTMLFragment()
                var cursor = start
                while cursor <= end {
                    if let html = nodes[cursor] as? HTMLBlock {
                        try parser.read(source.original(html))
                        cursor += 1
                    } else if let run = displays[cursor], run.end <= end {
                        try parser.append(HTMLNode(name: "#markdown", display: run.text))
                        cursor = run.end
                    } else {
                        let from = cursor
                        repeat { cursor += 1 } while cursor <= end && !(nodes[cursor] is HTMLBlock) && displays[cursor] == nil
                        try parser.append(HTMLNode(name: "#markdown", markdown: Array(nodes[from..<cursor])))
                    }
                }
                let children = try parser.finish()
                let before = blocks.count
                htmlSource = raw
                renderHTML(children)
                htmlSource = nil
                if blocks.count == before { throw HTMLFailure.invalid }
            } catch {
                add(.paragraph, InlineText(text: raw))
            }
        }
        disclosures.sort { $0.summary < $1.summary }
    }

    private mutating func renderHTML(_ nodes: [HTMLNode], quote: Bool = false, depth: Int = 0,
                                     marker: (String, Block.ListMarker)? = nil) {
        var content = InlineText(text: marker?.0 ?? "")
        if let marker { content.spans.append((NSRange(location: 0, length: marker.0.utf16.count), .listMarker)) }
        func flush(_ builder: inout Builder) {
            if content.text.last == " " && content.spans.allSatisfy({ NSMaxRange($0.0) < content.text.utf16.count }) { content.text.removeLast() }
            guard !content.text.isEmpty else { return }
            let detail: Block.Detail = marker.flatMap { m in
                if case .listMarker? = content.spans.first?.1 { return .list(m.1) }
                return nil
            } ?? .none
            builder.add(quote ? .quote : .paragraph, content, detail: detail)
            content = InlineText()
        }
        for node in nodes {
            guard node.isBlock else { content.append(node); continue }
            flush(&self)
            let first = blocks.count
            let wasLocal = localHeadings
            localHeadings = true
            defer { localHeadings = wasLocal }
            switch node.name {
            case "#markdown":
                if let display = node.display { add(.paragraph, InlineText(text: display), display: true) }
                for child in node.markdown { visit(child, inQuote: quote) }
            case "h1", "h2", "h3", "h4", "h5", "h6", "summary":
                var title = InlineText()
                for child in node.children { title.append(child) }
                localHeadings = wasLocal
                if let level = Int(node.name.dropFirst()) { add(.heading(level), title) }
                else {
                    let generated = title.text.isEmpty
                    if generated { title.text = defaultSummary }
                    add(.paragraph, title)
                    blocks[first].html?.summary = true
                    blocks[first].html?.generatedSummary = generated
                }
            case "details":
                renderHTML(node.children, quote: quote, depth: depth)
                if blocks.count > first {
                    let start = NSMaxRange(blocks[first].range) + 1
                    disclosures.append(.init(summary: first, end: blocks.count, open: node.attributes["open"] != nil,
                                             range: NSRange(location: start, length: position - start)))
                }
            case "ul", "ol":
                let ordered = node.name == "ol"
                for (index, li) in node.content.enumerated() {
                    let prefix = String(repeating: "    ", count: min(depth, 4)) + (ordered ? "\(index + 1). " : "•  ")
                    let info = Block.ListMarker(depth: min(depth, 4), ordered: ordered, checked: nil, continuation: false)
                    renderHTML(li.children, quote: quote, depth: depth + 1, marker: (prefix, info))
                }
            case "hr": add(.quote, InlineText(text: "────────"), detail: .rule)
            case "pre": add(.code, InlineText(text: node.text), detail: .code(nil))
            case "table": renderTable(node)
            case "blockquote":
                renderHTML(node.children, quote: true, depth: depth)
                if !quote, first < blocks.count { blocks[first].startsQuote = true }
            default: renderHTML(node.children, quote: quote, depth: depth)
            }
            let last = blocks.count - 1
            for index in first..<blocks.count {
                if blocks[index].html?.alignment == nil { blocks[index].html?.alignment = node.style.alignment }
                if node.style.box {
                    blocks[index].html?.box = node.style
                    blocks[index].html?.first = index == first
                    blocks[index].html?.last = index == last
                }
                if !node.style.styles.isEmpty {
                    let range = NSRange(location: 0, length: blocks[index].text.utf16.count)
                    blocks[index].spans.insert(contentsOf: node.style.styles.map { (range, $0) }, at: 0)
                }
            }
        }
        flush(&self)
    }

    private mutating func renderTable(_ node: HTMLNode) {
        let rows = node.tableRows
        let defaults = rows[0].content.map { $0.style.alignment ?? node.style.alignment ?? .left }
        var content = InlineText()
        var alignments: [[Block.Alignment]] = []
        var backgrounds: [Int: [(column: Int, range: NSRange, color: Int)]] = [:]
        for (i, row) in rows.enumerated() {
            if i > 0 { content.text += "\n" }
            var align: [Block.Alignment] = []
            for (j, cell) in row.content.enumerated() {
                if j > 0 { content.text += "\t" }
                align.append(cell.style.alignment ?? defaults[j])
                let start = content.text.utf16.count
                var value = InlineText()
                value.append(cell)
                content.merge(value, offset: start)
                let range = NSRange(location: start, length: value.text.utf16.count)
                if let color = cell.style.background { backgrounds[i, default: []].append((j, range, color)) }
                if cell.name == "th" { content.spans.append((range, .bold)) }
            }
            alignments.append(align)
        }
        add(.table, content, detail: .table(defaults))
        blocks[blocks.count - 1].html?.cells = alignments
        blocks[blocks.count - 1].html?.cellBackgrounds = backgrounds
        blocks[blocks.count - 1].html?.header = rows[0].content.allSatisfy { $0.name == "th" }
    }
}
