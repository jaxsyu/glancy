import AppKit
import ReaderCore

/// The system supplies the document URL. No link activation, application
/// state, helper processes or network access is involved.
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
        let bytes = try file.read(upToCount: limit + 1) ?? Data()
        guard !bytes.contains(0), bytes.count == min(info.st_size, off_t(limit + 1)) else {
            throw CocoaError(.fileReadCorruptFile)
        }
        func decode(_ count: Int) throws -> String {
            var end = count
            if end < bytes.count {
                while end > max(0, count - 3), bytes[end] & 0xC0 == 0x80 { end -= 1 }
            }
            guard let text = String(data: bytes.prefix(end), encoding: .utf8) else {
                throw CocoaError(.fileReadCorruptFile)
            }
            return text
        }
        guard !task.isCancelled else { throw CancellationError() }
        var lines = 0, end = min(bytes.count, 256 * 1024)
        for i in 0..<end where bytes[i] == 10 || (bytes[i] == 13 && (i + 1 == end || bytes[i + 1] != 10)) {
            lines += 1
            if lines > 4096 { end = i; break }
        }
        let partial = end < bytes.count
        let document = ReadingDocument(markdown: try decode(end), defaultSummary: NSLocalizedString("preview.detail", comment: ""),
                                       incompleteTail: partial)
        guard !task.isCancelled else { throw CancellationError() }
        if partial, document.blocks.isEmpty {
            // One giant block cannot be safely presented as complete Markdown.
            let result = notice("preview.source")
            result.append(NSAttributedString(string: try decode(min(bytes.count, limit)),
                                             attributes: [.font: mono, .foregroundColor: MarkdownBase.ink]))
            return result
        }
        var images = PreviewImages(url, task: task)
        let result = partial ? notice("preview.truncated") : NSMutableAttributedString()
        for (index, block) in document.blocks.enumerated() {
            guard !task.isCancelled else { throw CancellationError() }
            if block.kind == .table {
                appendTable(block, to: result)
            } else {
                result.append(paragraph(block, first: index == 0, pictures: &images))
            }
        }
        return result.length == 0 ? notice("preview.empty") : result
    }

    private static func notice(_ key: String) -> NSMutableAttributedString {
        let style = NSMutableParagraphStyle()
        style.paragraphSpacing = 14
        style.minimumLineHeight = 19
        return NSMutableAttributedString(string: NSLocalizedString(key, comment: "") + "\n",
            attributes: [.font: NSFont.systemFont(ofSize: 13), .foregroundColor: MarkdownBase.secondary, .paragraphStyle: style])
    }

    private static func frame() -> NSTextTableBlock {
        let table = NSTextTable()
        table.numberOfColumns = 1
        table.layoutAlgorithm = .fixedLayoutAlgorithm
        return NSTextTableBlock(table: table, startingRow: 0, rowSpan: 1, startingColumn: 0, columnSpan: 1)
    }

    private static func paragraph(_ block: Block, first: Bool, pictures: inout PreviewImages) -> NSAttributedString {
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
            case .image(let source, let alt, let options):
                let label = alt.isEmpty ? NSLocalizedString("preview.image", comment: "") : alt
                if let image = pictures.attachment(source, alt: label, options: options) {
                    line.addAttribute(.attachment, value: image, range: range)
                } else {
                    images.append((range, label))
                }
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
