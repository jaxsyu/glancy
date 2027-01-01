import AppKit
import ReaderCore

/// TextKit owns the height. A lightweight AppKit surface is mounted only
/// while the attachment is visible, just as in the reader.
final class BlockAttachment: NSTextAttachment {
    let block: Block
    let tableRows: Int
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
        tableRows = block.tableRowCount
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

    var blockHeight: CGFloat {
        if block.kind == .table { return metrics.height }
        if waiting { return block.isMermaid ? 212 : 76 }
        if formula != nil { return BlockLayout.mathBar + ceil(formulaSize.height) + 14 }
        return metrics.height - metrics.barHeight + BlockLayout.codeBar
    }

    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any], location: NSTextLocation,
                                   textContainer: NSTextContainer?, proposedLineFragment line: CGRect,
                                   position: CGPoint) -> CGRect {
        let width = max(40, line.width)
        let height: CGFloat
        if let diagram {
            let scale = min(1, max(0.25, width / diagram.size.width))
            height = min(620, max(152, ceil(diagram.size.height * scale) + 62))
        } else {
            if block.kind == .table { metrics.fitTable(block, images: images, width: width, mounted: false) }
            height = blockHeight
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
    private var header: PreviewHeader?
    private var codeWidth: CGFloat = 0
    override var isFlipped: Bool { true }

    init(_ item: BlockAttachment, frame: CGRect) {
        self.item = item
        super.init(frame: frame)
        wantsLayer = true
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
            if !item.images.isEmpty {
                scroll.contentView.postsBoundsChangedNotifications = true
                NotificationCenter.default.addObserver(self, selector: #selector(tableScrolled),
                    name: NSView.boundsDidChangeNotification, object: scroll.contentView)
            }
        }
        if item.block.kind != .table, item.formula == nil {
            let label = item.waiting ? L10n.text("preview.loading") : item.failed ? L10n.text("preview.sourceLabel") :
                item.block.isMermaid ? "Mermaid" : String((item.block.language ?? "").prefix(36))
            let header = PreviewHeader(frame: .zero)
            header.label = label
            self.header = header
            addSubview(header)
        }
        needsLayout = true
    }

    required init?(coder: NSCoder) { nil }

    @objc private func tableScrolled() {
        (superview as? ReadingText)?.reader?.schedule()
    }

    func cellFrame(_ offset: Int) -> CGRect? {
        guard let doc = scroll?.documentView, let frame = item.metrics.table?.imageFrames[offset] else { return nil }
        return convert(frame, from: doc).intersection(bounds)
    }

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

    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() {
        guard code != nil || item.waiting || drawing != nil else { return }
        effectiveAppearance.performAsCurrentDrawingAppearance {
            if drawing != nil {
                layer?.borderColor = MarkdownStyle.divider.cgColor
                layer?.borderWidth = 1
            } else {
                layer?.backgroundColor = MarkdownStyle.surface.cgColor
            }
            layer?.cornerRadius = 10
        }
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
        header?.frame = CGRect(x: 0, y: 12, width: bounds.width, height: 20)
        header?.showHint = codeWidth > bounds.width && bounds.width >= 280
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
    }
}

// Keep label drawing local to the title strip. Painting the block's layer
// just for a few glyphs can allocate a full-height backing surface.
private final class PreviewHeader: NSView {
    var label = ""
    var showHint = false { didSet { if showHint != oldValue { needsDisplay = true } } }
    override var isFlipped: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func draw(_ dirtyRect: NSRect) {
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 12, weight: .medium),
                                                   .foregroundColor: MarkdownStyle.secondary]
        let hint = showHint ? L10n.text("preview.pan") : ""
        let tail = (hint as NSString).size(withAttributes: attrs).width
        (label as NSString).draw(in: CGRect(x: 16, y: 0, width: max(1, bounds.width - 40 - tail), height: 18), withAttributes: attrs)
        (hint as NSString).draw(at: CGPoint(x: bounds.maxX - 16 - tail, y: 0), withAttributes: attrs)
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
        if item.block.kind == .table {
            wantsLayer = true
            layer?.cornerRadius = 7
            layer?.masksToBounds = true
        }
        setAccessibilityElement(true)
        setAccessibilityRole(.staticText)
        setAccessibilityLabel(item.block.plainText(in: NSRange(location: 0, length: item.block.text.utf16.count)))
    }

    required init?(coder: NSCoder) { nil }

    // Small text grids need a single scale-matched backing image. Larger
    // grids and image cells stay on AppKit's clipped, lazy drawing path.
    override var wantsUpdateLayer: Bool {
        guard item.block.kind == .table, item.images.isEmpty, !bounds.isEmpty else { return false }
        let scale = window?.backingScaleFactor ?? 2
        let width = ceil(bounds.width * scale), height = ceil(bounds.height * scale)
        return max(width, height) <= 4096 && width * height <= 1024 * 1024
    }

    override func updateLayer() {
        effectiveAppearance.performAsCurrentDrawingAppearance {
            let grid = NSImage(size: bounds.size, flipped: true) { [weak self] rect in
                self?.paint(rect)
                return true
            }
            layer?.contents = grid.layerContents(forContentsScale: window?.backingScaleFactor ?? 2)
        }
    }

    override func viewDidChangeBackingProperties() {
        super.viewDidChangeBackingProperties()
        needsDisplay = true
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        paint(dirtyRect)
    }

    private func paint(_ dirtyRect: NSRect) {
        if let formula = item.formula {
            let size = item.formulaSize
            formula.draw(in: CGRect(x: (bounds.width - size.width) / 2, y: BlockLayout.mathBar + 2,
                                    width: size.width, height: size.height), flipped: true)
            return
        }
        guard let table = item.metrics.table, !table.rows.isEmpty,
              let context = NSGraphicsContext.current?.cgContext else { return }
        table.paintRows(in: dirtyRect, block: item.block)
        for row in table.row(at: dirtyRect.minY)...table.row(at: dirtyRect.maxY) {
            for cell in table.rows[row] {
                for line in cell.lines where line.range.length > 0 && line.frame.intersects(dirtyRect) {
                    line.paint(line.shape(in: table.text), text: table.text, context: context)
                }
            }
        }
        for (offset, frame) in table.imageFrames where frame.intersects(dirtyRect) {
            item.images[offset]?.displayImage(for: frame.size)?.draw(in: frame, from: .zero, operation: .sourceOver,
                fraction: 1, respectFlipped: true, hints: nil)
        }
    }
}
