import AppKit

extension NSClipView {
    var documentStartY: CGFloat {
        isFlipped ? documentRect.minY : documentRect.maxY - bounds.height
    }

    var atDocumentStart: Bool {
        (bounds.minY - documentStartY) * (isFlipped ? 1 : -1) <= 0.5
    }
}

// The document owns its viewport. Only this non-interactive edge fades over it.
private final class ReadingEdge: NSView {
    var paper = NSColor.white
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override func draw(_ dirtyRect: NSRect) {
        NSGradient(starting: paper.withAlphaComponent(0), ending: paper)?.draw(in: bounds, angle: 90)
    }
}

final class ReaderSurface: FileDropView {
    private let bar: ReaderToolbar
    private let reader: NSView
    private let banner: NSStackView
    private let edge = ReadingEdge()
    private weak var pageError: NSTextField?
    #if GLANCY_BENCH
    var pageErrorFrame: [CGFloat]? {
        guard let hint = pageError, hint.superview === self else { return nil }
        return [hint.frame.minX, bounds.height - hint.frame.maxY, hint.frame.width, hint.frame.height]
    }
    var showsFade: Bool { !edge.isHidden }
    #endif
    private weak var clip: NSClipView?
    private let paper: NSColor

    init(opener: AppDelegate, bar: ReaderToolbar, reader: NSView, banner: NSStackView) {
        self.bar = bar
        self.reader = reader
        self.banner = banner
        paper = (reader as? PassiveView)?.backgroundColor ?? MarkdownStyle.paper
        super.init(opener: opener)
        edge.paper = paper
        edge.isHidden = true
        addSubview(reader)
        addSubview(edge)
        addSubview(banner)
        addSubview(bar)
    }

    required init?(coder: NSCoder) { nil }

    override func draw(_ dirtyRect: NSRect) {
        paper.setFill()
        dirtyRect.fill()
    }

    func updateFocus() { bar.updateFocus() }

    func showPageError(_ hint: NSTextField) {
        pageError = hint
        addSubview(hint)
        needsLayout = true
    }

    func updateBanner() {
        banner.isHidden = banner.arrangedSubviews.allSatisfy(\.isHidden)
        needsLayout = true
    }

    func showDestination(clearance: CGFloat) {
        if clearance < edge.frame.height { edge.isHidden = true }
        else { scrolled() }
    }

    func observe(_ view: NSClipView?) {
        guard view !== clip else { return }
        if let clip { NotificationCenter.default.removeObserver(self, name: NSView.boundsDidChangeNotification, object: clip) }
        clip = view
        if let view {
            view.postsBoundsChangedNotifications = true
            NotificationCenter.default.addObserver(self, selector: #selector(scrolled),
                                                   name: NSView.boundsDidChangeNotification, object: view)
        }
        scrolled()
    }

    @objc private func scrolled() {
        guard let clip else { return }
        let hidden = clip.atDocumentStart
        if edge.isHidden != hidden { edge.isHidden = hidden }
    }

    // Keep AppKit's top border on the window edge. The standard buttons
    // are bottom-aligned in the compact title bar.
    func alignWindowButtons() {
        guard let window, !window.styleMask.contains(.fullScreen),
              let close = window.standardWindowButton(.closeButton),
              let titleBar = close.siblingContainer(of: self),
              titleBar.frame.height <= 32, titleBar.frame.width == bounds.width else { return }
        let center = close.convert(close.bounds, to: self).midY
        let delta = bounds.maxY - 29 - center
        if delta < -0.5 {
            var frame = titleBar.frame
            frame.origin.y += delta
            frame.size.height -= delta
            titleBar.frame = frame
        }
    }

    override func layout() {
        super.layout()
        alignWindowButtons()
        let width = bounds.width
        let height = bar.height(for: width)
        let top = bounds.height - height
        bar.frame = NSRect(x: 0, y: top, width: width, height: height)
        bar.needsLayout = true
        let message = banner.isHidden ? 0 : banner.fittingSize.height + 8
        banner.frame = NSRect(x: 14, y: top - message + 4, width: max(0, width - 28), height: max(0, message - 8))
        let h = max(0, top - message)
        reader.frame = NSRect(x: 0, y: 0, width: width, height: h)
        edge.frame = NSRect(x: 0, y: h - 17, width: width, height: 17)
        if let hint = pageError, hint.superview === self {
            bar.layoutSubtreeIfNeeded()
            let size = hint.intrinsicContentSize
            let center = bar.page.convert(bar.page.bounds, to: self).midX
            let x = max(10, min(width - size.width - 10, center - size.width / 2))
            hint.frame = NSRect(x: x.rounded(), y: h - 4 - size.height, width: size.width, height: size.height)
        }
        if let button = window?.firstResponder as? NSButton, button.isDescendant(of: bar) {
            bar.layoutSubtreeIfNeeded()
            if button.isHiddenOrHasHiddenAncestor {
                window?.makeFirstResponder(bar.searching ? bar.field : (reader as? NSScrollView)?.documentView ?? reader)
            }
        }
    }
}

extension NSView {
    func siblingContainer(of content: NSView) -> NSView? {
        var view: NSView? = self
        while let current = view, current.superview !== content.superview { view = current.superview }
        return view === content ? nil : view
    }
}
