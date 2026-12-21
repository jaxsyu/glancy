import AppKit
import PDFKit

// PDFKit's highlightedSelections has no current-item rule or exclusion for a
// drag selection. Keep the PDF and its annotations untouched. Only this
// viewport-sized view paints marks, using PDFKit's own page transforms.
final class PDFHighlights: NSView {
    private var indices: [ObjectIdentifier: [Int]] = [:]

    init(in view: PDFView) {
        super.init(frame: view.bounds)
        autoresizingMask = [.width, .height]
        wantsLayer = true
        view.addSubview(self)
        let center = NotificationCenter.default
        for name in [Notification.Name.PDFViewSelectionChanged, .PDFViewScaleChanged, .PDFViewPageChanged] {
            center.addObserver(self, selector: #selector(invalidate), name: name, object: view)
        }
        if let clip = view.documentView?.enclosingScrollView?.contentView {
            clip.postsBoundsChangedNotifications = true
            center.addObserver(self, selector: #selector(invalidate), name: NSView.boundsDidChangeNotification, object: clip)
        }
    }

    required init?(coder: NSCoder) { nil }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    @objc private func invalidate() { needsDisplay = true }

    func append(_ selection: PDFSelection, at index: Int) {
        for page in selection.pages { indices[ObjectIdentifier(page), default: []].append(index) }
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let view = superview as? PassiveView, let reader = view.reader,
              view.document?.allowsCopying == true else { return }
        let contrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        // After a document swap PDFKit can leave visiblePages empty until
        // the next scroll, even with a valid current page and transform.
        var pages = view.visiblePages
        if pages.isEmpty, let page = view.currentPage { pages = [page] }
        for page in pages {
            guard let matches = indices[ObjectIdentifier(page)] else { continue }
            func frame(_ selection: PDFSelection) -> NSRect {
                convert(view.convert(selection.bounds(for: page), from: page), from: view)
            }
            // Restrict even a Select All to this page before splitting lines.
            var selected: [NSRect] = []
            if let selection = reader.explicitSelection {
                for part in 0..<selection.numberOfTextRanges(on: page) {
                    let range = selection.range(at: part, on: page)
                    if let local = page.selection(for: range) {
                        selected += local.selectionsByLine().map(frame)
                    }
                }
            }
            for index in matches {
                let hit = reader.hits[index]
                guard frame(hit).intersects(dirtyRect) else { continue }
                for line in hit.selectionsByLine() where line.pages.contains(page) {
                    let rect = frame(line)
                    guard !rect.isEmpty, rect.intersects(dirtyRect) else { continue }
                    paint(rect, current: index == reader.current, excluding: selected, contrast: contrast)
                }
            }
        }
    }

    private func paint(_ rect: NSRect, current: Bool, excluding selected: [NSRect], contrast: Bool) {
        NSGraphicsContext.saveGraphicsState()
        let path = NSBezierPath(roundedRect: rect, xRadius: 2, yRadius: 2)
        path.addClip()
        for part in selected where rect.intersects(part) {
            let clip = NSBezierPath(rect: rect)
            clip.appendRect(part)
            clip.windingRule = .evenOdd
            clip.addClip()
        }
        // A translucent wash preserves the printed ink on both dark and light
        // pages. The two-tone rule is independent of the application theme.
        let gold = NSColor(srgbRed: 1, green: current ? 0.67 : 0.82, blue: 0.10, alpha: current ? 0.29 : 0.19)
        gold.setFill()
        rect.fill()
        if contrast && !current {
            NSColor.systemOrange.setStroke()
            path.lineWidth = 2
            path.stroke()
        }
        NSGraphicsContext.restoreGraphicsState()
        if current {
            var rule = rect
            rule.size.height = contrast ? 2 : 1.5
            NSColor(srgbRed: 1, green: 0.79, blue: 0.36, alpha: 1).setFill()
            rule.offsetBy(dx: 0, dy: -1).fill()
            NSColor(srgbRed: 0.46, green: 0.28, blue: 0, alpha: 1).setFill()
            rule.fill()
        }
    }
}
