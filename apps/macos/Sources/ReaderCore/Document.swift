import Foundation
import Markdown

/// All ranges use UTF-16 so the model, TextKit and pasteboard agree.
public struct Block {
    public struct ListMarker {
        public let depth: Int
        public let ordered: Bool
        public let checked: Bool?
        public let continuation: Bool
    }

    // Preserve structural information without inserting formatting characters
    // or changing the kind used by existing reading positions.
    public enum Alignment { case left, center, right }
    enum Detail {
        case none, list(ListMarker), rule, table([Alignment]), code(String?)
    }
    fileprivate let detail: Detail
    public var alignments: [Alignment] {
        if case let .table(columns) = detail { return columns }
        return []
    }
    public var language: String? {
        if case let .code(language) = detail { return language }
        return nil
    }
    public var list: ListMarker? {
        if case let .list(marker) = detail { return marker }
        return nil
    }
    public var isRule: Bool {
        if case .rule = detail { return true }
        return false
    }
    public internal(set) var startsQuote = false
    public internal(set) var extraBlankLinesAfter: UInt32 = 0

    public enum Kind: Equatable { case heading(Int), paragraph, quote, table, code }
    public enum Style {
        case bold, emphasis, mono, link(String), strikethrough, listMarker
        case underline, mark, key, small, subscriptText, superscriptText, color(Int), background(Int)
        case image(source: ImageSource, alt: String, options: ImageOptions = ImageOptions())
    }
    public let kind: Kind
    public fileprivate(set) var text: String
    public internal(set) var spans: [(NSRange, Style)]
    fileprivate let headingPath: [String]
    public var section: String { headingPath.last ?? "" }
    public fileprivate(set) var range: NSRange

    public struct Formula {
        public let range: NSRange
        let delimiter: Int
        public func source(in text: NSString) -> String {
            text.substring(with: NSRange(location: range.location + delimiter,
                                          length: range.length - 2 * delimiter))
        }
    }

    public internal(set) var html: HTMLLayout?
    public var presentation: Kind { html?.heading.map(Kind.heading) ?? kind }
    fileprivate var positionText: String { html?.generatedSummary == true ? HTMLLayout.legacySummary : text }

    public let inlineMath: [Formula]
    public let displayMath: Formula?
    public var embedded: Bool { kind == .table || kind == .code || displayMath != nil }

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
            guard case let .image(_, alt, _) = style, span.location >= cursor, span.location < end else { continue }
            result += string.substring(with: NSRange(location: cursor, length: span.location - cursor)) + alt
            cursor = NSMaxRange(span)
        }
        return result + string.substring(with: NSRange(location: cursor, length: end - cursor))
    }
}

struct InlineText {
    var text = ""
    var formulas: [Block.Formula] = []
    var spans: [(NSRange, Block.Style)] = []

    var fragments: [HTMLSource] = []

    mutating func appendChildren<C: Sequence>(_ children: C, source: LiteralSource,
                                              runs: [Int: LiteralSource.Run], dropping: Int = 0, baseIndex: Int = 0)
        where C.Element == Markup {
        var skip = 0
        for (index, child) in children.enumerated() where index >= skip {
            if let run = runs[index + baseIndex] {
                let drop = index == 0 ? dropping : 0
                let base = text.utf16.count - drop
                for formula in run.formulas where formula.range.location >= drop {
                    var range = formula.range
                    range.location += base
                    formulas.append(.init(range: range, delimiter: formula.delimiter))
                }
                text += run.text.dropFirst(drop)
                skip = run.end - baseIndex
            } else if index == 0, dropping > 0, let first = child as? Text {
                text += first.string.dropFirst(dropping)
            } else {
                append(child, source: source)
            }
        }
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
        case let html as InlineHTML: text += html.rawHTML
        default:
            let runs = source.runs(in: node)
            if source.hasHTML, node.children.contains(where: { $0 is InlineHTML }) {
                appendHTMLChildren(Array(node.children), source: source, runs: runs, dropping: dropping)
            } else {
                appendChildren(node.children, source: source, runs: runs, dropping: dropping)
            }
            if node is Strikethrough { style = .strikethrough }
            if node is Strong { style = .bold }
            if node is Emphasis { style = .emphasis }
            if let link = node as? Link { style = .link(link.destination ?? "") }
        }
        if let style { spans.append((NSRange(location: start, length: text.utf16.count - start), style)) }
    }
}

struct Builder {
    let source: LiteralSource
    let defaultSummary: String
    var blocks: [Block] = []
    var headingPath: [String] = []
    var position = 0
    var disclosures: [HTMLDisclosure] = []
    var htmlSource: String?
    var localHeadings = false

    mutating func add(_ kind: Block.Kind, _ content: InlineText, detail: Block.Detail = .none, display: Bool = false) {
        let local: Int?
        if case .heading(let level) = kind, localHeadings { local = level } else { local = nil }
        let kind = local == nil ? kind : .paragraph
        if case .heading(let level) = kind {
            // Keep skipped levels distinct, sharing the path until the next heading.
            headingPath = Array(headingPath.prefix(level - 1))
            while headingPath.count < level - 1 { headingPath.append("") }
            headingPath.append(content.text)
        }
        let fence: Bool
        if case let .code(language) = detail { fence = language?.lowercased() == "math" }
        else { fence = false }
        let length = content.text.utf16.count
        let hasBody = display && length > 4 && content.text.dropFirst(2).dropLast(2).contains { !$0.isWhitespace }
        let math = fence || hasBody
            ? Block.Formula(range: NSRange(location: 0, length: length), delimiter: fence ? 0 : 2) : nil
        let count = kind == .table || kind == .code || math != nil ? 1 : length
        guard count > 0 else { return }
        blocks.append(Block(detail: detail, kind: kind, text: content.text, spans: content.spans, headingPath: headingPath,
                            range: NSRange(location: position, length: count),
                            inlineMath: kind == .paragraph || kind == .quote ? content.formulas : [],
                            displayMath: math))
        if htmlSource != nil || !content.fragments.isEmpty || local != nil {
            blocks[blocks.count - 1].html = HTMLLayout(source: htmlSource, fragments: content.fragments, heading: local)
        }
        position += count + 1
    }

    mutating func preserveGap(before node: Markup) {
        if !blocks.isEmpty, let lines = source.takeExtraBlankLines(before: node) {
            blocks[blocks.count - 1].extraBlankLinesAfter = lines
        }
    }

    mutating func build(_ document: Document) {
        let displays = source.displays(in: document)
        if source.hasHTML && document.children.contains(where: { $0 is HTMLBlock }) {
            visitHTMLBlocks(Array(document.children), displays: displays)
            return
        }
        var skip = 0
        for (index, child) in document.children.enumerated() where index >= skip {
            if let display = displays[index] {
                preserveGap(before: child)
                add(.paragraph, InlineText(text: display.text), display: true)
                skip = display.end
            } else {
                visit(child)
            }
        }
    }

    mutating func visit(_ node: Markup, prefix: String = "", inQuote: Bool = false, depth: Int = 0,
                        dropping: Int = 0, detail: Block.Detail = .none) {
        preserveGap(before: node)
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
                    content.merge(value, offset: offset)
                    offset += value.text.utf16.count
                }
            }
            add(.table, content, detail: .table(table.columnAlignments.map {
                switch $0 {
                case .center: return .center
                case .right: return .right
                default: return .left
                }
            }))
        case let code as CodeBlock:
            let language = code.language?.split(whereSeparator: \.isWhitespace).first.map(String.init)
            add(.code, InlineText(text: code.code), detail: .code(language))
        case is Heading, is Paragraph, is HTMLBlock:
            var content = InlineText(text: prefix)
            if !prefix.isEmpty { content.spans.append((NSRange(location: 0, length: prefix.utf16.count), .listMarker)) }
            if let html = node as? HTMLBlock {
                let raw = source.original(html)
                if let nodes = try? HTMLFragment.parse(raw), !nodes.contains(where: { $0.isBlock }) {
                    content.appendHTML(nodes, raw: raw)
                } else { content.text += raw }
            } else {
                content.append(node, source: source, dropping: dropping)
            }
            let kind = (node as? Heading).map { Block.Kind.heading($0.level) }
            add(kind ?? (inQuote ? .quote : .paragraph), content, detail: detail)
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
                func itemStyle(continuation: Bool) -> Block.Detail {
                    .list(.init(depth: depth, ordered: number != nil, checked: task.box.map { $0 == .checked },
                                continuation: continuation))
                }
                if separate {
                    preserveGap(before: item)
                    let span = NSRange(location: 0, length: marker.utf16.count)
                    add(inQuote ? .quote : .paragraph, InlineText(text: marker, spans: [(span, .listMarker)]),
                        detail: itemStyle(continuation: false))
                }
                for (i, child) in item.children.enumerated() {
                    let indent = i == 0 && !separate ? marker : String(repeating: " ", count: marker.count)
                    visit(child, prefix: indent, inQuote: inQuote, depth: depth + 1, dropping: i == 0 ? task.skip : 0,
                          detail: itemStyle(continuation: i > 0 || separate))
                }
            }
        case is ThematicBreak:
            add(.quote, InlineText(text: "────────"), detail: .rule)
        default:
            let first = blocks.count
            for (index, child) in node.children.enumerated() {
                visit(child, prefix: index == 0 ? prefix : "", inQuote: inQuote || node is BlockQuote, depth: depth,
                      detail: index == 0 ? detail : .none)
            }
            if node is BlockQuote, !inQuote, first < blocks.count { blocks[first].startsQuote = true }
        }
    }
}

public struct ReadingDocument {
    public private(set) var blocks: [Block]
    public private(set) var disclosures: [HTMLDisclosure]
    public init(markdown: String, defaultSummary: String = "", incompleteTail: Bool = false) {
        let markdown = markdown.utf8.starts(with: [0xef, 0xbb, 0xbf]) ? String(markdown.dropFirst()) : markdown
        var builder = Builder(source: LiteralSource(markdown),
                              defaultSummary: defaultSummary.isEmpty ? HTMLLayout.legacySummary : defaultSummary)
        var document = Document(parsing: markdown)
        // A preview prefix can end inside a table, list, fence or paragraph.
        // Drop that entire top-level subtree before converting it to blocks.
        if incompleteTail, document.childCount > 0 {
            let count = document.childCount
            document.replaceChildrenInRange((count - 1)..<count, with: [BlockMarkup]())
        }
        builder.build(document)
        blocks = builder.blocks
        disclosures = builder.disclosures
    }

    // Localizing a generated summary never changes block identity, HTML source
    // or authored text. Rebase only the absolute UTF-16 ranges after it.
    public func replacingDefaultSummary(with title: String) -> Self? {
        guard !title.isEmpty, let first = disclosures.first(where: {
            let block = blocks[$0.summary]
            return block.html?.generatedSummary == true && block.text != title
        }) else { return nil }
        var result = self
        var delta = 0
        for index in first.summary..<blocks.count {
            result.blocks[index].range.location += delta
            if blocks[index].html?.generatedSummary == true {
                result.blocks[index].text = title
                result.blocks[index].range.length = title.utf16.count
                delta += title.utf16.count - blocks[index].range.length
            }
        }
        result.disclosures = disclosures.map { group in
            let start = NSMaxRange(result.blocks[group.summary].range) + 1
            let end = NSMaxRange(result.blocks[group.end - 1].range) + 1
            return HTMLDisclosure(summary: group.summary, end: group.end, open: group.open,
                                  range: NSRange(location: start, length: end - start))
        }
        return result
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

        public func position(digest: Digest) -> Position {
            Position(block: digest(block.kind, block.positionText), path: block.headingPath.map { digest(nil, $0) },
                     previous: previous.map { digest(nil, $0) }, next: next.map { digest(nil, $0) },
                     index: index, localOffset: localOffset, viewportOffset: viewportOffset, fraction: fraction)
        }
    }

    /// The caller supplies the document-specific digest. Only the target includes its block kind.
    public typealias Digest = (Block.Kind?, String) -> Data

    public struct Position: Codable, Equatable {
        fileprivate let block: Data
        fileprivate let path: [Data]
        fileprivate let previous: Data?
        fileprivate let next: Data?
        public let index: Int
        public let localOffset: Int
        public let viewportOffset: Double
        public let fraction: Double

        public func isValid(digestSize: Int) -> Bool {
            index >= 0 && localOffset >= 0 && viewportOffset.isFinite && (0...1).contains(fraction)
                && path.count <= 6 && block.count == digestSize && path.allSatisfy { $0.count == digestSize }
                && (previous == nil || previous?.count == digestSize) && (next == nil || next?.count == digestSize)
        }
    }

    private func neighbor(_ index: Int) -> String? {
        blocks.indices.contains(index) ? blocks[index].positionText : nil
    }

    public func anchor(at index: Int, localOffset: Int = 0, viewportOffset: Double = 0, fraction: Double) -> Anchor {
        let block = blocks[index]
        // Like a hit, a table anchor is local to the cell text stream.
        let offset = block.kind == .table ? ((0..<block.text.utf16.count).contains(localOffset) ? localOffset : 0)
                                         : min(max(0, localOffset), block.range.length - 1)
        return Anchor(block: block, index: index, previous: neighbor(index - 1), next: neighbor(index + 1),
                      localOffset: offset,
                      viewportOffset: viewportOffset, fraction: min(1, max(0, fraction)))
    }

    /// During a live save, one edited value need not invalidate the other cells.
    /// Require the same table context, header, row labels and all separators.
    public func remappedTableAnchor(_ point: Anchor, length: Int = 1) -> Anchor? {
        let previous = point.block
        guard previous.kind == .table, previous.html == nil, blocks.indices.contains(point.index) else { return nil }
        let current = blocks[point.index]
        guard current.kind == .table, current.html == nil, previous.headingPath == current.headingPath,
              previous.alignments == current.alignments, previous.text != current.text,
              neighbor(point.index - 1) == point.previous, neighbor(point.index + 1) == point.next else { return nil }

        let old = previous.text as NSString
        let new = current.text as NSString
        var start = 0
        for (a, b) in zip(previous.text.utf16, current.text.utf16) {
            if a != b { break }
            start += 1
        }
        let separators = CharacterSet(charactersIn: "\t\n")
        let left = old.rangeOfCharacter(from: separators, options: .backwards, range: NSRange(location: 0, length: start))
        guard left.location != NSNotFound, old.substring(with: left) == "\t",
              old.range(of: "\n").location < left.location else { return nil }
        func cellEnd(_ text: NSString) -> Int {
            let rest = NSRange(location: start, length: text.length - start)
            return min(text.length, text.rangeOfCharacter(from: separators, options: [], range: rest).location)
        }
        let end = cellEnd(old)
        let tail = old.length - end
        guard tail == new.length - cellEnd(new),
              previous.text.utf16.suffix(tail).elementsEqual(current.text.utf16.suffix(tail)) else { return nil }
        let offset = point.localOffset
        guard length > 0, length <= old.length - offset, offset + length <= left.location || offset > end else { return nil }
        return anchor(at: point.index, localOffset: offset > end ? offset + new.length - old.length : offset,
                      viewportOffset: point.viewportOffset, fraction: point.fraction)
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
            let cell = !identical && original.kind == .table && index == hit.block
                ? remappedTableAnchor(old.anchor(at: index, localOffset: local.location, fraction: 0), length: local.length)
                : nil
            for i in start..<end {
                let range = hits[i].local
                let sameCell = cell?.localOffset == range.location && range.length == local.length
                guard identical ? range == local : sameCell || sameContext(text, range) else { continue }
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
        return restore(index: anchor.index, matches: { $0.kind == reference.kind && $0.positionText == reference.positionText },
                       scope: { block in
            if block.headingPath == reference.headingPath { return 2 }
            return block.section == reference.section ? 1 : 0
        }, context: { index in
            let previous = anchor.previous != nil && neighbor(index - 1) == anchor.previous ? 1 : 0
            let next = anchor.next != nil && neighbor(index + 1) == anchor.next ? 1 : 0
            return previous + next
        })
    }

    public func restore(_ position: Position, digest: Digest) -> Destination {
        guard position.index >= 0 else { return .fraction }
        func identify(_ text: String) -> Data { digest(nil, text) }
        func matches(_ block: Block) -> Bool { digest(block.kind, block.positionText) == position.block }
        func scope(_ block: Block) -> Int {
            let path = block.headingPath.map(identify)
            if path == position.path { return 2 }
            return path.last == position.path.last ? 1 : 0
        }
        func context(_ index: Int) -> Int {
            let previous = position.previous != nil && neighbor(index - 1).map(identify) == position.previous ? 1 : 0
            let next = position.next != nil && neighbor(index + 1).map(identify) == position.next ? 1 : 0
            return previous + next
        }
        // This is already the maximum possible D7 score. Avoid hashing an unchanged document.
        let index = position.index
        if blocks.indices.contains(index), matches(blocks[index]), scope(blocks[index]) == 2,
           neighbor(index - 1).map(identify) == position.previous, neighbor(index + 1).map(identify) == position.next {
            return .block(index)
        }
        return restore(index: index, matches: matches, scope: scope, context: context)
    }

    private func restore(index original: Int, matches: (Block) -> Bool, scope: (Block) -> Int,
                         context: (Int) -> Int) -> Destination {
        var heading: Int?
        var headingRank = 0
        var best: Int?
        var rank = (-1, 0, 0)
        for (index, block) in blocks.enumerated() {
            if case .heading = block.kind, headingRank < 2 {
                let chapter = scope(block)
                if chapter > headingRank {
                    heading = index
                    headingRank = chapter
                }
            }
            guard matches(block) else { continue }
            let chapter = scope(block)
            let neighbors = context(index)
            // A changed heading needs evidence from the surrounding paragraphs.
            guard chapter > 0 || neighbors > 0 else { continue }
            let score = (chapter, neighbors, -abs(index - original))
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
