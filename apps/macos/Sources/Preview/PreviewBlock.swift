import AppKit
import ReaderCore

/// TextKit owns the height. A lightweight AppKit surface is mounted only
/// while the attachment is visible, just as in the reader.
final class BlockAttachment: NSTextAttachment {
    let block: Block
    let zoom = DiagramZoom()
    var metrics: BlockLayout
    var images: [Int: Illustration]
    var diagram: DiagramSVG?
    var formula: MathDrawing?
    var syntax: [SyntaxRun] = []
    var failed = false
    var horizontal: CGFloat = 0

    init(_ block: Block, images: [Int: Illustration], size: CGFloat) {
        self.block = block
        self.images = images
        metrics = BlockLayout(block, size: size)
        if let math = block.displayMath {
            failed = math.range.length > MathRequest.maxBytes + 4 ||
                math.source(in: block.text as NSString).utf8.count > MathRequest.maxBytes ||
                math.source(in: block.text as NSString).trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        }
        super.init(data: nil, ofType: nil)
        allowsTextAttachmentView = false
        image = NSImage(size: NSSize(width: 1, height: 1))
    }

    required init?(coder: NSCoder) { nil }

    var waiting: Bool {
        !failed && ((block.isMermaid && diagram == nil) || (block.displayMath != nil && formula == nil))
    }

    var formulaSize: NSSize {
        formula?.bounds(metrics.bodySize * 1.12).size ?? .zero
    }

    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any], location: NSTextLocation,
                                   textContainer: NSTextContainer?, proposedLineFragment line: CGRect,
                                   position: CGPoint) -> CGRect {
        let width = max(40, line.width)
        let height: CGFloat
        if block.kind == .table {
            metrics.fitTable(block, images: images, width: width, mounted: false)
            height = metrics.height
        } else if let diagram {
            let scale = min(1, max(0.25, width / diagram.size.width))
            height = min(620, max(152, ceil(diagram.size.height * scale) + 62))
        } else if waiting {
            height = block.isMermaid ? 212 : 76
        } else if formula != nil {
            height = BlockLayout.mathBar + ceil(formulaSize.height) + 14
        } else {
            height = metrics.height - metrics.barHeight + BlockLayout.codeBar
        }
        return CGRect(x: 0, y: 0, width: width, height: height)
    }
}

final class PreviewBlockView: NSView {
    let item: BlockAttachment
    private var scroll: NSScrollView?
    private var drawing: DiagramCanvas?
    private var zoomBar: NSSegmentedControl?
    private var code: NSTextView?
    private var codeWidth: CGFloat = 0
    override var isFlipped: Bool { true }

    init(_ item: BlockAttachment, frame: CGRect) {
        self.item = item
        super.init(frame: frame)
        if let svg = item.diagram {
            let canvas = DiagramCanvas(item.zoom, standalone: false)
            canvas.fitHeight = true
            canvas.failed = { [weak self] in
                guard let self, let text = self.superview as? ReadingText, self.item.diagram != nil else { return }
                let offset = self.item.block.range.location
                guard let page = text.reader?.page, page.block(at: offset) === self.item else { return }
                self.item.diagram = nil
                self.item.failed = true
                text.replaceBlock(offset, page: page)
            }
            canvas.drawing = svg
            canvas.setAccessibilityLabel(L10n.text("diagram.title"))
            drawing = canvas
            addSubview(canvas)
            let bar = NSSegmentedControl(labels: ["−", "100%", "+"], trackingMode: .momentary, target: self, action: #selector(zoom(_:)))
            bar.controlSize = .small
            bar.segmentStyle = .rounded
            for (i, key) in ["diagram.zoomOut", "diagram.resetZoom", "diagram.zoomIn"].enumerated() {
                bar.setWidth(i == 1 ? 54 : 30, forSegment: i)
                bar.setToolTip(L10n.text(key), forSegment: i)
            }
            zoomBar = bar
            canvas.changed = { [weak self] in self?.labelZoom() }
            addSubview(bar)
        } else if !item.waiting {
            let scroll = PreviewStrip()
            scroll.drawsBackground = false
            scroll.hasHorizontalScroller = true
            scroll.autohidesScrollers = true
            scroll.scrollerStyle = .overlay
            scroll.horizontalScrollElasticity = .none
            scroll.verticalScrollElasticity = .none
            if item.block.kind == .table || item.formula != nil {
                scroll.documentView = PreviewDrawing(item)
            } else {
                let text = NSTextView(usingTextLayoutManager: true)
                text.isEditable = false
                text.isSelectable = true
                text.drawsBackground = false
                text.isHorizontallyResizable = false
                text.isVerticallyResizable = false
                text.textContainer?.lineFragmentPadding = 0
                text.textContainer?.widthTracksTextView = false
                text.textContainerInset = NSSize(width: 16, height: 0)
                text.isAutomaticDataDetectionEnabled = false
                text.isAutomaticLinkDetectionEnabled = false
                code = text
                scroll.documentView = text
                colorCode()
            }
            self.scroll = scroll
            addSubview(scroll)
        }
        needsLayout = true
    }

    required init?(coder: NSCoder) { nil }

    func saveOffset() {
        if let scroll { item.horizontal = scroll.contentView.bounds.minX }
    }

    private func colorCode() {
        guard let code else { return }
        let raw = item.block.text
        let value = NSMutableAttributedString(attributedString: item.metrics.code(raw.hasSuffix("\n") ? String(raw.dropLast()) : raw))
        let palette = effectiveAppearance.previewContrast ? MarkdownStyle.contrastSyntaxInk : MarkdownStyle.syntaxInk
        for run in item.syntax where run.range.location < value.length {
            let part = NSIntersectionRange(run.range, NSRange(location: 0, length: value.length))
            value.addAttribute(.foregroundColor, value: palette[run.kind] ?? MarkdownStyle.ink, range: part)
        }
        let selection = code.selectedRange()
        code.textStorage?.setAttributedString(value)
        if NSMaxRange(selection) <= value.length { code.setSelectedRange(selection) }
        codeWidth = ceil(value.size().width) + 36
        code.textContainer?.containerSize = NSSize(width: codeWidth, height: .greatestFiniteMagnitude)
    }

    func refresh() {
        colorCode()
        needsDisplay = true
        needsLayout = true
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        refresh()
    }

    @objc private func zoom(_ sender: NSSegmentedControl) {
        drawing?.step(sender.selectedSegment - 1)
    }

    private func labelZoom() {
        guard let drawing, let zoomBar else { return }
        zoomBar.setLabel("\(Int(drawing.percent.rounded()))%", forSegment: 1)
        zoomBar.setEnabled(drawing.percent > 25, forSegment: 0)
        zoomBar.setEnabled(drawing.percent < 400, forSegment: 2)
    }

    override func layout() {
        super.layout()
        if let drawing, let zoomBar {
            zoomBar.frame = NSRect(x: max(4, bounds.maxX - 138), y: 8, width: 126, height: 24)
            drawing.frame = NSRect(x: 10, y: 38, width: max(1, bounds.width - 20), height: max(1, bounds.height - 48))
            labelZoom()
        }
        guard let scroll, let document = scroll.documentView else { return }
        let x = max(item.horizontal, scroll.contentView.bounds.minX)
        item.horizontal = 0
        let y = code == nil ? 0 : BlockLayout.codeBar
        scroll.frame = CGRect(x: 0, y: y, width: bounds.width, height: max(1, bounds.height - y))
        let width = max(item.metrics.table?.width ?? 0, item.formulaSize.width + 4, codeWidth, bounds.width)
        document.frame = CGRect(x: 0, y: 0, width: width, height: scroll.bounds.height)
        if x > 0 { scroll.contentView.scroll(to: CGPoint(x: min(x, width - bounds.width), y: 0)) }
        document.needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        if item.block.kind == .table || item.formula != nil { return }
        let path = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 10, yRadius: 10)
        if code != nil || item.waiting { MarkdownStyle.surface.setFill(); path.fill() }
        if drawing != nil { MarkdownStyle.divider.setStroke(); path.stroke() }
        let label = item.waiting ? L10n.text("preview.loading") : item.failed ? L10n.text("preview.sourceLabel") :
            item.block.isMermaid ? "Mermaid" : String((item.block.language ?? "").prefix(36))
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12, weight: .medium),
                                                   .foregroundColor: MarkdownStyle.secondary]
        let hint = codeWidth > bounds.width && bounds.width >= 280 ? L10n.text("preview.pan") : ""
        let tail = (hint as NSString).size(withAttributes: attrs).width
        (label as NSString).draw(in: CGRect(x: 16, y: 12, width: max(1, bounds.width - 40 - tail), height: 18), withAttributes: attrs)
        (hint as NSString).draw(at: CGPoint(x: bounds.maxX - 16 - tail, y: 12), withAttributes: attrs)
    }
}

private final class PreviewStrip: NSScrollView {
    override func scrollWheel(with event: NSEvent) {
        if abs(event.scrollingDeltaY) > abs(event.scrollingDeltaX) { nextResponder?.scrollWheel(with: event) }
        else { super.scrollWheel(with: event) }
    }
}

private final class PreviewDrawing: NSView {
    let item: BlockAttachment
    override var isFlipped: Bool { true }

    init(_ item: BlockAttachment) {
        self.item = item
        super.init(frame: .zero)
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        setAccessibilityLabel(item.block.plainText(in: NSRange(location: 0, length: item.block.text.utf16.count)))
    }

    required init?(coder: NSCoder) { nil }

    override func draw(_ dirtyRect: NSRect) {
        if let formula = item.formula {
            let size = item.formulaSize
            formula.draw(in: CGRect(x: (bounds.width - size.width) / 2, y: BlockLayout.mathBar + 2,
                                    width: size.width, height: size.height), flipped: true)
            return
        }
        guard let table = item.metrics.table, !table.rows.isEmpty,
              let context = NSGraphicsContext.current?.cgContext else { return }
        NSBezierPath(roundedRect: bounds, xRadius: 7, yRadius: 7).addClip()
        table.paintRows(in: dirtyRect, block: item.block)
        for row in table.row(at: dirtyRect.minY)...table.row(at: dirtyRect.maxY) {
            for cell in table.rows[row] {
                for line in cell.lines where line.range.length > 0 && line.frame.intersects(dirtyRect) {
                    line.paint(line.shape(in: table.text), text: table.text, context: context)
                }
            }
        }
        for (offset, frame) in table.imageFrames where frame.intersects(dirtyRect) {
            item.images[offset]?.tableImage(for: frame.size)?.draw(in: frame, from: .zero, operation: .sourceOver,
                fraction: 1, respectFlipped: true, hints: nil)
        }
    }
}
