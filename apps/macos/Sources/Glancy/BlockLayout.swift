import AppKit
import ReaderCore

/// The outer layout needs heights for offscreen blocks, but column measurement
/// and attributed text are only needed while a block is mounted.
struct BlockLayout {
    let bodySize: CGFloat
    var codeSize: CGFloat { bodySize * 14.5 / 17 }
    var codeLine: CGFloat { codeSize * 1.65 }
    static let codeBar: CGFloat = 40
    static let diagramBar: CGFloat = 66
    private(set) var barHeight = codeBar
    var tableSize: CGFloat { max(12, bodySize * 15 / 17) }
    var tableLine: CGFloat { tableSize * 1.55 }
    static let tableInset: CGFloat = 18
    static let rowSpace: CGFloat = 10 + 1 + 10

    private(set) var height: CGFloat = 0
    private(set) var rowBottoms: [CGFloat] = []
    private(set) var imageRows: [Int: Int] = [:]

    init(_ block: Block, images: [Int: Illustration], size: CGFloat) {
        bodySize = size
        if block.kind == .code || block.displayMath != nil {
            // A terminal newline belongs to the clipboard, not another visible row.
            let lines = block.text.utf8.reduce(block.text.hasSuffix("\n") ? 0 : 1) { $1 == 10 ? $0 + 1 : $0 }
            if block.isMermaid { barHeight = Self.diagramBar }
            if block.displayMath != nil { barHeight = MathBlock.bar }
            height = barHeight + 2 + CGFloat(max(1, lines)) * codeLine + 16
            rowBottoms = []
            return
        }
        var bottoms: [CGFloat] = []
        let offsets = images.keys.sorted()
        var picture = 0
        var top: CGFloat = 0
        var offset = 0
        for row in block.text.split(separator: "\n", omittingEmptySubsequences: false) {
            let end = offset + row.utf16.count
            var line = tableLine
            while picture < offsets.count, offsets[picture] < end {
                imageRows[offsets[picture]] = bottoms.count
                line = max(line, images[offsets[picture]]?.attachment.bounds.height ?? 0)
                picture += 1
            }
            top += line + Self.rowSpace
            bottoms.append(top)
            offset = end + 1
        }
        height = top
        rowBottoms = bottoms
    }

    func code(_ source: String) -> NSAttributedString {
        let font = NSFont.monospacedSystemFont(ofSize: codeSize, weight: .regular)
        let paragraph = NSMutableParagraphStyle()
        paragraph.minimumLineHeight = codeLine
        paragraph.maximumLineHeight = codeLine
        paragraph.tabStops = []
        paragraph.defaultTabInterval = ("    " as NSString).size(withAttributes: [.font: font]).width
        return NSAttributedString(string: source, attributes: [
            .font: font, .foregroundColor: MarkdownStyle.ink, .paragraphStyle: paragraph
        ])
    }
}

/// Keep one selectable text stream. Tabs retain their original UTF-16 indices;
/// per-row tab stops place each cell at the requested alignment in its column.
struct TableLayout {
    static func pinnedWidth(first: CGFloat, total: CGFloat, viewport: CGFloat) -> CGFloat {
        total - viewport > 1 && viewport >= 480 && first <= viewport / 3 ? first : 0
    }

    private struct Row {
        let range: NSRange
        let widths: [CGFloat]
    }

    private var rows: [Row] = []
    private let cellAlignments: [[Block.Alignment]]
    private var columns: [CGFloat] = []
    private let lineHeight: CGFloat
    let naturalWidth: CGFloat
    var firstWidth: CGFloat { columns.first ?? 0 }

    init(_ block: Block, images: [Int: Illustration], metrics: BlockLayout, text: NSMutableAttributedString) {
        cellAlignments = block.html?.cells ?? []
        lineHeight = metrics.tableLine
        let font = NSFont.monospacedDigitSystemFont(ofSize: metrics.tableSize, weight: .regular)
        let title = NSFont.monospacedDigitSystemFont(ofSize: metrics.tableSize, weight: .semibold)
        text.addAttributes([.font: font, .foregroundColor: MarkdownStyle.ink],
                           range: NSRange(location: 0, length: text.length))
        if block.hasTableHeader {
            text.addAttributes([.font: title, .foregroundColor: MarkdownStyle.heading],
                               range: (block.text as NSString).lineRange(for: NSRange(location: 0, length: 0)))
        }
        for (offset, image) in images {
            let attachment = image.attachment
            attachment.bounds.origin.y = (font.capHeight - attachment.bounds.height) / 2
            text.addAttributes([.attachment: attachment, .toolTip: image.label],
                               range: NSRange(location: offset, length: 1))
        }
        if !block.spans.isEmpty || block.html?.cellBackgrounds.isEmpty == false || block.html?.box?.background != nil {
            var preferences = ReadingPreferences.Layout()
            preferences.size = Int(metrics.tableSize.rounded())
            MarkdownStyle(preferences).styleSpans(block, line: text, attrs: [.font: font])
        }

        var offset = 0
        for row in block.text.split(separator: "\n", omittingEmptySubsequences: false) {
            let start = offset
            var widths: [CGFloat] = []
            for (column, value) in row.split(separator: "\t", omittingEmptySubsequences: false).enumerated() {
                let range = NSRange(location: offset, length: value.utf16.count)
                let width = text.attributedSubstring(from: range).size().width
                let measured = max(width, images[offset]?.attachment.bounds.width ?? 0)
                widths.append(measured)
                if column == columns.count { columns.append(0) }
                columns[column] = max(columns[column], ceil(measured) + (column == 0 ? BlockLayout.tableInset : 12) + 12)
                offset = NSMaxRange(range) + 1
            }
            let range = NSRange(location: start, length: min(offset, text.length) - start)
            rows.append(Row(range: range, widths: widths))
        }
        if !columns.isEmpty { columns[columns.count - 1] += 7 }
        naturalWidth = columns.reduce(0, +)
    }

    func cellRect(column: Int, row: CGRect) -> CGRect {
        let extra = max(0, row.width - naturalWidth) / CGFloat(columns.count)
        let x = columns.prefix(column).reduce(0, +) + CGFloat(column) * extra
        return CGRect(x: x, y: row.minY, width: columns[column] + extra, height: row.height)
    }

    func place(in text: NSMutableAttributedString, width: CGFloat, alignments: [Block.Alignment]) {
        let extra = max(0, width - naturalWidth) / CGFloat(max(1, columns.count))
        text.beginEditing()
        for (index, row) in rows.enumerated() {
            let alignments = cellAlignments.indices.contains(index) ? cellAlignments[index] : alignments
            let style = NSMutableParagraphStyle()
            // Images supply their own ascent and descent. Applying their height
            // as a text minimum first adds leading twice and shifts later rows.
            style.minimumLineHeight = lineHeight
            style.paragraphSpacing = BlockLayout.rowSpace
            var stops: [NSTextTab] = []
            var x = -BlockLayout.tableInset
            for (column, measured) in row.widths.enumerated() {
                let cell = columns[column] + extra
                let left: CGFloat = column == 0 ? BlockLayout.tableInset : 12
                let right: CGFloat = column + 1 == columns.count ? 19 : 12
                let spare = max(0, cell - left - right - measured)
                var start = x + left
                if alignments.indices.contains(column) {
                    switch alignments[column] {
                    case .right: start += spare
                    case .center: start += spare / 2
                    case .left: break
                    }
                }
                if column == 0 { style.firstLineHeadIndent = start }
                else { stops.append(NSTextTab(textAlignment: .left, location: start)) }
                x += cell
            }
            style.tabStops = stops
            text.addAttribute(.paragraphStyle, value: style, range: row.range)
        }
        text.endEditing()
    }
}

extension Block {
    var hasTableHeader: Bool { html?.cells.isEmpty != false || html?.header == true }
}
