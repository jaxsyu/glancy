import AppKit

private func rounded(_ rect: NSRect, _ radius: CGFloat) -> NSBezierPath {
    NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
}

private func drawLabel(_ button: NSButton, at y: CGFloat) {
    let active = button.state == .on
    let text = NSAttributedString(string: button.title, attributes: [
        .font: NSFont.systemFont(ofSize: 12, weight: active ? .medium : .regular),
        .foregroundColor: active ? NSColor.linkColor : NSColor.labelColor
    ])
    text.draw(at: NSPoint(x: (button.bounds.width - text.size().width) / 2, y: y))
}

final class SettingsTab: NSButton {
    override var isFlipped: Bool { true }
    func configure(_ name: String, symbol: String) {
        title = name
        isBordered = false
        focusRingType = .none
        setAccessibilityLabel(name)
        setAccessibilityRole(.radioButton)
        let glyph = NSImageView(frame: NSRect(x: 19, y: 5, width: 24, height: 25))
        glyph.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
        glyph.symbolConfiguration = .init(pointSize: 18, weight: .medium)
        glyph.setAccessibilityElement(false)
        addSubview(glyph)
    }

    override func draw(_ dirtyRect: NSRect) {
        let selected = state == .on
        let path = rounded(bounds.insetBy(dx: 1, dy: 1), 15)
        if selected || isHighlighted {
            (isHighlighted ? NSColor.quaternaryLabelColor : MarkdownStyle.color(0xFCFDFF, 0x454950)).setFill()
            path.fill()
            NSColor.separatorColor.setStroke()
            path.lineWidth = 0.6
            path.stroke()
        }
        (subviews.first as? NSImageView)?.contentTintColor = selected ? .linkColor : .secondaryLabelColor
        drawLabel(self, at: 32)
        if window?.firstResponder === self, window?.isKeyWindow == true,
           (window?.windowController as? SettingsController)?.keyboardNavigation == true {
            NSColor.keyboardFocusIndicatorColor.setStroke()
            path.lineWidth = 2
            path.stroke()
        }
    }

    override var focusRingMaskBounds: NSRect { bounds }
    override func drawFocusRingMask() { rounded(bounds.insetBy(dx: 1, dy: 1), 15).fill() }
}

final class AppearanceButton: NSButton {
    override var isFlipped: Bool { true }
    private var theme = ReadingPreferences.Theme.system

    func configure(_ theme: ReadingPreferences.Theme) {
        self.theme = theme
        title = theme.title
        isBordered = false
        focusRingType = .none
        setAccessibilityLabel(title)
        setAccessibilityRole(.radioButton)
    }

    override func draw(_ dirtyRect: NSRect) {
        let screen = NSRect(x: 5, y: 5, width: 78, height: 50)
        NSGraphicsContext.saveGraphicsState()
        rounded(screen, 9).addClip()
        NSGraphicsContext.saveGraphicsState()
        if theme != .dark { desktop(dark: false) }
        NSGraphicsContext.restoreGraphicsState()
        if theme == .system { NSRect(x: 44, y: 0, width: 44, height: 60).clip() }
        if theme != .light { desktop(dark: true) }
        NSGraphicsContext.restoreGraphicsState()
        if state == .on || isHighlighted {
            let path = rounded(screen.insetBy(dx: -3, dy: -3), 12)
            NSColor.controlAccentColor.setStroke()
            path.lineWidth = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast ? 3 : 2
            path.stroke()
        }
        drawLabel(self, at: 64)
    }

    private func desktop(dark: Bool) {
        func color(_ light: Int, _ night: Int) -> NSColor { MarkdownStyle.rgb(dark ? night : light) }
        NSGradient(starting: color(0x99CBED, 0x275482), ending: color(0x868DDA, 0x192B5D))?.draw(in: bounds, angle: 35)
        color(0xFADFD7, 0x69577E).setFill()
        NSBezierPath(ovalIn: NSRect(x: 20, y: -65, width: 114, height: 86)).fill()
        color(0x6FB6DF, 0x286194).setFill()
        NSBezierPath(ovalIn: NSRect(x: -43, y: 30, width: 107, height: 73)).fill()
        color(0x3475AD, 0x0F365C).setFill()
        NSBezierPath(ovalIn: NSRect(x: -38, y: 39, width: 90, height: 66)).fill()
        let card = rounded(NSRect(x: 17, y: 16, width: 54, height: 48), 6)
        color(0xFCFDFF, 0x2B2D34).setFill()
        card.fill()
        card.addClip()
        color(0xE4EAF2, 0x434957).setFill()
        NSRect(x: 17, y: 16, width: 16, height: 40).fill()
        for (index, value) in [0xFB625C, 0xFFBF3E, 0x34BF51].enumerated() {
            MarkdownStyle.rgb(value).setFill()
            NSBezierPath(ovalIn: NSRect(x: 20 + 4*index, y: 21, width: 3, height: 3)).fill()
        }
        color(0xC2CDDC, 0x747C8B).setFill()
        for i in 0..<3 { NSRect(x: 37, y: 31 + 6*i, width: 28, height: 2).fill() }
    }
}

// The provisional two-page illustration from the frozen About pane.
enum GlancyMark {
    static func image() -> NSImage {
        NSImage(size: NSSize(width: 98, height: 94), flipped: true) { _ in
            draw()
            return true
        }
    }

    private static func draw() {
        for front in [false, true] {
            NSGraphicsContext.saveGraphicsState()
            let transform = NSAffineTransform()
            transform.translateX(by: front ? 56 : 41, yBy: front ? 47.5 : 44.5)
            transform.rotate(byDegrees: front ? 10 : -15)
            transform.translateX(by: -30, yBy: -37.5)
            transform.concat()
            let page = rounded(NSRect(x: 0, y: 0, width: 60, height: 75), 12)
            let shadow = NSShadow()
            shadow.shadowOffset = NSSize(width: 0, height: -3)
            shadow.shadowBlurRadius = 6
            shadow.shadowColor = NSColor.black.withAlphaComponent(0.24)
            NSGraphicsContext.saveGraphicsState()
            shadow.set()
            NSColor.white.setFill()
            page.fill()
            NSGraphicsContext.restoreGraphicsState()
            let start = front ? 0xFFFFFF : 0x83D6FF
            let end = front ? 0xDEEDFF : 0x225BBF
            NSGradient(starting: MarkdownStyle.rgb(start), ending: MarkdownStyle.rgb(end))?.draw(in: page, angle: 60)
            if front {
                MarkdownStyle.rgb(0x2770D9).setFill()
                let ribbon = NSBezierPath()
                ribbon.move(to: NSPoint(x: 40, y: 0))
                for point in [NSPoint(x: 51, y: 0), NSPoint(x: 51, y: 23), NSPoint(x: 45.5, y: 17), NSPoint(x: 40, y: 23)] {
                    ribbon.line(to: point)
                }
                ribbon.fill()
                MarkdownStyle.rgb(0x5791D9).setFill()
                rounded(NSRect(x: 11, y: 19, width: 19, height: 4), 2).fill()
                MarkdownStyle.rgb(0xAEC7E6).setFill()
                for i in 0..<3 { rounded(NSRect(x: 11, y: 33 + 8*i, width: i == 2 ? 26 : 37, height: 3), 1.5).fill() }
            }
            NSGraphicsContext.restoreGraphicsState()
        }
    }
}
