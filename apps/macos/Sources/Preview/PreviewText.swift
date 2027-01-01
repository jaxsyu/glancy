import AppKit
import ReaderCore

// A remote Quick Look window can cache the background before TextKit has a
// viewport. Mount small markers with their laid-out lines, independently of
// that cache. The text view already supplies the accessibility elements.
private final class PreviewMarker: NSView {
    var checked: Bool?
    override var isFlipped: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override func draw(_ dirtyRect: NSRect) {
        ReadingText.drawMarker(in: bounds.insetBy(dx: 1, dy: 1), checked: checked)
    }
}

/// TextKit 2 keeps long documents lazy. Use the reader's paragraph decoration,
/// disclosure and logical offset map without its links, menus or session state.
final class ReadingText: NSTextView {
    weak var reader: PreviewController?
    var model: ReadingDocument? { reader?.page?.model }
    let style = MarkdownStyle(ReadingPreferences.Layout())
    var mathMap = MathProjection()
    // Finder may clip the top of the extension during its opening animation.
    // That inset is part of visibleRect, but is not a scroll by the reader.
    var scrollOrigin: CGFloat { enclosingScrollView?.contentView.bounds.minY ?? 0 }
    var hasLines: Bool { reader?.page?.hasLines == true }
    var lines: [Int: NSView] = [:]
    var taskElements: [Int: NSAccessibilityElement] = [:]
    private var markers: [Int: PreviewMarker] = [:]
    private(set) var pictures: [Int: PreviewPictureView] = [:]
    private(set) var mounted: [Int: PreviewBlockView] = [:]
    private(set) var backgrounds: PreviewBackgrounds?
    private var measuredWidth: CGFloat = 0
    private var measuredBlocks = 0
    private var layoutTime: TimeInterval = 0
    private static let layoutBudget: TimeInterval = 0.060
    private var estimate: CGFloat?

    override func setFrameSize(_ newSize: NSSize) {
        var size = newSize
        if let estimate, size.width == frame.width { size.height = max(size.height, estimate) }
        super.setFrameSize(size)
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        reader?.schedule()
    }

    override func layout() {
        super.layout()
        reader?.schedule()
    }

    override func viewDidEndLiveResize() {
        super.viewDidEndLiveResize()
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
        for picture in pictures.values { picture.removeFromSuperview() }
        pictures.removeAll()
        for marker in markers.values { marker.removeFromSuperview() }
        markers.removeAll()
        for line in lines.values { line.removeFromSuperview() }
        for view in mounted.values { view.removeFromSuperview() }
        lines.removeAll()
        taskElements.removeAll()
        mounted.removeAll()
        backgrounds?.removeFromSuperview()
        backgrounds = nil
        estimate = nil
        measuredWidth = 0
        measuredBlocks = 0
        layoutTime = 0
        mathMap = MathProjection()
        string = ""
    }

    func removeBlock(_ offset: Int) {
        pictures.removeValue(forKey: offset)?.removeFromSuperview()
        if let view = mounted.removeValue(forKey: offset) {
            view.saveOffset()
            view.removeFromSuperview()
        }
    }

    func replaceBlock(_ offset: Int, page: MarkdownPreview) {
        let location = NSRange(location: offset, length: 1)
        preservingPosition(changing: offset) {
            removeBlock(offset)
            textStorage?.replaceCharacters(in: mathMap.display(location), with: page.source.attributedSubstring(from: location))
        }
    }

    // Cover the interval between the first paint and the end of the pass.
    func estimateHeight(in page: MarkdownPreview) {
        guard page.measureAhead, let storage = textStorage, let width = textContainer?.containerSize.width,
              let body = MarkdownMeasure.estimate(page.model.blocks, embeddedCount: page.embeddedCount,
                  storage: storage, map: mathMap, bodySize: style.settings.bodySize,
                  images: page.pictures, width: width, viewportHeight: minSize.height) else { return }
        let height = ceil(body + 2 * textContainerInset.height)
        guard height > frame.height, height.isFinite else { return }
        measuredWidth = width
        estimate = height
        setFrameSize(NSSize(width: frame.width, height: height))
    }

    // NSTextView initially counts an unvisited attachment as one character.
    // Give TextKit short runs of paragraphs after the first viewport, without
    // mounting distant controls or forcing an entire document on a scroll.
    func measureNext(in page: MarkdownPreview) -> Bool {
        guard !inLiveResize, let width = textContainer?.containerSize.width, width > 0,
              let layout = textLayoutManager, let manager = layout.textContentManager else { return false }
        if measuredWidth != width {
            estimate = nil
            measuredWidth = width
            measuredBlocks = 0
            layoutTime = 0
        }
        let blocks = page.model.blocks
        guard measuredBlocks < blocks.count, layoutTime < Self.layoutBudget else { return false }
        let start = ProcessInfo.processInfo.systemUptime
        let document = manager.documentRange
        repeat {
            let first = measuredBlocks
            measuredBlocks = MarkdownMeasure.batchEnd(blocks, from: first, through: nil)
            guard measuredBlocks > first else { estimate = nil; return false }
            let begin = mathMap.display(blocks[first].range.location)
            let end = measuredBlocks == blocks.count ? textStorage?.length ?? 0
                : mathMap.display(blocks[measuredBlocks].range.location)
            if begin < end, let from = manager.location(document.location, offsetBy: begin),
               let to = manager.location(from, offsetBy: end - begin),
               let span = NSTextRange(location: from, end: to) {
                layout.ensureLayout(for: span)
            }
        } while measuredBlocks < blocks.count && ProcessInfo.processInfo.systemUptime - start < 0.002
        layoutTime += ProcessInfo.processInfo.systemUptime - start
        if measuredBlocks < blocks.count && layoutTime < Self.layoutBudget { return true }
        estimate = nil
        updateHeight(layout)
        return false
    }

    private func updateHeight(_ layout: NSTextLayoutManager) {
        let scale = window?.backingScaleFactor ?? 1
        let body = layout.usageBoundsForTextContainer.height
        guard body > 0, body.isFinite else { return }
        let height = max(minSize.height, ceil((body + 2 * textContainerInset.height) * scale) / scale)
        if frame.height != height { setFrameSize(NSSize(width: frame.width, height: height)) }
    }

    @discardableResult
    func sync() -> Range<Int>? {
        guard let page = reader?.page, let layout = textLayoutManager, let manager = layout.textContentManager,
              let viewport = layout.textViewportLayoutController.viewportRange, !viewport.isEmpty else { return nil }
        syncLines()
        syncDisclosures()
        let start = manager.documentRange.location
        func source(_ location: NSTextLocation) -> Int {
            max(0, mathMap.source(manager.offset(from: start, to: location)))
        }
        // TextKit keeps some neighbouring lines ready. Mount their surfaces
        // before the next scroll frame, but schedule work by the real viewport.
        let visible = visibleRect.insetBy(dx: 0, dy: -80)
        let range = decorationRange(in: visible) ?? viewport
        let lower = source(range.location), upper = source(range.endLocation)
        guard upper > lower else { return nil }
        let origin = textContainerOrigin
        func attachmentFrame(_ location: NSTextLocation, _ fragment: NSTextLayoutFragment) -> CGRect {
            let frame = fragment.layoutFragmentFrame
            return fragment.frameForTextAttachment(at: location)
                .offsetBy(dx: origin.x + frame.minX, dy: origin.y + frame.minY)
        }
        if page.hasBackgrounds {
            if backgrounds == nil { backgrounds = PreviewBackgrounds() }
            backgrounds?.sync(behind: self) {
                drawMarkdownDecorations(in: visible, drawing: range)
            }
        }
        var oldPictures = Set(pictures.keys)
        let indices = page.pictureOffsets.indexRange(in: lower..<upper)
        for offset in page.pictureOffsets[indices] where !mathMap.isHidden(offset) {
            guard let picture = page.pictures[offset],
                  let location = manager.location(start, offsetBy: mathMap.display(offset)),
                  let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable else { continue }
            let frame = attachmentFrame(location, fragment)
            guard !frame.isEmpty, frame.intersects(visible) else { continue }
            oldPictures.remove(offset)
            if let view = pictures[offset] {
                if view.frame != frame { view.frame = frame }
            } else {
                let view = PreviewPictureView(picture, frame: frame)
                addSubview(view)
                pictures[offset] = view
            }
        }
        for offset in oldPictures { pictures.removeValue(forKey: offset)?.removeFromSuperview() }
        var remaining = Set(mounted.keys)
        var stale = Set(markers.keys)
        if let first = page.model.index(at: lower) {
            for index in first..<page.model.blocks.count {
                let block = page.model.blocks[index]
                let offset = block.range.location
                if offset >= upper { break }
                guard block.embedded || block.list != nil, !mathMap.isHidden(offset),
                      let location = manager.location(start, offsetBy: mathMap.display(offset)),
                      let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable else { continue }
                if let rect = markerFrame(block, fragment), rect.intersects(visible) {
                    stale.remove(offset)
                    let frame = rect.insetBy(dx: -1, dy: -1)
                    if let marker = markers[offset] {
                        if marker.frame != frame { marker.frame = frame }
                    } else {
                        let marker = PreviewMarker(frame: frame)
                        marker.checked = block.list?.checked
                        marker.setAccessibilityElement(false)
                        addSubview(marker)
                        markers[offset] = marker
                    }
                }
                guard block.embedded, let item = page.block(at: offset) else { continue }
                let frame = attachmentFrame(location, fragment)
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
        for offset in stale { markers.removeValue(forKey: offset)?.removeFromSuperview() }
        return source(viewport.location)..<source(viewport.endLocation)
    }

    // A horizontally scrolled table can hide a cell even in a visible row.
    func showsImage(_ target: MarkdownStyle.Target) -> Bool {
        guard !mathMap.isHidden(target.offset) else { return false }
        if let cell = target.cell {
            guard let view = mounted[target.offset], let rect = view.cellFrame(cell) else { return false }
            return visibleRect.intersects(convert(rect, from: view))
        }
        guard let view = pictures[target.offset] else { return false }
        return visibleRect.intersects(view.frame)
    }

    // Use only geometry TextKit already has. Looking ahead must never force
    // layout through a long document or create offscreen views.
    func imageNearby(_ target: MarkdownStyle.Target) -> Bool {
        guard target.cell == nil, !mathMap.isHidden(target.offset),
              let layout = textLayoutManager, let manager = layout.textContentManager,
              let location = manager.location(manager.documentRange.location, offsetBy: mathMap.display(target.offset)),
              let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable else { return false }
        let origin = fragment.layoutFragmentFrame.origin
        let frame = fragment.frameForTextAttachment(at: location)
            .offsetBy(dx: origin.x + textContainerOrigin.x, dy: origin.y + textContainerOrigin.y)
        return visibleRect.insetBy(dx: 0, dy: -visibleRect.height).intersects(frame)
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
    func preservingPosition(changing offset: Int? = nil, _ update: () -> Void) {
        let selection = mathMap.source(selectedRange())
        let before = scrollOrigin
        let hit = before > 0 ? characterIndexForInsertion(at: CGPoint(x: textContainerOrigin.x + 1, y: before + 1)) : 0
        let anchor = hit == NSNotFound ? 0 : mathMap.source(hit)
        let y = before > 0 ? position(anchor, ensure: false) : nil
        update()
        // Replacing an offscreen attachment briefly drops its measured height
        // to a single line. Resolve just that edit before AppKit sees it.
        if let offset, measuredBlocks > 0, let layout = textLayoutManager,
           let manager = layout.textContentManager,
           let from = manager.location(manager.documentRange.location, offsetBy: mathMap.display(offset)),
           let to = manager.location(from, offsetBy: 1), let span = NSTextRange(location: from, end: to) {
            layout.ensureLayout(for: span)
            if measuredBlocks == model?.blocks.count { updateHeight(layout) }
        } else if offset == nil {
            estimate = nil
            measuredBlocks = 0
            layoutTime = 0
        }
        let target = mathMap.display(selection)
        if NSMaxRange(target) <= (textStorage?.length ?? 0), selectedRange() != target { setSelectedRange(target) }
        if let y, let new = position(anchor, ensure: true), let clip = enclosingScrollView?.contentView {
            let next = max(0, before + new - y)
            if abs(next - clip.bounds.minY) >= 0.5 {
                clip.scroll(to: NSPoint(x: 0, y: next))
                enclosingScrollView?.reflectScrolledClipView(clip)
            }
        }
        reader?.schedule()
    }
}
