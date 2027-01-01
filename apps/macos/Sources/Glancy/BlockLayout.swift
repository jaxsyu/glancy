import AppKit
import ReaderCore

extension Block {
    var isMermaid: Bool {
        guard let label = language, label.utf8.count == 7 else { return false }
        return label.lowercased() == "mermaid"
    }
}

/// TextKit asks for the height before mounting the inner view.
struct BlockLayout {
    let bodySize: CGFloat
    var codeSize: CGFloat { bodySize * 14.5 / 17 }
    var codeLine: CGFloat { codeSize * 1.65 }
    static let mathBar: CGFloat = 26
    static let codeBar: CGFloat = 40
    static let diagramBar: CGFloat = 66
    private(set) var barHeight = codeBar
    var tableSize: CGFloat { max(12, bodySize * 15 / 17) }
    var tableLine: CGFloat { tableSize * 1.55 }
    static let tableInset: CGFloat = 18
    static let rowSpace: CGFloat = 10 + 1 + 10

    private var codeHeight: CGFloat = 0
    private(set) var table: TableLayout?
    var height: CGFloat { table?.rowBottoms.last ?? codeHeight }
    var rowBottoms: [CGFloat] { table?.rowBottoms ?? [] }
    var imageRows: [Int: Int] { table?.imageRows ?? [:] }

    init(_ block: Block, size: CGFloat) {
        bodySize = size
        if block.kind == .code || block.displayMath != nil {
            // A terminal newline belongs to the clipboard, not another visible row.
            let lines = block.text.utf8.reduce(block.text.hasSuffix("\n") ? 0 : 1) { $1 == 10 ? $0 + 1 : $0 }
            if block.isMermaid { barHeight = Self.diagramBar }
            if block.displayMath != nil { barHeight = Self.mathBar }
            codeHeight = barHeight + 2 + CGFloat(max(1, lines)) * codeLine + 16
        }
    }

    mutating func fitTable(_ block: Block, images: [Int: Illustration], width: CGFloat, mounted: Bool) {
        if table == nil { table = TableLayout(block, images: images, metrics: self) }
        table?.fit(width, mounted: mounted)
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

extension Block {
    var tableRowCount: Int { kind == .table ? text.utf8.reduce(1) { $1 == 10 ? $0 + 1 : $0 } : 0 }
    var hasTableHeader: Bool { html?.cells.isEmpty != false || html?.header == true }
}
