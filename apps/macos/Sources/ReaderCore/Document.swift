import Foundation
import Markdown

/// All ranges use UTF-16 so the model, TextKit and pasteboard agree.
public struct Block {
    public enum Kind: Equatable { case heading(Int), paragraph, quote, table, code }
    public enum Style { case bold, emphasis, mono, link, image(String) }
    public let kind: Kind
    public let text: String
    public let spans: [(NSRange, Style)]
    public let section: String
    public let range: NSRange

    public var embedded: Bool { kind == .table || kind == .code }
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
            style = .image(image.source ?? "")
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
    var section = ""
    var position = 0

    mutating func add(_ kind: Block.Kind, _ content: InlineText) {
        if case .heading = kind { section = content.text }
        let count = kind == .table || kind == .code ? 1 : content.text.utf16.count
        guard count > 0 else { return }
        blocks.append(Block(kind: kind, text: content.text, spans: content.spans, section: section,
                            range: NSRange(location: position, length: count)))
        position += count + 1
    }

    mutating func visit(_ node: Markup, prefix: String = "", inQuote: Bool = false, depth: Int = 0) {
        switch node {
        case let table as Table:
            let rows = [table.head as Markup] + Array(table.body.children)
            let lines = rows.map { row in
                row.children.map { cell -> String in
                    var result = InlineText()
                    result.append(cell)
                    return result.text
                }.joined(separator: "\t")
            }
            add(.table, InlineText(text: lines.joined(separator: "\n")))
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
                result += block.embedded ? block.text : (block.text as NSString).substring(with:
                    NSRange(location: part.location - block.range.location, length: part.length))
            }
            if NSLocationInRange(NSMaxRange(block.range), selection) && !result.hasSuffix("\n") { result += "\n" }
        }
        return result
    }

    public struct Anchor {
        let block: Block
        let index: Int
        public let fraction: Double
    }

    public func anchor(at index: Int, fraction: Double) -> Anchor {
        Anchor(block: blocks[index], index: index, fraction: fraction)
    }

    /// A nil result instructs the scroll view to use the saved reading fraction.
    public func restore(_ anchor: Anchor) -> Int? {
        let reference = anchor.block
        let sameSection = blocks.indices.filter { blocks[$0].section == reference.section }
        let candidates = sameSection.filter { blocks[$0].text == reference.text && blocks[$0].kind == reference.kind }
        return candidates.min { abs($0 - anchor.index) < abs($1 - anchor.index) }
            ?? sameSection.first { if case .heading = blocks[$0].kind { return true }; return false }
    }
}

public func localImage(_ source: String, relativeTo file: URL) -> URL? {
    guard let path = source.removingPercentEncoding, !path.isEmpty, !path.hasPrefix("/"),
          !path.contains(":"), !path.contains("\\"), !path.contains("\0") else { return nil }
    let url = file.deletingLastPathComponent().appendingPathComponent(path).standardizedFileURL.resolvingSymlinksInPath()
    guard ["png", "jpg", "jpeg", "gif", "heic", "webp", "tiff"].contains(url.pathExtension.lowercased()),
          (try? url.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) == true,
          (try? url.resourceValues(forKeys: [.volumeIsLocalKey]).volumeIsLocal) == true else { return nil }
    return url
}
