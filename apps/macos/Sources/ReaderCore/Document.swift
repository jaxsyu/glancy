import Foundation
import Markdown

/// All ranges use UTF-16 so the model, TextKit and pasteboard agree.
public struct Block {
    public enum Kind: Equatable { case heading(Int), paragraph, quote, table, code }
    public enum Style { case bold, emphasis, mono, link(String), strikethrough, listMarker, image(source: ImageSource, alt: String) }
    public let kind: Kind
    public let text: String
    public let spans: [(NSRange, Style)]
    fileprivate let headingPath: [String]
    public var section: String { headingPath.last ?? "" }
    public let range: NSRange

    public var embedded: Bool { kind == .table || kind == .code }

    /// A table has one outer offset but its cells use the same local UTF-16
    /// coordinates as an ordinary paragraph.
    public func plainText(in range: NSRange) -> String {
        let string = text as NSString
        guard range.location >= 0, range.location <= string.length, range.length >= 0,
              range.length <= string.length - range.location else { return "" }
        let end = NSMaxRange(range)
        var cursor = range.location
        var result = ""
        for (span, style) in spans {
            guard case let .image(_, alt) = style, span.location >= cursor, span.location < end else { continue }
            result += string.substring(with: NSRange(location: cursor, length: span.location - cursor)) + alt
            cursor = NSMaxRange(span)
        }
        return result + string.substring(with: NSRange(location: cursor, length: end - cursor))
    }
}

private struct InlineText {
    var text = ""
    var spans: [(NSRange, Block.Style)] = []

    mutating func appendHTML(_ raw: String) {
        guard let image = HTMLImage(raw) else { text += raw; return }
        spans.append((NSRange(location: text.utf16.count, length: 1), .image(source: image.source, alt: image.alt)))
        text += "\u{fffc}"
    }

    mutating func append(_ node: Markup, source: LiteralSource, dropping: Int = 0) {
        let start = text.utf16.count
        var style: Block.Style?
        switch node {
        case let t as Text: text += t.string
        case let t as InlineCode: text += t.code; style = .mono
        case is SoftBreak: text += " "
        case is LineBreak: text += "\u{2028}"
        case let image as Image:
            text += "\u{fffc}"
            style = .image(source: ImageSource(image.source ?? ""), alt: image.plainText)
        case let html as InlineHTML: appendHTML(html.rawHTML)
        default:
            let runs = source.runs(in: node)
            var skip = 0
            for (index, child) in node.children.enumerated() where index >= skip {
                if let run = runs[index] {
                    text += run.text.dropFirst(index == 0 ? dropping : 0)
                    skip = run.end
                } else if index == 0, dropping > 0, let first = child as? Text {
                    text += first.string.dropFirst(dropping)
                } else {
                    append(child, source: source)
                }
            }
            if node is Strikethrough { style = .strikethrough }
            if node is Strong { style = .bold }
            if node is Emphasis { style = .emphasis }
            if let link = node as? Link { style = .link(link.destination ?? "") }
        }
        if let style { spans.append((NSRange(location: start, length: text.utf16.count - start), style)) }
    }
}

private struct Builder {
    let source: LiteralSource
    var blocks: [Block] = []
    var headingPath: [String] = []
    var position = 0

    mutating func add(_ kind: Block.Kind, _ content: InlineText) {
        if case .heading(let level) = kind {
            // Keep skipped levels distinct, sharing the path until the next heading.
            headingPath = Array(headingPath.prefix(level - 1))
            while headingPath.count < level - 1 { headingPath.append("") }
            headingPath.append(content.text)
        }
        let count = kind == .table || kind == .code ? 1 : content.text.utf16.count
        guard count > 0 else { return }
        blocks.append(Block(kind: kind, text: content.text, spans: content.spans, headingPath: headingPath,
                            range: NSRange(location: position, length: count)))
        position += count + 1
    }

    mutating func build(_ document: Document) {
        let displays = source.displays(in: document)
        var skip = 0
        for (index, child) in document.children.enumerated() where index >= skip {
            if let display = displays[index] {
                add(.paragraph, InlineText(text: display.text))
                skip = display.end
            } else {
                visit(child)
            }
        }
    }

    mutating func visit(_ node: Markup, prefix: String = "", inQuote: Bool = false, depth: Int = 0, dropping: Int = 0) {
        switch node {
        case let table as Table:
            let rows = [table.head as Markup] + Array(table.body.children)
            var content = InlineText()
            var offset = 0
            for (rowIndex, row) in rows.enumerated() {
                source.alignTableRow(row)
                if rowIndex > 0 { content.text += "\n"; offset += 1 }
                for (column, cell) in row.children.enumerated() {
                    if column > 0 { content.text += "\t"; offset += 1 }
                    var value = InlineText()
                    value.append(cell, source: source)
                    for (range, style) in value.spans {
                        switch style {
                        case .image, .strikethrough, .link:
                            content.spans.append((NSRange(location: offset + range.location, length: range.length), style))
                        default: break
                        }
                    }
                    content.text += value.text
                    offset += value.text.utf16.count
                }
            }
            add(.table, content)
        case let code as CodeBlock:
            add(.code, InlineText(text: code.code))
        case is Heading, is Paragraph, is HTMLBlock:
            var content = InlineText(text: prefix)
            if !prefix.isEmpty { content.spans.append((NSRange(location: 0, length: prefix.utf16.count), .listMarker)) }
            if let html = node as? HTMLBlock {
                // cmark adds a trailing LF. The block separator already supplies one.
                var raw = html.rawHTML
                if raw.last == "\n" { raw.removeLast() }
                content.appendHTML(raw)
            } else {
                content.append(node, source: source, dropping: dropping)
            }
            let kind = (node as? Heading).map { Block.Kind.heading($0.level) }
            add(kind ?? (inQuote ? .quote : .paragraph), content)
        case let list as ListItemContainer:
            for (index, item) in list.listItems.enumerated() {
                let number = (node as? OrderedList).map { "\($0.startIndex + UInt(index)). " }
                let first = item.child(at: 0)
                let task = source.task(item, first: first)
                let box = task.box.map { $0 == .checked ? "☑  " : "☐  " }
                let marker = String(repeating: "    ", count: depth)
                    + (number ?? (box == nil ? "•  " : "")) + (box ?? "")
                // A task can be empty or start with a sublist or fenced block.
                let separate = !(first is Paragraph || first is Heading || first is HTMLBlock || first is BlockQuote)
                if separate { add(inQuote ? .quote : .paragraph, InlineText(text: marker)) }
                for (i, child) in item.children.enumerated() {
                    let indent = i == 0 && !separate ? marker : String(repeating: " ", count: marker.count)
                    visit(child, prefix: indent, inQuote: inQuote, depth: depth + 1, dropping: i == 0 ? task.skip : 0)
                }
            }
        case is ThematicBreak:
            add(.quote, InlineText(text: "────────"))
        default:
            for (index, child) in node.children.enumerated() {
                visit(child, prefix: index == 0 ? prefix : "", inQuote: inQuote || node is BlockQuote, depth: depth)
            }
        }
    }
}

public struct ReadingDocument {
    public let blocks: [Block]
    public init(markdown: String) {
        var builder = Builder(source: LiteralSource(markdown))
        builder.build(Document(parsing: markdown))
        blocks = builder.blocks
    }

    public struct Hit {
        public let block: Int
        public let local: NSRange
    }

    public func matches(_ query: String, cancelled: () -> Bool = { false }) -> [Hit] {
        guard !query.isEmpty else { return [] }
        var hits: [Hit] = []
        for (index, block) in blocks.enumerated() {
            if cancelled() { return [] }
            let text = block.text as NSString
            var start = 0
            while start < text.length {
                let match = text.range(of: query, options: [.caseInsensitive],
                                       range: NSRange(location: start, length: text.length - start))
                guard match.location != NSNotFound, match.length > 0 else { break }
                hits.append(Hit(block: index, local: match))
                start = NSMaxRange(match)
            }
        }
        return hits
    }

    public func index(at position: Int) -> Int? {
        guard !blocks.isEmpty else { return nil }
        var low = 0, high = blocks.count
        while low + 1 < high {
            let mid = (low + high) / 2
            if blocks[mid].range.location <= position { low = mid } else { high = mid }
        }
        return low
    }

    public func plainText(in selection: NSRange) -> String {
        guard let first = index(at: selection.location), selection.length > 0 else { return "" }
        var result = ""
        for block in blocks[first...] {
            if block.range.location >= NSMaxRange(selection) { break }
            let part = NSIntersectionRange(block.range, selection)
            if part.length > 0 {
                let local = block.embedded ? NSRange(location: 0, length: block.text.utf16.count)
                    : NSRange(location: part.location - block.range.location, length: part.length)
                result += block.plainText(in: local)
            }
            if NSLocationInRange(NSMaxRange(block.range), selection) && !result.hasSuffix("\n") { result += "\n" }
        }
        return result
    }

    public struct Anchor {
        let block: Block
        public let index: Int
        let previous: String?
        let next: String?
        public let localOffset: Int
        public let viewportOffset: Double
        public let fraction: Double
    }

    private func neighbor(_ index: Int) -> String? {
        blocks.indices.contains(index) ? blocks[index].text : nil
    }

    public func anchor(at index: Int, localOffset: Int = 0, viewportOffset: Double = 0, fraction: Double) -> Anchor {
        let block = blocks[index]
        return Anchor(block: block, index: index, previous: neighbor(index - 1), next: neighbor(index + 1),
                      localOffset: min(max(0, localOffset), block.range.length - 1),
                      viewportOffset: viewportOffset, fraction: min(1, max(0, fraction)))
    }

    /// Unlike a reading anchor, a hit must not fall back to a heading or a nearby index.
    public func restoredIndex(of hit: Hit, from old: ReadingDocument, in hits: [Hit]) -> Int? {
        guard old.blocks.indices.contains(hit.block), !hits.isEmpty else { return nil }
        let original = old.blocks[hit.block]
        let local = hit.local
        let source = original.text as NSString
        guard NSMaxRange(local) <= source.length else { return nil }
        let left = min(12, local.location)
        let right = min(12, source.length - NSMaxRange(local))
        let before = source.substring(with: NSRange(location: local.location - left, length: left))
        let after = source.substring(with: NSRange(location: NSMaxRange(local), length: right))

        func sameContext(_ text: NSString, _ range: NSRange) -> Bool {
            left + right > 0 && range.location >= left && NSMaxRange(range) + right <= text.length &&
                text.substring(with: NSRange(location: range.location - left, length: left)) == before &&
                text.substring(with: NSRange(location: NSMaxRange(range), length: right)) == after
        }

        func canMatch(_ previous: Block, _ current: Block) -> Bool {
            previous.kind == current.kind &&
                (previous.headingPath.isEmpty || previous.headingPath == current.headingPath)
        }

        func context(_ oldIndex: Int, _ newIndex: Int) -> Int {
            var same = 0
            for delta in [-1, 1] {
                if let nearby = old.neighbor(oldIndex + delta), nearby == neighbor(newIndex + delta) { same += 1 }
            }
            return same
        }

        var best: Int?
        var bestRank = (0, 0, 0)
        var start = 0
        while start < hits.count {
            let index = hits[start].block
            let block = blocks[index]
            var end = start + 1
            while end < hits.count && hits[end].block == index { end += 1 }
            defer { start = end }
            guard canMatch(original, block) else { continue }
            let identical = block.text == original.text
            let text = block.text as NSString
            let rank = (identical ? 2 : 1, block.headingPath == original.headingPath ? 1 : 0,
                        context(hit.block, index))
            guard rank >= bestRank else { continue }
            for i in start..<end {
                let range = hits[i].local
                guard identical ? range == local : sameContext(text, range) else { continue }
                best = rank == bestRank ? nil : i
                bestRank = rank
            }
        }
        guard let best else { return nil }
        let index = hits[best].block
        let candidate = blocks[index]
        // A unique result in an edited block can still match two old occurrences.
        if candidate.text != original.text {
            let word = source.substring(with: local)
            var cursor = 0
            while cursor < source.length {
                let other = source.range(of: word, options: .caseInsensitive,
                                         range: NSRange(location: cursor, length: source.length - cursor))
                guard other.location != NSNotFound, other.length > 0 else { break }
                if other != local && sameContext(source, other) { return nil }
                cursor = NSMaxRange(other)
            }
        }
        let edited = candidate.text != original.text || candidate.headingPath != original.headingPath
        for i in old.blocks.indices where i != hit.block {
            let other = old.blocks[i]
            guard canMatch(other, candidate) else { continue }
            if other.headingPath == original.headingPath, other.text == original.text {
                // Only the neighbors can distinguish duplicate originals.
                if context(i, index) >= bestRank.2 { return nil }
            } else if edited, other.text == candidate.text {
                // An unchanged old block owns its hits ahead of a partial context match.
                return nil
            }
        }
        return best
    }

    public enum Destination: Equatable {
        case block(Int), section(Int), fraction
    }

    public func restore(_ anchor: Anchor) -> Destination {
        let reference = anchor.block
        var heading: Int?
        var headingRank = 0
        var best: Int?
        var rank = (-1, 0, 0)
        // Inserting an ancestor can change the path but leave the chapter intact.
        func scope(_ block: Block) -> Int {
            if block.headingPath == reference.headingPath { return 2 }
            return block.section == reference.section ? 1 : 0
        }
        for (index, block) in blocks.enumerated() {
            if case .heading = block.kind, scope(block) > headingRank {
                heading = index
                headingRank = scope(block)
            }
            guard block.kind == reference.kind, block.text == reference.text else { continue }
            let chapter = scope(block)
            let previous = anchor.previous != nil && neighbor(index - 1) == anchor.previous ? 1 : 0
            let next = anchor.next != nil && neighbor(index + 1) == anchor.next ? 1 : 0
            // A changed heading needs evidence from the surrounding paragraphs.
            guard chapter > 0 || previous + next > 0 else { continue }
            let score = (chapter, previous + next, -abs(index - anchor.index))
            if score > rank {
                rank = score
                best = index
            }
        }
        if let best, rank.0 >= headingRank { return .block(best) }
        if let heading { return .section(heading) }
        return .fraction
    }
}
