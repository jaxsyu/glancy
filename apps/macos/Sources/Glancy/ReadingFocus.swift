import AppKit

extension ReaderWindow {
    @objc func toggleReadingFocus() {
        guard let surface, let window, window.attachedSheet == nil,
              session.revision > 0 || surface.readingFocus else { return }
        dismissPanel(restore: true)
        if !bar.searching { window.makeFirstResponder(markdown?.text ?? pdf?.view) }
        let update = {
            surface.toggleReadingFocus(reader: self)
            surface.layoutSubtreeIfNeeded()
        }
        if let markdown { markdown.preservePosition(during: update) }
        else if let pdf { pdf.preservePosition(during: update) }
        else { update() }
    }
}

// A transient, window-local exit button. Neither mouse tracking nor the
// hide timer exists in the regular reading layout.
final class FocusExit: ReaderMaterial {
    let button = ToolbarButton()
    private var tracking: NSTrackingArea?
    private var delay: DispatchWorkItem?
    private var inside = false
    private var available = true

    init(reader: ReaderWindow) {
        super.init(frame: .zero)
        button.isBordered = false
        button.font = .systemFont(ofSize: 12.5, weight: .medium)
        button.image = NSImage(systemSymbolName: "arrow.down.right.and.arrow.up.left", accessibilityDescription: nil)?
            .withSymbolConfiguration(.init(pointSize: 12, weight: .medium))
        button.imagePosition = .imageLeading
        button.imageHugsTitle = true
        button.target = reader
        button.action = #selector(ReaderWindow.toggleReadingFocus)
        refreshLanguage()
        addSubview(button)
        let workspace = NSWorkspace.shared
        updateMaterial(reduceTransparency: workspace.accessibilityDisplayShouldReduceTransparency,
                       increaseContrast: workspace.accessibilityDisplayShouldIncreaseContrast)
    }

    required init?(coder: NSCoder) { nil }

    func refreshLanguage() {
        button.title = " " + L10n.text("focus.exit")
        button.setAccessibilityLabel(L10n.text("focus.exit"))
        button.toolTip = L10n.text("focus.exit") + " (Esc)"
    }

    func position(in surface: ReaderSurface, hidden: Bool, fullScreen: Bool) {
        let width = ceil(button.intrinsicContentSize.width) + 24
        frame = NSRect(x: surface.bounds.maxX - width - 15, y: surface.bounds.maxY - (fullScreen ? 42 : 44),
                       width: width, height: 30)
        button.frame = bounds
        let strip = NSRect(x: 0, y: surface.bounds.maxY - 60, width: surface.bounds.width, height: 60)
        if tracking?.rect != strip {
            if let tracking { surface.removeTrackingArea(tracking) }
            let area = NSTrackingArea(rect: strip, options: [.mouseEnteredAndExited, .activeInKeyWindow],
                                      owner: self, userInfo: nil)
            surface.addTrackingArea(area)
            tracking = area
            inside = window.map { strip.contains(surface.convert($0.mouseLocationOutsideOfEventStream, from: nil)) } ?? false
        }
        available = !hidden
        isHidden = hidden || (!inside && delay == nil && window?.firstResponder !== button)
    }

    func detach() {
        if let tracking { superview?.removeTrackingArea(tracking) }
        delay?.cancel()
        removeFromSuperview()
    }

    override func mouseEntered(with event: NSEvent) {
        inside = true
        if available { isHidden = false }
    }

    override func mouseExited(with event: NSEvent) {
        inside = false
        reveal(for: 0.45)
    }

    func reveal(for seconds: TimeInterval) {
        if available { isHidden = false }
        delay?.cancel()
        let fade = DispatchWorkItem { [weak self] in
            guard let self else { return }
            self.delay = nil
            if !self.inside && self.window?.firstResponder !== self.button { self.isHidden = true }
        }
        delay = fade
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds, execute: fade)
    }
}
