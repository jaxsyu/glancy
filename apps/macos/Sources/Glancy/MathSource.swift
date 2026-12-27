import AppKit

extension ReadingText {
    func formulaFrame(_ item: InlineMath) -> CGRect? {
        guard let layout = textLayoutManager, let manager = layout.textContentManager,
              let viewport = layout.textViewportLayoutController.viewportRange,
              let location = manager.location(manager.documentRange.location, offsetBy: item.offset),
              viewport.isEmpty || viewport.contains(location), let fragment = layout.textLayoutFragment(for: location),
              fragment.state == .layoutAvailable else { return nil }
        let origin = fragment.layoutFragmentFrame.origin
        let frame = fragment.frameForTextAttachment(at: location)
            .offsetBy(dx: origin.x + textContainerOrigin.x, dy: origin.y + textContainerOrigin.y)
        return frame.intersects(visibleRect) ? frame : nil
    }

    func formulaMenu(at point: NSPoint) -> NSMenu? {
        guard let item = mathMap.items.first(where: { formulaFrame($0)?.contains(point) == true }) else { return nil }
        let menu = NSMenu()
        for (title, selector) in [(L10n.text("source.show"), #selector(showFormula(_:))), (L10n.text("source.copy"), #selector(copyFormula(_:)))] {
            let command = menu.addItem(withTitle: title, action: selector, keyEquivalent: "")
            command.target = self
            command.representedObject = item
        }
        return menu
    }

    @objc private func showFormula(_ sender: NSMenuItem) {
        if let item = sender.representedObject as? InlineMath { showSource(item) }
    }

    @objc private func copyFormula(_ sender: NSMenuItem) {
        if let item = sender.representedObject as? InlineMath {
            showSource(item, copyTo: .general)
        }
    }

    func showSource(_ item: InlineMath, copyTo board: NSPasteboard? = nil) {
        guard let frame = formulaFrame(item) else { return }
        mathPopover?.close()
        let panel = NSPopover()
        let source = SourcePanel(item.run.request.tex, width: min(400, max(220, visibleRect.width - 48)))
        source.onClose = { [weak panel] in panel?.performClose(nil) }
        panel.contentViewController = source
        panel.behavior = .transient
        panel.animates = false
        panel.show(relativeTo: frame, of: self, preferredEdge: .maxY)
        mathPopover = panel
        if let board { source.copySource(to: board) }
    }

    func handleFormulaKey(_ key: UInt16, shift: Bool) -> Bool {
        if key == 48 {
            let visible = mathMap.items.filter { formulaFrame($0) != nil }
            let index = visible.firstIndex { $0 === focusedFormula }.map { $0 + (shift ? -1 : 1) }
                ?? (shift ? -1 : 0)
            focusedFormula = visible.indices.contains(index) ? visible[index] : nil
            if let item = focusedFormula {
                NSAccessibility.post(element: self, notification: .announcementRequested, userInfo: [
                    .announcement: L10n.format("math.announcement", item.run.request.tex),
                    .priority: NSAccessibilityPriorityLevel.medium.rawValue
                ])
                return true
            }
        } else if let item = focusedFormula {
            if key == 36 || key == 76 { showSource(item); return true }
            focusedFormula = nil
            return key == 53
        }
        return false
    }
}

final class SourcePanel: NSViewController {
    var onClose: (() -> Void)?
    private let source: String
    private let copyButton = NSButton()
    private let field = NSTextView.scrollableTextView()

    init(_ source: String, width: CGFloat, label: String = L10n.text("math.source")) {
        self.source = source
        super.init(nibName: nil, bundle: nil)
        let font = NSFont.monospacedSystemFont(ofSize: 14, weight: .regular)
        let bounds = (source as NSString).boundingRect(with: NSSize(width: width - 42, height: 300),
            options: [.usesLineFragmentOrigin, .usesFontLeading], attributes: [.font: font])
        let height = min(240, max(32, ceil(bounds.height) + 14))
        view = NSView(frame: NSRect(x: 0, y: 0, width: width, height: height + 48))
        field.frame = NSRect(x: 12, y: 38, width: width - 24, height: height)
        if let text = field.documentView as? NSTextView {
            text.isEditable = false
            text.isRichText = false
            text.font = font
            text.string = source
            text.setAccessibilityLabel(label)
            text.drawsBackground = false
        }
        field.drawsBackground = false
        field.borderType = .noBorder
        view.addSubview(field)
        let close = NSButton(title: L10n.text("common.close"), target: self, action: #selector(dismissPanel))
        close.keyEquivalent = "\u{1b}"
        close.frame = NSRect(x: width - 76, y: 6, width: 68, height: 28)
        view.addSubview(close)
        copyButton.title = L10n.text("source.copy")
        copyButton.target = self
        copyButton.action = #selector(copyAction)
        copyButton.frame = NSRect(x: 8, y: 6, width: 116, height: 28)
        view.addSubview(copyButton)
    }

    required init?(coder: NSCoder) { nil }
    @objc private func dismissPanel() { onClose?() }
    @objc private func copyAction() { copySource(to: .general) }

    func copySource(to board: NSPasteboard) {
        board.clearContents()
        let copied = board.setString(source, forType: .string)
        if !copied { (field.documentView as? NSTextView)?.selectAll(nil) }
        copyButton.title = copied ? L10n.text("common.copied") : L10n.text("common.copySelection")
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.3) { [weak self] in self?.copyButton.title = L10n.text("source.copy") }
    }
}
