import AppKit
import ReaderCore

/// TextKit 2 keeps long documents lazy. Use the reader's paragraph decoration,
/// disclosure and logical offset map without its links, menus or session state.
final class ReadingText: NSTextView {
    weak var reader: PreviewController?
    var model: ReadingDocument? { reader?.page?.model }
    let style = MarkdownStyle(ReadingPreferences.Layout())
    var mathMap = MathProjection()
    var hasLines = false
    var lines: [Int: NSView] = [:]
    var taskElements: [Int: NSAccessibilityElement] = [:]
    private(set) var mounted: [Int: PreviewBlockView] = [:]

    override func drawBackground(in rect: NSRect) {
        super.drawBackground(in: rect)
        drawMarkdownDecorations(in: rect, drawing: decorationRange(in: rect))
        reader?.schedule()
    }

    override func layout() {
        super.layout()
        reader?.schedule()
    }

    override func accessibilityChildren() -> [Any]? {
        (super.accessibilityChildren() ?? []) + accessibleTaskBoxes()
    }

    override func mouseDown(with event: NSEvent) {
        let point = convert(event.locationInWindow, from: nil)
        if let button = reader?.disclosures?.buttons.values.first(where: { $0.summaryFrame.contains(point) }) {
            button.toggle()
            return
        }
        super.mouseDown(with: event)
    }

    override func menu(for event: NSEvent) -> NSMenu? { nil }

    func reset() {
        for line in lines.values { line.removeFromSuperview() }
        for view in mounted.values { view.removeFromSuperview() }
        lines.removeAll()
        taskElements.removeAll()
        mounted.removeAll()
        hasLines = false
        mathMap = MathProjection()
        string = ""
    }

    func removeBlock(_ offset: Int) {
        if let view = mounted.removeValue(forKey: offset) {
            view.saveOffset()
            view.removeFromSuperview()
        }
    }

    func replaceBlock(_ offset: Int, page: MarkdownPreview) {
        let location = NSRange(location: offset, length: 1)
        preservingPosition {
            removeBlock(offset)
            textStorage?.replaceCharacters(in: mathMap.display(location), with: page.source.attributedSubstring(from: location))
        }
    }

    @discardableResult
    func sync() -> Range<Int>? {
        guard let page = reader?.page, let layout = textLayoutManager, let manager = layout.textContentManager,
              let range = layout.textViewportLayoutController.viewportRange, !range.isEmpty else { return nil }
        syncLines()
        syncDisclosures()
        let start = manager.documentRange.location
        let lower = max(0, mathMap.source(manager.offset(from: start, to: range.location)))
        let upper = mathMap.source(manager.offset(from: start, to: range.endLocation))
        guard upper > lower else { return nil }
        var remaining = Set(mounted.keys)
        let visible = visibleRect.insetBy(dx: 0, dy: -80)
        if let first = page.model.index(at: lower) {
            for index in first..<page.model.blocks.count {
                let block = page.model.blocks[index]
                let offset = block.range.location
                if offset >= upper { break }
                guard block.embedded, !mathMap.isHidden(offset), let item = page.block(at: offset),
                      let location = manager.location(start, offsetBy: mathMap.display(offset)),
                      let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable else { continue }
                let origin = fragment.layoutFragmentFrame.origin
                let frame = fragment.frameForTextAttachment(at: location)
                    .offsetBy(dx: origin.x + textContainerOrigin.x, dy: origin.y + textContainerOrigin.y)
                guard !frame.isEmpty, frame.intersects(visible) else { continue }
                remaining.remove(offset)
                if let surface = mounted[offset] {
                    if surface.frame != frame { surface.frame = frame }
                } else {
                    let view = PreviewBlockView(item, frame: frame)
                    addSubview(view)
                    mounted[offset] = view
                }
            }
        }
        for offset in remaining { removeBlock(offset) }
        return lower..<upper
    }

    private func position(_ offset: Int, ensure: Bool) -> CGFloat? {
        guard let layout = textLayoutManager, let manager = layout.textContentManager,
              let location = manager.location(manager.documentRange.location, offsetBy: mathMap.display(offset)) else { return nil }
        if ensure { layout.ensureLayout(for: NSTextRange(location: location)) }
        guard let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable else { return nil }
        return fragment.layoutFragmentFrame.minY + textContainerOrigin.y
    }

    /// Changes are expressed in source space. Keep a visible paragraph and
    /// the native selection stable even across a fold or inline replacement.
    func preservingPosition(_ update: () -> Void) {
        let selection = mathMap.source(selectedRange())
        let before = visibleRect
        let hit = before.minY > 0 ? characterIndexForInsertion(at: CGPoint(x: textContainerOrigin.x + 1, y: before.minY + 1)) : 0
        let anchor = hit == NSNotFound ? 0 : mathMap.source(hit)
        let y = before.minY > 0 ? position(anchor, ensure: false) : nil
        update()
        let target = mathMap.display(selection)
        if NSMaxRange(target) <= (textStorage?.length ?? 0), selectedRange() != target { setSelectedRange(target) }
        if let y, let new = position(anchor, ensure: true), let clip = enclosingScrollView?.contentView {
            let next = max(0, before.minY + new - y)
            if abs(next - clip.bounds.minY) >= 0.5 {
                clip.scroll(to: NSPoint(x: 0, y: next))
                enclosingScrollView?.reflectScrolledClipView(clip)
            }
        }
        needsDisplay = true
        reader?.schedule()
    }
}
