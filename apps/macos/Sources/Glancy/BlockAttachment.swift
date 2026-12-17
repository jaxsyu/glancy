import AppKit
import ReaderCore

/// A table or code block occupies one character in the outer text system.
final class BlockAttachment: NSTextAttachment {
    static let type = "org.glancy.scroll-block"
    let block: Block
    private let height: CGFloat
    weak var content: NSTextView?
    var match: NSRange? {
        didSet { reveal() }
    }

    init(_ block: Block) {
        self.block = block
        let rows = block.text.split(separator: "\n", omittingEmptySubsequences: false).count
        height = 22 + CGFloat(max(1, rows)) * 22
        super.init(data: nil, ofType: Self.type)
        // ReadingText explicitly mounts a single provider per visible fragment.
        allowsTextAttachmentView = false
        image = NSImage(size: NSSize(width: 1, height: 1))
    }

    required init?(coder: NSCoder) { nil }

    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any],
                                   location: NSTextLocation, textContainer: NSTextContainer?,
                                   proposedLineFragment line: CGRect, position: CGPoint) -> CGRect {
        CGRect(x: 0, y: 0, width: max(40, line.width - 2), height: height)
    }

    func reveal() {
        guard let content else { return }
        content.setSelectedRange(match ?? NSRange(location: 0, length: 0))
        guard let match else { return }
        content.scrollRangeToVisible(match)
    }
}

private final class HorizontalScroll: NSScrollView {
    override func scrollWheel(with event: NSEvent) {
        if abs(event.scrollingDeltaY) > abs(event.scrollingDeltaX) {
            nextResponder?.scrollWheel(with: event)
        } else {
            super.scrollWheel(with: event)
        }
    }
}

final class BlockProvider: NSTextAttachmentViewProvider {
    override func loadView() {
        guard let attachment = textAttachment as? BlockAttachment else { return }
        let block = attachment.block
        let scroll = HorizontalScroll(frame: NSRect(x: 0, y: 0, width: 400, height: 60))
        scroll.hasHorizontalScroller = true
        scroll.autohidesScrollers = true
        scroll.horizontalScrollElasticity = .none
        scroll.verticalScrollElasticity = .none
        scroll.backgroundColor = .quaternaryLabelColor
        scroll.wantsLayer = true
        scroll.layer?.cornerRadius = 6

        let inner = NSTextView(usingTextLayoutManager: true)
        inner.isEditable = false
        inner.isSelectable = true
        inner.drawsBackground = false
        inner.textContainerInset = NSSize(width: 9, height: 7)
        inner.isHorizontallyResizable = true
        inner.isVerticallyResizable = false
        inner.textContainer?.widthTracksTextView = false
        inner.textContainer?.containerSize = NSSize(width: 1_000_000, height: 10_000_000)
        let paragraph = NSMutableParagraphStyle()
        paragraph.minimumLineHeight = 22
        paragraph.maximumLineHeight = 22
        let font: NSFont = block.kind == .table ? .systemFont(ofSize: 14) : .monospacedSystemFont(ofSize: 13, weight: .regular)
        if block.kind == .table {
            var widths: [CGFloat] = []
            for row in block.text.components(separatedBy: "\n") {
                for (i, value) in row.components(separatedBy: "\t").enumerated() {
                    if i == widths.count { widths.append(0) }
                    widths[i] = max(widths[i], ceil((value as NSString).size(withAttributes: [.font: font]).width) + 36)
                }
            }
            var x: CGFloat = 0
            paragraph.tabStops = widths.map { width in
                x += width
                return NSTextTab(textAlignment: .left, location: x)
            }
        } else {
            paragraph.tabStops = []
            paragraph.defaultTabInterval = 32
        }
        let text = NSMutableAttributedString(string: block.text, attributes: [
            .paragraphStyle: paragraph, .font: font, .foregroundColor: NSColor.labelColor
        ])
        if block.kind == .table {
            let header = (block.text as NSString).lineRange(for: NSRange(location: 0, length: 0))
            text.addAttribute(.font, value: NSFont.boldSystemFont(ofSize: 14), range: header)
        }
        let size = text.size()
        inner.frame = NSRect(x: 0, y: 0, width: ceil(size.width) + 46, height: ceil(size.height) + 20)
        inner.textStorage?.setAttributedString(text)
        scroll.documentView = inner
        view = scroll
    }
}
