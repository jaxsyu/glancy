import AppKit

final class DiagramZoom {
    var percent: CGFloat?
    var pan = NSPoint.zero
}

// The frame always stays inside the viewport. Scaling only changes the vector
// drawing transform, never the size of a scroll document or a backing bitmap.
final class DiagramCanvas: NSView {
    var zoom: DiagramZoom { didSet { drag = nil } }
    let standalone: Bool
    var drawing: DiagramSVG? { didSet { needsDisplay = true; needsLayout = true } }
    var changed: (() -> Void)?
    var failed: (() -> Void)?
    private var drag: NSPoint?
    override var isFlipped: Bool { true }
    #if GLANCY_BENCH
    var strong = false { didSet { needsDisplay = true; changed?() } }
    private(set) var painted: UInt64 = 0
    private(set) var firstDraw: UInt64 = 0
    var traceOffset = -1
    func resetInspection() { painted = 0; firstDraw = 0; strong = false }
    #endif

    init(_ zoom: DiagramZoom, standalone: Bool) {
        self.zoom = zoom
        self.standalone = standalone
        super.init(frame: .zero)
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(refresh),
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
    }

    required init?(coder: NSCoder) { nil }
    @objc private func refresh() { needsDisplay = true; changed?() }
    override func viewDidChangeEffectiveAppearance() { super.viewDidChangeEffectiveAppearance(); needsDisplay = true }

    var percent: CGFloat {
        if let value = zoom.percent { return value }
        guard let size = drawing?.size else { return 100 }
        let fit = min(bounds.width / size.width, standalone ? bounds.height / size.height : 1)
        return max(25, min(100, floor(fit * 100)))
    }

    private var overflow: NSPoint {
        guard let size = drawing?.size else { return .zero }
        return NSPoint(x: max(0, (size.width * percent / 100 - bounds.width) / 2),
                       y: max(0, (size.height * percent / 100 - bounds.height) / 2))
    }

    @discardableResult
    func move(dx: CGFloat, dy: CGFloat) -> Bool {
        let limit = overflow
        let old = zoom.pan
        zoom.pan.x = min(limit.x, max(-limit.x, old.x + dx))
        zoom.pan.y = min(limit.y, max(-limit.y, old.y + dy))
        if old != zoom.pan { needsDisplay = true; return true }
        return false
    }

    func step(_ direction: Int) {
        let steps: [CGFloat] = [25, 50, 75, 100, 125, 150, 175, 200, 250, 300, 400]
        if direction == 0 { zoom.pan = .zero; scale(100) }
        else if direction > 0 { scale(steps.first { $0 > percent } ?? 400) }
        else { scale(steps.last { $0 < percent } ?? 25) }
    }

    func scale(_ value: CGFloat, around focus: NSPoint? = nil) {
        let target = min(400, max(25, value))
        let factor = target / percent
        let x = (focus?.x ?? bounds.midX) - bounds.midX
        let y = (focus?.y ?? bounds.midY) - bounds.midY
        zoom.percent = target
        move(dx: (zoom.pan.x - x) * (factor - 1), dy: (zoom.pan.y - y) * (factor - 1))
        needsDisplay = true
        changed?()
        window?.invalidateCursorRects(for: self)
    }

    override func layout() {
        super.layout()
        move(dx: 0, dy: 0)
        window?.invalidateCursorRects(for: self)
        changed?()
    }

    var canvasCursor: NSCursor {
        if drag != nil { return .closedHand }
        return overflow == .zero ? .arrow : .openHand
    }

    override func resetCursorRects() { addCursorRect(visibleRect, cursor: canvasCursor) }
    override func cursorUpdate(with event: NSEvent) { canvasCursor.set() }

    override func mouseDown(with event: NSEvent) {
        guard overflow != .zero else { return }
        drag = convert(event.locationInWindow, from: nil)
        NSCursor.closedHand.set()
    }
    override func mouseDragged(with event: NSEvent) {
        guard let previous = drag else { return }
        let point = convert(event.locationInWindow, from: nil)
        move(dx: point.x - previous.x, dy: point.y - previous.y)
        drag = point
    }
    override func mouseUp(with event: NSEvent) {
        guard drag != nil else { return }
        drag = nil
        window?.invalidateCursorRects(for: self)
        if visibleRect.contains(convert(event.locationInWindow, from: nil)) { canvasCursor.set() }
    }
    override func magnify(with event: NSEvent) {
        guard event.magnification.isFinite else { return }
        scale(percent * (1 + event.magnification), around: convert(event.locationInWindow, from: nil))
    }
    override func scrollWheel(with event: NSEvent) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("canvas", timing) }
        #endif
        let horizontal = abs(event.scrollingDeltaX) > abs(event.scrollingDeltaY)
        let factor: CGFloat = event.hasPreciseScrollingDeltas ? 1 : 12
        if standalone || horizontal || percent > 100 {
            let dx = event.scrollingDeltaX * factor
            let dy = event.scrollingDeltaY * factor
            if move(dx: horizontal || standalone ? dx : 0, dy: !horizontal || standalone ? dy : 0) { return }
        }
        if !standalone { super.scrollWheel(with: event) }
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let drawing else { return }
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        defer { live?.finish("chartDraw", began, 0) }
        let start = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.stages?.record("chartDraw", traceOffset, since: start) }
        #endif
        let dark = effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        var contrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        #if GLANCY_BENCH
        if firstDraw == 0 {
            firstDraw = DispatchTime.now().uptimeNanoseconds
            ScrollProbe.active?.note("firstDrawing")
        }
        contrast = contrast || strong
        #endif
        let paintedImage: Bool = autoreleasepool {
            guard let image = drawing.image(dark: dark, contrast: contrast),
                  let vector = image.representations.first, vector.size.width > 0, vector.size.height > 0,
                  let context = NSGraphicsContext.current?.cgContext else { return false }
            let width = drawing.size.width * percent / 100, height = drawing.size.height * percent / 100
            // Drawing NSImage into a scaled rect can allocate an intermediate
            // bitmap for the whole diagram even when clipped. Transform the
            // context instead and draw the representation at its native size.
            context.saveGState()
            defer { context.restoreGState() }
            context.clip(to: bounds.intersection(dirtyRect))
            context.translateBy(x: bounds.midX + zoom.pan.x - width / 2, y: bounds.midY + zoom.pan.y + height / 2)
            context.scaleBy(x: width / vector.size.width, y: -height / vector.size.height)
            return vector.draw()
        }
        guard paintedImage else {
            DispatchQueue.main.async { [weak self, weak drawing, failed] in
                if let self, self.drawing === drawing { failed?() }
            }
            return
        }
        #if GLANCY_BENCH
        if painted == 0 { painted = DispatchTime.now().uptimeNanoseconds }
        #endif
    }
}

private final class DiagramPill: ReaderMaterial {
    override var radius: CGFloat { 15 }
    override var background: NSColor { MarkdownStyle.surface }
}

final class DiagramView: NSView {
    let canvas: DiagramCanvas
    let mode = NSSegmentedControl(frame: .zero)
    private let zoomBar = DiagramPill()
    private let actions = DiagramPill()
    let minus = ToolbarButton(), plus = ToolbarButton(), percent = ToolbarButton()
    let copyButton = ToolbarButton(), expand = ToolbarButton()
    let hint = NSTextField(labelWithString: "")
    private var feedback: DispatchWorkItem?
    var onCopy: ((NSPasteboard) -> Bool)?
    var onMode: ((Bool) -> Void)?
    var onOpen: (() -> Void)?
    var tabOrder: [NSView] { [mode, minus, percent, plus, copyButton, expand] }

    override var isFlipped: Bool { true }
    init(_ zoom: DiagramZoom, standalone: Bool = false) {
        canvas = DiagramCanvas(zoom, standalone: standalone)
        super.init(frame: .zero)
        addSubview(canvas)
        addSubview(zoomBar)
        addSubview(actions)
        mode.isHidden = standalone
        mode.segmentStyle = .rounded
        mode.controlSize = .regular
        mode.trackingMode = .selectOne
        mode.segmentCount = 2
        mode.target = self
        mode.action = #selector(toggle)
        addSubview(mode)
        addSubview(hint)
        hint.font = .systemFont(ofSize: 12)
        hint.textColor = MarkdownStyle.secondary
        hint.lineBreakMode = .byTruncatingTail
        hint.alignment = .center
        func configure(_ b: ToolbarButton, _ action: Selector, in group: NSView) {
            b.target = self
            b.action = action
            b.isBordered = false
            b.contentTintColor = .labelColor
            group.addSubview(b)
        }
        configure(minus, #selector(scale), in: zoomBar)
        configure(percent, #selector(scale), in: zoomBar)
        configure(plus, #selector(scale), in: zoomBar)
        configure(copyButton, #selector(copySourceButton), in: actions)
        configure(expand, #selector(open), in: actions)
        refreshLanguage()
        icon("doc.on.doc", on: copyButton)
        expand.isHidden = standalone
        percent.font = .monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        canvas.changed = { [weak self] in self?.updateScale() }
        updateScale()
    }
    required init?(coder: NSCoder) { nil }

    func refreshLanguage() {
        canvas.setAccessibilityLabel(L10n.text("diagram.title"))
        mode.setLabel(L10n.text("diagram.mode"), forSegment: 0)
        mode.setLabel(L10n.text("source.title"), forSegment: 1)
        mode.setAccessibilityLabel(L10n.text("diagram.modeLabel"))
        minus.setActionLabel(L10n.text("diagram.zoomOut"))
        percent.setActionLabel(L10n.text("diagram.resetZoom"))
        plus.setActionLabel(L10n.text("diagram.zoomIn"))
        copyButton.setActionLabel(L10n.text("diagram.copySource"))
        expand.setActionLabel(L10n.text("diagram.openWindow"))
        needsLayout = true
    }

    private func icon(_ name: String, on button: ToolbarButton) {
        button.image = NSImage(systemSymbolName: name, accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 13, weight: .medium))
        button.imagePosition = .imageOnly
    }

    func prepareSymbols() {
        guard minus.image == nil else { return }
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("symbols", timing) }
        #endif
        icon("minus", on: minus)
        icon("plus", on: plus)
        if !canvas.standalone { icon("arrow.up.left.and.arrow.down.right", on: expand) }
    }

    func present(_ drawing: DiagramSVG?, source: Bool = false, message: String = "") {
        canvas.drawing = drawing
        canvas.isHidden = source || drawing == nil
        zoomBar.isHidden = canvas.isHidden
        expand.isHidden = canvas.standalone || canvas.isHidden
        if !canvas.isHidden { prepareSymbols() }
        mode.selectedSegment = source ? 1 : 0
        mode.setToolTip(source && drawing == nil ? L10n.text("diagram.retry") : L10n.text("diagram.show"), forSegment: 0)
        hint.stringValue = message
        hint.isHidden = message.isEmpty
        actions.isHidden = canvas.standalone && drawing == nil
        needsLayout = true
        needsDisplay = true
        updateScale()
    }

    func detach() {
        removeFromSuperview()
        onCopy = nil
        onMode = nil
        onOpen = nil
        canvas.drawing = nil
        canvas.failed = nil
        #if GLANCY_BENCH
        canvas.resetInspection()
        #endif
        if let feedback {
            feedback.cancel()
            self.feedback = nil
            copyButton.image = NSImage(systemSymbolName: "doc.on.doc", accessibilityDescription: nil)
            copyButton.setAccessibilityLabel(L10n.text("diagram.copySource"))
        }
        for button in [minus, percent, plus, copyButton, expand] { button.resetHover() }
    }

    @objc private func toggle() { onMode?(mode.selectedSegment == 1) }
    @objc private func scale(_ sender: NSButton) { canvas.step(sender === plus ? 1 : sender === minus ? -1 : 0) }
    @objc private func open() { onOpen?() }
    @objc private func copySourceButton() { copySource(to: .general) }
    func copySource(to pasteboard: NSPasteboard) {
        let ok = onCopy?(pasteboard) == true
        feedback?.cancel()
        copyButton.image = NSImage(systemSymbolName: ok ? "checkmark" : "exclamationmark", accessibilityDescription: nil)
        copyButton.setAccessibilityLabel(ok ? L10n.text("common.copied") : L10n.text("common.copyFailed"))
        let reset = DispatchWorkItem { [weak self] in
            self?.copyButton.image = NSImage(systemSymbolName: "doc.on.doc", accessibilityDescription: nil)
            self?.copyButton.setAccessibilityLabel(L10n.text("diagram.copySource"))
        }
        feedback = reset
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.3, execute: reset)
    }

    override func draw(_ dirtyRect: NSRect) {
        guard !canvas.standalone, mode.selectedSegment == 0 else { return }
        let stroke = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 13, yRadius: 13)
        (zoomBar.contrast ? NSColor.secondaryLabelColor : MarkdownStyle.divider).setStroke()
        stroke.lineWidth = 1
        stroke.stroke()
    }

    private func updateScale() {
        let value = canvas.percent
        let title = "\(Int(value.rounded()))%"
        if percent.title != title { percent.title = title; percent.setAccessibilityValue(title) }
        minus.isEnabled = value > 25
        plus.isEnabled = value < 400
        var strong = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        #if GLANCY_BENCH
        strong = strong || canvas.strong
        #endif
        for pill in [zoomBar, actions] where pill.contrast != strong {
            pill.updateMaterial(reduceTransparency: true, increaseContrast: strong)
            needsDisplay = true
        }
    }

    override func layout() {
        super.layout()
        let w = bounds.width, h = bounds.height
        let modeWidth = max(91, ceil(mode.intrinsicContentSize.width))
        let aw: CGFloat = expand.isHidden ? 34 : 64
        let wrapped = w < modeWidth + aw + 143 && !mode.isHidden && !zoomBar.isHidden
        let y: CGFloat = wrapped ? 44 : 9
        mode.frame = NSRect(x: 9, y: 11, width: modeWidth, height: 28)
        actions.frame = NSRect(x: w - aw - 9, y: y, width: aw, height: 30)
        zoomBar.frame = NSRect(x: actions.frame.minX - 116, y: y, width: 110, height: 30)
        for (b, x, width) in [(minus, 2, 29), (percent, 31, 48), (plus, 79, 29),
                              (copyButton, 2, 30), (expand, 32, 30)] {
            b.frame = NSRect(x: x, y: 1, width: width, height: 28)
        }
        let inset: CGFloat = canvas.standalone ? 48 : 13
        let top = y + 39
        canvas.frame = NSRect(x: inset, y: top, width: max(0, w - 2 * inset), height: max(0, h - top - inset))
        hint.frame = NSRect(x: 8, y: mode.selectedSegment == 1 ? 44 : h / 2 - 9, width: max(0, w - 16), height: 19)
    }
}
