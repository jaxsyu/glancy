import AppKit

// Source choice belongs to the block and survives provider recycling.
// A search can reveal it temporarily without overwriting that choice.
final class MathBlock {
    static let bar = BlockLayout.mathBar
    var drawing: MathDrawing? {
        didSet { if let drawing { measure(drawing) } }
    }
    private var estimate: CGFloat?
    var measured: Bool { estimate != nil }
    func measure(_ drawing: MathDrawing) { estimate = drawing.bounds(1).height }
    var source = false
    var temporary = false
    var showingSource: Bool { source || temporary || drawing == nil }

    func height(_ layout: BlockLayout) -> CGFloat {
        guard !source, !temporary, let estimate else { return layout.height }
        return Self.bar + ceil(estimate * layout.bodySize * 1.12) + 14
    }
}

final class MathButton: NSButton {
    var focusChanged: ((Bool) -> Void)?
    override var acceptsFirstResponder: Bool { true }

    override func becomeFirstResponder() -> Bool {
        let ok = super.becomeFirstResponder()
        if ok { focusChanged?(true) }
        return ok
    }

    override func resignFirstResponder() -> Bool {
        let ok = super.resignFirstResponder()
        if ok { focusChanged?(false) }
        return ok
    }
}

final class MathControls: NSView {
    let toggle = MathButton()
    let copyButton = MathButton()
    var tabOrder: [NSView] { [toggle, copyButton] }
    private weak var owner: BlockAttachment?
    private var hovering = false
    private var focused = false
    private var feedback: DispatchWorkItem?

    init(_ item: BlockAttachment, scroll: NSScrollView) {
        owner = item
        super.init(frame: .zero)
        for b in [toggle, copyButton] {
            b.font = .systemFont(ofSize: 12, weight: .medium)
            b.isBordered = false
            b.contentTintColor = MarkdownStyle.secondary
            b.target = self
            b.focusChanged = { [weak self] value in self?.focused = value; self?.visibility() }
            addSubview(b)
        }
        toggle.action = #selector(switchMode)
        copyButton.action = #selector(copySource)
        scroll.addTrackingArea(NSTrackingArea(rect: .zero, options: [.activeInKeyWindow, .inVisibleRect,
            .mouseEnteredAndExited], owner: self))
        refreshLanguage()
    }

    func refreshLanguage() {
        copyButton.title = L10n.text("common.copy")
        copyButton.setAccessibilityLabel(L10n.text("math.copySource"))
        update()
    }

    required init?(coder: NSCoder) { nil }

    override func mouseEntered(with event: NSEvent) { hover(true) }
    override func mouseExited(with event: NSEvent) { hover(false) }
    func hover(_ value: Bool) { hovering = value; visibility() }

    private func visibility() {
        alphaValue = hovering || focused ? 1 : 0
    }

    func update() {
        guard let math = owner?.math else { return }
        toggle.title = math.showingSource ? L10n.text("math.mode") : L10n.text("source.title")
        toggle.setAccessibilityLabel(math.showingSource ? L10n.text("math.showFormula") : L10n.text("math.showSource"))
        toggle.isEnabled = math.drawing != nil
        visibility()
    }

    @objc private func switchMode() {
        guard let item = owner, let math = item.math, let reader = item.reader else { return }
        math.source = !math.showingSource
        math.temporary = false
        item.updateMath()
        reader.reflowBlock(item, manualSwitch: true)
    }

    @objc private func copySource() { owner?.copyCode(to: .general) }

    func showFeedback(_ copied: Bool) {
        feedback?.cancel()
        copyButton.title = copied ? L10n.text("common.copied") : L10n.text("common.copySelection")
        let clear = DispatchWorkItem { [weak self] in
            self?.copyButton.title = L10n.text("common.copy")
            self?.feedback = nil
            self?.visibility()
            self?.needsLayout = true
        }
        feedback = clear
        visibility()
        needsLayout = true
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.3, execute: clear)
    }

    override func layout() {
        super.layout()
        let width = max(51, ceil(copyButton.intrinsicContentSize.width) + 10)
        copyButton.frame = NSRect(x: bounds.width - width, y: 1, width: width, height: 24)
        let toggleWidth = max(48, ceil(toggle.intrinsicContentSize.width) + 10)
        toggle.frame = NSRect(x: copyButton.frame.minX - toggleWidth - 1, y: 1, width: toggleWidth, height: 24)
    }
}

// TextKit 2 paints glyphs in separate fragment layers. Keep the source
// mounted for selection and search, but show only one surface at a time.
final class MathCanvas: NSView {
    weak var item: BlockAttachment?
    override var isFlipped: Bool { true }
    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let item, let drawing = item.math?.drawing else { return }
        let size = drawing.bounds(item.metrics.bodySize * 1.12).size
        drawing.draw(in: NSRect(x: (bounds.width - size.width) / 2, y: MathBlock.bar + 2,
                                width: size.width, height: size.height), flipped: true)
    }
}
