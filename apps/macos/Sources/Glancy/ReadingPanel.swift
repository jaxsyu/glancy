import AppKit
import PDFKit

extension ReaderWindow {
    @objc func showPreferences(_ sender: Any?) {
        guard let surface, window != nil, session.revision > 0 else { return }
        if preferencesPanel != nil { dismissPreferences(restore: true); return }
        surface.dismissOverlay()
        let source = sender as? NSButton ?? ((sender as? NSMenuItem)?.menu?.supermenu == nil ? bar.more : nil)
        let panel = ReadingPanel(reader: self, source: source)
        preferencesPanel = panel
        surface.addSubview(panel)
        bar.preferences.contentTintColor = .controlAccentColor
        bar.preferences.setAccessibilityExpanded(true)
        surface.needsLayout = true
        surface.layoutSubtreeIfNeeded()
        panel.focusFirst()
        if !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            let fade = CABasicAnimation(keyPath: "opacity")
            fade.fromValue = 0
            fade.toValue = 1
            fade.duration = 0.12
            panel.layer?.add(fade, forKey: "reveal")
        }
    }

    func dismissPreferences(restore: Bool) {
        guard let panel = preferencesPanel, let window else { return }
        preferencesPanel = nil
        bar.preferences.contentTintColor = .labelColor
        bar.preferences.setAccessibilityExpanded(false)
        // The find editor is detached while another field is being edited.
        // Restore its insertion point instead of selecting the query again.
        if restore, bar.searching, field.isEnabled {
            window.makeFirstResponder(field)
            if let range = panel.findSelection, NSMaxRange(range) <= field.stringValue.utf16.count {
                field.currentEditor()?.selectedRange = range
            }
        } else if restore, let button = panel.source, !button.isHiddenOrHasHiddenAncestor, button.isEnabled {
            window.makeFirstResponder(button)
        } else {
            window.makeFirstResponder(restore ? markdown?.text ?? pdf?.view : nil)
        }
        panel.removeFromSuperview()
    }
}

private final class PanelContent: NSView {
    override var isFlipped: Bool { true }
    var wells: [NSRect] = []
    var groups: [[NSButton]] = []
    var rule: CGFloat = 0
    weak var focus: NSView? { didSet { needsDisplay = true } }
    private static let plain = MarkdownStyle.color(0xFFFFFF, 0x47494F)
    private static let track = MarkdownStyle.color(0xE8E9EC, 0x25262A)
    private static let selected = MarkdownStyle.color(0xFFFFFF, 0x56585E)

    override func draw(_ dirtyRect: NSRect) {
        let strong = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        let border: NSColor = strong ? .secondaryLabelColor : .separatorColor
        func fill(_ rect: NSRect, _ color: NSColor, radius: CGFloat, edge: Bool) {
            let path = NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
            color.setFill()
            path.fill()
            if edge || strong {
                border.setStroke()
                path.lineWidth = strong ? 1 : 0.5
                path.stroke()
            }
        }
        for well in wells { fill(well, Self.plain, radius: 10, edge: true) }
        for group in groups {
            let rect = group.reduce(NSRect.null) { $0.union($1.frame) }
            fill(rect.insetBy(dx: -2, dy: -2), Self.track, radius: 10, edge: false)
            for item in group where item.state == .on {
                fill(item.frame, Self.selected, radius: 8, edge: true)
            }
        }
        border.setFill()
        if let step = wells.last {
            for x in [step.minX + 56, step.maxX - 56] {
                NSRect(x: x, y: step.minY + 6, width: 0.5, height: 18).fill()
            }
        }
        NSRect(x: 17, y: rule, width: bounds.width - 34, height: 0.75).fill()
        if let focus, window?.isKeyWindow == true {
            let rect = focus.frame.insetBy(dx: -1, dy: -1)
            let path = NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8)
            NSColor.keyboardFocusIndicatorColor.setStroke()
            path.lineWidth = 2.5
            path.stroke()
        }
    }
}

// Only the field editor owns an uncommitted value. All other values are read
// from ReadingPreferences or the live reader of this window.
final class ReadingPanel: ReaderMaterial, NSTextFieldDelegate {
    override var radius: CGFloat { 21 }
    private static let paper = MarkdownStyle.color(0xF8F8FA, 0x303135)
    override var background: NSColor { Self.paper }
    private weak var reader: ReaderWindow?
    private(set) weak var source: NSButton?
    let findSelection: NSRange?
    private let scroll = NSScrollView()
    private let content = PanelContent()
    private let font = NSPopUpButton(frame: .zero, pullsDown: false)
    private let less = ToolbarButton()
    private let more = ToolbarButton()
    private let amount = ToolbarButton()
    private let exact = NSTextField()
    private let limit = NSTextField(labelWithString: "")
    private let error = NSTextField(labelWithString: "请输入 420 至 900 之间的整数")
    private let slider = NSSlider()
    private let local = NSTextField(labelWithString: "")
    private let reset = ToolbarButton()
    private var modes: [NSButton] = []
    private var themes: [NSButton] = []
    private var order: [NSControl] = []
    private var keyboardFocus = false
    private var editing = false
    private var isPDF: Bool { reader?.pdf != nil }
    private var extra: CGFloat { error.isHidden ? 0 : 21 }

    init(reader: ReaderWindow, source: NSButton?) {
        self.reader = reader
        self.source = source
        findSelection = reader.field.currentEditor()?.selectedRange
        super.init(frame: .zero)
        wantsLayer = true
        let shade = NSShadow()
        shade.shadowColor = NSColor.black.withAlphaComponent(0.22)
        shade.shadowBlurRadius = 16
        shade.shadowOffset = NSSize(width: 0, height: -5)
        shadow = shade
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        setAccessibilityLabel("阅读偏好")
        let workspace = NSWorkspace.shared
        updateMaterial(reduceTransparency: workspace.accessibilityDisplayShouldReduceTransparency,
                       increaseContrast: workspace.accessibilityDisplayShouldIncreaseContrast)
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        scroll.verticalScrollElasticity = .none
        scroll.documentView = content
        addSubview(scroll)
        error.isHidden = true
        if !isPDF { buildFontMenu() }
        let top: CGFloat = isPDF ? 17 : 60
        label(isPDF ? "缩放比例" : "默认字号", top)
        content.wells.append(NSRect(x: 92, y: top, width: 201, height: 30))
        for (button, symbol, title, x) in [(less, "minus", isPDF ? "缩小 PDF" : "默认字号减小 1 磅", 92),
                                           (more, "plus", isPDF ? "放大 PDF" : "默认字号增大 1 磅", 237)] {
            add(button, title, #selector(step(_:)), NSRect(x: CGFloat(x), y: top, width: 56, height: 30))
            button.image = NSImage(systemSymbolName: symbol, accessibilityDescription: title)
            button.imagePosition = .imageOnly
        }
        add(amount, "固定当前缩放比例", #selector(manual), NSRect(x: 149, y: top, width: 87, height: 30))
        amount.font = .monospacedDigitSystemFont(ofSize: 13, weight: .medium)
        if !isPDF {
            amount.toolTip = nil
            amount.action = nil
            amount.setAccessibilityRole(.staticText)
        }
        label(isPDF ? "显示模式" : "行距", top + 43)
        modes = choices(isPDF ? ["适合宽度", "适合页面"] : ReadingPreferences.Spacing.allCases.map(\.title),
                        top + 43, #selector(mode(_:)))
        if !isPDF { buildWidth() }
        content.addSubview(appearanceLabel)
        themes = choices(ReadingPreferences.Theme.allCases.map(\.title), 0, #selector(theme(_:)), wideFirst: true)
        content.groups = [modes, themes]
        order = isPDF ? [less, amount, more] : [font, less, more]
        order += modes
        if !isPDF { order += [exact, slider] }
        order += themes
        if !isPDF { order.append(reset) }
        for control in order { control.focusRingType = .none }
        refresh()
        arrange()
    }

    required init?(coder: NSCoder) { nil }

    private func label(_ title: String, _ top: CGFloat) {
        let label = NSTextField(labelWithString: title)
        label.frame = NSRect(x: 17, y: top + 6, width: 72, height: 18)
        content.addSubview(label)
    }

    private func add(_ button: NSButton, _ title: String, _ action: Selector, _ frame: NSRect) {
        button.frame = frame
        button.target = self
        button.action = action
        button.isBordered = false
        button.toolTip = title
        button.setAccessibilityLabel(title)
        button.contentTintColor = .labelColor
        content.addSubview(button)
    }

    private func choices(_ titles: [String], _ top: CGFloat, _ action: Selector, wideFirst: Bool = false) -> [NSButton] {
        var x: CGFloat = 94
        return titles.enumerated().map { index, title in
            let button = ToolbarButton()
            let width = wideFirst && index == 0 ? 81 : floor((292 - x) / CGFloat(titles.count - index)) - 1
            add(button, title, action, NSRect(x: x, y: top + 2, width: width, height: 26))
            button.title = title
            button.tag = index
            button.setAccessibilityRole(.radioButton)
            x += width + 1
            return button
        }
    }

    private func buildFontMenu() {
        label("正文字体", 17)
        content.wells.append(NSRect(x: 92, y: 17, width: 201, height: 30))
        font.isBordered = false
        font.addItems(withTitles: ReadingPreferences.Typeface.allCases.map(\.title))
        font.frame = NSRect(x: 101, y: 20, width: 184, height: 24)
        font.target = self
        font.action = #selector(face)
        font.setAccessibilityLabel("正文字体")
        content.addSubview(font)
    }

    private func buildWidth() {
        label("正文宽度", 146)
        exact.frame = NSRect(x: 229, y: 151, width: 44, height: 19)
        exact.alignment = .right
        exact.font = .monospacedDigitSystemFont(ofSize: 13, weight: .medium)
        exact.isBordered = false
        exact.drawsBackground = false
        exact.usesSingleLineMode = true
        exact.cell?.isScrollable = true
        exact.delegate = self
        exact.toolTip = error.stringValue
        exact.setAccessibilityLabel("正文宽度，单位为磅")
        content.addSubview(exact)
        let unit = NSTextField(labelWithString: "pt")
        unit.font = .systemFont(ofSize: 12)
        unit.textColor = .secondaryLabelColor
        unit.frame = NSRect(x: 277, y: 152, width: 18, height: 17)
        content.addSubview(unit)
        limit.frame = NSRect(x: 100, y: 153, width: 123, height: 17)
        limit.alignment = .right
        limit.font = .systemFont(ofSize: 11)
        limit.textColor = .secondaryLabelColor
        content.addSubview(limit)
        error.frame = NSRect(x: 17, y: 176, width: 276, height: 18)
        error.font = .systemFont(ofSize: 12)
        error.textColor = MarkdownStyle.color(0xB13420, 0xFFA590)
        content.addSubview(error)
        let range = ReadingPreferences.Layout.widths
        slider.minValue = Double(range.lowerBound)
        slider.maxValue = Double(range.upperBound)
        slider.isContinuous = true
        slider.target = self
        slider.action = #selector(slide)
        slider.setAccessibilityLabel("正文宽度，单位为磅")
        content.addSubview(slider)
        local.font = .systemFont(ofSize: 11.5)
        local.textColor = .secondaryLabelColor
        content.addSubview(local)
        add(reset, "恢复默认排版", #selector(defaults), .zero)
        reset.title = "恢复默认排版"
        reset.toolTip = "恢复字体、字号、行距和正文宽度，保留当前外观"
        reset.font = .systemFont(ofSize: 12)
    }

    private let appearanceLabel = NSTextField(labelWithString: "外观")
    private func arrange() {
        let y: CGFloat = isPDF ? 120 : 232 + extra
        content.frame.size = NSSize(width: 310, height: y + (isPDF ? 52 : 78))
        content.rule = y - 15
        appearanceLabel.frame = NSRect(x: 17, y: y + 6, width: 72, height: 18)
        for button in themes { button.frame.origin.y = y + 2 }
        if !isPDF {
            slider.frame = NSRect(x: 17, y: 177 + extra, width: 276, height: 26)
            local.frame = NSRect(x: 17, y: y + 45, width: 175, height: 18)
            reset.frame = NSRect(x: 199, y: y + 39, width: 98, height: 29)
        }
        superview?.needsLayout = true
        content.needsDisplay = true
    }

    func position(in surface: ReaderSurface, top: CGFloat) {
        guard let reader else { return }
        let w = min(surface.bounds.width - 24, content.frame.width)
        let h = min(max(0, top - 12), content.frame.height)
        let right = surface.bounds.width - w - 12
        var rect = NSRect(x: right, y: top - h, width: w, height: h)
        if reader.bar.searching {
            let anchor = reader.bar.preferences.isHiddenOrHasHiddenAncestor ? reader.field : reader.bar.preferences
            let center = anchor.convert(anchor.bounds, to: surface).midX
            rect.origin.x = min(right, max(12, (center - w / 2).rounded()))
            if let match = matchFrame(in: surface), rect.intersects(match.insetBy(dx: -9, dy: 0)) {
                if match.maxX + 9 <= right { rect.origin.x = right }
                else if match.minX > w + 24 { rect.origin.x = 12 }
            }
        }
        let resized = h != frame.height
        frame = rect
        scroll.frame = h < content.frame.height ? bounds.insetBy(dx: 0, dy: min(h / 2, 8)) : bounds
        if resized, let focus = content.focus { content.scrollToVisible(focus.frame.insetBy(dx: 0, dy: -8)) }
        showLimit()
    }

    private func matchFrame(in surface: ReaderSurface) -> NSRect? {
        if let md = reader?.markdown, let rect = md.visibleMatchRect {
            return md.text.convert(rect, to: surface)
        }
        if let pdf = reader?.pdf, let hit = pdf.currentHit, let page = hit.pages.first {
            let rect = pdf.view.convert(hit.bounds(for: page), from: page)
            return pdf.view.convert(rect, to: surface)
        }
        return nil
    }

    private func showLimit() {
        guard let width = reader?.markdown?.text.textContainer?.containerSize.width else { return }
        let room = Int(width.rounded())
        limit.stringValue = room > 0 && room < ReadingPreferences.layout.width ? "当前 \(room) pt" : ""
    }

    func refresh() {
        guard let reader else { return }
        func select(_ buttons: [NSButton], _ index: Int?) {
            for item in buttons {
                let selected = item.tag == index
                item.state = selected ? .on : .off
                item.setAccessibilityValue(selected)
                item.contentTintColor = selected ? .labelColor : MarkdownStyle.secondary
                item.font = .systemFont(ofSize: 12, weight: selected ? .medium : .regular)
            }
        }
        select(themes, ReadingPreferences.Theme.allCases.firstIndex(of: ReadingPreferences.theme))
        if let pdf = reader.pdf {
            amount.title = String(format: "%.0f%%", pdf.view.scaleFactor * 100)
            amount.setAccessibilityValue(amount.title)
            less.isEnabled = reader.canZoom(inward: false)
            more.isEnabled = reader.canZoom(inward: true)
            select(modes, pdf.zoomMode.rawValue)
        } else if let md = reader.markdown {
            let value = ReadingPreferences.layout
            font.selectItem(withTitle: value.font.title)
            amount.title = "\(value.size) pt"
            amount.setAccessibilityLabel("默认字号 \(value.size) 磅")
            less.isEnabled = value.size > ReadingPreferences.Layout.sizes.lowerBound
            more.isEnabled = value.size < ReadingPreferences.Layout.sizes.upperBound
            select(modes, ReadingPreferences.Spacing.allCases.firstIndex(of: value.spacing))
            if !editing { exact.stringValue = String(value.width) }
            if slider.integerValue != value.width { slider.integerValue = value.width }
            showLimit()
            local.stringValue = md.temporarySize.map { "本窗口暂用 \($0) pt" } ?? "排版用于所有 Markdown"
            reset.isEnabled = value != .init() || md.temporarySize != nil
            reset.contentTintColor = reset.isEnabled ? .linkColor : .labelColor
        }
        content.needsDisplay = true
        if let control = window?.firstResponder as? NSControl, !control.isEnabled, order.contains(control) {
            move(to: control === reset ? font : (control === less ? more : less))
        }
    }

    @objc private func face() {
        reader?.opener?.changeLayout(.font(ReadingPreferences.Typeface.allCases[font.indexOfSelectedItem]))
    }

    @objc private func step(_ sender: NSButton) {
        if isPDF {
            if sender === more { reader?.enlarge() } else { reader?.shrink() }
        } else {
            reader?.opener?.changeLayout(.size(ReadingPreferences.layout.size + (sender === more ? 1 : -1)))
        }
    }

    @objc private func manual() { reader?.selectZoom(.manual) }

    @objc private func mode(_ sender: NSButton) {
        if isPDF { reader?.selectZoom(sender.tag == 0 ? .width : .page) }
        else { reader?.opener?.changeLayout(.spacing(ReadingPreferences.Spacing.allCases[sender.tag])) }
    }

    @objc private func theme(_ sender: NSButton) {
        reader?.opener?.changeTheme(ReadingPreferences.Theme.allCases[sender.tag])
    }

    @objc private func defaults() { reader?.opener?.changeLayout(.reset) }

    @objc private func slide() {
        reader?.opener?.changeLayout(.width(Int(slider.doubleValue.rounded())))
    }

    func scrollContent(_ event: NSEvent) {
        scroll.scrollWheel(with: event)
    }

    private func showError(_ visible: Bool) {
        guard visible == error.isHidden else { return }
        error.isHidden = !visible
        arrange()
        if visible {
            NSAccessibility.post(element: exact, notification: .announcementRequested, userInfo: [
                .announcement: error.stringValue, .priority: NSAccessibilityPriorityLevel.high.rawValue
            ])
            content.scrollToVisible(error.frame)
        }
    }

    private func finishWidth(cancel: Bool = false, byKey: Bool = false) -> Bool {
        let width = ReadingPreferences.Layout.parseWidth(exact.currentEditor()?.string ?? exact.stringValue)
        if byKey && !cancel && width == nil {
            showError(true)
            exact.currentEditor()?.selectAll(nil)
            return false
        }
        editing = false
        showError(false)
        if !cancel, let width { reader?.opener?.changeLayout(.width(width)) }
        exact.stringValue = String(ReadingPreferences.layout.width)
        return true
    }

    func controlTextDidBeginEditing(_ obj: Notification) { editing = true }
    func controlTextDidChange(_ obj: Notification) { showError(false) }
    func controlTextDidEndEditing(_ obj: Notification) {
        if editing { _ = finishWidth() }
    }

    func cancelEditing() {
        editing = false
        exact.abortEditing()
    }

    func handleMouseDown(_ event: NSEvent) -> Bool {
        keyboardFocus = false
        let inside = !isPDF && exact.bounds.contains(exact.convert(event.locationInWindow, from: nil))
        // AppKit installs its field editor before NSTextField.mouseDown. Take
        // only the first click, leaving subsequent caret and drag input native.
        if inside, event.type == .leftMouseDown, exact.currentEditor() == nil {
            move(to: exact)
            return true
        }
        if !inside, exact.currentEditor() != nil { window?.makeFirstResponder(slider) }
        updateFocus()
        return false
    }

    func updateFocus() {
        let focus = window?.firstResponder
        let field = exact.currentEditor() != nil
        content.focus = field ? exact : (keyboardFocus ? focus as? NSControl : nil)
    }

    func focusFirst() {
        keyboardFocus = source == nil || source === reader?.bar.more ||
            window?.firstResponder === source || NSApp.currentEvent?.type == .keyDown
        move(to: isPDF ? modes[0] : font)
    }

    private func move(to target: NSControl) {
        if target === exact { exact.selectText(nil) }
        else { window?.makeFirstResponder(target) }
        updateFocus()
        content.scrollToVisible(target.frame.insetBy(dx: 0, dy: -8))
    }

    func handleKey(_ event: NSEvent) -> Bool {
        guard let window else { return false }
        let key = event.keyCode
        let shift = event.modifierFlags.contains(.shift)
        let enter = key == 36 || key == 76
        keyboardFocus = true
        updateFocus()
        if exact.currentEditor() != nil, enter || key == 53 {
            if finishWidth(cancel: key == 53, byKey: true) { move(to: slider) }
            return true
        }
        if key == 53 {
            reader?.dismissPreferences(restore: true)
            return true
        }
        let current = exact.currentEditor() != nil ? exact : window.firstResponder as? NSControl
        if key == 48 {
            let enabled = order.filter { $0.isEnabled }
            let index = enabled.firstIndex { $0 === current } ?? 0
            move(to: enabled[(index + (shift ? -1 : 1) + enabled.count) % enabled.count])
            return true
        }
        if enter, let button = current as? NSButton {
            button.performClick(nil)
            return true
        }
        if key == 123 || key == 124 {
            let delta = key == 123 ? -1 : 1
            if current === slider {
                reader?.opener?.changeLayout(.step(delta))
                return true
            }
            for group in content.groups {
                if let index = group.firstIndex(where: { $0 === current }) {
                    let next = group[(index + delta + group.count) % group.count]
                    move(to: next)
                    next.performClick(nil)
                    return true
                }
            }
        }
        return false
    }
}

#if GLANCY_BENCH
extension ReadingPanel {
    func inspect(_ action: String) -> [String: Any] {
        if action == "clickWidth", let window {
            let point = exact.convert(NSPoint(x: exact.bounds.midX, y: exact.bounds.midY), to: nil)
            for type in [NSEvent.EventType.leftMouseUp, .leftMouseDown] {
                if let event = NSEvent.mouseEvent(with: type, location: point, modifierFlags: [],
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                    context: nil, eventNumber: 0, clickCount: 1, pressure: 1) {
                    NSApp.postEvent(event, atStart: true)
                }
            }
        } else if action == "font" {
            font.selectItem(at: 2)
            font.sendAction(font.action, to: font.target)
        } else if let width = Double(action) {
            slider.doubleValue = width
            slider.sendAction(slider.action, to: slider.target)
        } else if let button = order.first(where: { $0.toolTip == action }) as? NSButton {
            button.performClick(nil)
        }
        superview?.layoutSubtreeIfNeeded()
        let focus = order.first { $0 === window?.firstResponder || ($0 as? NSTextField)?.currentEditor() === window?.firstResponder }
        return ["open": true, "frame": [frame.minX, frame.minY, frame.width, frame.height],
                "solid": solid, "mode": modes.first { $0.state == .on }?.title ?? "",
                "theme": themes.first { $0.state == .on }?.title ?? "",
                "amount": amount.title, "scope": local.stringValue, "room": limit.stringValue,
                "width": exact.stringValue, "invalid": !error.isHidden, "reset": reset.isEnabled,
                "minus": less.isEnabled, "plus": more.isEnabled, "position": content.visibleRect.minY,
                "focused": focus?.accessibilityLabel() ?? "", "visible": focus.map { content.visibleRect.contains($0.frame) } ?? false]
    }
}
#endif
