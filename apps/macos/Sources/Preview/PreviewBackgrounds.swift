import AppKit

// Only the visible spans need a fill. Drawing them into NSTextView's paper
// can keep a full-window, high precision backing store in a remote preview.
final class PreviewBackgrounds: NSView {
    private var shapes: [CAShapeLayer] = []
    private var count = 0
    private var visible = CGRect.zero
    override var isFlipped: Bool { true }
    override var wantsUpdateLayer: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    func sync(behind text: NSTextView, _ draw: () -> Void) {
        guard let clip = text.superview else { return }
        if superview == nil {
            wantsLayer = true
            setAccessibilityElement(false)
            clip.addSubview(self, positioned: .below, relativeTo: text)
        }
        if frame != text.frame { frame = text.frame }
        visible = text.visibleRect.insetBy(dx: -16, dy: -80)
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        count = 0
        effectiveAppearance.performAsCurrentDrawingAppearance(draw)
        while shapes.count > count { shapes.removeLast().removeFromSuperlayer() }
        CATransaction.commit()
    }

    func add(_ rect: CGRect, fill: NSColor?, radius: CGFloat, stroke: NSColor?, width: CGFloat,
             first: Bool = true, last: Bool = true) {
        let clipped = rect.intersection(visible)
        guard !clipped.isEmpty else { return }
        if count == shapes.count {
            let shape = CAShapeLayer()
            shape.masksToBounds = true
            layer?.addSublayer(shape)
            shapes.append(shape)
        }
        let shape = shapes[count]
        count += 1
        shape.frame = clipped
        shape.contentsScale = window?.backingScaleFactor ?? 2
        shape.fillColor = fill?.cgColor
        shape.strokeColor = width > 0 ? stroke?.cgColor : nil
        shape.lineWidth = width
        var area = shape.bounds.insetBy(dx: width / 2, dy: width / 2)
        if !first || clipped.minY > rect.minY { area.origin.y -= radius + width; area.size.height += radius + width }
        if !last || clipped.maxY < rect.maxY { area.size.height += radius + width }
        shape.path = CGPath(roundedRect: area, cornerWidth: radius, cornerHeight: radius, transform: nil)
    }
}
