import AppKit
import ReaderCore

/// Only the URL supplied by Quick Look is opened. Rendering consumes values,
/// never destinations, resources, reader state or helper processes.
enum MarkdownPreview {
    private static let body = NSFont.systemFont(ofSize: 17)
    private static let mono = NSFont.monospacedSystemFont(ofSize: 15, weight: .regular)
    private static let limit = 1024 * 1024

    static func read(_ url: URL, task: Operation) throws -> NSAttributedString {
        guard !task.isCancelled else { throw CancellationError() }
        guard url.isFileURL, url.host == nil || url.host == "" || url.host == "localhost",
              ["md", "markdown"].contains(url.pathExtension.lowercased()) else { throw CocoaError(.fileReadUnsupportedScheme) }
        let (info, file) = try LocalFile.readOnly(url.path)
        defer { try? file.close() }
        var bytes = try file.read(upToCount: limit + 1) ?? Data()
        let truncated = bytes.count > limit
        if truncated {
            // The extra byte tells us if the cut falls inside a UTF-8 scalar.
            var boundary = limit
            while boundary > limit - 3 && bytes[boundary] & 0xC0 == 0x80 { boundary -= 1 }
            bytes.removeSubrange(boundary...)
        }
        guard !bytes.contains(0), let source = String(data: bytes, encoding: .utf8),
              truncated || bytes.count == info.st_size else { throw CocoaError(.fileReadCorruptFile) }
        guard !task.isCancelled else { throw CancellationError() }
        if truncated || bytes.count > 256 * 1024 || bytes.lazy.filter({ $0 == 10 }).prefix(4097).count > 4096 {
            let result = notice(truncated ? "preview.truncated" : "preview.source")
            result.append(NSAttributedString(string: source, attributes: [.font: mono, .foregroundColor: MarkdownBase.ink]))
            return result
        }
        let document = ReadingDocument(markdown: source, defaultSummary: NSLocalizedString("preview.detail", comment: ""))
        let result = NSMutableAttributedString()
        for block in document.blocks {
            guard !task.isCancelled else { throw CancellationError() }
            if block.kind == .table {
                appendTable(block, to: result)
            } else {
                result.append(paragraph(block, first: result.length == 0))
            }
        }
        return result.length == 0 ? notice("preview.empty") : result
    }

    private static func notice(_ key: String) -> NSMutableAttributedString {
        NSMutableAttributedString(string: NSLocalizedString(key, comment: "") + "\n\n",
                                  attributes: [.font: body, .foregroundColor: MarkdownBase.secondary])
    }

    private static func frame() -> NSTextTableBlock {
        let table = NSTextTable()
        table.numberOfColumns = 1
        table.layoutAlgorithm = .fixedLayoutAlgorithm
        return NSTextTableBlock(table: table, startingRow: 0, rowSpan: 1, startingColumn: 0, columnSpan: 1)
    }

    private static func paragraph(_ block: Block, first: Bool) -> NSAttributedString {
        let kind = block.presentation
        var attrs = MarkdownBase.attributes(for: kind, bodyFont: body, lineHeight: body.pointSize * 1.7,
                                            gap: block.list == nil ? body.pointSize * 0.8 : 4)
        let style = attrs[.paragraphStyle] as! NSMutableParagraphStyle
        if block.isRule {
            style.alignment = .center
            attrs[.foregroundColor] = MarkdownBase.divider
        } else {
            switch kind {
            case .heading(let level):
                let spacing = MarkdownBase.levels[level - 1]
                style.paragraphSpacingBefore = first ? 0 : max(0, spacing.before - body.pointSize * 0.8)
                style.paragraphSpacing = spacing.after
            case .quote:
                let box = frame()
                box.setWidth(2, type: .absoluteValueType, for: .padding)
                box.setWidth(3, type: .absoluteValueType, for: .border, edge: .minX)
                box.setBorderColor(MarkdownBase.divider)
                style.firstLineHeadIndent = 13
                style.headIndent = 13
                style.textBlocks = [box]
            case .code:
                attrs[.font] = mono
                let box = frame()
                box.backgroundColor = MarkdownBase.surface
                box.setWidth(11, type: .absoluteValueType, for: .padding)
                style.textBlocks = [box]
                style.minimumLineHeight = 22
                style.paragraphSpacing = 0
                box.setWidth(14, type: .absoluteValueType, for: .margin, edge: .maxY)
            default: break
            }
        }
        if let list = block.list {
            style.headIndent += CGFloat(min(list.depth, 5) * 20 + 18)
        }
        // The paragraph already supplies the terminating line break.
        let text = kind == .code && block.text.hasSuffix("\n") ? String(block.text.dropLast()) : block.text
        let line = NSMutableAttributedString(string: text + "\n", attributes: attrs)
        var images: [(NSRange, String)] = []
        for (range, span) in block.spans {
            guard range.length > 0, NSMaxRange(range) < line.length else { continue }
            switch span {
            case .image(_, let alt, _):
                images.append((range, alt.isEmpty ? NSLocalizedString("preview.image", comment: "") : alt))
            case .mono, .key:
                line.addAttributes([.font: mono, .backgroundColor: MarkdownBase.inlineCode], range: range)
            case .bold:
                let size = (attrs[.font] as? NSFont)?.pointSize ?? body.pointSize
                line.addAttribute(.font, value: NSFont.boldSystemFont(ofSize: size), range: range)
            case .emphasis: line.addAttribute(.obliqueness, value: 0.18, range: range)
            case .link: line.addAttribute(.foregroundColor, value: MarkdownBase.link, range: range)
            case .strikethrough: line.addAttribute(.strikethroughStyle, value: 1, range: range)
            case .underline: line.addAttribute(.underlineStyle, value: 1, range: range)
            case .listMarker: line.addAttribute(.foregroundColor, value: MarkdownBase.secondary, range: range)
            default: break
            }
        }
        for (range, alt) in images.reversed() { line.replaceCharacters(in: range, with: alt) }
        return line
    }

    private static func appendTable(_ block: Block, to output: NSMutableAttributedString) {
        let value = block.plainText(in: NSRange(location: 0, length: block.text.utf16.count))
        let rows = value.components(separatedBy: "\n").map { $0.components(separatedBy: "\t") }
        let columns = block.alignments.count
        guard (1...8).contains(columns), rows.count * columns <= 512, rows.allSatisfy({ $0.count == columns }) else {
            let source = value.replacingOccurrences(of: "\t", with: "  |  ") + "\n"
            output.append(NSAttributedString(string: source, attributes: [.font: mono, .foregroundColor: MarkdownBase.ink]))
            return
        }
        let table = NSTextTable()
        table.numberOfColumns = columns
        table.collapsesBorders = true
        table.layoutAlgorithm = .fixedLayoutAlgorithm
        for (row, values) in rows.enumerated() {
            for (column, text) in values.enumerated() {
                let cell = NSTextTableBlock(table: table, startingRow: row, rowSpan: 1, startingColumn: column, columnSpan: 1)
                cell.setWidth(7, type: .absoluteValueType, for: .padding)
                cell.setWidth(1, type: .absoluteValueType, for: .border)
                cell.setBorderColor(MarkdownBase.divider)
                if row == 0 { cell.backgroundColor = MarkdownBase.surface }
                let style = NSMutableParagraphStyle()
                style.textBlocks = [cell]
                switch block.alignments[column] {
                case .left: style.alignment = .left
                case .right: style.alignment = .right
                case .center: style.alignment = .center
                }
                let font = NSFont.systemFont(ofSize: 15, weight: row == 0 ? .semibold : .regular)
                output.append(NSAttributedString(string: text + "\n", attributes: [
                    .font: font, .foregroundColor: MarkdownBase.ink, .paragraphStyle: style
                ]))
            }
        }
        output.append(NSAttributedString(string: "\n", attributes: [.font: NSFont.systemFont(ofSize: 10)]))
    }
}
