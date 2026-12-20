import AppKit

extension ReaderSession.Problem {
    var explanation: (title: String, detail: String, symbol: String) {
        switch self {
        case .missing:
            return ("找不到文件", "文件可能已被移动、重命名或删除。", "doc.badge.ellipsis")
        case .permission:
            return ("没有读取权限", "请重新选择这份文件，允许 Glancy 读取。", "lock")
        case .encoding:
            return ("无法识别文本编码", "Glancy 支持 UTF-8 编码的 Markdown 文件。", "doc.text")
        case .locked:
            return ("这份 PDF 已加密", "Glancy 暂不支持打开加密 PDF，请用其他应用打开。", "lock")
        case .damaged:
            return ("这份 PDF 已损坏", "请尝试获取一份完整的副本，或使用其他应用打开。", "doc.badge.ellipsis")
        case .interactive(let type):
            return ("暂不支持这份 PDF", "文档包含 Glancy 暂不支持的交互内容（\(type)）。为避免执行主动内容，已停止读取。可用其他应用打开。", "doc")
        case .unknownPDF:
            return ("无法打开这份 PDF", "无法识别文件结构，或暂不支持此格式。可用其他应用打开。", "doc")
        case .unreadable:
            return ("无法打开文件", "请重试或重新选择文件。", "doc")
        case .relocation(let message):
            return ("重新定位失败", message, "doc")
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
        icon.image = NSImage(systemSymbolName: "exclamationmark.triangle", accessibilityDescription: "旧版")
        icon.symbolConfiguration = .init(pointSize: 15, weight: .medium)
        icon.contentTintColor = warning
        for button in [action, retry, fold] { button.target = owner }
        retry.title = "重试"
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
        fold.title = collapsed ? " 旧版" : ""
        fold.imagePosition = collapsed ? .imageLeft : .imageOnly
        fold.toolTip = collapsed ? text + " 点击展开" : "收起提示"
        fold.setAccessibilityLabel(collapsed ? "当前为旧版，展开提示。" + text : "收起旧版提示")
        needsLayout = true
        needsDisplay = true
    }

    func toggle() {
        collapsed.toggle()
        refresh()
    }

    private func textFrame(_ width: CGFloat) -> NSRect {
        let available = max(1, width - 42 - 40 - action.intrinsicContentSize.width
                            - (retry.isHidden ? 0 : retry.intrinsicContentSize.width + 4))
        let size = label.cell!.cellSize(forBounds: NSRect(x: 0, y: 0, width: available, height: 400))
        return NSRect(x: 38, y: 0, width: available, height: ceil(size.height))
    }

    func place(left: CGFloat, right: CGFloat, top: CGFloat) -> CGFloat {
        inset = right - left < 460 ? 9 : 15
        let w = collapsed ? 72 : max(1, right - left - 2 * inset)
        let h = collapsed ? 28 : max(43, textFrame(w).height + 16)
        frame = NSRect(x: collapsed ? right - inset - w : left, y: top - h - 5,
                       width: collapsed ? w : right - left, height: h + 5)
        return h + 5
    }

    override func layout() {
        super.layout()
        if collapsed { fold.frame = plate.insetBy(dx: 4, dy: 0); return }
        let center = plate.midY
        icon.frame = NSRect(x: inset + 12, y: center - 10, width: 18, height: 20)
        var text = textFrame(plate.width)
        text.origin.x += inset
        text.origin.y = round(center - text.height / 2)
        label.frame = text
        var x = text.maxX + 6
        for button in [action, retry] where !button.isHidden {
            button.frame = NSRect(x: x, y: center - 14, width: button.intrinsicContentSize.width, height: 28)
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
