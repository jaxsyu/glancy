import AppKit

// NSMenu owns the command definitions and targets. Its default tracking
// window cannot keep a 35 pt row, a text icon and a common shortcut column.
// Use the reader's own popover surface and real, focusable AppKit controls.
final class MorePanel: ReaderPanel {
    final class Row: NSButton {
        let item: NSMenuItem
        let shortcut: String
        private weak var panel: MorePanel?
        private var tracking: NSTrackingArea?
        private static let label = NSFont.systemFont(ofSize: 13.5)
        private static let key = NSFont.systemFont(ofSize: 12.5)
        private static let aa = NSFont.systemFont(ofSize: 15, weight: .medium)
        var selected = false {
            didSet {
                setAccessibilitySelected(selected)
                needsDisplay = true
            }
        }
        override var acceptsFirstResponder: Bool { isEnabled }

        init(_ item: NSMenuItem, panel: MorePanel) {
            self.item = item
            self.panel = panel
            shortcut = item.keyEquivalent.isEmpty ? "" : "⌘" + (item.keyEquivalent == "-" ? "−" : item.keyEquivalent.uppercased())
            super.init(frame: .zero)
            title = item.title
            isBordered = false
            isEnabled = item.isEnabled
            focusRingType = .none
            target = panel
            action = #selector(MorePanel.invoke(_:))
            setAccessibilityRole(.menuItem)
            setAccessibilityLabel(title)
            if !shortcut.isEmpty { setAccessibilityHelp(shortcut) }
        }

        required init?(coder: NSCoder) { nil }

        override func updateTrackingAreas() {
            super.updateTrackingAreas()
            if let tracking { removeTrackingArea(tracking) }
            let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .mouseMoved, .activeInKeyWindow, .inVisibleRect],
                                      owner: self, userInfo: nil)
            addTrackingArea(area)
            tracking = area
        }

        override func mouseEntered(with event: NSEvent) { panel?.hover(self) }
        override func mouseExited(with event: NSEvent) { panel?.leave(self) }
        override func mouseMoved(with event: NSEvent) { panel?.hover(self) }

        var neededWidth: CGFloat {
            let name = (title as NSString).size(withAttributes: [.font: Self.label]).width
            let hint = (shortcut as NSString).size(withAttributes: [.font: Self.key]).width
            return ceil(39 + name + (hint > 0 ? 20 + hint : 0) + 12)
        }

        override func draw(_ dirtyRect: NSRect) {
            let highlighted = isEnabled && selected && (panel?.fromKeyboard == true || panel?.contrast == true)
            if isEnabled && (selected || isHighlighted) {
                let fillColor = highlighted ? NSColor.selectedContentBackgroundColor :
                    ToolbarButton.highlight(in: effectiveAppearance, pressed: isHighlighted)
                fillColor.setFill()
                var fill = bounds
                if panel?.scrolls == true { fill.size.width -= 7 }
                let radius = max(0, (panel?.radius ?? 0) - frame.minX)
                NSBezierPath(roundedRect: fill, xRadius: radius, yRadius: radius).fill()
            }
            let ink: NSColor = !isEnabled ? .disabledControlTextColor : highlighted ? .alternateSelectedControlTextColor : .labelColor
            let secondary: NSColor = !isEnabled ? .disabledControlTextColor : highlighted ? ink : .secondaryLabelColor
            func label(_ value: String, font: NSFont, color: NSColor, at x: CGFloat, alignment: CGFloat = 0) {
                let attrs: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: color]
                let size = (value as NSString).size(withAttributes: attrs)
                let origin = NSPoint(x: x - size.width * alignment, y: (bounds.height - size.height) / 2)
                (value as NSString).draw(at: origin, withAttributes: attrs)
            }
            if item.action == #selector(ReaderWindow.showPreferences(_:)) {
                label("Aa", font: Self.aa, color: ink, at: 19, alignment: 0.5)
            } else if let image = item.image?.withSymbolConfiguration(.init(paletteColors: [ink])) {
                let factor = 18 / max(1, image.size.width, image.size.height)
                let w = image.size.width * factor, h = image.size.height * factor
                image.draw(in: NSRect(x: 19 - w / 2, y: bounds.midY - h / 2, width: w, height: h),
                           from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
            }
            label(title, font: Self.label, color: ink, at: 39)
            if !shortcut.isEmpty { label(shortcut, font: Self.key, color: secondary, at: bounds.maxX - (panel?.scrolls == true ? 17 : 12), alignment: 1) }
        }
    }

    private final class Content: NSView {
        override var isFlipped: Bool { true }
        var rules: [CGFloat] = []
        override func draw(_ dirtyRect: NSRect) {
            NSColor.separatorColor.setFill()
            for y in rules {
                NSRect(x: 11, y: y, width: bounds.width - 22, height: 1 / (window?.backingScaleFactor ?? 1)).fill()
            }
        }
    }

    private weak var reader: ReaderWindow?
    private let content = Content()
    private var commands = NSMenu()
    private(set) var rows: [Row] = []
    private(set) weak var current: Row?
    // AppKit sends enter/exit when a new tracking area appears under a
    // stationary pointer, including when scrolling to a row via Home/End.
    private var keyboardPoint: NSPoint?
    private var fromKeyboard: Bool { keyboardPoint != nil }
    private var scrolls = false {
        didSet { if scrolls != oldValue { rows.forEach { $0.needsDisplay = true } } }
    }
    private var hiddenName = false
    private var hiddenExternal = false
    override var acceptsFirstResponder: Bool { true }
    static let rowHeight: CGFloat = 33

    init(reader: ReaderWindow) {
        self.reader = reader
        super.init(reader: reader, source: reader.bar.more, title: L10n.text("toolbar.more"), content: content,
                   toolbarFinish: true)
        setAccessibilityRole(.menu)
    }

    required init?(coder: NSCoder) { nil }

    func rebuild() {
        guard let reader else { return }
        setAccessibilityLabel(L10n.text("toolbar.more"))
        let action = current?.item.action
        let hadFocus = window?.firstResponder === current && current != nil
        if hadFocus { window?.makeFirstResponder(self) }
        for row in rows { row.removeFromSuperview() }
        rows.removeAll()
        content.rules.removeAll()
        hiddenName = reader.bar.filename.isHidden
        hiddenExternal = reader.bar.external.isHiddenOrHasHiddenAncestor
        commands = reader.moreMenu()
        var y: CGFloat = 0
        for item in commands.items {
            if item.isSeparatorItem {
                content.rules.append(y + 4)
                y += 9
            } else {
                let row = Row(item, panel: self)
                row.frame = NSRect(x: 6, y: y, width: 0, height: Self.rowHeight)
                content.addSubview(row)
                rows.append(row)
                y += Self.rowHeight
            }
        }
        let width = max(230, (rows.map(\.neededWidth).max() ?? 0) + 12)
        for row in rows { row.frame.size.width = width - 12 }
        content.frame.size = NSSize(width: width, height: y)
        content.needsDisplay = true
        content.scroll(.zero)
        if let action, let same = rows.first(where: { $0.item.action == action && $0.isEnabled }) {
            select(same, keyboard: hadFocus)
        } else if hadFocus { focusFirst(keyboard: true) }
    }

    func position(in surface: ReaderSurface, bar: ReaderToolbar) {
        if rows.isEmpty || hiddenName != bar.filename.isHidden || hiddenExternal != bar.external.isHiddenOrHasHiddenAncestor {
            rebuild()
        }
        let button = bar.more.convert(bar.more.bounds, to: surface)
        let w = content.frame.width
        let right = min(surface.bounds.maxX - 12, button.maxX + 2)
        let top = bar.frame.minY + 4
        // At the top of a short window, stop in the gap between rows.
        let available = max(0, top - 12)
        scrolls = content.frame.height + 12 > available
        let h = rows.last(where: { $0.frame.maxY + 12 <= available }).map { $0.frame.maxY + 12 } ?? available
        frame = NSRect(x: max(12, right - w), y: top - h, width: w, height: h)
        scroll.frame = bounds.insetBy(dx: 0, dy: min(6, h / 2))
        if fromKeyboard, let current { content.scrollToVisible(current.frame) }
    }

    func focusFirst(keyboard: Bool) {
        if keyboard { select(rows.first(where: \.isEnabled), keyboard: true) }
        else { window?.makeFirstResponder(self) }
    }

    private func select(_ row: Row?, keyboard: Bool) {
        current?.selected = false
        current = row
        keyboardPoint = keyboard ? NSEvent.mouseLocation : nil
        row?.selected = true
        if keyboard, let row {
            window?.makeFirstResponder(row)
            content.scrollToVisible(row.frame)
        }
    }

    private func hover(_ row: Row) {
        guard row.isEnabled, current !== row || fromKeyboard else { return }
        if let keyboardPoint, keyboardPoint == NSEvent.mouseLocation { return }
        select(row, keyboard: false)
    }

    private func leave(_ row: Row) {
        if current === row, !fromKeyboard { select(nil, keyboard: false) }
    }

    @objc private func invoke(_ row: Row) {
        guard let reader, reader.morePanel === self, row.isEnabled, row.item.menu === commands,
              let action = row.item.action, let target = row.item.target else { return }
        reader.dismissMore(restore: true)
        NSApp.sendAction(action, to: target, from: row.item)
    }

    override func accessibilityPerformCancel() -> Bool {
        guard let reader, reader.morePanel === self else { return false }
        reader.dismissMore(restore: true)
        return true
    }

    func handleKey(_ event: NSEvent) -> Bool {
        let enabled = rows.filter(\.isEnabled)
        guard !enabled.isEmpty else { return accessibilityPerformCancel() }
        switch event.keyCode {
        case 53: return accessibilityPerformCancel()
        case 36, 49, 76: current?.performClick(nil)
        case 115: select(enabled.first, keyboard: true)
        case 119: select(enabled.last, keyboard: true)
        case 48, 125, 126:
            let back = event.keyCode == 126 || (event.keyCode == 48 && event.modifierFlags.contains(.shift))
            let start = enabled.firstIndex { $0 === current } ?? (back ? 0 : -1)
            select(enabled[(start + (back ? -1 : 1) + enabled.count) % enabled.count], keyboard: true)
        default: return false
        }
        return true
    }
}
