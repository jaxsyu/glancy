import Foundation
import Markdown

/// All ranges use UTF-16 so the model, TextKit and pasteboard agree.
public struct Block {
    public enum Kind: Equatable { case heading(Int), paragraph, quote, table, code }
    public enum Style { case bold, emphasis, mono, link, image(source: ImageSource, alt: String) }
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

    mutating func append(_ node: Markup) {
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
        case is InlineHTML: break
        default:
            for child in node.children { append(child) }
            if node is Strong { style = .bold }
            if node is Emphasis { style = .emphasis }
            if node is Link { style = .link }
        }
        if let style { spans.append((NSRange(location: start, length: text.utf16.count - start), style)) }
    }
}

private struct Builder {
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

    mutating func visit(_ node: Markup, prefix: String = "", inQuote: Bool = false, depth: Int = 0) {
        switch node {
        case let table as Table:
            let rows = [table.head as Markup] + Array(table.body.children)
            var content = InlineText()
            var offset = 0
            for (rowIndex, row) in rows.enumerated() {
                if rowIndex > 0 { content.text += "\n"; offset += 1 }
                for (column, cell) in row.children.enumerated() {
                    if column > 0 { content.text += "\t"; offset += 1 }
                    var value = InlineText()
                    value.append(cell)
                    for (range, style) in value.spans {
                        if case .image = style {
                            content.spans.append((NSRange(location: offset + range.location, length: range.length), style))
                        }
                    }
                    content.text += value.text
                    offset += value.text.utf16.count
                }
            }
            add(.table, content)
        case let code as CodeBlock:
            add(.code, InlineText(text: code.code))
        case is Heading, is Paragraph:
            var content = InlineText(text: prefix)
            content.append(node)
            let kind = (node as? Heading).map { Block.Kind.heading($0.level) }
            add(kind ?? (inQuote ? .quote : .paragraph), content)
        case is UnorderedList, is OrderedList:
            for (index, item) in node.children.enumerated() {
                let marker = (node as? OrderedList).map { "\($0.startIndex + UInt(index)). " } ?? "•  "
                visit(item, prefix: String(repeating: "    ", count: depth) + marker,
                      inQuote: inQuote, depth: depth + 1)
            }
        case is ThematicBreak:
            add(.quote, InlineText(text: "────────"))
        case is HTMLBlock: break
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
        var builder = Builder()
        builder.visit(Document(parsing: markdown))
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
        let index: Int
        let previous: String?
        let next: String?
        public let fraction: Double
    }

    private func neighbor(_ index: Int) -> String? {
        blocks.indices.contains(index) ? blocks[index].text : nil
    }

    public func anchor(at index: Int, fraction: Double) -> Anchor {
        Anchor(block: blocks[index], index: index, previous: neighbor(index - 1),
               next: neighbor(index + 1), fraction: fraction)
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

    /// A nil result instructs the scroll view to use the saved reading fraction.
    public func restore(_ anchor: Anchor) -> Int? {
        let reference = anchor.block
        let named = blocks.indices.filter { blocks[$0].section == reference.section }
        let samePath = named.filter { blocks[$0].headingPath == reference.headingPath }
        let section = samePath.isEmpty ? named : samePath
        let candidates = section.filter { blocks[$0].text == reference.text && blocks[$0].kind == reference.kind }
        func rank(_ index: Int) -> (Int, Int) {
            let previous = neighbor(index - 1) == anchor.previous ? 1 : 0
            let next = neighbor(index + 1) == anchor.next ? 1 : 0
            return (previous + next, -abs(index - anchor.index))
        }
        return candidates.max { rank($0) < rank($1) }
            ?? section.first { if case .heading = blocks[$0].kind { return true }; return false }
    }
}
