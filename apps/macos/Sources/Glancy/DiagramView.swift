import AppKit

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
