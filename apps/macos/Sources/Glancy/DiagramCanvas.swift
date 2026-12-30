import AppKit

final class DiagramZoom {
    var percent: CGFloat?
    var pan = NSPoint.zero
}

// The frame always stays inside the viewport. Scaling only changes the vector
// drawing transform, never the size of a scroll document or a backing bitmap.
final class DiagramCanvas: NSView {
    var zoom: DiagramZoom { didSet { drag = nil } }
    let standalone: Bool
    var fitHeight = false
    var drawing: DiagramSVG? { didSet { needsDisplay = true; needsLayout = true } }
    var changed: (() -> Void)?
    var failed: (() -> Void)?
    private var drag: NSPoint?
    override var isFlipped: Bool { true }
    #if GLANCY_BENCH
    var strong = false { didSet { needsDisplay = true; changed?() } }
    private(set) var painted: UInt64 = 0
    private(set) var firstDraw: UInt64 = 0
    var traceOffset = -1
    func resetInspection() { painted = 0; firstDraw = 0; strong = false }
    #endif

    init(_ zoom: DiagramZoom, standalone: Bool) {
        self.zoom = zoom
        self.standalone = standalone
        super.init(frame: .zero)
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        #if !GLANCY_PREVIEW
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(refresh),
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
        #endif
    }

    required init?(coder: NSCoder) { nil }
    @objc private func refresh() { needsDisplay = true; changed?() }
    override func viewDidChangeEffectiveAppearance() { super.viewDidChangeEffectiveAppearance(); needsDisplay = true }

    var percent: CGFloat {
        if let value = zoom.percent { return value }
        guard let size = drawing?.size else { return 100 }
        let fit = min(bounds.width / size.width, standalone || fitHeight ? bounds.height / size.height : 1)
        return max(25, min(100, floor(fit * 100)))
    }

    private var overflow: NSPoint {
        guard let size = drawing?.size else { return .zero }
        return NSPoint(x: max(0, (size.width * percent / 100 - bounds.width) / 2),
                       y: max(0, (size.height * percent / 100 - bounds.height) / 2))
    }

    @discardableResult
    func move(dx: CGFloat, dy: CGFloat) -> Bool {
        let limit = overflow
        let old = zoom.pan
        zoom.pan.x = min(limit.x, max(-limit.x, old.x + dx))
        zoom.pan.y = min(limit.y, max(-limit.y, old.y + dy))
        if old != zoom.pan { needsDisplay = true; return true }
        return false
    }

    func step(_ direction: Int) {
        let steps: [CGFloat] = [25, 50, 75, 100, 125, 150, 175, 200, 250, 300, 400]
        if direction == 0 { zoom.pan = .zero; scale(100) }
        else if direction > 0 { scale(steps.first { $0 > percent } ?? 400) }
        else { scale(steps.last { $0 < percent } ?? 25) }
    }

    func scale(_ value: CGFloat, around focus: NSPoint? = nil) {
        let target = min(400, max(25, value))
        let factor = target / percent
        let x = (focus?.x ?? bounds.midX) - bounds.midX
        let y = (focus?.y ?? bounds.midY) - bounds.midY
        zoom.percent = target
        move(dx: (zoom.pan.x - x) * (factor - 1), dy: (zoom.pan.y - y) * (factor - 1))
        needsDisplay = true
        changed?()
        window?.invalidateCursorRects(for: self)
    }

    override func layout() {
        super.layout()
        move(dx: 0, dy: 0)
        window?.invalidateCursorRects(for: self)
        changed?()
    }

    var canvasCursor: NSCursor {
        if drag != nil { return .closedHand }
        return overflow == .zero ? .arrow : .openHand
    }

    override func resetCursorRects() { addCursorRect(visibleRect, cursor: canvasCursor) }
    override func cursorUpdate(with event: NSEvent) { canvasCursor.set() }

    override func mouseDown(with event: NSEvent) {
        guard overflow != .zero else { return }
        drag = convert(event.locationInWindow, from: nil)
        NSCursor.closedHand.set()
    }
    override func mouseDragged(with event: NSEvent) {
        guard let previous = drag else { return }
        let point = convert(event.locationInWindow, from: nil)
        move(dx: point.x - previous.x, dy: point.y - previous.y)
        drag = point
    }
    override func mouseUp(with event: NSEvent) {
        guard drag != nil else { return }
        drag = nil
        window?.invalidateCursorRects(for: self)
        if visibleRect.contains(convert(event.locationInWindow, from: nil)) { canvasCursor.set() }
    }
    override func magnify(with event: NSEvent) {
        guard event.magnification.isFinite else { return }
        scale(percent * (1 + event.magnification), around: convert(event.locationInWindow, from: nil))
    }
    override func scrollWheel(with event: NSEvent) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("canvas", timing) }
        #endif
        let horizontal = abs(event.scrollingDeltaX) > abs(event.scrollingDeltaY)
        let factor: CGFloat = event.hasPreciseScrollingDeltas ? 1 : 12
        if standalone || horizontal || percent > 100 {
            let dx = event.scrollingDeltaX * factor
            let dy = event.scrollingDeltaY * factor
            if move(dx: horizontal || standalone ? dx : 0, dy: !horizontal || standalone ? dy : 0) { return }
        }
        if !standalone { super.scrollWheel(with: event) }
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let drawing else { return }
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        defer { live?.finish("chartDraw", began, 0) }
        let start = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.stages?.record("chartDraw", traceOffset, since: start) }
        #endif
        let dark = effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        #if GLANCY_PREVIEW
        let contrast = effectiveAppearance.previewContrast
        #else
        var contrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        #endif
        #if GLANCY_BENCH
        if firstDraw == 0 {
            firstDraw = DispatchTime.now().uptimeNanoseconds
            ScrollProbe.active?.note("firstDrawing")
        }
        contrast = contrast || strong
        #endif
        let paintedImage: Bool = autoreleasepool {
            guard let image = drawing.image(dark: dark, contrast: contrast),
                  let vector = image.representations.first, vector.size.width > 0, vector.size.height > 0,
                  let context = NSGraphicsContext.current?.cgContext else { return false }
            let width = drawing.size.width * percent / 100, height = drawing.size.height * percent / 100
            // Drawing NSImage into a scaled rect can allocate an intermediate
            // bitmap for the whole diagram even when clipped. Transform the
            // context instead and draw the representation at its native size.
            context.saveGState()
            defer { context.restoreGState() }
            context.clip(to: bounds.intersection(dirtyRect))
            context.translateBy(x: bounds.midX + zoom.pan.x - width / 2, y: bounds.midY + zoom.pan.y + height / 2)
            context.scaleBy(x: width / vector.size.width, y: -height / vector.size.height)
            return vector.draw()
        }
        guard paintedImage else {
            DispatchQueue.main.async { [weak self, weak drawing, failed] in
                if let self, self.drawing === drawing { failed?() }
            }
            return
        }
        #if GLANCY_BENCH
        if painted == 0 { painted = DispatchTime.now().uptimeNanoseconds }
        #endif
    }
}
