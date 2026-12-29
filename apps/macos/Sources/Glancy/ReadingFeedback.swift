import AppKit

extension ReaderSession.Problem {
    var explanation: (title: String, detail: String, symbol: String) {
        switch self {
        case .missing:
            return (L10n.text("error.missing"), L10n.text("error.missingInfo"), "doc.badge.ellipsis")
        case .permission:
            return (L10n.text("error.permission"), L10n.text("error.permissionInfo"), "lock")
        case .encoding:
            return (L10n.text("error.encoding"), L10n.text("error.encodingInfo"), "doc.text")
        case .locked:
            return (L10n.text("error.locked"), L10n.text("error.lockedInfo"), "lock")
        case .damaged:
            return (L10n.text("error.damaged"), L10n.text("error.damagedInfo"), "doc.badge.ellipsis")
        case .interactive(let type):
            return (L10n.text("error.interactive"), L10n.format("error.interactiveInfo", type.title), "doc")
        case .unknownPDF:
            return (L10n.text("error.unknownPDF"), L10n.text("error.unknownPDFInfo"), "doc")
        case .unreadable:
            return (L10n.text("error.unreadable"), L10n.text("error.unreadableInfo"), "doc")
        case .relocation(let reason):
            let detail = reason == .conflict ? L10n.text("locate.conflict") : L10n.text("locate.unreadable")
            return (L10n.text("error.relocation"), detail, "doc")
        }
    }
}

private func lines(_ text: String, size: CGFloat) -> NSTextField {
    let label = NSTextField(wrappingLabelWithString: text)
    label.font = .systemFont(ofSize: size)
    label.textColor = MarkdownStyle.ink
    return label
}

// These views are created only when a read actually needs feedback.
final class OpeningNotice: NSView {
    private let icon = NSImageView()
    private let heading: NSTextField
    private let detail: NSTextField
    private let scroll = NSScrollView()
    let buttons: [NSButton]
    override var isFlipped: Bool { true }

    init(_ title: String, detail reason: String = "", symbol: String, buttons: [NSButton]) {
        heading = NSTextField(labelWithString: title)
        detail = lines(reason, size: 13)
        self.buttons = buttons
        super.init(frame: .zero)
        icon.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
        icon.symbolConfiguration = .init(pointSize: 38, weight: .light)
        icon.contentTintColor = MarkdownStyle.secondary
        heading.font = .systemFont(ofSize: 18, weight: .semibold)
        heading.textColor = MarkdownStyle.ink
        heading.alignment = .center
        detail.textColor = MarkdownStyle.secondary
        detail.alignment = .center
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        scroll.documentView = detail
        [icon, heading, scroll].forEach(addSubview)
        for button in buttons {
            button.bezelStyle = .rounded
            button.controlSize = .large
            addSubview(button)
        }
        buttons.first?.bezelColor = .controlAccentColor
    }

    required init?(coder: NSCoder) { nil }

    override func layout() {
        super.layout()
        let w = min(420, max(1, bounds.width - 32))
        let x = (bounds.width - w) / 2
        let detailHeight = detail.stringValue.isEmpty ? 0 : ceil(detail.cell!.cellSize(forBounds:
            NSRect(x: 0, y: 0, width: w, height: .greatestFiniteMagnitude)).height)
        let widths = buttons.map { max(76, $0.intrinsicContentSize.width + 4) }
        let total = widths.reduce(0, +) + CGFloat(buttons.count - 1) * 6
        let wrap = total > w
        let fixed: CGFloat = wrap ? 177 : 136
        let h = detailHeight == 0 ? 0 : min(detailHeight + 8, max(28, bounds.height - fixed - 8))
        let y = max(0, floor((bounds.height - fixed - h) / 2))
        icon.frame = NSRect(x: x, y: y, width: w, height: 48)
        heading.frame = NSRect(x: x, y: y + 60, width: w, height: 24)
        detail.frame = NSRect(x: 0, y: 0, width: w, height: detailHeight)
        scroll.frame = NSRect(x: x, y: y + 92, width: w, height: max(0, h - 8))
        var left = (bounds.width - total) / 2
        var top = y + 100 + h
        for (i, button) in buttons.enumerated() {
            if wrap && i == 0 { left = (bounds.width - widths[0]) / 2 }
            if wrap && i == 1 {
                left = (bounds.width - total + widths[0] + 6) / 2
                top += 41
            }
            button.frame = NSRect(x: left, y: top, width: widths[i], height: 36)
            left += widths[i] + 6
        }
    }
}

final class UpdateBanner: NSView {
    var paper = NSColor.white
    private var inset: CGFloat = 0
    private let warning = MarkdownStyle.color(0xA85B06, 0xFFBF66)
    private let wash = MarkdownStyle.color(0xFFF8EA, 0x383125)
    private let label = lines("", size: 13)
    private let icon = NSImageView()
    let action = NSButton()
    let retry = NSButton()
    let fold = ToolbarButton()
    private(set) var collapsed = false
    var buttons: [NSButton] { [action, retry, fold].filter { !$0.isHidden } }

    init(owner: ReaderWindow) {
        super.init(frame: .zero)
        icon.symbolConfiguration = .init(pointSize: 15, weight: .medium)
        icon.contentTintColor = warning
        for button in [action, retry, fold] { button.target = owner }
        retry.action = #selector(owner.retryReading)
        fold.action = #selector(owner.foldNotice)
        fold.isBordered = false
        fold.font = .systemFont(ofSize: 12, weight: .medium)
        addSubview(icon)
        addSubview(label)
        [action, retry, fold].forEach(addSubview)
    }

    required init?(coder: NSCoder) { nil }

    func update(_ text: String, title: String, selector: Selector) {
        icon.image = NSImage(systemSymbolName: "exclamationmark.triangle", accessibilityDescription: L10n.text("warning.older"))
        retry.title = L10n.text("common.retry")
        label.stringValue = text
        action.title = title
        action.action = selector
        refresh()
    }

    private func refresh() {
        let text = label.stringValue
        retry.isHidden = action.action != #selector(ReaderWindow.locateOriginal) || collapsed
        label.isHidden = collapsed
        icon.isHidden = collapsed
        action.isHidden = collapsed
        fold.image = NSImage(systemSymbolName: collapsed ? "exclamationmark.triangle" : "chevron.up",
                             accessibilityDescription: nil)
        fold.contentTintColor = warning
        fold.title = collapsed ? " " + L10n.text("warning.older") : ""
        fold.imagePosition = collapsed ? .imageLeft : .imageOnly
        fold.toolTip = collapsed ? L10n.format("warning.expandHint", text) : L10n.text("warning.collapseHint")
        fold.setAccessibilityLabel(collapsed ? L10n.format("warning.expand", text) : L10n.text("warning.collapse"))
        needsLayout = true
        needsDisplay = true
    }

    func toggle() {
        collapsed.toggle()
        refresh()
    }

    private func textFrame(_ width: CGFloat) -> NSRect {
        let inline = width - 82 - action.intrinsicContentSize.width
            - (retry.isHidden ? 0 : retry.intrinsicContentSize.width + 4)
        // Move actions below the message when they would leave a narrow column.
        let stacked = inline < 150
        let available = max(1, stacked ? width - 78 : inline)
        let size = label.cell!.cellSize(forBounds: NSRect(x: 0, y: 0, width: available, height: 400))
        return NSRect(x: 38, y: stacked ? 32 : 0, width: available, height: ceil(size.height))
    }

    func place(left: CGFloat, right: CGFloat, top: CGFloat) -> CGFloat {
        inset = right - left < 460 ? 9 : 15
        let w = collapsed ? max(72, fold.intrinsicContentSize.width + 16) : max(1, right - left - 2 * inset)
        let h = collapsed ? 28 : max(43, textFrame(w).maxY + 16)
        frame = NSRect(x: collapsed ? right - inset - w : left, y: top - h - 5,
                       width: collapsed ? w : right - left, height: h + 5)
        return h + 5
    }

    override func layout() {
        super.layout()
        if collapsed { fold.frame = plate.insetBy(dx: 4, dy: 0); return }
        var text = textFrame(plate.width)
        let stacked = text.minY > 0
        let center = plate.midY + text.minY / 2
        icon.frame = NSRect(x: inset + 12, y: center - 10, width: 18, height: 20)
        text.origin.x += inset
        text.origin.y = round(center - text.height / 2)
        label.frame = text
        var x = stacked ? text.minX : text.maxX + 6
        let y = stacked ? plate.minY + 6 : center - 14
        for button in [action, retry] where !button.isHidden {
            button.frame = NSRect(x: x, y: y, width: button.intrinsicContentSize.width, height: 28)
            x = button.frame.maxX + 4
        }
        fold.frame = NSRect(x: plate.maxX - 34, y: center - 14, width: 28, height: 28)
    }

    private var plate: NSRect {
        let x = collapsed ? 0 : inset
        return NSRect(x: x, y: 5, width: bounds.width - 2 * x, height: bounds.height - 5)
    }

    override func draw(_ dirtyRect: NSRect) {
        if !collapsed { paper.setFill(); bounds.fill() }
        let path = NSBezierPath(roundedRect: plate.insetBy(dx: 0.5, dy: 0.5), xRadius: 14, yRadius: 14)
        wash.setFill()
        path.fill()
        warning.withAlphaComponent(NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast ? 1 : 0.32).setStroke()
        path.lineWidth = 0.8
        path.stroke()
    }
}
