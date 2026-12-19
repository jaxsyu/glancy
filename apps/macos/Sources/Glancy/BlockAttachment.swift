import AppKit
import ReaderCore

/// A table or code block occupies one character in the outer text system.
final class BlockAttachment: NSTextAttachment {
    static let type = "org.glancy.scroll-block"
    let block: Block
    private var height: CGFloat
    private(set) var images: [Int: Illustration]
    private(set) weak var content: NSTextView?
    private var match: NSRange?
    private var savedOffset: CGFloat?

    var manualOffset: CGFloat? {
        guard let clip = content?.enclosingScrollView?.contentView else { return savedOffset }
        return match == nil || followsMatch(in: clip.bounds) ? nil : clip.bounds.minX
    }

    func setMatch(_ range: NSRange?, restoring offset: CGFloat? = nil) {
        let previous = match
        match = range
        savedOffset = offset
        if range != nil { selectMatch() }
        else if content?.selectedRange() == previous {
            content?.setSelectedRange(.init(location: 0, length: 0))
        }
    }

    init(_ block: Block, images: [Int: Illustration]) {
        self.images = images
        self.block = block
        let rows = block.text.split(separator: "\n", omittingEmptySubsequences: false).count
        height = 22 + CGFloat(max(1, rows)) * 22
        super.init(data: nil, ofType: Self.type)
        if !images.isEmpty { height = ceil(styledText().size().height) + 22 }
        // ReadingText explicitly mounts a single provider per visible fragment.
        allowsTextAttachmentView = false
        image = NSImage(size: NSSize(width: 1, height: 1))
    }

    private func styledText() -> NSAttributedString {
        let paragraph = NSMutableParagraphStyle()
        paragraph.minimumLineHeight = 22
        if images.isEmpty { paragraph.maximumLineHeight = 22 }
        let font: NSFont = block.kind == .table ? .systemFont(ofSize: 14) : .monospacedSystemFont(ofSize: 13, weight: .regular)
        let text = NSMutableAttributedString(string: block.text, attributes: [
            .font: font, .foregroundColor: NSColor.labelColor
        ])
        for (offset, image) in images {
            text.addAttributes([.attachment: image.attachment, .toolTip: image.label], range: NSRange(location: offset, length: 1))
        }
        if block.kind == .table {
            for (range, style) in block.spans {
                if case let .link(target) = style {
                    text.addMarkdownLink(target, in: range)
                } else if case .strikethrough = style {
                    text.addAttribute(.strikethroughStyle, value: NSUnderlineStyle.single.rawValue, range: range)
                }
            }
            let header = (block.text as NSString).lineRange(for: NSRange(location: 0, length: 0))
            text.addAttribute(.font, value: NSFont.boldSystemFont(ofSize: 14), range: header)
            var offset = 0
            var widths: [CGFloat] = []
            for row in block.text.components(separatedBy: "\n") {
                for (i, value) in row.components(separatedBy: "\t").enumerated() {
                    if i == widths.count { widths.append(0) }
                    let range = NSRange(location: offset, length: value.utf16.count)
                    widths[i] = max(widths[i], ceil(text.attributedSubstring(from: range).size().width) + 36)
                    offset = NSMaxRange(range) + 1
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
        text.addAttribute(.paragraphStyle, value: paragraph, range: NSRange(location: 0, length: text.length))
        return text
    }

    func populate(_ inner: NSTextView) {
        let text = styledText()
        let size = text.size()
        inner.frame = NSRect(x: 0, y: 0, width: ceil(size.width) + 46, height: ceil(size.height) + 20)
        inner.textStorage?.setAttributedString(text)
    }

    func releaseImages() { images.removeAll() }

    func replaceImage(at offset: Int, with result: Result<NSImage, ImageFailure>) {
        guard let old = images[offset] else { return }
        images[offset] = Illustration(result, alt: old.alt)
        if let content {
            let selection = content.selectedRange()
            populate(content)
            content.setSelectedRange(selection)
            height = content.frame.height + 2
        } else {
            height = ceil(styledText().size().height) + 22
        }
    }

    required init?(coder: NSCoder) { nil }

    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any],
                                   location: NSTextLocation, textContainer: NSTextContainer?,
                                   proposedLineFragment line: CGRect, position: CGPoint) -> CGRect {
        CGRect(x: 0, y: 0, width: max(40, line.width - 2), height: height)
    }

    func mount(in scroll: NSScrollView) {
        content = scroll.documentView as? NSTextView
        if match != nil { selectMatch() }
    }

    func unmount() {
        savedOffset = manualOffset
        content = nil
    }

    private func selectMatch() {
        guard let content, let match, let scroll = content.enclosingScrollView else { return }
        content.setSelectedRange(match)
        position(in: scroll, restoring: savedOffset)
    }

    private var matchRect: NSRect? {
        guard let content, let match, content.selectedRange() == match,
              let layout = content.textLayoutManager, let range = layout.textSelections.first?.textRanges.first
        else { return nil }
        layout.ensureLayout(for: range)
        var rect = NSRect.null
        layout.enumerateTextSegments(in: range, type: .selection, options: .rangeNotRequired) { _, frame, _, _ in
            rect = rect.union(frame)
            return true
        }
        let origin = content.textContainerOrigin
        return rect.isEmpty ? nil : rect.offsetBy(dx: origin.x, dy: origin.y)
    }

    // Vertical scrolling can hide the entire view. Only compare the inner horizontal viewport.
    private func followsMatch(in clip: NSRect) -> Bool {
        matchRect.map { $0.maxX > clip.minX && $0.minX < clip.maxX } == true
    }

    func resize(_ scroll: NSScrollView, to frame: NSRect) {
        let follow = frame.width < scroll.frame.width && followsMatch(in: scroll.contentView.bounds)
        scroll.frame = frame
        if follow { position(in: scroll) }
    }

    private func position(in scroll: NSScrollView, restoring offset: CGFloat? = nil) {
        scroll.layoutSubtreeIfNeeded()
        let clip = scroll.contentView
        var origin = clip.bounds.origin
        if let offset {
            origin.x = offset
        } else {
            guard let rect = matchRect else { return }
            if rect.maxX > clip.bounds.maxX { origin.x = rect.maxX - clip.bounds.width + 12 }
            else if rect.minX < clip.bounds.minX { origin.x = rect.minX - 12 }
            else { return }
        }
        // Only the inner clip moves. Never ask an ancestor to scroll on layout.
        clip.scroll(to: origin)
        scroll.reflectScrolledClipView(clip)
    }
}

private final class HorizontalScroll: NSScrollView {
    // AppKit may shift an unselected text view during a live window drag.
    private var savedOrigin: NSPoint?

    override func viewWillStartLiveResize() {
        if (documentView as? NSTextView)?.selectedRange().length == 0 {
            savedOrigin = contentView.bounds.origin
        }
        super.viewWillStartLiveResize()
    }

    override func viewDidEndLiveResize() {
        super.viewDidEndLiveResize()
        if let savedOrigin, (documentView as? NSTextView)?.selectedRange().length == 0 {
            contentView.scroll(to: savedOrigin)
        }
        savedOrigin = nil
    }

    override func scrollWheel(with event: NSEvent) {
        if abs(event.scrollingDeltaY) > abs(event.scrollingDeltaX) {
            nextResponder?.scrollWheel(with: event)
        } else {
            savedOrigin = nil
            super.scrollWheel(with: event)
        }
    }
}

private final class BlockText: LinkedText {
    var block: Block?

    override func copy(_ sender: Any?) {
        guard let block, selectedRange().length > 0 else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(block.plainText(in: selectedRange()), forType: .string)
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
        // Keep the unfocused text selection distinct while the find field is active.
        scroll.backgroundColor = NSColor.alternatingContentBackgroundColors.last ?? .controlBackgroundColor
        scroll.wantsLayer = true
        scroll.layer?.cornerRadius = 6

        let inner = BlockText(usingTextLayoutManager: true)
        inner.block = block
        inner.isEditable = false
        inner.isSelectable = true
        inner.drawsBackground = false
        inner.textContainerInset = NSSize(width: 9, height: 7)
        inner.isHorizontallyResizable = true
        inner.isVerticallyResizable = false
        inner.textContainer?.widthTracksTextView = false
        inner.textContainer?.containerSize = NSSize(width: 1_000_000, height: 10_000_000)
        attachment.populate(inner)
        scroll.documentView = inner
        view = scroll
    }
}
