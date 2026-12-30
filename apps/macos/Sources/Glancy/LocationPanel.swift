import AppKit

extension ReaderWindow {
    @objc func showPath() {
        guard let surface, let window, window.attachedSheet == nil else { return }
        if locationPanel != nil { dismissLocation(restore: true); return }
        dismissMore(restore: true)
        dismissPreferences(restore: true)
        surface.dismissOverlay()
        let source = bar.filename.isHidden ? bar.more : bar.filename
        let panel = LocationPanel(reader: self, source: source)
        locationPanel = panel
        bar.filename.expanded = true
        surface.addSubview(panel)
        surface.needsLayout = true
        surface.layoutSubtreeIfNeeded()
        if handlingMouseDown { panel.copyName.focusRingType = .none }
        window.makeFirstResponder(panel.copyName)
    }

    @objc func closeLocation() { dismissLocation(restore: true) }

    func dismissLocation(restore: Bool) {
        guard let panel = locationPanel, let window else { return }
        locationPanel = nil
        bar.filename.expanded = false
        removePanel(panel, from: window, restore: restore)
    }
}

// Keep real strings in TextKit, including characters hidden by truncation.
// Both Edit > Copy and the contextual command use the active selection.
final class LocationText: NSTextView {
    weak var panel: LocationPanel?

    override func validateMenuItem(_ item: NSMenuItem) -> Bool {
        if item.action == #selector(copy(_:)) { return panel != nil }
        return super.validateMenuItem(item)
    }

    override func copy(_ sender: Any?) { panel?.copy(sender) }
}

final class LocationPanel: ReaderPanel, NSLayoutManagerDelegate {
    private final class Content: NSView {
        override var isFlipped: Bool { true }
        var separator: CGFloat = 0 { didSet { needsDisplay = true } }
        override func draw(_ dirtyRect: NSRect) {
            NSColor.separatorColor.setFill()
            NSRect(x: 15, y: separator, width: max(0, bounds.width - 30),
                   height: 1 / (window?.backingScaleFactor ?? 1)).fill()
        }
    }

    private let content = Content()
    let name = LocationText()
    let folder = LocationText()
    let copyName = ToolbarButton()
    let copyPath = ToolbarButton()
    private var path = ""
    private var feedback: [ObjectIdentifier: DispatchWorkItem] = [:]
    let documentIcon = NSImageView()
    let folderIcon = NSImageView()
    private var preferredWidth: CGFloat = 342
    override var radius: CGFloat { 15 }
    var separator: CGFloat { content.separator }

    init(reader: ReaderWindow, source: NSButton) {
        super.init(reader: reader, source: source, title: L10n.text("location.title"), content: content)
        for (icon, symbol) in [(documentIcon, "doc.text"), (folderIcon, "folder")] {
            icon.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)?
                .withSymbolConfiguration(.init(pointSize: 15, weight: .regular))
            icon.imageScaling = .scaleProportionallyUpOrDown
            icon.contentTintColor = .secondaryLabelColor
            icon.setAccessibilityElement(false)
            content.addSubview(icon)
        }
        for (text, button) in [(name, copyName), (folder, copyPath)] {
            text.panel = self
            text.isEditable = false
            text.isSelectable = true
            text.isRichText = false
            text.drawsBackground = false
            text.isHorizontallyResizable = false
            text.isVerticallyResizable = false
            text.textContainer?.lineFragmentPadding = 0
            text.textContainer?.widthTracksTextView = true
            text.textContainer?.heightTracksTextView = false
            text.font = .systemFont(ofSize: text === name ? 13.5 : 12.5, weight: text === name ? .semibold : .regular)
            text.textColor = text === name ? .labelColor : .secondaryLabelColor
            content.addSubview(text)
            button.isBordered = false
            button.title = ""
            button.imagePosition = .imageOnly
            button.contentTintColor = .secondaryLabelColor
            button.target = self
            button.action = #selector(copyRow(_:))
            content.addSubview(button)
        }
        name.textContainer?.maximumNumberOfLines = 1
        name.textContainer?.lineBreakMode = .byTruncatingMiddle
        folder.layoutManager?.delegate = self
        update(reader.url)
        refreshLanguage()
    }

    required init?(coder: NSCoder) { nil }

    static func directory(_ url: URL) -> String { url.deletingLastPathComponent().path }

    // Prefer breaks after a slash. TextKit still breaks an individual
    // component wider than the entire column without changing the string.
    func layoutManager(_ layoutManager: NSLayoutManager, shouldBreakLineByWordBeforeCharacterAt index: Int) -> Bool {
        let text = folder.string as NSString
        return index > 1 && index <= text.length && text.character(at: index - 1) == 47
    }

    func refreshLanguage() {
        setAccessibilityLabel(L10n.text("location.title"))
        setAccessibilityCustomActions([NSAccessibilityCustomAction(name: L10n.text("location.close")) { [weak self] in
            self?.accessibilityPerformCancel() ?? false
        }])
        name.setAccessibilityLabel(L10n.text("location.filename"))
        folder.setAccessibilityLabel(L10n.text("location.folder"))
        for button in [copyName, copyPath] { reset(button) }
    }

    override func accessibilityPerformCancel() -> Bool {
        guard let reader = window?.windowController as? ReaderWindow else { return false }
        reader.closeLocation()
        return true
    }

    private func symbol(_ value: String, on button: NSButton, label: String) {
        button.image = NSImage(systemSymbolName: value, accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 13, weight: .regular))
        button.setActionLabel(label)
    }

    private func reset(_ button: NSButton) {
        feedback.removeValue(forKey: ObjectIdentifier(button))?.cancel()
        let label = button === copyName ? L10n.text("location.copyName") : L10n.text("location.copyPath")
        symbol("doc.on.doc", on: button, label: label)
    }

    @objc private func copyRow(_ button: NSButton) {
        write(button === copyName ? name.string : path, on: button)
    }

    @objc func copy(_ sender: Any?) {
        if let text = window?.firstResponder as? LocationText, text.panel === self, text.selectedRange().length > 0 {
            write((text.string as NSString).substring(with: text.selectedRange()), on: text === name ? copyName : copyPath)
        } else {
            write(path, on: copyPath)
        }
    }

    private func write(_ value: String, on button: NSButton) {
        guard window != nil else { return }
        #if GLANCY_BENCH
        guard let board = Probe.shared?.pasteboard else { return }
        #else
        let board = NSPasteboard.general
        #endif
        board.clearContents()
        let ok = board.setString(value, forType: .string)
        let key = ObjectIdentifier(button)
        feedback[key]?.cancel()
        symbol(ok ? "checkmark" : "exclamationmark.triangle", on: button,
               label: ok ? L10n.text("common.copied") : L10n.text("common.copyFailed"))
        let reset = DispatchWorkItem { [weak self, weak button] in
            if let button { self?.reset(button) }
        }
        feedback[key] = reset
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.6, execute: reset)
    }

    // Work only with the current URL. No directory enumeration, alias resolution or access requests.
    func update(_ url: URL) {
        path = url.path
        name.string = url.lastPathComponent
        folder.string = Self.directory(url)
        for text in [name, folder] {
            let style = NSMutableParagraphStyle()
            style.minimumLineHeight = text === name ? 20 : 18
            style.lineBreakMode = text === name ? .byTruncatingMiddle : .byWordWrapping
            if let storage = text.textStorage {
                storage.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: storage.length))
            }
            text.toolTip = path
            text.setAccessibilityHelp(path)
        }
        for button in [copyName, copyPath] { reset(button) }
        let title = (name.string as NSString).size(withAttributes: [.font: name.font!]).width
        let directory = (folder.string as NSString).size(withAttributes: [.font: folder.font!]).width
        preferredWidth = min(468, max(342, ceil(max(title, min(304, directory / 2))) + 96))
        content.frame = .zero
        superview?.needsLayout = true
    }

    func position(in surface: ReaderSurface, bar: ReaderToolbar) {
        let w = min(preferredWidth, surface.bounds.width - 24)
        if content.frame.width != w {
            func row(_ text: NSTextView, _ icon: NSImageView, _ button: NSButton, top: CGFloat) -> CGFloat {
                let line: CGFloat = text === name ? 20 : 18
                let width = max(1, w - 91)
                // AppKit puts the glyph baseline slightly below the line box centre.
                text.frame = NSRect(x: 41, y: top + (26 - line) / 2 - 1, width: width, height: line)
                if let container = text.textContainer, let layout = text.layoutManager {
                    container.containerSize = NSSize(width: width, height: .greatestFiniteMagnitude)
                    layout.ensureLayout(for: container)
                    text.frame.size.height = max(line, ceil(layout.usedRect(for: container).height))
                }
                icon.frame = NSRect(x: 15, y: top + 4, width: 17, height: 18)
                button.frame = NSRect(x: w - 41, y: top, width: 26, height: 26)
                return text.frame.maxY + (26 - line) / 2 + 1
            }
            content.separator = row(name, documentIcon, copyName, top: 10) + 7
            let bottom = row(folder, folderIcon, copyPath, top: content.separator + 8)
            content.frame.size = NSSize(width: w, height: bottom + 10)
            content.scroll(.zero)
        }
        let anchor = bar.filename.isHidden ? bar.more : bar.filename
        let center = anchor.convert(anchor.bounds, to: surface).midX
        let x = max(12, min(surface.bounds.width - w - 12, (center - w / 2).rounded()))
        let top = bar.frame.minY + 4
        let h = min(content.frame.height, max(0, top - 12))
        frame = NSRect(x: x, y: top - h, width: w, height: h)
        scroll.frame = h < content.frame.height ? bounds.insetBy(dx: 0, dy: min(8, h / 2)) : bounds
    }

    func handleKey(_ event: NSEvent) -> Bool {
        guard let window else { return false }
        switch event.keyCode {
        case 53: return accessibilityPerformCancel()
        case 36, 49, 76:
            guard let button = window.firstResponder as? NSButton,
                  button === copyName || button === copyPath else { return false }
            button.performClick(nil)
        case 48:
            copyName.focusRingType = .default
            let views: [NSView] = [name, copyName, folder, copyPath]
            let index = views.firstIndex { $0 === window.firstResponder } ?? 0
            let next = views[(index + (event.modifierFlags.contains(.shift) ? views.count - 1 : 1)) % views.count]
            window.makeFirstResponder(next)
            (next as? NSTextView)?.selectAll(nil)
            content.scrollToVisible(next.frame)
        default: return false
        }
        return true
    }
}
