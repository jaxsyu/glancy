import AppKit
import PDFKit

extension ReaderWindow {
    @objc func showPreferences(_ sender: Any?) {
        guard let surface, window != nil, session.revision > 0 else { return }
        if preferencesPanel != nil { dismissPreferences(restore: true); return }
        dismissMore(restore: true)
        dismissLocation(restore: true)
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
        removePanel(panel, from: window, restore: restore)
    }

    func removePanel(_ panel: ReaderPanel, from window: NSWindow, restore: Bool) {
        // The find editor is detached while another field is being edited.
        // Restore its insertion point instead of selecting the query again.
        if restore, bar.searching, field.isEnabled {
            window.makeFirstResponder(field)
            if let range = panel.findSelection, NSMaxRange(range) <= field.stringValue.utf16.count {
                field.currentEditor()?.selectedRange = range
            }
        } else if restore, !handlingMouseDown, window.isKeyWindow, let button = panel.source, !button.isHiddenOrHasHiddenAncestor, button.isEnabled {
            window.makeFirstResponder(button)
        } else {
            window.makeFirstResponder(restore ? markdown?.text ?? pdf?.view : nil)
        }
        panel.removeFromSuperview()
    }
}

final class PanelContent: NSView {
    override var isFlipped: Bool { true }
    var wells: [NSRect] = []
    var cards: [NSRect] = []
    var separators: [CGFloat] = []
    private static let card = MarkdownStyle.color(0xFFFFFF, 0x303135)
    var groups: [[NSButton]] = []
    var rule: CGFloat?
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
        for rect in cards { fill(rect, Self.card, radius: 15, edge: true) }
        border.setFill()
        for y in separators { NSRect(x: 38, y: y, width: bounds.width - 76, height: strong ? 1 : 0.5).fill() }
        for well in wells { fill(well, Self.plain, radius: 10, edge: true) }
        for group in groups {
            let rect = group.reduce(NSRect.null) { $0.union($1.frame) }
            fill(rect.insetBy(dx: -2, dy: -2), Self.track, radius: 10, edge: false)
            for item in group where item.state == .on {
                fill(item.frame, Self.selected, radius: 8, edge: true)
            }
        }
        border.setFill()
        if let step = wells.last, rule != nil {
            for x in [step.minX + 56, step.maxX - 56] {
                NSRect(x: x, y: step.minY + 6, width: 0.5, height: 18).fill()
            }
        }
        if let rule { NSRect(x: 17, y: rule, width: bounds.width - 34, height: 0.75).fill() }
        if let focus, window?.isKeyWindow == true {
            let rect = focus.frame.insetBy(dx: -1, dy: -1)
            let path = NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8)
            NSColor.keyboardFocusIndicatorColor.setStroke()
            path.lineWidth = 2.5
            path.stroke()
        }
    }
}

class ReaderPanel: ReaderMaterial {
    private static let paper = MarkdownStyle.color(0xF8F8FA, 0x303135)
    override var background: NSColor { toolbarFinish ? super.background : Self.paper }
    private(set) weak var source: NSButton?
    let findSelection: NSRange?
    let scroll = NSScrollView()

    init(reader: ReaderWindow, source: NSButton?, title: String, content: NSView, toolbarFinish: Bool = false) {
        self.source = source
        findSelection = reader.field.currentEditor()?.selectedRange
        super.init(frame: .zero)
        self.toolbarFinish = toolbarFinish
        wantsLayer = true
        let shade = NSShadow()
        shade.shadowColor = NSColor.black.withAlphaComponent(toolbarFinish ? 0.17 : 0.22)
        shade.shadowBlurRadius = toolbarFinish ? 8 : 16
        shade.shadowOffset = NSSize(width: 0, height: toolbarFinish ? -3 : -5)
        shadow = shade
        setAccessibilityElement(true)
        setAccessibilityRole(.group)
        setAccessibilityLabel(title)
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
    }

    required init?(coder: NSCoder) { nil }

    func scrollContent(_ event: NSEvent) { scroll.scrollWheel(with: event) }
}

// Only the field editor owns an uncommitted value.
final class ReadingPanel: ReaderPanel {
    override var radius: CGFloat { 21 }
    private weak var reader: ReaderWindow?
    let controls: ReadingControls
    private var content: PanelContent { controls.content }

    init(reader: ReaderWindow, source: NSButton?) {
        controls = ReadingControls(app: reader.opener, reader: reader)
        self.reader = reader
        super.init(reader: reader, source: source, title: L10n.text("reading.preferences"), content: controls.content)
    }

    required init?(coder: NSCoder) { nil }

    func refreshLanguage() {
        setAccessibilityLabel(L10n.text("reading.preferences"))
        controls.refreshLanguage()
    }

    func focusFirst() {
        controls.focusFirst(keyboard: reader?.handlingMouseDown != true)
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
            if let match = reader.matchFrame(in: surface), rect.intersects(match.insetBy(dx: -9, dy: 0)) {
                if match.maxX + 9 <= right { rect.origin.x = right }
                else if match.minX > w + 24 { rect.origin.x = 12 }
            }
        }
        let resized = h != frame.height
        frame = rect
        scroll.frame = h < content.frame.height ? bounds.insetBy(dx: 0, dy: min(h / 2, 8)) : bounds
        if resized, let focus = content.focus { content.scrollToVisible(focus.frame.insetBy(dx: 0, dy: -8)) }
        controls.showLimit()
    }

}

extension ReaderWindow {
    func matchFrame(in surface: ReaderSurface) -> NSRect? {
        if let md = markdown, let rect = md.visibleMatchRect {
            return md.text.convert(rect, to: surface)
        }
        if let pdf, let hit = pdf.currentHit, let page = hit.pages.first {
            let rect = pdf.view.convert(hit.bounds(for: page), from: page)
            return pdf.view.convert(rect, to: surface)
        }
        return nil
    }

}

// Aa and Settings use the same native controls, editing lifecycle and actions.
// Only a live reader contributes window-local state.
final class ReadingControls: NSObject, NSTextFieldDelegate {
    private weak var app: AppDelegate?
    private weak var reader: ReaderWindow?
    private var window: NSWindow? { content.window }
    private let inSettings: Bool
    let content = PanelContent()
    private let font = NSPopUpButton(frame: .zero, pullsDown: false)
    private let less = ToolbarButton()
    private let more = ToolbarButton()
    private let amount = ToolbarButton()
    private let exact = NSTextField()
    private let limit = NSTextField(labelWithString: "")
    private let error = NSTextField(labelWithString: "")
    private let slider = NSSlider()
    private let local = NSTextField(labelWithString: "")
    private let reset = ToolbarButton()
    private var modes: [NSButton] = []
    private var themes: [NSButton] = []
    private(set) var order: [NSControl] = []
    private var keyboardFocus = false
    private var editing = false
    private var isPDF: Bool { reader?.pdf != nil }
    private var extra: CGFloat { error.isHidden ? 0 : 21 }

    private var pdfModes: [NSButton] = []
    private var labels: [NSTextField] = []
    private let unit = NSTextField(labelWithString: "pt")
    private let pdfTitle = NSTextField(labelWithString: "PDF")
    private let pdfHint = NSTextField(labelWithString: L10n.text("reading.pdfHint"))

    init(app: AppDelegate?, reader: ReaderWindow? = nil) {
        self.reader = reader
        self.app = app
        inSettings = reader == nil
        super.init()
        error.isHidden = true
        if !isPDF { buildFontMenu() }
        let top: CGFloat = isPDF ? 17 : 60
        label(at: top)
        content.wells.append(NSRect(x: 92, y: top, width: 201, height: 30))
        for (button, symbol, x) in [(less, "minus", 92), (more, "plus", 237)] {
            add(button, #selector(step(_:)), NSRect(x: CGFloat(x), y: top, width: 56, height: 30))
            button.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
            button.imagePosition = .imageOnly
        }
        add(amount, #selector(manual), NSRect(x: 149, y: top, width: 87, height: 30))
        amount.font = .monospacedDigitSystemFont(ofSize: 13, weight: .medium)
        if !isPDF {
            amount.toolTip = nil
            amount.action = nil
            amount.setAccessibilityRole(.staticText)
        }
        label(at: top + 43)
        modes = choices(isPDF ? 2 : ReadingPreferences.Spacing.allCases.count, top + 43, #selector(mode(_:)))
        if !isPDF { buildWidth() }
        if inSettings {
            buildSettings()
            content.groups = [modes, pdfModes]
        } else {
            content.addSubview(appearanceLabel)
            themes = choices(ReadingPreferences.Theme.allCases.count, 0, #selector(theme(_:)), wideFirst: true)
            content.groups = [modes, themes]
        }
        if inSettings {
            order = [reset, font, less, more] + modes + [slider, exact] + pdfModes
        } else if isPDF {
            order = [less, amount, more] + modes + themes
        } else {
            order = [font, less, more] + modes + [exact, slider] + themes + [reset]
        }
        for control in order { control.focusRingType = .none }
        refreshLanguage()
        arrange()
    }

    // Change labels in place so a width edit and the active control survive.
    func refreshLanguage() {
        func rename(_ buttons: [NSButton], _ titles: [String]) {
            for (button, title) in zip(buttons, titles) {
                button.title = title
                button.setActionLabel(title)
            }
        }
        let pdfChoices = [L10n.text("pdf.fitWidth"), L10n.text("pdf.fitPage")]
        let rows: [String]
        if isPDF {
            rows = [L10n.text("pdf.zoom"), L10n.text("pdf.mode")]
            amount.setActionLabel(L10n.text("pdf.manual"))
            rename(modes, pdfChoices)
        } else {
            rows = [L10n.text("reading.font"), L10n.text("reading.size"), L10n.text("reading.spacing"),
                    L10n.text("reading.width"), L10n.text("reading.zoom")]
            font.setAccessibilityLabel(rows[0])
            font.removeAllItems()
            font.addItems(withTitles: ReadingPreferences.Typeface.allCases.map(\.title))
            rename(modes, ReadingPreferences.Spacing.allCases.map(\.title))
            rename(pdfModes, pdfChoices)
            error.stringValue = L10n.text("reading.widthError")
            exact.toolTip = error.stringValue
            exact.setAccessibilityLabel(L10n.text("reading.widthLabel"))
            slider.setAccessibilityLabel(L10n.text("reading.widthLabel"))
            reset.title = L10n.text("reading.reset")
            reset.setAccessibilityLabel(reset.title)
            reset.toolTip = L10n.text("reading.resetHint")
            displayedLimit = nil
        }
        for (label, title) in zip(labels, rows) { label.stringValue = title }
        less.setActionLabel(isPDF ? L10n.text("pdf.smaller") : L10n.text("reading.smaller"))
        more.setActionLabel(isPDF ? L10n.text("pdf.larger") : L10n.text("reading.larger"))
        appearanceLabel.stringValue = L10n.text("reading.theme")
        rename(themes, ReadingPreferences.Theme.allCases.map(\.title))
        refresh()
    }

    private func label(at top: CGFloat) {
        let label = NSTextField(labelWithString: "")
        label.frame = NSRect(x: 17, y: top + 6, width: inSettings ? 200 : 72, height: 18)
        labels.append(label)
        content.addSubview(label)
    }

    private func add(_ button: NSButton, _ action: Selector, _ frame: NSRect) {
        button.frame = frame
        button.target = self
        button.action = action
        button.isBordered = false
        button.contentTintColor = .labelColor
        content.addSubview(button)
    }

    private func choices(_ count: Int, _ top: CGFloat, _ action: Selector, wideFirst: Bool = false) -> [NSButton] {
        var x: CGFloat = 94
        return (0..<count).map { index in
            let button = ToolbarButton()
            let width = wideFirst && index == 0 ? 81 : floor((292 - x) / CGFloat(count - index)) - 1
            add(button, action, NSRect(x: x, y: top + 2, width: width, height: 26))
            button.tag = index
            button.setAccessibilityRole(.radioButton)
            x += width + 1
            return button
        }
    }

    private func buildFontMenu() {
        label(at: 17)
        content.wells.append(NSRect(x: 92, y: 17, width: 201, height: 30))
        font.isBordered = false
        font.frame = NSRect(x: 101, y: 20, width: 184, height: 24)
        font.target = self
        font.action = #selector(face)
        content.addSubview(font)
    }

    private func buildWidth() {
        label(at: 146)
        exact.frame = NSRect(x: 229, y: 151, width: 44, height: 19)
        exact.alignment = .right
        exact.font = .monospacedDigitSystemFont(ofSize: 13, weight: .medium)
        exact.isBordered = false
        exact.drawsBackground = false
        exact.usesSingleLineMode = true
        exact.cell?.isScrollable = true
        exact.delegate = self
        content.addSubview(exact)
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
        content.addSubview(slider)
        local.font = .systemFont(ofSize: 11.5)
        local.textColor = .secondaryLabelColor
        content.addSubview(local)
        add(reset, #selector(defaults), .zero)
        reset.font = .systemFont(ofSize: 12)
    }

    var current: NSControl? { exact.currentEditor() == nil ? window?.firstResponder as? NSControl : exact }

    @objc private func defaultZoom(_ sender: NSButton) {
        ReadingPreferences.pdfFitPage = sender.tag == 1
        refresh()
    }

    private func buildSettings() {
        let heading = NSTextField(labelWithString: "Markdown")
        heading.frame = NSRect(x: 27, y: 16, width: 150, height: 19)
        for title in [heading, pdfTitle] {
            title.font = .systemFont(ofSize: 13, weight: .semibold)
            content.addSubview(title)
        }
        for note in [local, pdfHint] {
            note.font = .systemFont(ofSize: 12)
            note.textColor = MarkdownStyle.secondary
            if note.superview == nil { content.addSubview(note) }
        }
        local.stringValue = L10n.text("reading.shared")
        reset.frame = NSRect(x: 435, y: 9, width: 102, height: 29)
        label(at: 0)
        pdfModes = choices(2, 0, #selector(defaultZoom(_:)))
        for (i, label) in labels.prefix(4).enumerated() {
            label.frame.origin = NSPoint(x: 38, y: 58 + i * 46)
        }
        content.wells = [NSRect(x: 327, y: 53, width: 195, height: 28),
                         NSRect(x: 402, y: 99, width: 120, height: 28),
                         NSRect(x: 455, y: 191, width: 46, height: 28)]
        font.frame = NSRect(x: 335, y: 55, width: 181, height: 24)
        less.frame = NSRect(x: 404, y: 101, width: 29, height: 24)
        amount.frame = NSRect(x: 433, y: 101, width: 58, height: 24)
        more.frame = NSRect(x: 491, y: 101, width: 29, height: 24)
        for (i, item) in modes.enumerated() { item.frame = NSRect(x: 329 + i * 64, y: 147, width: 63, height: 24) }
        slider.frame = NSRect(x: 267, y: 192, width: 177, height: 26)
        exact.frame = NSRect(x: 458, y: 196, width: 39, height: 19)
        unit.frame.origin = NSPoint(x: 506, y: 197)
        error.frame = NSRect(x: 242, y: 222, width: 280, height: 18)
        error.alignment = .right
    }

    private func arrangeSettings() {
        content.frame.size = NSSize(width: 560, height: 394 + extra)
        content.cards = [NSRect(x: 23, y: 44, width: 514, height: 184 + extra),
                         NSRect(x: 23, y: 300 + extra, width: 514, height: 46)]
        content.separators = [90, 136, 182]
        local.frame = NSRect(x: 27, y: 236 + extra, width: 506, height: 18)
        pdfTitle.frame = NSRect(x: 27, y: 272 + extra, width: 130, height: 19)
        labels.last?.frame.origin = NSPoint(x: 38, y: 314 + extra)
        for (i, item) in pdfModes.enumerated() {
            item.frame = NSRect(x: CGFloat(329 + i * 96), y: 311 + extra, width: 95, height: 24)
        }
        pdfHint.frame = NSRect(x: 27, y: 354 + extra, width: 506, height: 18)
        content.needsDisplay = true
        if content.window != nil { app?.settings?.fitPage() }
    }

    private let appearanceLabel = NSTextField(labelWithString: "")
    private func arrange() {
        if inSettings { arrangeSettings(); return }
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
        reader?.surface?.needsLayout = true
        content.needsDisplay = true
    }

    private var displayedLimit: Int?

    func showLimit() {
        guard let width = reader?.markdown?.text.textContainer?.containerSize.width else { return }
        let room = Int(width.rounded())
        let current = room > 0 && room < ReadingPreferences.layout.width ? room : nil
        guard displayedLimit != current else { return }
        displayedLimit = current
        limit.stringValue = current.map { L10n.format("reading.currentWidth", $0) } ?? ""
    }

    func refresh() {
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
        if let reader, let pdf = reader.pdf {
            amount.title = String(format: "%.0f%%", pdf.view.scaleFactor * 100)
            amount.setAccessibilityValue(amount.title)
            less.isEnabled = reader.canZoom(inward: false)
            more.isEnabled = reader.canZoom(inward: true)
            select(modes, pdf.zoomMode.rawValue)
        } else {
            let temporary = reader?.markdown?.temporarySize
            let value = ReadingPreferences.layout
            if let index = ReadingPreferences.Typeface.allCases.firstIndex(of: value.font) {
                font.selectItem(at: index)
            }
            amount.title = "\(value.size) pt"
            amount.setAccessibilityLabel(L10n.format("reading.currentSize", value.size))
            less.isEnabled = value.size > ReadingPreferences.Layout.sizes.lowerBound
            more.isEnabled = value.size < ReadingPreferences.Layout.sizes.upperBound
            select(modes, ReadingPreferences.Spacing.allCases.firstIndex(of: value.spacing))
            if !editing { exact.stringValue = String(value.width) }
            if slider.integerValue != value.width { slider.integerValue = value.width }
            showLimit()
            select(pdfModes, ReadingPreferences.pdfFitPage ? 1 : 0)
            if !inSettings {
                local.stringValue = temporary.map { L10n.format("reading.temporarySize", $0) }
                    ?? L10n.text("reading.allMarkdown")
            }
            reset.isEnabled = value != .init() || temporary != nil
            reset.contentTintColor = reset.isEnabled ? .linkColor : .labelColor
        }
        content.needsDisplay = true
        if let control = window?.firstResponder as? NSControl, !control.isEnabled, order.contains(control) {
            move(to: control === reset ? font : (control === less ? more : less))
        }
    }

    @objc private func face() {
        app?.changeLayout(.font(ReadingPreferences.Typeface.allCases[font.indexOfSelectedItem]))
    }

    @objc private func step(_ sender: NSButton) {
        if isPDF {
            if sender === more { reader?.enlarge() } else { reader?.shrink() }
        } else {
            app?.changeLayout(.size(ReadingPreferences.layout.size + (sender === more ? 1 : -1)))
        }
    }

    @objc private func manual() { reader?.selectZoom(.manual) }

    @objc private func mode(_ sender: NSButton) {
        if isPDF { reader?.selectZoom(sender.tag == 0 ? .width : .page) }
        else { app?.changeLayout(.spacing(ReadingPreferences.Spacing.allCases[sender.tag])) }
    }

    @objc private func theme(_ sender: NSButton) {
        app?.changeTheme(ReadingPreferences.Theme.allCases[sender.tag])
    }

    @objc private func defaults() { app?.changeLayout(.reset) }

    @objc private func slide() {
        app?.changeLayout(.width(Int(slider.doubleValue.rounded())))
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
        if !cancel, let width { app?.changeLayout(.width(width)) }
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
        content.focus = field ? exact : (keyboardFocus && (focus as? NSView)?.superview === content ? focus as? NSControl : nil)
    }

    func focusFirst(keyboard: Bool) {
        keyboardFocus = keyboard
        move(to: isPDF ? modes[0] : font)
    }

    func move(to target: NSControl) {
        if inSettings { keyboardFocus = true }
        if target === exact { exact.selectText(nil) }
        else { window?.makeFirstResponder(target) }
        updateFocus()
        content.scrollToVisible(target.frame.insetBy(dx: 0, dy: -8))
    }

    func handleKey(_ event: NSEvent) -> Bool {
        guard window != nil else { return false }
        let key = event.keyCode
        let shift = event.modifierFlags.contains(.shift)
        let enter = key == 36 || key == 76
        keyboardFocus = true
        updateFocus()
        if exact.currentEditor() != nil, enter || key == 53 {
            if finishWidth(cancel: key == 53, byKey: true) { move(to: slider) }
            return true
        }
        if inSettings && (key == 53 || key == 48) { return false }
        if key == 53 {
            reader?.dismissPreferences(restore: true)
            return true
        }
        let current = self.current
        if key == 48 {
            let enabled = order.filter { $0.isEnabled }
            let index = enabled.firstIndex { $0 === current } ?? 0
            move(to: enabled[(index + (shift ? -1 : 1) + enabled.count) % enabled.count])
            return true
        }
        if enter || key == 49, let button = current as? NSButton {
            button.performClick(nil)
            return true
        }
        if key == 123 || key == 124 {
            let delta = key == 123 ? -1 : 1
            if current === slider {
                app?.changeLayout(.step(delta))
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
extension PanelContent {
    var clippedLabels: [String] {
        subviews.compactMap { view in
            guard !view.isHidden, let control = view as? NSControl, let font = control.font else { return nil }
            if let label = control as? NSTextField, !label.isEditable {
                let text = label.stringValue as NSString
                let attributes: [NSAttributedString.Key: Any] = [.font: font]
                if label.maximumNumberOfLines > 1 {
                    let size = NSSize(width: view.bounds.width - 4, height: .greatestFiniteMagnitude)
                    let rect = text.boundingRect(with: size, options: .usesLineFragmentOrigin, attributes: attributes)
                    if rect.height > view.bounds.height { return label.stringValue }
                } else if text.size(withAttributes: attributes).width + 4 > view.bounds.width {
                    return label.stringValue
                }
            } else if let button = control as? NSButton, button.imagePosition != .imageOnly {
                if let picker = button as? NSPopUpButton, picker.selectedItem?.representedObject is URL { return nil }
                let width = (button.title as NSString).size(withAttributes: [.font: font]).width
                let extra = button is NSPopUpButton ? 24 : (button.image?.size.width ?? 0) + 4
                if width + extra > view.bounds.width { return button.title }
            }
            return nil
        }
    }
}

extension ReadingControls {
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
        let panel = content.enclosingScrollView?.superview as? ReadingPanel
        panel?.superview?.layoutSubtreeIfNeeded()
        let frame = panel?.frame ?? content.frame
        let focus = order.first { $0 === window?.firstResponder || ($0 as? NSTextField)?.currentEditor() === window?.firstResponder }
        return ["open": true, "frame": [frame.minX, frame.minY, frame.width, frame.height],
                "solid": panel?.solid ?? true, "mode": modes.first { $0.state == .on }?.title ?? "",
                "clipped": content.clippedLabels,
                "theme": themes.first { $0.state == .on }?.title ?? "",
                "amount": amount.title, "scope": local.stringValue, "room": limit.stringValue,
                "width": exact.stringValue, "invalid": !error.isHidden, "reset": reset.isEnabled,
                "minus": less.isEnabled, "plus": more.isEnabled, "position": content.visibleRect.minY,
                "focused": focus?.accessibilityLabel() ?? "", "visible": focus.map { content.visibleRect.contains($0.frame) } ?? false]
    }
}
#endif
