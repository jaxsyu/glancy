import AppKit

extension ReaderWindow {
    @objc func showPath() {
        guard let surface, let window, window.attachedSheet == nil else { return }
        if locationPanel != nil { dismissLocation(restore: true); return }
        dismissPreferences(restore: true)
        surface.dismissOverlay()
        let source = bar.filename.isHidden ? bar.more : bar.filename
        let panel = LocationPanel(reader: self, source: source)
        locationPanel = panel
        bar.filename.expanded = true
        surface.addSubview(panel)
        surface.needsLayout = true
        surface.layoutSubtreeIfNeeded()
        if handlingMouseDown {
            panel.closeButton.focusRingType = .none
        }
        window.makeFirstResponder(panel.closeButton)
    }

    @objc func closeLocation() { dismissLocation(restore: true) }

    func dismissLocation(restore: Bool) {
        guard let panel = locationPanel, let window else { return }
        locationPanel = nil
        bar.filename.expanded = false
        removePanel(panel, from: window, restore: restore)
    }
}

final class LocationPanel: ReaderPanel {
    private final class Content: NSView {
        override var isFlipped: Bool { true }
    }

    private let content = Content()
    let name = NSTextView()
    let folder = NSTextView()
    let closeButton = ToolbarButton()
    let copyButton = ToolbarButton()
    private var path = ""
    private var feedback: DispatchWorkItem?
    private let documentIcon = NSImageView()
    private let folderIcon = NSImageView()
    override var radius: CGFloat { 17 }

    init(reader: ReaderWindow, source: NSButton) {
        super.init(reader: reader, source: source, title: L10n.text("location.title"), content: content)
        for (icon, symbol) in [(documentIcon, "doc.text"), (folderIcon, "folder")] {
            icon.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
            icon.imageScaling = .scaleProportionallyUpOrDown
            icon.contentTintColor = .secondaryLabelColor
            content.addSubview(icon)
        }
        for text in [name, folder] {
            text.isEditable = false
            text.isSelectable = true
            text.isRichText = false
            text.drawsBackground = false
            text.textContainer?.lineFragmentPadding = 0
            text.textContainer?.widthTracksTextView = true
            text.font = .systemFont(ofSize: text === name ? 13 : 12, weight: text === name ? .semibold : .regular)
            text.textColor = text === name ? .labelColor : .secondaryLabelColor
            text.setAccessibilityLabel(text === name ? L10n.text("location.filename") : L10n.text("location.folder"))
            content.addSubview(text)
        }
        copyButton.isBordered = false
        copyButton.title = ""
        copyButton.contentTintColor = .secondaryLabelColor
        copyButton.imagePosition = .imageOnly
        copyButton.target = self
        copyButton.action = #selector(copy(_:))
        content.addSubview(copyButton)
        closeButton.isBordered = false
        closeButton.image = NSImage(systemSymbolName: "xmark", accessibilityDescription: L10n.text("location.close"))?
            .withSymbolConfiguration(.init(pointSize: 11, weight: .medium))
        closeButton.imagePosition = .imageOnly
        closeButton.contentTintColor = .secondaryLabelColor
        closeButton.toolTip = L10n.text("location.close")
        closeButton.setAccessibilityLabel(closeButton.toolTip)
        closeButton.target = reader
        closeButton.action = #selector(reader.closeLocation)
        content.addSubview(closeButton)
        update(reader.url)
    }

    required init?(coder: NSCoder) { nil }

    // Work only with the current URL. No directory enumeration, alias resolution or access requests.
    static func directory(_ url: URL) -> String {
        url.deletingLastPathComponent().path
    }

    private func showCopySymbol(_ symbol: String, label: String) {
        copyButton.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 12, weight: .medium))
        copyButton.toolTip = label
        copyButton.setAccessibilityLabel(label)
    }

    private func resetCopy() {
        feedback?.cancel()
        feedback = nil
        showCopySymbol("doc.on.doc", label: L10n.text("location.copyPath"))
    }

    // The text views handle their own selections. When a button has focus,
    // the standard Edit > Copy action reaches this panel instead.
    @objc func copy(_ sender: Any?) {
        guard window != nil else { return }
        #if GLANCY_BENCH
        guard let board = Probe.shared?.pasteboard else { return }
        #else
        let board = NSPasteboard.general
        #endif
        board.clearContents()
        let ok = board.setString(path, forType: .string)
        feedback?.cancel()
        showCopySymbol(ok ? "checkmark" : "exclamationmark.triangle",
                       label: ok ? L10n.text("common.copied") : L10n.text("common.copyFailed"))
        let reset = DispatchWorkItem { [weak self] in self?.resetCopy() }
        feedback = reset
        DispatchQueue.main.asyncAfter(deadline: .now() + 2, execute: reset)
    }

    func update(_ url: URL) {
        path = url.path
        resetCopy()
        name.string = url.lastPathComponent
        folder.string = Self.directory(url)
        for text in [name, folder] {
            let style = NSMutableParagraphStyle()
            style.minimumLineHeight = text === name ? 20 : 18
            if let storage = text.textStorage {
                storage.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: storage.length))
            }
            text.toolTip = path
            text.setAccessibilityHelp(path)
        }
        content.frame = .zero
        superview?.needsLayout = true
    }

    func position(in surface: ReaderSurface, bar: ReaderToolbar) {
        let w = min(320, surface.bounds.width - 24)
        if content.frame.width != w {
            func place(_ text: NSTextView, icon: NSImageView, y: CGFloat, width: CGFloat) -> CGFloat {
                text.frame = NSRect(x: 40, y: y, width: width, height: 20)
                if let container = text.textContainer, let layout = text.layoutManager {
                    layout.ensureLayout(for: container)
                    text.frame.size.height = max(19, ceil(layout.usedRect(for: container).height))
                }
                icon.frame = NSRect(x: 14, y: y + 1, width: 18, height: 18)
                return text.frame.maxY
            }
            let next = place(name, icon: documentIcon, y: 13, width: w - 110) + 10
            let bottom = place(folder, icon: folderIcon, y: next, width: w - 54)
            closeButton.frame = NSRect(x: w - 37, y: 12, width: 23, height: 23)
            // Keep the icon next to the final line, including wrapped filenames.
            var end = NSPoint(x: name.frame.maxX, y: name.frame.midY)
            if let layout = name.layoutManager, layout.numberOfGlyphs > 0 {
                let line = layout.lineFragmentUsedRect(forGlyphAt: layout.numberOfGlyphs - 1, effectiveRange: nil)
                end.x = name.frame.minX + name.textContainerOrigin.x + line.maxX
                end.y = name.frame.minY + name.textContainerOrigin.y + line.midY
            }
            copyButton.frame = NSRect(x: min(ceil(end.x) + 1, closeButton.frame.minX - 27),
                                      y: (end.y - 11.5).rounded(), width: 23, height: 23)
            content.frame.size = NSSize(width: w, height: bottom + 12)
            content.scroll(.zero)
        }
        let anchor = bar.filename.isHidden ? bar.more : bar.filename
        let center = anchor.convert(anchor.bounds, to: surface).midX
        let x = max(12, min(surface.bounds.width - w - 12, (center - w / 2).rounded()))
        let top = bar.frame.minY + 4
        let h = min(content.frame.height, max(0, top - 12))
        frame = NSRect(x: x, y: top - h, width: w, height: h)
        scroll.frame = h < content.frame.height ? bounds.insetBy(dx: 0, dy: 8) : bounds
    }

    func handleKey(_ event: NSEvent) -> Bool {
        guard let window else { return false }
        switch event.keyCode {
        case 53: (window.windowController as? ReaderWindow)?.closeLocation()
        case 36, 49, 76:
            guard let button = window.firstResponder as? NSButton,
                  button === closeButton || button === copyButton else { return false }
            button.performClick(nil)
        case 48:
            closeButton.focusRingType = .default
            let views: [NSView] = [closeButton, name, folder, copyButton]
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
