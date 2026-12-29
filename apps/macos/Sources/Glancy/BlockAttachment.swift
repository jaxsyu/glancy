import AppKit
import ReaderCore

/// A table or code block occupies one character in the outer text system.
final class BlockAttachment: NSTextAttachment {
    static let type = "org.glancy.scroll-block"
    private(set) var block: Block
    let math: MathBlock?
    var mathControls: MathControls? { scroll?.mathControls }
    var reader: MarkdownReader? { (scroll?.superview as? ReadingText)?.reader }

    func move(to block: Block) {
        self.block = block
        #if GLANCY_BENCH
        diagramView?.canvas.traceOffset = block.range.location
        #endif
    }

    func updateMath() {
        guard let math, let scroll, let inner = content as? BlockText else { return }
        scroll.mathControls?.update()
        inner.isHidden = !math.showingSource
        scroll.mathCanvas?.isHidden = math.showingSource
        inner.fit(self, width: scroll.frame.width)
        inner.needsDisplay = true
        inner.setHighlights(math.showingSource ? highlights : [], current: current)
        scroll.contentView.scroll(to: .zero)
        scroll.reflectScrolledClipView(scroll.contentView)
    }

    let diagram: DiagramBlock?
    var diagramView: DiagramView? { scroll?.diagramView }

    func updateDiagram() { scroll?.updateDiagram() }

    func refreshLanguage() {
        guard let scroll else { return }
        if let button = scroll.button {
            button.title = L10n.text("common.copy")
            button.setAccessibilityLabel(L10n.text("code.copyBlock"))
        }
        scroll.mathCanvas?.setAccessibilityLabel(L10n.format("math.label", block.text))
        scroll.mathControls?.refreshLanguage()
        diagram?.refreshLanguage()
    }

    private(set) var images: [Int: Illustration]
    let tableRows: Int
    private(set) var metrics: BlockLayout
    private(set) weak var content: LinkedText?
    private var measuredSourceWidth: CGFloat?
    private var match: NSRange?
    private var savedOffset: CGFloat?
    private var savedSelection: NSRange?
    private var highlights: [NSRange] = []
    private var current: NSRange?
    private weak var cachedSyntax: SyntaxResult?
    private var job: CodeSyntax.Job?

    private var scroll: HorizontalScroll? { content?.enclosingScrollView as? HorizontalScroll }

    // The immutable source keeps the same font across remounts. Its width
    // matters only for horizontal scrolling, never for the chart's height.
    fileprivate func sourceWidth(_ text: NSAttributedString) -> CGFloat {
        if let measuredSourceWidth { return measuredSourceWidth }
        guard diagram?.showingSource != false else { return 0 }
        #if GLANCY_BENCH
        let measuring = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note(diagram == nil ? "sourceWidth" : "chartSourceWidth", measuring) }
        #endif
        let width = ceil(text.size().width) + 16 + 20
        measuredSourceWidth = width
        return width
    }

    func updateTableContrast() {
        guard block.kind == .table, let content else { return }
        content.setNeedsDisplay(content.visibleRect)
        scroll?.edges.needsDisplay = true
    }
    func syncTableViewport() { scroll?.placeEdges() }
    var pinnedWidth: CGFloat { scroll?.pinnedWidth ?? 0 }
    var copyTitle: String? { scroll?.button?.title }

    var manualOffset: CGFloat? {
        guard let clip = scroll?.contentView else { return savedOffset }
        return match == nil || followsMatch(in: clip.bounds) ? nil : clip.bounds.minX
    }

    private var explicitSelection: NSRange? {
        guard let content else { return savedSelection }
        return content.hasExplicitSelection ? content.selectedRange() : nil
    }

    private var tableOffset: CGFloat? {
        if match != nil { return manualOffset }
        return scroll?.contentView.bounds.minX ?? savedOffset
    }

    var hasTableState: Bool { (explicitSelection?.length ?? 0) > 0 || (tableOffset ?? 0) > 0 }

    func restoreTableState(from old: BlockAttachment) {
        savedSelection = old.explicitSelection
        savedOffset = old.tableOffset
    }

    func revealTableMatch() {
        if block.kind == .table, let scroll { position(in: scroll) }
    }

    func setHighlights(_ ranges: [NSRange], current: NSRange?) {
        highlights = ranges
        self.current = current
        content?.setHighlights(math?.showingSource == false ? [] : ranges, current: current)
        scroll?.edges.needsDisplay = true
    }

    func setMatch(_ range: NSRange?, restoring offset: CGFloat? = nil) {
        let previous = match
        match = range
        if range != nil {
            if savedSelection?.length == 0 { savedSelection = nil }
            savedOffset = offset
            selectMatch()
        } else if content?.automaticSelection == true, content?.selectedRange() == previous {
            content?.setSelectedRange(.init(location: 0, length: 0))
        }
    }

    init(_ block: Block, images: [Int: Illustration], size: CGFloat) {
        self.images = images
        self.block = block
        // Count once during style construction, never in the first scroll or
        // each time an image forces the table to recompute its metrics.
        tableRows = block.kind == .table ? block.text.utf8.reduce(1) { $1 == 10 ? $0 + 1 : $0 } : 0
        math = block.displayMath == nil ? nil : MathBlock()
        diagram = block.isMermaid ? DiagramBlock() : nil
        metrics = BlockLayout(block, size: size)
        super.init(data: nil, ofType: Self.type)
        // ReadingText explicitly mounts a single provider per visible fragment.
        allowsTextAttachmentView = false
        image = NSImage(size: NSSize(width: 1, height: 1))
    }

    required init?(coder: NSCoder) { nil }

    func releaseImages() {
        images.removeAll()
        if block.kind == .table { metrics = BlockLayout(block, size: metrics.bodySize) }
    }

    func fitTable(_ width: CGFloat) {
        #if GLANCY_BENCH
        if block.kind == .table && metrics.table?.viewport == width { ScrollProbe.active?.note("tableHit") }
        #endif
        guard block.kind == .table, metrics.table?.viewport != width else { return }
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer {
            ScrollProbe.active?.note("table", timing)
            ScrollProbe.active?.stages?.record("tableFit", block.range.location, metrics.height, since: timing)
        }
        #endif
        metrics.fitTable(block, images: images, width: width, mounted: content != nil)
    }

    func refreshImageLabels() -> Bool {
        var changed = false
        for (offset, image) in images {
            guard let localized = image.localized(inTable: true) else { continue }
            images[offset] = localized
            changed = true
        }
        if changed { updateMetrics(metrics.bodySize) }
        return changed
    }

    func replaceImages(at offsets: [Int], with result: MarkdownImages.Bitmap?, access: Illustration.Access?) {
        for offset in offsets {
            guard let old = images[offset] else { continue }
            images[offset] = Illustration(result, alt: old.alt, options: old.options, inTable: true, access: access)
        }
        updateMetrics(metrics.bodySize)
    }

    func rescale(to size: CGFloat) {
        if metrics.bodySize != size { updateMetrics(size) }
    }

    private func updateMetrics(_ size: CGFloat) {
        let pan = match == nil ? scroll?.contentView.bounds.minX : manualOffset
        measuredSourceWidth = nil
        metrics = BlockLayout(block, size: size)
        if let scroll, let inner = content as? BlockText {
            let selection = inner.selectedRange()
            let automatic = inner.automaticSelection
            inner.populate(self, width: scroll.frame.width)
            if automatic { inner.selectHit(selection) } else { inner.setSelectedRange(selection) }
            inner.setHighlights(math?.showingSource == false ? [] : highlights, current: current)
            position(in: scroll, restoring: pan)
            scroll.edges.needsDisplay = true
        }
    }

    var blockHeight: CGFloat {
        math?.height(metrics) ?? diagram.flatMap { $0.showingSource ? nil : $0.chartHeight } ?? metrics.height
    }

    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any],
                                   location: NSTextLocation, textContainer: NSTextContainer?,
                                   proposedLineFragment line: CGRect, position: CGPoint) -> CGRect {
        fitTable(max(40, line.width))
        return CGRect(x: 0, y: 0, width: max(40, line.width), height: blockHeight)
    }

    func mount(in scroll: NSScrollView) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("mountTime", timing) }
        #endif
        guard let inner = scroll.documentView as? BlockText else { return }
        content = inner
        if let diagram, let panel = diagramView, let reader = (scroll.superview as? ReadingText)?.reader {
            diagram.mount(self, reader: reader, panel: panel)
        }
        inner.syntax = cachedSyntax
        inner.populate(self, width: scroll.frame.width)
        inner.setHighlights(highlights, current: current)
        if math != nil { updateMath() }
        if let savedSelection { inner.setSelectedRange(savedSelection) }
        if match != nil { selectMatch() }
        else if let savedOffset, savedOffset != 0 { position(in: scroll, restoring: savedOffset) }
        if block.kind == .code, cachedSyntax == nil, let input = SyntaxInput(block.language, block.text) {
            job = CodeSyntax.shared.submit(input) { [weak self, weak inner] result in
                guard let self, let inner, self.content === inner else { return }
                self.job = nil
                self.cachedSyntax = result
                inner.syntax = result
                inner.colorCode()
            }
        }
    }

    func unmount() {
        metrics.table?.releaseTypesetter()
        content?.htmlPopover?.close()
        diagram?.unmount()
        math?.drawing = nil
        job?.deliver = nil
        job = nil
        if let content, content.overlaysSelection {
            NSWorkspace.shared.notificationCenter.removeObserver(content,
                name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
        }
        let selection = content?.selectedRange()
        savedSelection = content?.automaticSelection == true && selection == match ? nil : selection
        savedOffset = match == nil ? scroll?.contentView.bounds.minX : manualOffset
        content = nil
    }

    @discardableResult
    func copyCode(to pasteboard: NSPasteboard) -> Bool {
        guard block.kind == .code || math != nil else { return false }
        pasteboard.clearContents()
        let copied = pasteboard.setString(block.displayMath?.source(in: block.text as NSString) ?? block.text, forType: .string)
        if !copied, let content {
            if let math {
                math.source = true
                updateMath()
                reader?.reflowBlock(self, manualSwitch: true)
            }
            content.window?.makeFirstResponder(content)
            content.selectAll(nil)
        }
        if let mathControls { mathControls.showFeedback(copied) }
        else { scroll?.showFeedback(copied) }
        return copied
    }

    private func selectMatch() {
        guard let content, let match, let scroll else { return }
        if !content.hasExplicitSelection { content.selectHit(match) }
        position(in: scroll, restoring: savedOffset)
    }

    // Pinned presentation is applied only after resolving logical glyph positions.
    private var logicalRect: NSRect? {
        if let table = content?.table, let match { return table.bounds(for: match) }
        guard math?.showingSource != false, diagram?.showingSource != false, let content, let match, let layout = content.textLayoutManager,
              let manager = layout.textContentManager,
              let start = manager.location(manager.documentRange.location, offsetBy: match.location),
              let end = manager.location(start, offsetBy: match.length),
              let range = NSTextRange(location: start, end: end)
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

    var matchRect: NSRect? {
        guard let rect = logicalRect, let scroll else { return nil }
        return rect.maxX <= pinnedWidth ? rect.offsetBy(dx: scroll.contentView.bounds.minX, dy: 0) : rect
    }

    // The reader handles the outer selection. Only a different selection
    // inside this block should suppress its own horizontal adjustment.
    private var followedMatchRect: NSRect? {
        guard let match, let content,
              !content.hasExplicitSelection || content.selectedRange() == match else { return nil }
        return logicalRect
    }

    // Vertical scrolling can hide the entire view. Only compare the inner horizontal viewport.
    private func followsMatch(in clip: NSRect) -> Bool {
        guard let rect = followedMatchRect else { return false }
        return visibleHorizontally(rect, in: clip)
    }

    private func visibleHorizontally(_ rect: NSRect, in clip: NSRect) -> Bool {
        if rect.maxX <= pinnedWidth { return true }
        return rect.maxX > clip.minX + pinnedWidth && rect.minX < clip.maxX
    }

    var isMatchVisible: Bool {
        guard let content, let clip = scroll?.contentView, let rect = followedMatchRect,
              visibleHorizontally(rect, in: clip.bounds) else { return false }
        return rect.maxY > content.visibleRect.minY && rect.minY < content.visibleRect.maxY
    }

    func resize(_ scroll: NSScrollView, to frame: NSRect) {
        let changed = frame.width != scroll.frame.width
        let follow = changed && followsMatch(in: scroll.contentView.bounds)
        scroll.frame = frame
        if changed { (content as? BlockText)?.fit(self, width: frame.width) }
        if follow { position(in: scroll) }
    }

    private func position(in scroll: NSScrollView, restoring offset: CGFloat? = nil) {
        scroll.layoutSubtreeIfNeeded()
        let clip = scroll.contentView
        var origin = clip.bounds.origin
        if let offset {
            origin.x = offset
        } else {
            guard let rect = logicalRect, rect.maxX > pinnedWidth else { return }
            let left = clip.bounds.minX + pinnedWidth
            if rect.minX >= left + 15 && rect.maxX <= clip.bounds.maxX - 15 { return }
            origin.x = rect.midX - (clip.bounds.width + pinnedWidth) / 2
        }
        // Only the inner clip moves. Never ask an ancestor to scroll on layout.
        origin.x = max(0, min(origin.x, (content?.frame.width ?? 0) - clip.bounds.width))
        clip.scroll(to: origin)
        scroll.reflectScrolledClipView(clip)
    }
}

private final class HorizontalScroll: NSScrollView {
    weak var owner: BlockAttachment?
    let edges = BlockEdges()
    var diagramView: DiagramView?
    var mathControls: MathControls?
    var mathCanvas: MathCanvas?
    var button: NSButton?
    private var label: NSTextField?
    private var feedback: DispatchWorkItem?
    private var savedOrigin: NSPoint?

    var pinnedWidth: CGFloat {
        guard let text = documentView as? BlockText, let table = text.table else { return 0 }
        return TableLayout.pinnedWidth(first: table.firstWidth, total: text.frame.width,
                                       viewport: contentView.bounds.width)
    }

    func configure(_ attachment: BlockAttachment, panel: DiagramView?) {
        owner = attachment
        hasHorizontalScroller = attachment.diagram?.showingSource ?? true
        autohidesScrollers = true
        horizontalScrollElasticity = .none
        verticalScrollElasticity = .none
        let code = attachment.block.kind == .code
        backgroundColor = code ? MarkdownStyle.surface : MarkdownStyle.paper
        wantsLayer = true
        layer?.masksToBounds = true
        layer?.cornerRadius = code ? 10 : 6
        edges.scroll = self
        edges.wantsLayer = true
        addSubview(edges, positioned: .above, relativeTo: contentView)
        if attachment.math != nil {
            layer?.cornerRadius = 0
            backgroundColor = MarkdownStyle.paper
            let canvas = MathCanvas()
            canvas.item = attachment
            canvas.setAccessibilityElement(true)
            canvas.setAccessibilityRole(.image)
            canvas.setAccessibilityLabel(L10n.format("math.label", attachment.block.text))
            contentView.addSubview(canvas)
            mathCanvas = canvas
            let controls = MathControls(attachment, scroll: self)
            mathControls = controls
            addSubview(controls, positioned: .above, relativeTo: nil)
            return
        }
        if !code {
            layer?.maskedCorners = isFlipped ? [.layerMinXMinYCorner, .layerMaxXMinYCorner]
                                             : [.layerMinXMaxYCorner, .layerMaxXMaxYCorner]
            return
        }
        if let diagram = attachment.diagram {
            panel?.canvas.zoom = diagram.zoom
            #if GLANCY_BENCH
            let timing = ScrollProbe.active?.start()
            let reused = panel != nil
            #endif
            let panel = panel ?? DiagramView(diagram.zoom)
            #if GLANCY_BENCH
            ScrollProbe.active?.note(reused ? "panelReuse" : "panelInit", timing)
            #endif
            diagramView = panel
            addSubview(panel, positioned: .above, relativeTo: nil)
            layer?.cornerRadius = 13
            updateDiagram()
            return
        }
        let language = NSTextField(labelWithString: attachment.block.language ?? "")
        language.font = .systemFont(ofSize: 12)
        language.textColor = MarkdownStyle.secondary
        language.lineBreakMode = .byTruncatingTail
        language.maximumNumberOfLines = 1
        addSubview(language)
        label = language
        let copy = NSButton(title: L10n.text("common.copy"), target: self, action: #selector(copyBlock))
        copy.isBordered = false
        copy.image = NSImage(systemSymbolName: "doc.on.doc", accessibilityDescription: nil)
        copy.imagePosition = .imageLeading
        copy.font = .systemFont(ofSize: 12)
        copy.contentTintColor = MarkdownStyle.secondary
        copy.setAccessibilityLabel(L10n.text("code.copyBlock"))
        addSubview(copy)
        button = copy
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        if diagramView != nil { updateDiagram() }
        if owner?.block.kind == .table { edges.needsDisplay = true }
        if mathControls != nil { documentView?.needsDisplay = true }
    }

    func updateDiagram() {
        guard let diagram = owner?.diagram else { return }
        let source = diagram.showingSource
        if source { (documentView as? BlockText)?.revealSource(in: self) }
        contentView.isHidden = !source
        edges.isHidden = !source
        hasHorizontalScroller = source
        backgroundColor = source ? MarkdownStyle.surface : MarkdownStyle.paper
        needsLayout = true
    }

    @objc private func copyBlock() { owner?.copyCode(to: .general) }

    func showFeedback(_ copied: Bool) {
        feedback?.cancel()
        button?.title = copied ? L10n.text("common.copied") : L10n.text("common.copySelection")
        needsLayout = true
        let item = DispatchWorkItem { [weak self] in
            self?.button?.title = L10n.text("common.copy")
            self?.needsLayout = true
        }
        feedback = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.3, execute: item)
    }

    // Avoid a table-height backing store. Keep drawing and hit testing in
    // table coordinates and move the surface only near its prefetch boundary.
    func placeEdges() {
        let area = contentView.frame
        var target = area
        var top: CGFloat = 0
        if owner?.block.kind == .table, let outer = superview {
            let viewport = convert(outer.visibleRect, from: outer)
            let margin = max(200, ceil(viewport.height / 2))
            let height = ceil(viewport.height) + 2 * margin
            if area.height > height {
                target.size.height = height
                let needed = viewport.insetBy(dx: 0, dy: -100)
                if edges.frame.size == target.size && edges.frame.minX == area.minX &&
                    edges.frame.minY <= max(area.minY, needed.minY) &&
                    edges.frame.maxY >= min(area.maxY, needed.maxY) {
                    target.origin.y = edges.frame.minY
                } else {
                    target.origin.y = max(area.minY, min(floor(viewport.minY) - margin, area.maxY - height))
                }
                top = isFlipped ? target.minY - area.minY : area.maxY - target.maxY
            }
        }
        guard edges.frame != target || edges.bounds.minY != top else { return }
        edges.frame = target
        edges.bounds.origin.y = top
        edges.needsDisplay = true
    }

    override func layout() {
        super.layout()
        placeEdges()
        (superview as? ReadingText)?.schedulePointerUpdate()
        if let mathControls {
            let h = MathBlock.bar
            mathControls.frame = NSRect(x: 0, y: isFlipped ? 0 : bounds.height - h, width: bounds.width, height: h)
            return
        }
        if let diagramView {
            let h = contentView.isHidden ? bounds.height : BlockLayout.diagramBar
            diagramView.frame = NSRect(x: 0, y: isFlipped ? 0 : bounds.height - h, width: bounds.width, height: h)
            return
        }
        guard let button, let label else { return }
        let y = isFlipped ? 0 : bounds.height - BlockLayout.codeBar
        let width = ceil(button.intrinsicContentSize.width) + 8
        button.frame = NSRect(x: bounds.width - 10 - width, y: y + 6, width: width, height: 28)
        label.frame = NSRect(x: 14, y: y + 12, width: max(0, button.frame.minX - 24), height: 16)
    }

    override func reflectScrolledClipView(_ clip: NSClipView) {
        super.reflectScrolledClipView(clip)
        edges.needsDisplay = true
        (superview as? ReadingText)?.schedulePointerUpdate()
    }

    // AppKit may shift an unselected text view during a live window drag.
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
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("nested", timing) }
        #endif
        if abs(event.scrollingDeltaY) > abs(event.scrollingDeltaX) {
            nextResponder?.scrollWheel(with: event)
        } else {
            savedOrigin = nil
            super.scrollWheel(with: event)
        }
    }
}

/// Decorations stay in the scroll view's coordinates while the text scrolls.
private final class BlockEdges: NSView {
    weak var scroll: HorizontalScroll?
    private let leading = CAGradientLayer()
    private let trailing = CAGradientLayer()

    // Keep the gradient a narrow compositor layer even for a multi-screen block.
    private func fade(_ strip: CAGradientLayer, show: Bool, code: Bool) {
        guard show else { strip.removeFromSuperlayer(); return }
        let top = code ? BlockLayout.codeBar : bounds.minY
        let color = code ? MarkdownStyle.surface : MarkdownStyle.paper
        let left = strip === leading
        strip.frame = NSRect(x: left ? 0 : bounds.width - 19, y: top, width: 19, height: bounds.maxY - top)
        strip.startPoint = CGPoint(x: left ? 0 : 1, y: 0.5)
        strip.endPoint = CGPoint(x: left ? 1 : 0, y: 0.5)
        strip.colors = [color.cgColor, color.withAlphaComponent(0).cgColor]
        if strip.superlayer == nil { layer?.addSublayer(strip) }
    }

    override var isFlipped: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func draw(_ dirtyRect: NSRect) {
        guard let scroll, let inner = scroll.documentView as? BlockText else { return }
        let clip = scroll.contentView.bounds
        let pin = scroll.pinnedWidth
        let left = clip.minX > 0.5
        let right = inner.frame.width - clip.maxX > 0.5
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        defer { live?.finish("edgeDraw", began, inner.table == nil ? 0 : 1) }
        #endif
        if inner.table != nil, let context = NSGraphicsContext.current?.cgContext {
            // The normal and pinned cells share this foreground surface.
            // It also covers AppKit's inactive selection at unwrapped coordinates.
            context.saveGState()
            context.translateBy(x: -clip.minX, y: 0)
            inner.drawTable(in: dirtyRect.offsetBy(dx: clip.minX, dy: 0))
            context.restoreGState()
        }
        if left && pin > 0 {
            let column = NSRect(x: 0, y: bounds.minY, width: pin, height: bounds.height).intersection(dirtyRect)
            if !column.isEmpty { inner.drawTable(in: column) }
            MarkdownStyle.divider.setFill()
            NSRect(x: pin - 1, y: bounds.minY, width: 1, height: bounds.height).fill(using: .sourceOver)
        }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        fade(leading, show: left && pin == 0, code: inner.table == nil)
        fade(trailing, show: right, code: inner.table == nil)
        CATransaction.commit()
    }
}

// TextKit 2 normally paints a second copy in its own fragment layers even
// when NSTextView.draw is overridden. Keep its logical storage and selection.
private final class TableFragment: NSTextLayoutFragment {
    override func draw(at point: CGPoint, in context: CGContext) {}
}

final class BlockText: LinkedText, NSTextLayoutManagerDelegate {
    func textLayoutManager(_ manager: NSTextLayoutManager, textLayoutFragmentFor location: NSTextLocation,
                           in element: NSTextElement) -> NSTextLayoutFragment {
        TableFragment(textElement: element, range: element.elementRange)
    }

    weak var owner: BlockAttachment?

    override func menu(for event: NSEvent) -> NSMenu? {
        let menu = super.menu(for: event)
        guard let html = owner?.block.html else { return menu }
        var point = convert(event.locationInWindow, from: nil)
        if let scroll = enclosingScrollView as? HorizontalScroll, scroll.pinnedWidth > 0 {
            let pin = scroll.edges.convert(event.locationInWindow, from: nil)
            if pin.x < scroll.pinnedWidth { point = pin }
        }
        let offset = characterIndexForInsertion(at: point)
        guard let raw = html.original(at: offset) ?? html.original(at: offset - 1) else { return menu }
        return htmlMenu(menu, raw: raw, point: convert(event.locationInWindow, from: nil))
    }

    private var naturalWidth: CGFloat = 0
    var syntax: SyntaxResult? {
        didSet {
            guard overlaysSelection else { return }
            NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(contrastChanged),
                name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
        }
    }
    override var overlaysSelection: Bool { syntax?.runs.isEmpty == false }

    @objc private func contrastChanged() { colorCode() }

    #if GLANCY_BENCH
    private(set) var coloredAt: UInt64 = 0
    private(set) var geometryPreserved = true
    #endif

    override func draw(_ rect: NSRect) {
        guard table == nil else { return }
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        defer { live?.finish("sourceDraw", began, Double(owner?.block.range.location ?? -1)) }
        #endif
        super.draw(rect)
        #if GLANCY_BENCH
        if coloredAt == 0, overlaysSelection {
            coloredAt = DispatchTime.now().uptimeNanoseconds
        }
        #endif
    }

    // Measure and populate the plain source first. Never replace text,
    // recompute geometry or move the clip when tokens arrive.
    func colorCode(increaseContrast: Bool? = nil) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("syntax", timing) }
        #endif
        guard let runs = syntax?.runs, !runs.isEmpty, let storage = textStorage else { return }
        let strong = increaseContrast ?? NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        let palette = strong ? MarkdownStyle.contrastSyntaxInk : MarkdownStyle.syntaxInk
        #if GLANCY_BENCH
        let original = frame.size
        #endif
        storage.beginEditing()
        for run in runs {
            if let ink = palette[run.kind] {
                storage.addAttribute(.foregroundColor, value: ink, range: run.range)
            }
        }
        storage.endEditing()
        #if GLANCY_BENCH
        geometryPreserved = geometryPreserved && original == frame.size
        #endif
        setNeedsDisplay(visibleRect)
        syncHighlights()
    }

    func populate(_ attachment: BlockAttachment, width: CGFloat) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("populate", timing) }
        #endif
        owner = attachment
        let block = attachment.block
        let text: NSAttributedString
        if block.kind == .code || attachment.math != nil {
            text = attachment.metrics.code(block.text)
            naturalWidth = attachment.sourceWidth(text)
            textContainerInset = NSSize(width: 16, height: attachment.metrics.barHeight + 2)
        } else {
            attachment.fitTable(width)
            guard let geometry = attachment.metrics.table else { return }
            table = geometry
            naturalWidth = geometry.width
            textContainerInset = .zero
            text = geometry.text
        }
        // A single unbroken code line may exceed the usual oversized container.
        textContainer?.containerSize = NSSize(width: max(1_000_000, naturalWidth),
                                              height: max(10_000_000, attachment.metrics.height))
        frame.size = NSSize(width: max(width, naturalWidth), height: attachment.metrics.height)
        textStorage?.setAttributedString(text)
        if attachment.math != nil { fit(attachment, width: width) }
        colorCode()
    }

    fileprivate func revealSource(in scroll: NSScrollView) {
        // Initial binding can precede populate. In that case populate will
        // already see source mode (including a failed render or a find hit).
        guard naturalWidth == 0, let owner, let textStorage else { return }
        naturalWidth = owner.sourceWidth(textStorage)
        textContainer?.containerSize.width = max(1_000_000, naturalWidth)
        frame.size.width = max(scroll.frame.width, naturalWidth)
    }

    func fit(_ attachment: BlockAttachment, width: CGFloat) {
        if let math = attachment.math {
            let drawing = math.showingSource ? nil : math.drawing
            let w = drawing.map { ceil($0.bounds(attachment.metrics.bodySize * 1.12).width) + 8 } ?? naturalWidth
            frame.size = NSSize(width: max(width, w), height: math.height(attachment.metrics))
            let canvas = (enclosingScrollView as? HorizontalScroll)?.mathCanvas
            canvas?.frame = frame
            canvas?.needsDisplay = true
            return
        }
        if let table {
            attachment.fitTable(width)
            frame.size = CGSize(width: table.width, height: attachment.metrics.height)
            needsDisplay = true
            (enclosingScrollView as? HorizontalScroll)?.edges.needsDisplay = true
        } else {
            frame.size.width = max(width, naturalWidth)
        }
    }

    override func markBackground(at y: CGFloat) -> NSColor {
        guard let first = owner?.metrics.rowBottoms.first else { return MarkdownStyle.surface }
        return y < first && owner?.block.hasTableHeader == true ? MarkdownStyle.surface : MarkdownStyle.paper
    }

    private func paintRows(in rect: NSRect) {
        guard let table, let first = table.rowBottoms.first else { return }
        let rows = table.rowBottoms
        if let background = owner?.block.html?.box?.background {
            MarkdownStyle.htmlFill(background).setFill()
            rect.fill(using: .sourceOver)
        } else if owner?.block.hasTableHeader == true {
            MarkdownStyle.surface.setFill()
            NSRect(x: rect.minX, y: 0, width: rect.width, height: first).fill(using: .sourceOver)
        }
        let backgrounds = owner?.block.html?.cellBackgrounds
        for index in table.row(at: rect.minY)...table.row(at: rect.maxY) {
            let y = rows[index]
            let top = index == 0 ? 0 : rows[index - 1]
            if top > rect.maxY { break }
            if let cells = backgrounds?[index] {
                let row = CGRect(x: 0, y: top, width: bounds.width, height: y - top)
                for cell in cells {
                    let area = table.cellRect(column: cell.column, row: row)
                    guard area.intersects(rect) else { continue }
                    MarkdownStyle.htmlFill(cell.color).setFill()
                    area.fill(using: .sourceOver)
                }
            }
            MarkdownStyle.divider.setFill()
            NSRect(x: rect.minX, y: y - 1, width: rect.width, height: 1).fill(using: .sourceOver)
        }
    }

    func drawTable(in rect: NSRect) {
        #if GLANCY_BENCH
        let begin = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.stages?.record("tableDraw", owner?.block.range.location ?? -1, since: begin) }
        #endif
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.saveGState()
        defer { context.restoreGState() }
        context.clip(to: rect)
        MarkdownStyle.paper.setFill()
        rect.fill(using: .sourceOver)
        paintRows(in: rect)
        drawCells(in: rect)
    }

    override func setNeedsDisplay(_ dirtyRect: NSRect) {
        super.setNeedsDisplay(dirtyRect)
        if table != nil, let scroll = enclosingScrollView as? HorizontalScroll {
            scroll.edges.setNeedsDisplay(dirtyRect.offsetBy(dx: -scroll.contentView.bounds.minX, dy: 0))
        }
    }

    override func characterIndexForInsertion(at point: NSPoint) -> Int {
        table?.index(at: point) ?? super.characterIndexForInsertion(at: point)
    }

    override func firstRect(forCharacterRange range: NSRange, actualRange: NSRangePointer?) -> NSRect {
        guard let table, let window, let rect = table.bounds(for: range, firstOnly: true) else {
            return super.firstRect(forCharacterRange: range, actualRange: actualRange)
        }
        actualRange?.pointee = range
        return screenRect(rect, in: window)
    }

    override func accessibilityFrame(for range: NSRange) -> NSRect {
        guard let table, let window, let rect = table.bounds(for: range) else {
            return super.accessibilityFrame(for: range)
        }
        return screenRect(rect, in: window)
    }

    private func screenRect(_ logical: NSRect, in window: NSWindow) -> NSRect {
        var rect = logical
        if let scroll = enclosingScrollView as? HorizontalScroll, rect.maxX <= scroll.pinnedWidth {
            rect.origin.x += scroll.contentView.bounds.minX
        }
        return window.convertToScreen(convert(rect, to: nil))
    }

    override func accessibilityRange(for point: NSPoint) -> NSRange {
        guard let table, let window, let scroll = enclosingScrollView as? HorizontalScroll else {
            return super.accessibilityRange(for: point)
        }
        let p = window.convertPoint(fromScreen: point)
        let pin = scroll.edges.convert(p, from: nil)
        let offset = table.index(at: pin.x < scroll.pinnedWidth ? pin : convert(p, from: nil))
        let source = table.text.string as NSString
        return offset < source.length ? source.rangeOfComposedCharacterSequence(at: offset) : NSRange(location: offset, length: 0)
    }

    override func setSelectedRange(_ range: NSRange, affinity: NSSelectionAffinity, stillSelecting flag: Bool) {
        super.setSelectedRange(range, affinity: affinity, stillSelecting: flag)
        if table != nil, let scroll = enclosingScrollView as? HorizontalScroll {
            scroll.edges.needsDisplay = true
        }
    }

    override func mouseDown(with event: NSEvent) {
        if owner?.math?.showingSource == false { return }
        guard let table, let scroll = enclosingScrollView as? HorizontalScroll, let window else {
            super.mouseDown(with: event)
            return
        }
        // Convert the pinned presentation back to the original text coordinates.
        let local = scroll.edges.convert(event.locationInWindow, from: nil)
        let point = local.x < scroll.pinnedWidth ? local : convert(event.locationInWindow, from: nil)
        if handleImageChoice(at: point) { return }
        let index = characterIndexForInsertion(at: point)
        guard let storage = textStorage, index <= storage.length else { return }
        for i in [index, index - 1] where i >= 0 && i < storage.length {
            var run = NSRange()
            if let link = storage.attribute(.link, at: i, effectiveRange: &run),
               let line = table.line(at: point), NSIntersectionRange(line.range, run).length > 0,
               line.rect(for: run, glyphs: line.shape(in: table.text)).contains(point) {
                clicked(onLink: link, at: i)
                return
            }
        }
        window.makeFirstResponder(self)
        let anchor = NSRange(location: index, length: 0)
        if event.clickCount > 1 {
            setSelectedRange(selectionRange(forProposedRange: anchor, granularity: event.clickCount == 2 ? .selectByWord : .selectByParagraph))
        } else {
            setSelectedRange(anchor)
        }
        while let next = window.nextEvent(matching: [.leftMouseDragged, .leftMouseUp]), next.type == .leftMouseDragged {
            let local = scroll.edges.convert(next.locationInWindow, from: nil)
            let target = local.x < scroll.pinnedWidth ? local : convert(next.locationInWindow, from: nil)
            let end = characterIndexForInsertion(at: target)
            guard end <= storage.length else { continue }
            setSelectedRange(NSRange(location: min(index, end), length: abs(index - end)))
        }
    }

    override func copy(_ sender: Any?) { writeSelection(to: .general) }

    func writeSelection(to pasteboard: NSPasteboard) {
        guard let block = owner?.block, selectedRange().length > 0 else { return }
        pasteboard.clearContents()
        pasteboard.setString(block.plainText(in: selectedRange()), forType: .string)
    }
}

final class BlockProvider: NSTextAttachmentViewProvider {
    var reusablePanel: DiagramView?

    func detachPanel() -> DiagramView? {
        guard let scroll = view as? HorizontalScroll, let panel = scroll.diagramView else { return nil }
        scroll.diagramView = nil
        panel.detach()
        return panel
    }

    override func loadView() {
        guard let attachment = textAttachment as? BlockAttachment else { return }
        #if GLANCY_BENCH
        let creating = ScrollProbe.active?.start()
        #endif
        let scroll = HorizontalScroll(frame: NSRect(x: 0, y: 0, width: 400, height: 60))
        #if GLANCY_BENCH
        ScrollProbe.active?.note("scrollInit", creating)
        let configuring = ScrollProbe.active?.start()
        #endif
        scroll.configure(attachment, panel: reusablePanel)
        reusablePanel = nil
        #if GLANCY_BENCH
        ScrollProbe.active?.note("scrollConfigure", configuring)
        let innerStart = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("textInit", innerStart) }
        #endif
        let inner = BlockText(usingTextLayoutManager: true)
        inner.isEditable = false
        inner.isSelectable = true
        inner.drawsBackground = true
        inner.backgroundColor = .clear
        inner.isHorizontallyResizable = false
        inner.isVerticallyResizable = false
        inner.textContainer?.lineFragmentPadding = 0
        inner.textContainer?.widthTracksTextView = false
        inner.configureReadingText()
        if attachment.block.kind == .table {
            inner.textLayoutManager?.delegate = inner
            inner.selectedTextAttributes = [.backgroundColor: NSColor.clear]
        }
        inner.linkLines.pinnedColumn = { [weak scroll] in scroll.map { ($0.edges, $0.pinnedWidth) } }
        scroll.documentView = inner
        view = scroll
    }
}

#if GLANCY_BENCH
extension BlockAttachment {
    func inspectContrast(_ strong: Bool) {
        (content as? BlockText)?.colorCode(increaseContrast: strong)
    }

    func inspectSelection(_ word: String, to pasteboard: NSPasteboard) {
        guard let inner = content as? BlockText else { return }
        inner.window?.makeFirstResponder(inner)
        inner.setSelectedRange((inner.string as NSString).range(of: word))
        inner.writeSelection(to: pasteboard)
    }

    var syntaxInspection: [String: Any]? {
        guard block.kind == .code, let inner = content as? BlockText, let storage = inner.textStorage else { return nil }
        var runs: [[Int]] = []
        var strong = 0
        let all = NSRange(location: 0, length: storage.length)
        storage.enumerateAttribute(.foregroundColor, in: all) { ink, range, _ in
            guard let color = ink as? NSColor else { return }
            let contrast = MarkdownStyle.contrastSyntaxInk.first { $0.value == color }?.key
            guard let kind = contrast ?? MarkdownStyle.syntaxInk.first(where: { $0.value == color })?.key else { return }
            if contrast != nil { strong += 1 }
            runs.append([range.location, range.length, kind.rawValue])
        }
        let plain = metrics.code(block.text)
        let stripped = NSMutableAttributedString(attributedString: storage)
        stripped.addAttribute(.foregroundColor, value: MarkdownStyle.ink, range: all)
        return ["label": block.language ?? "", "offset": block.range.location, "runs": runs,
                "painted": inner.coloredAt, "visible": !inner.visibleRect.isEmpty && inner.visibleRect.maxY > BlockLayout.codeBar,
                "pending": job != nil, "eligible": SyntaxInput(block.language, block.text) != nil,
                "intact": storage.string.utf8.elementsEqual(block.text.utf8) && stripped.isEqual(to: plain)
                    && inner.geometryPreserved && inner.textLayoutManager != nil,
                "strong": strong,
                "width": inner.frame.width, "height": inner.frame.height]
    }
}
#endif
