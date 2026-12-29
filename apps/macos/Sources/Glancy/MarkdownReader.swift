import AppKit
import ReaderCore

private let destinationKey = NSAttributedString.Key("GlancyDestination")

extension NSMutableAttributedString {
    func addMarkdownLink(_ destination: String, in range: NSRange) {
        // Only an inert fragment reaches AppKit's link previews and contextual actions.
        addAttributes([.link: "#glancy-\(range.location)", destinationKey: destination,
                       .foregroundColor: MarkdownStyle.link], range: range)
    }
}

class LinkedText: NSTextView {
    // AppKit also schedules substitutions in read-only text. Do not start
    // the spell checker for edits that cannot be applied. Preserve explicit
    // spelling, grammar, links and all other checks.
    override func checkText(in range: NSRange, types checkingTypes: NSTextCheckingTypes,
                            options: [NSSpellChecker.OptionKey: Any] = [:]) {
        let editing: NSTextCheckingResult.CheckingType = [.quote, .dash, .replacement, .correction]
        if !isEditable, checkingTypes != 0, checkingTypes & ~editing.rawValue == 0 {
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("readOnlyCheck", -1, Double(checkingTypes))
            #endif
            return
        }
        super.checkText(in: range, types: checkingTypes, options: options)
    }

    lazy var linkLines = MarkdownLinkLines(self)
    var table: TableLayout?
    var marks: [NSRange] = []
    var currentMark: NSRange?
    var markView: MarkView?
    var htmlPopover: NSPopover?
    private(set) var automaticSelection = false
    var hasExplicitSelection: Bool { !automaticSelection && selectedRange().length > 0 }
    var overlaysSelection: Bool { false }

    func markBackground(at y: CGFloat) -> NSColor { MarkdownStyle.paper }

    func selectHit(_ range: NSRange) {
        setSelectedRange(range)
        automaticSelection = true
    }

    override func mouseDown(with event: NSEvent) {
        if !handleImageChoice(event) { super.mouseDown(with: event) }
    }

    override func draw(_ rect: NSRect) {
        super.draw(rect)
        syncHighlights()
    }

    override func setSelectedRange(_ range: NSRange, affinity: NSSelectionAffinity, stillSelecting flag: Bool) {
        super.setSelectedRange(range, affinity: affinity, stillSelecting: flag)
        selectionChanged()
    }

    // Keyboard extension can update the TextKit selection without calling
    // setSelectedRange. Repaint the overlap even when no glyphs changed.
    @objc private func selectionChanged() {
        automaticSelection = false
        linkLines.updateFocus()
        if table != nil { setNeedsDisplay(visibleRect) }
        if overlaysSelection { syncHighlights() } else { markView?.needsDisplay = true }
    }

    override func drawBackground(in rect: NSRect) {
        super.drawBackground(in: rect)
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("decorations", timing) }
        #endif
        let body = self as? ReadingText
        let drawing = body?.decorationRange(in: rect)
        body?.drawMarkdownDecorations(in: rect, drawing: drawing)
        linkLines.draw(in: rect, drawing: drawing)
    }

    func configureReadingText() {
        NotificationCenter.default.addObserver(self, selector: #selector(selectionChanged),
            name: NSTextView.didChangeSelectionNotification, object: self)
        configureSelection()
        // Keep the stored link colour, which may be adjusted for an HTML fill.
        linkTextAttributes = [.underlineStyle: 0]
        if self is ReadingText {
            addTrackingArea(NSTrackingArea(rect: .zero, options: [.activeInKeyWindow, .inVisibleRect,
                .cursorUpdate, .mouseMoved, .mouseEnteredAndExited], owner: self, userInfo: nil))
        }
    }

    // NSTextView normally installs an I-beam for the entire view, including
    // its margins and descendants. Use the visible reader's single hit test.
    override func resetCursorRects() {}
    override func cursorUpdate(with event: NSEvent) { updatePointer(event) }
    override func mouseMoved(with event: NSEvent) { updatePointer(event) }
    override func mouseEntered(with event: NSEvent) { updatePointer(event) }

    private func updatePointer(_ event: NSEvent) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("pointerMove", timing) }
        #endif
        let reader = window?.windowController as? ReaderWindow
        reader?.markdown?.text.updatePointer(at: event.locationInWindow)
    }

    fileprivate func cursorForText(at point: NSPoint) -> NSCursor {
        guard let storage = textStorage, let window else { return .arrow }
        var local = convert(point, from: nil)
        if let (overlay, width) = linkLines.pinnedColumn?(), width > 0 {
            let pinned = overlay.convert(point, from: nil)
            if pinned.x < width { local = pinned }
        }
        if let text = self as? ReadingText,
           text.reader?.disclosures?.buttons.values.contains(where: { $0.summaryFrame.contains(local) }) == true {
            return .arrow
        }
        let index = characterIndexForInsertion(at: local)
        if let action = imageAction(at: local, caret: index) {
            if case .link = action { return .pointingHand }
            return .arrow
        }
        // The insertion point alone also snaps to nearby blank space. Check
        // both sides against their actual grapheme rects (including pinned cells).
        let source = storage.string as NSString
        for i in [index, index - 1] where i >= 0 && i < source.length {
            guard storage.attribute(.attachment, at: i, effectiveRange: nil) == nil,
                  source.character(at: i) != 10 else { continue }
            let range = source.rangeOfComposedCharacterSequence(at: i)
            if let table {
                guard let line = table.line(at: local), line.frame.contains(local),
                      NSIntersectionRange(line.range, range).length > 0,
                      line.rect(for: range, glyphs: line.shape(in: table.text)).contains(local) else { continue }
            } else {
                let rect = firstRect(forCharacterRange: range, actualRange: nil)
                guard window.convertFromScreen(rect).contains(point) else { continue }
            }
            return storage.attribute(.link, at: i, effectiveRange: nil) == nil ? .iBeam : .pointingHand
        }
        return .arrow
    }

    func invalidateVisibleInk() {
        // A same-theme contrast change can reuse already coloured glyph fragments.
        guard let storage = textStorage, let layout = textLayoutManager, let manager = layout.textContentManager,
              let viewport = layout.textViewportLayoutController.viewportRange else { return }
        let start = manager.offset(from: manager.documentRange.location, to: viewport.location)
        let end = manager.offset(from: manager.documentRange.location, to: viewport.endLocation)
        guard start >= 0, start < end, end <= storage.length else { return }
        let span = NSRange(location: start, length: end - start)
        var affected: NSRange?
        storage.enumerateAttribute(MarkdownStyle.adaptiveInk, in: span) { value, run, _ in
            if value != nil { affected = affected.map { NSUnionRange($0, run) } ?? run }
        }
        if let affected {
            storage.edited(.editedAttributes, range: affected, changeInLength: 0)
            // Background drawing also needs the newly materialized fragments.
            layout.textViewportLayoutController.layoutViewport()
            setNeedsDisplay(visibleRect)
        }
    }

    override func clicked(onLink link: Any, at charIndex: Int) {
        guard let storage = textStorage, charIndex >= 0, charIndex < storage.length,
              let target = storage.attribute(destinationKey, at: charIndex, effectiveRange: nil) as? String,
              let reader = window?.windowController as? ReaderWindow else { return }
        // Let AppKit finish mouse tracking before changing the front window.
        RunLoop.main.perform(inModes: [.default]) { [weak reader, revision = reader.session.revision] in
            guard let reader, reader.session.revision == revision else { return }
            reader.follow(MarkdownLink(target))
        }
    }
}

// A live horizontal offset belongs to the page. Don't let the clip follow
// the document view and cancel that offset. Nested tables scroll separately.
private final class ReadingClip: NSClipView {
    // Extra drawing coverage during a drag is not scrollable content.
    override var documentRect: NSRect {
        var rect = super.documentRect
        if let text = documentView as? ReadingText, let height = text.liveDocumentHeight {
            // The cached document rect can refer to the previous frame.
            // Only expose what the current drawing view actually backs.
            rect.size.height = min(text.frame.height, max(bounds.maxY, height))
        }
        return rect
    }

    override func constrainBoundsRect(_ proposed: NSRect) -> NSRect {
        var rect = super.constrainBoundsRect(proposed)
        rect.origin.x = 0
        return rect
    }
}

final class ReadingText: LinkedText {
    weak var reader: MarkdownReader?
    var style = MarkdownStyle(ReadingPreferences.layout) {
        didSet {
            lastReflow = nil
            discardColumn()
        }
    }
    private var resizeAnchor: ReadingDocument.Anchor?
    // Rewrapping invalidates every fragment above the viewport, even if
    // the user returns to the original width. Share the content storage
    // and keep at most one previous column during consecutive edge drags.
    private struct Column {
        let layout: NSTextLayoutManager
        let height: CGFloat
        let geometry: MarkdownGeometry?
        let viewport: NSTextRange?
        let inset: CGFloat
    }
    private var savedColumn: Column?
    private var originalHeight: CGFloat? {
        guard let savedColumn, savedColumn.layout === textLayoutManager else { return nil }
        return savedColumn.height
    }

    fileprivate func discardColumn() {
        guard let layout = savedColumn?.layout else { return }
        setPrefixOffset(0)
        savedColumn = nil
        liveMinimum?.estimate = nil
        if layout !== textLayoutManager { layout.textContentManager?.removeTextLayoutManager(layout) }
    }

    private func chooseLayout(width: CGFloat) {
        guard let savedColumn, let layout = textLayoutManager, let content = layout.textContentManager,
              let container = textContainer else { return }
        let next: NSTextLayoutManager
        let returning = layout !== savedColumn.layout
        if returning {
            guard savedColumn.layout.textContainer?.size.width == width else { return }
            next = savedColumn.layout
        } else {
            savedColumn.geometry?.pause()
            next = NSTextLayoutManager()
            let other = NSTextContainer(size: NSSize(width: width, height: container.size.height))
            other.widthTracksTextView = false
            other.lineFragmentPadding = 0
            next.textContainer = other
            content.addTextLayoutManager(next)
        }
        next.textSelections = layout.textSelections
        container.textView = nil
        content.primaryTextLayoutManager = next
        next.textContainer?.textView = self
        if returning {
            setPrefixOffset(0)
            content.removeTextLayoutManager(layout)
        }
        #if GLANCY_BENCH
        ScrollProbe.active?.note(returning ? "recovered" : "retained", nil, width)
        #endif
    }

    private var liveMinimum: (height: CGFloat, column: CGFloat, proposed: CGFloat?, estimate: CGFloat?)?
    fileprivate var liveDocumentHeight: CGFloat? { originalHeight ?? liveMinimum?.estimate ?? liveMinimum?.proposed }

    // TextKit's temporary column may estimate the unseen prefix and suffix
    // at very different scales. Keep the actual rewrapped span and estimate
    // only the tail beyond the last fragment laid out in both columns.
    fileprivate func estimateColumnHeight(at anchor: NSTextLocation) {
        var offset: CGFloat = 0
        defer { setPrefixOffset(offset) }
        let live = liveMinimum != nil
        guard live || reader?.geometry?.waitingForTop == true,
              resizeAnchor != nil, let savedColumn,
              let layout = textLayoutManager, layout !== savedColumn.layout,
              let manager = layout.textContentManager, manager === savedColumn.layout.textContentManager,
              let current = layout.textViewportLayoutController.viewportRange,
              let previous = savedColumn.viewport,
              anchor.compare(previous.location) != .orderedAscending else { return }
        // If either column already sees the last fragment, use its native
        // end constraint. Never ask TextKit to lay out a missing fragment.
        let end = manager.documentRange.endLocation
        let commonEnd = current.endLocation.compare(previous.endLocation) == .orderedAscending
            ? current.endLocation : previous.endLocation
        guard current.endLocation.compare(end) == .orderedAscending,
              previous.endLocation.compare(end) == .orderedAscending,
              anchor.compare(commonEnd) == .orderedAscending,
              let last = manager.location(commonEnd, offsetBy: -1) else { return }

        func span(in column: NSTextLayoutManager) -> (head: CGFloat, bottom: CGFloat)? {
            guard let first = column.textLayoutFragment(for: anchor), first.state == .layoutAvailable,
                  let final = column.textLayoutFragment(for: last), final.state == .layoutAvailable else { return nil }
            return (first.layoutFragmentFrame.minY, final.layoutFragmentFrame.maxY)
        }
        // A short prefix is not a useful scale reference.
        guard let old = span(in: savedColumn.layout), old.head >= visibleRect.height, old.head > 0,
              let new = span(in: layout), new.head > 0 else { return }
        let tail = savedColumn.height - savedColumn.inset - old.bottom
        // A temporary prefix can grow or shrink by several screens.
        // Keep the line within the original drawing area in either case,
        // retaining the real rewrapped distance to the common fragment.
        let missing = old.head - new.head
        let correction = live && abs(missing) > visibleRect.height ? missing : 0
        let scale = (new.head + correction) / old.head
        let height = super.textContainerOrigin.y + correction + new.bottom + tail * scale
        guard tail > 0, height.isFinite else { return }
        if live {
            liveMinimum?.estimate = height
            offset = correction
        } else if missing > visibleRect.height, let reader {
            reader.geometry?.reserveTail(to: height, in: reader)
        }
    }

    // Translate the text and clip together. The offset belongs only to the
    // live column and must be gone before normal scrolling or measurement.
    private var prefixOffset: CGFloat = 0

    override var textContainerOrigin: NSPoint {
        let origin = super.textContainerOrigin
        return NSPoint(x: origin.x, y: origin.y + prefixOffset)
    }

    private func setPrefixOffset(_ offset: CGFloat) {
        if offset > 0, let height = liveMinimum?.estimate, height > frame.height {
            // This is backing coverage, not a new proposal from TextKit.
            super.setFrameSize(NSSize(width: frame.width, height: ceil(height)))
        }
        guard offset != prefixOffset, let reader else { return }
        let y = reader.view.contentView.bounds.minY + offset - prefixOffset
        prefixOffset = offset
        invalidateTextContainerOrigin()
        reader.scroll(y: y)
    }

    private enum LiveAlignment { case none, beforeLayout, afterLayout }
    private var liveAlignment = LiveAlignment.none
    private var reflectingLiveRange = false
    fileprivate var headingCheck: DispatchWorkItem?
    private var followResizeMatch = false
    private var lastReflow: (anchor: ReadingDocument.Anchor, width: CGFloat, y: CGFloat)?
    var mathMap = MathProjection()
    var mathPopover: NSPopover?
    weak var focusedFormula: InlineMath? { didSet { setNeedsDisplay(visibleRect) } }

    override func menu(for event: NSEvent) -> NSMenu? {
        let point = convert(event.locationInWindow, from: nil)
        let menu = formulaMenu(at: point) ?? super.menu(for: event)
        guard let model else { return menu }
        let caret = characterIndexForInsertion(at: point)
        for i in [caret, caret - 1] where i >= 0 && i < (textStorage?.length ?? 0) {
            let offset = mathMap.source(i)
            guard let index = model.index(at: offset) else { continue }
            let block = model.blocks[index]
            if let raw = block.html?.original(at: offset - block.range.location) {
                return htmlMenu(menu, raw: raw, point: point)
            }
        }
        return menu
    }

    override func mouseDown(with event: NSEvent) {
        if let buttons = reader?.disclosures?.buttons, !buttons.isEmpty {
            let point = convert(event.locationInWindow, from: nil)
            if let button = buttons.values.first(where: { $0.summaryFrame.contains(point) }) {
                button.toggle()
                return
            }
        }
        super.mouseDown(with: event)
    }

    override func resignFirstResponder() -> Bool {
        focusedFormula = nil
        return super.resignFirstResponder()
    }
    private(set) var hasLines = false
    var lines: [Int: NSView] = [:]
    var taskElements: [Int: NSAccessibilityElement] = [:]

    override func accessibilityChildren() -> [Any]? {
        (super.accessibilityChildren() ?? []) + accessibleTaskBoxes()
    }

    private var document: ReadingDocument?
    var model: ReadingDocument? {
        get { document }
        set {
            document = newValue
            discardColumn()
            lastReflow = nil
            taskElements.removeAll()
            for line in lines.values { line.removeFromSuperview() }
            lines.removeAll()
            hasLines = model?.blocks.contains { $0.kind == .quote } ?? false
            resizeAnchor = nil
            liveAlignment = .none
            liveMinimum = nil
            for block in embedded where !block.spans.isEmpty && !mathMap.isHidden(block.range.location) {
                let value = textStorage?.attribute(.attachment, at: mathMap.display(block.range.location), effectiveRange: nil)
                (value as? BlockAttachment)?.releaseImages()
            }
            for item in mounted.values {
                (item.textAttachment as? BlockAttachment)?.unmount()
                item.view?.removeFromSuperview()
            }
            mounted.removeAll()
            sparePanel = nil
            htmlPopover?.close()
            htmlPopover = nil
            mathPopover?.close()
            mathPopover = nil
            focusedFormula = nil
            mathMap = MathProjection()
            embedded = model?.blocks.filter { $0.embedded } ?? []
        }
    }
    fileprivate func moveContent(to updated: ReadingDocument, folds: [NSRange], move: (Int) -> Int) {
        document = updated
        embedded = updated.blocks.filter(\.embedded)
        mounted = Dictionary(uniqueKeysWithValues: mounted.map { (move($0.key), $0.value) })
        for item in mathMap.items { item.run.range.location = move(item.run.range.location) }
        mathMap.fold(folds)
        discardColumn()
        lastReflow = nil
        for line in lines.values { line.removeFromSuperview() }
        lines.removeAll()
        taskElements.removeAll()
    }

    func refreshLanguage() {
        for provider in mounted.values {
            (provider.textAttachment as? BlockAttachment)?.refreshLanguage()
        }
        sparePanel?.refreshLanguage()
        for item in mathMap.items {
            item.image?.accessibilityDescription = L10n.format("math.label", item.run.request.tex)
        }
        if let state = reader?.disclosures {
            for (index, button) in state.buttons { button.update(state.expanded(index), refreshing: true) }
        }
        taskElements.removeAll()
    }

    var blockControls: [NSView] {
        let arrows = reader?.disclosures?.buttons.sorted { $0.key < $1.key }.map { $0.value as NSView } ?? []
        return arrows + mounted.keys.sorted().flatMap { offset -> [NSView] in
            guard let item = mounted[offset]?.textAttachment as? BlockAttachment else { return [] }
            if let controls = item.mathControls, !controls.visibleRect.isEmpty { return controls.tabOrder }
            guard let panel = item.diagramView, !panel.visibleRect.isEmpty else { return [] }
            return panel.tabOrder
        }
    }

    fileprivate private(set) var embedded: [Block] = []
    var embeddedCount: Int { embedded.count }
    private var mounted: [Int: BlockProvider] = [:]
    // A single empty panel can be rebound to the next diagram. Never keep
    // a detached drawing, text view, scroll view or source alive for reuse.
    private(set) var sparePanel: DiagramView?

    // Use the existing spare slot. Leave the canvas unbound and outside
    // the view hierarchy until an actual provider requests it.
    func preparePanel() {
        guard sparePanel == nil, !mounted.values.contains(where: {
            ($0.textAttachment as? BlockAttachment)?.diagram != nil
        }) else { return }
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("panelAhead", timing) }
        #endif
        sparePanel = DiagramView(DiagramZoom())
    }

    var hasVisibleTable: Bool {
        mounted.values.contains { provider in
            (provider.textAttachment as? BlockAttachment)?.block.kind == .table &&
                provider.view?.frame.intersects(visibleRect) == true
        }
    }

    func tableAnchor(in model: ReadingDocument, fraction: Double) -> ReadingDocument.Anchor? {
        let top = visibleRect.minY
        let probe = top + 27
        for (offset, provider) in mounted {
            guard let frame = provider.view?.frame, frame.minY <= probe, frame.maxY > probe,
                  let table = (provider.textAttachment as? BlockAttachment)?.metrics.table,
                  let index = model.index(at: offset) else { continue }
            let anchor = table.anchor(at: probe - frame.minY)
            return model.anchor(at: index, localOffset: anchor.offset,
                                viewportOffset: frame.minY + anchor.y - top, fraction: fraction)
        }
        return nil
    }

    // Between consecutive resizes TextKit hit testing can report a distant
    // fragment even though the same line is still at the top of the clip.
    // Reuse that line only while the rendered width and scroll origin match.
    private var unchangedAnchor: ReadingDocument.Anchor? {
        guard let lastReflow, lastReflow.width == frame.width,
              abs(lastReflow.y - visibleRect.minY) <= 0.5 else { return nil }
        return lastReflow.anchor
    }

    private func anchorForResize(live: Bool = false) -> ReadingDocument.Anchor? {
        unchangedAnchor ?? reader?.captureAnchor(forResize: live)
    }

    func beginResize(live: Bool = false) {
        resizeAnchor = anchorForResize(live: live)
        followResizeMatch = reader?.matchIsVisible == true
    }

    override func viewWillStartLiveResize() {
        beginResize(live: true)
        if let anchor = resizeAnchor, anchor.fraction > 0, reader?.headingIndex == nil, !followResizeMatch,
           let width = textContainer?.containerSize.width {
            // On a second grip TextKit can shorten the temporary column
            // before the first rewrap. Retain the already backed area up to
            // the original height, independently of the scrollable extent.
            let covered = savedColumn.map { min(frame.height, $0.height) } ?? 0
            liveMinimum = (max(visibleRect.maxY, covered), width, nil, nil)
            if savedColumn == nil, let layout = textLayoutManager {
                savedColumn = Column(layout: layout, height: frame.height, geometry: reader?.geometry,
                                     viewport: layout.textViewportLayoutController.viewportRange,
                                     inset: textContainerOrigin.y)
            }
        } else { discardColumn() }
        #if GLANCY_BENCH
        if let trace = ScrollProbe.active {
            trace.note("dragBegin", nil, visibleRect.minY)
            trace.stages?.record("dragAnchor", resizeAnchor?.index ?? -1, resizeAnchor?.viewportOffset ?? 0)
        }
        #endif
        super.viewWillStartLiveResize()
    }

    override func viewDidEndLiveResize() {
        #if GLANCY_BENCH
        // dragEnd measures the aligned position, before column cleanup.
        let finish = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("resizeFinish", finish) }
        #endif
        // NSTextView can snap to a line on mouse-up. Preserve the actual
        // scroll position. Full-screen animation can crop visibleRect.
        setPrefixOffset(0)
        let y = reader?.view.contentView.bounds.minY
        let offset = frame.minX
        if offset != 0 {
            // Restore the full-width hit area without moving the column.
            setFrameOrigin(.zero)
            textContainerInset.width += offset
        }
        super.viewDidEndLiveResize()
        if liveMinimum != nil, resizeAnchor == nil {
            // Flush TextKit's pending reveal before handing the clip back.
            textLayoutManager?.textViewportLayoutController.layoutViewport()
        }
        let coverage = liveMinimum
        liveMinimum = nil
        liveAlignment = .none
        if let coverage, let reader {
            if let originalHeight {
                reader.geometry = savedColumn?.geometry
                setFrameSize(NSSize(width: frame.width, height: originalHeight))
            } else {
                finishLiveHeight(coverage.proposed, in: reader)
                reader.prepareGeometry(afterDrag: true)
                reader.geometry?.reserveAfterDrag(through: resizeAnchor?.index, in: reader)
            }
        }
        if coverage != nil, let reader, let anchor = resizeAnchor, let model {
            // AppKit can snap to a different wrapped line on mouse-up.
            // Finish synchronously, before a wheel event can take over.
            reader.view.layoutSubtreeIfNeeded()
            reader.placeLive(anchor, block: model.blocks[anchor.index])
            if visibleRect.minY > 0 { lastReflow = (anchor, frame.width, visibleRect.minY) }
        } else if followResizeMatch, let reader, !reader.hasAttachmentMatch, reader.headingIndex == nil,
                  let anchor = resizeAnchor, anchor.fraction > 0, let model {
            // The last rewrap can move a visible body hit after its reveal.
            // Recheck once at mouse-up, keeping the match in view if it moved offscreen.
            reader.position(model.blocks[anchor.index], localOffset: anchor.localOffset,
                            viewportOffset: anchor.viewportOffset, verifyPosition: true)
            if !reader.matchIsVisible { reader.revealMatch() }
        } else if let reader, let y, abs(reader.view.contentView.bounds.minY - y) > 0.5 {
            reader.scroll(y: y)
        }
        endResize()
        #if GLANCY_BENCH
        ScrollProbe.active?.note("dragEnd", nil, visibleRect.minY)
        #endif
        if originalHeight != nil { savedColumn = nil }
        else {
            if coverage == nil { reader?.prepareGeometry(afterDrag: true) }
            if let reader, reader.view.contentView.bounds.minY > 1 {
                reader.geometry?.waitForTop(in: reader, includePrefix: coverage != nil)
            }
            if lastReflow == nil { discardColumn() }
        }
        if let reader { reader.geometry?.schedule(in: reader) }
    }

    func endResize() {
        // NSTextView may align the first line to the clip edge, discarding
        // the document inset even when no reflow was needed.
        if resizeAnchor?.fraction == 0, visibleRect.minY > 0, visibleRect.minY <= textContainerOrigin.y + 0.5 {
            reader?.backToTop()
        }
        resizeAnchor = nil
        if reader?.headingIndex != nil { checkHeadingAfterResize() }
    }

    // TextKit can revise preceding fragment heights during the next layout.
    // Finish that pass before rechecking the target, outside layout() itself.
    private func checkHeadingAfterResize() {
        guard headingCheck == nil else { return }
        let check = DispatchWorkItem { [weak self] in
            guard let self else { return }
            self.headingCheck = nil
            guard let reader = self.reader, self.window != nil,
                  self.resizeAnchor == nil, !self.inLiveResize else { return }
            reader.view.layoutSubtreeIfNeeded()
            reader.checkRewrappedHeading()
        }
        headingCheck = check
        DispatchQueue.main.async(execute: check)
    }

    // TextKit may shorten the backing area a layout ahead of the glyphs.
    // Keep the visible prefix covered during a drag, allowing for narrower
    // lines. This temporary extent never enters the measured height cache.
    private func coveringResize(_ proposed: NSSize, column: CGFloat?) -> NSSize {
        guard let liveMinimum, let column, column > 0 else { return proposed }
        if let originalHeight { return NSSize(width: proposed.width, height: originalHeight) }
        let height = liveMinimum.height * max(1, liveMinimum.column / column)
        let extent = prefixOffset > 0 ? liveMinimum.estimate ?? 0 : 0
        return NSSize(width: proposed.width, height: max(proposed.height, height, extent))
    }

    // Return to TextKit's own proposal for this column. Only an actual
    // final fragment permits clamping the anchor against the document end.
    private func finishLiveHeight(_ proposed: CGFloat?, in reader: MarkdownReader) {
        var height = proposed
        if let layout = textLayoutManager, let manager = layout.textContentManager,
           let range = layout.textViewportLayoutController.viewportRange, !range.isEmpty,
           manager.offset(from: range.endLocation, to: manager.documentRange.endLocation) == 0 {
            let body = layout.usageBoundsForTextContainer.height
            if body > 0 { height = reader.documentHeight(body) }
        } else if let proposed, proposed < visibleRect.maxY {
            return
        }
        if let height, height.isFinite, height != frame.height {
            setFrameSize(NSSize(width: frame.width, height: height))
        }
    }

    override func setFrameSize(_ newSize: NSSize) {
        guard newSize.width != frame.width, let container = textContainer, let reader else {
            #if GLANCY_BENCH
            if frame.height != newSize.height { ScrollProbe.active?.note("proposed", nil, newSize.height) }
            #endif
            var size = newSize
            // A transient empty viewport after mouse-up can otherwise
            // clamp the clip to zero before the first user input.
            if let reader, reader.geometry?.waitingForTop == true, visibleRect.minY > 1,
               newSize.height <= reader.view.contentSize.height {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("emptyProposal", nil, frame.height)
                #endif
                size.height = frame.height
            }
            if let reader, let provisional = reader.geometry?.provisionalHeight {
                // A known measurement for this width supersedes TextKit's
                // transient estimate from the outgoing column in either direction.
                if let width = textContainer?.containerSize.width, reader.height(for: width) != nil {
                    size.height = max(reader.view.contentSize.height, provisional)
                } else {
                    size.height = max(size.height, provisional)
                }
            }
            if liveMinimum != nil, size.height > visibleRect.height { liveMinimum?.proposed = size.height }
            size = coveringResize(size, column: textContainer?.containerSize.width)
            #if GLANCY_BENCH
            if frame.height != size.height { ScrollProbe.active?.note("height", nil, size.height) }
            #endif
            super.setFrameSize(size)
            return
        }
        // The document view tracks the clip (already excluding any scroller).
        // Only the container wraps. Moving a capped column needs no new line layout.
        let windowWidth = window?.frame.width ?? newSize.width
        let width = style.columnWidth(available: newSize.width, windowWidth: windowWidth)
        let wrap = width != container.containerSize.width
        #if GLANCY_BENCH
        let sizing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note(wrap ? "rewrap" : "inset", sizing, width) }
        let start = resizeSamples == nil ? nil : DispatchTime.now().uptimeNanoseconds
        defer {
            if let start, (resizeSamples?.count ?? 0) < 2048 {
                let elapsed = DispatchTime.now().uptimeNanoseconds - start
                resizeSamples?.append([Double(start) / 1e6, Double(elapsed) / 1e6,
                                       Double(newSize.width), wrap ? 1 : 0, inLiveResize ? 1 : 0])
            }
        }
        #endif
        // During live resize, moving only the inset can leave the cached
        // glyphs behind or clip their trailing edge at the old view width.
        // Keep all ink and subviews in one coordinate space and move it.
        let margin = (newSize.width - width) / 2
        let offset = inLiveResize ? max(0, margin - style.sideMargin(windowWidth: windowWidth)) : 0
        let inset = NSSize(width: margin - offset, height: windowWidth < 460 ? 17 : 26)
        // Across 460 pt the top inset can change even at the same wrap width.
        let reposition = wrap || inset.height != textContainerInset.height
        // Toggling the dock rewraps the text. A selected heading may be
        // well below the ordinary top-line anchor at the end of a document.
        let heading = reposition ? reader.headingIndex : nil
        let anchor = reposition && heading == nil ? resizeAnchor ?? anchorForResize() : nil
        let follow = reposition && heading == nil && (resizeAnchor == nil ? reader.matchIsVisible : followResizeMatch)
        if reposition && !inLiveResize {
            // AppKit can deliver the last width after viewDidEndLiveResize.
            // Only the temporary column rewraps. Keep the original while
            // the same line is still in place and no other target took over.
            if savedColumn != nil, wrap, resizeAnchor == nil, heading == nil, !follow,
               unchangedAnchor != nil, savedColumn?.layout.textContainer?.size.width != width {
                // Bounds changes during position() belong to this reflow.
                lastReflow = nil
            } else { discardColumn() }
        }
        let hadCommonSpan = liveMinimum?.estimate != nil
        if wrap, liveMinimum != nil, inLiveResize { chooseLayout(width: width) }
        if reposition {
            reader.geometry = nil
            liveMinimum?.proposed = nil
            liveMinimum?.estimate = nil
            liveAlignment = .none
        }
        super.setFrameSize(coveringResize(newSize, column: width))
        if frame.minX != offset { setFrameOrigin(NSPoint(x: offset, y: 0)) }
        let insetChanged = inset != textContainerInset
        if insetChanged { textContainerInset = inset }
        if wrap { textContainer?.containerSize.width = width }
        if reposition {
            reader.prepareGeometry()
            if let index = heading ?? anchor?.index, index > 0, resizeAnchor == nil {
                reader.geometry?.measurePrefix(through: index, in: reader)
                #if GLANCY_BENCH
                ScrollProbe.active?.note("anchorIndex", nil, Double(index))
                ScrollProbe.active?.note("anchorY", nil, anchor?.viewportOffset ?? 0)
                #endif
            }
            if let heading, let model {
                reader.position(model.blocks[heading], verifyPosition: true)
                if resizeAnchor == nil, !inLiveResize { checkHeadingAfterResize() }
            } else if let anchor, let model {
                if anchor.fraction == 0 { reader.backToTop() }
                else if liveMinimum != nil, resizeAnchor != nil {
                    // A new column may already have a viewport that misses
                    // the anchor. Only reuse a previously aligned span.
                    liveAlignment = hadCommonSpan && originalHeight == nil ? .beforeLayout : .afterLayout
                    needsLayout = true
                } else {
                    // A rewrap can clamp the anchor to a temporary bottom.
                    // Verify it before revealMatch measures a still-mounted
                    // hit against an empty or outdated viewport.
                    reader.position(model.blocks[anchor.index], localOffset: anchor.localOffset,
                                    viewportOffset: anchor.viewportOffset,
                                    verifyPosition: follow && reader.hasAttachmentMatch)
                }
            }
            lastReflow = nil
            if follow { reader.revealMatch() }
            else if !inLiveResize, let anchor, visibleRect.minY > 0, visibleRect.maxY < frame.height {
                lastReflow = (anchor, frame.width, visibleRect.minY)
            }
            if !inLiveResize, lastReflow == nil { discardColumn() }
        }
        // Reuse fragments when entering the fixed inset. After reflow TextKit
        // occasionally leaves an empty viewport at a scrolled anchor.
        if inLiveResize, let viewport = textLayoutManager?.textViewportLayoutController,
           wrap ? viewport.viewportRange?.isEmpty != false : insetChanged {
            viewport.layoutViewport()
        }
    }

    // Cached scrolling can move the clip without drawing any text. Coalesce
    // bounds changes and use the fragments after TextKit lays out the viewport.
    private var pointerUpdatePending = false

    // Tracking can answer the pending clip notification in the same turn.
    // Any intervening geometry change requires a new hit test.
    private var trackedPoint: (location: NSPoint, cursor: NSCursor)?

    func schedulePointerUpdate() {
        trackedPoint = nil
        guard !pointerUpdatePending, window?.isKeyWindow == true else { return }
        pointerUpdatePending = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            let tracked = self.trackedPoint
            self.trackedPoint = nil
            self.pointerUpdatePending = false
            guard let window = self.window, NSEvent.pressedMouseButtons == 0 else { return }
            let point = window.mouseLocationOutsideOfEventStream
            if let tracked, tracked.location == point, tracked.cursor == NSCursor.current { return }
            self.updatePointer(at: point)
        }
    }

    func updatePointer(at point: NSPoint) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("pointer", timing) }
        #endif
        guard let window, window.isKeyWindow, window.attachedSheet == nil,
              visibleRect.contains(convert(point, from: nil)), let hit = window.contentView?.hitTest(point),
              hit === self || hit.isDescendant(of: self) else { return }
        let cursor: NSCursor
        if let canvas = hit as? DiagramCanvas { cursor = canvas.canvasCursor }
        else if let text = hit as? LinkedText { cursor = text.cursorForText(at: point) }
        else { cursor = .arrow }
        cursor.set()
        if pointerUpdatePending { trackedPoint = (point, cursor) }
    }

    fileprivate func cancelLiveAnchor() {
        guard inLiveResize else { return }
        #if GLANCY_BENCH
        if let resizeAnchor { ScrollProbe.active?.note("cancelResize", nil, Double(resizeAnchor.index)) }
        #endif
        setPrefixOffset(0)
        liveMinimum?.estimate = nil
        resizeAnchor = nil
        liveAlignment = .none
    }

    // AppKit may scroll the clip directly without a wheel event in sendEvent.
    @objc fileprivate func beginLiveScroll() {
        if !inLiveResize { discardColumn() }
        reader?.cancelHeading()
    }

    private var liveScrollY: CGFloat?
    private var aligningScroll = false

    @objc fileprivate func didScroll() {
        liveScrollY = reader?.view.contentView.bounds.minY
    }

    @objc fileprivate func viewportChanged() {
        #if GLANCY_BENCH
        ScrollProbe.active?.live?.snapshot(reader)
        #endif
        if savedColumn != nil, !inLiveResize, let lastReflow,
           abs(lastReflow.y - visibleRect.minY) > 0.5 { discardColumn() }
        if let reader { reader.geometry?.scrolled(in: reader, aligning: aligningScroll) }
        schedulePointerUpdate()
        if hasLines || markView != nil || !embedded.isEmpty || reader?.disclosures != nil { needsLayout = true }
        reader?.math?.schedule()
        reader?.imageBatch?.viewportChanged()
    }

    @objc func updateColorContrast() {
        invalidateVisibleInk()
        for provider in mounted.values {
            (provider.textAttachment as? BlockAttachment)?.updateTableContrast()
        }
    }

    // After a distant jump, TextKit can replace estimates above the clip
    // while laying out an upward step. Walk back from the last known fragment
    // only through the strip the user actually exposed, before origins move.
    private func exposedTop() -> (NSTextLocation, CGFloat)? {
        defer { liveScrollY = nil }
        guard let liveScrollY, !inLiveResize, !aligningScroll, let reader,
              liveScrollY == reader.view.contentView.bounds.minY, liveScrollY > 0,
              reader.headingIndex == nil, let layout = textLayoutManager else { return nil }
        let viewport = layout.textViewportLayoutController
        let top = liveScrollY - textContainerOrigin.y
        let delta = viewport.viewportBounds.minY - top
        guard delta > 0, delta < visibleRect.height, let range = viewport.viewportRange, !range.isEmpty,
              let first = layout.textLayoutFragment(for: range.location), first.state == .layoutAvailable else { return nil }
        var remaining = first.layoutFragmentFrame.minY - top
        guard remaining > 0 else { return nil }
        var start = range.location
        layout.enumerateTextLayoutFragments(from: start, options: [.reverse, .ensuresLayout]) { fragment in
            start = fragment.rangeInElement.location
            remaining -= fragment.layoutFragmentFrame.height
            return remaining > 0
        }
        return (start, remaining)
    }

    // Finish the same layout transaction before mounting attachments or
    // painting. An intervening tall fragment can refine the origin again.
    fileprivate func alignTop(_ start: NSTextLocation, offset: CGFloat) {
        guard let layout = textLayoutManager, let view = reader?.view else { return }
        let clip = view.contentView
        aligningScroll = true
        defer { aligningScroll = false }
        for _ in 0..<3 {
            guard let fragment = layout.textLayoutFragment(for: start), fragment.state == .layoutAvailable else { break }
            let y = fragment.layoutFragmentFrame.minY + textContainerOrigin.y - offset
            guard abs(y - clip.bounds.minY) > 0.5, y >= 0, y + clip.bounds.height <= frame.height else { break }
            clip.setBoundsOrigin(NSPoint(x: 0, y: y))
            layout.textViewportLayoutController.layoutViewport()
            view.reflectScrolledClipView(clip)
        }
    }

    override func layout() {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        #endif
        let top = exposedTop()
        // While rewrapping the same temporary column, the clip still
        // describes the previous width. Resolve the reading line first
        // so AppKit doesn't lay out an unrelated part of the document.
        // A fresh or restored column still needs its native layout first.
        let continuing = liveAlignment == .beforeLayout
        if !continuing { super.layout() }
        let align = liveAlignment != .none
        if align, let reader, let anchor = resizeAnchor, let model {
            liveAlignment = .none
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("liveLayout", Int(frame.width), visibleRect.minY)
            #endif
            reader.placeLive(anchor, block: model.blocks[anchor.index])
        }
        if continuing { super.layout() }
        if let (start, offset) = top { alignTop(start, offset: offset) }
        #if GLANCY_BENCH
        ScrollProbe.active?.note("layout", timing)
        #endif
        if let reader { reader.geometry?.didLayout(in: reader) }
        syncAttachments()
        schedulePointerUpdate()
        if let markView, markView.frame != visibleRect { syncHighlights() }
        reader?.imageBatch?.viewportChanged()

        // scroll(y:) reflected the pre-layout range. A changed clip range
        // alone need not trigger AppKit's frame notification. Once the user
        // takes over, cancelLiveAnchor has already cleared resizeAnchor.
        if align, liveAlignment == .none, !reflectingLiveRange, resizeAnchor != nil,
           liveMinimum != nil, inLiveResize, let view = reader?.view {
            reflectingLiveRange = true
            view.reflectScrolledClipView(view.contentView)
            reflectingLiveRange = false
        }
    }

    // AppKit reserves attachment space on macOS 15 but can leave a generic
    // file icon there. Host provider views for the current viewport explicitly.
    func syncAttachments() {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("sync", timing) }
        #endif
        syncLines()
        reader?.math?.schedule()
        syncDisclosures()
        guard !embedded.isEmpty, let layout = textLayoutManager,
              let manager = layout.textContentManager, let storage = textStorage else { return }
        var visible = Set<Int>()
        #if GLANCY_BENCH
        var scans = 0
        defer { ScrollProbe.active?.note("scan", nil, Double(scans)) }
        #endif
        let start = manager.documentRange.location
        let region = visibleRect.insetBy(dx: 0, dy: -100)
        #if GLANCY_BENCH
        syncCount += 1
        syncY = visibleRect.minY
        #endif
        // The block array is ordered by logical offset, including ordinary tables and code.
        var candidates = embedded[...]
        // During a full-screen transition TextKit may publish an empty range
        // while the visible fragments are still laid out. Use their frames then.
        if let viewport = layout.textViewportLayoutController.viewportRange, !viewport.isEmpty {
            let lower = mathMap.source(manager.offset(from: start, to: viewport.location))
            let upper = mathMap.source(manager.offset(from: start, to: viewport.endLocation))
            func lowerBound(_ offset: Int) -> Int {
                var low = 0, high = embedded.count
                while low < high {
                    let mid = (low + high) / 2
                    if embedded[mid].range.location < offset { low = mid + 1 } else { high = mid }
                }
                return low
            }
            // A neighbouring attachment may still intersect the 100 pt margin
            // after rewrapping. Its actual fragment frame decides membership.
            let margin = reader?.math == nil && reader?.disclosures == nil ? 1 : 0
            let first = max(0, lowerBound(lower) - margin)
            let end = min(embedded.count, lowerBound(upper) + margin)
            candidates = embedded[first..<end]
        }
        for block in candidates {
            #if GLANCY_BENCH
            scans += 1
            #endif
            let offset = block.range.location
            if mathMap.isHidden(offset) { continue }
            let display = mathMap.display(offset)
            guard let location = manager.location(start, offsetBy: display),
                  let fragment = layout.textLayoutFragment(for: location),
                  fragment.state == .layoutAvailable,
                  let attachment = storage.attribute(.attachment, at: display, effectiveRange: nil) as? BlockAttachment
            else { continue }
            let origin = fragment.layoutFragmentFrame.origin
            let rect = fragment.frameForTextAttachment(at: location)
                .offsetBy(dx: origin.x + textContainerOrigin.x, dy: origin.y + textContainerOrigin.y)
            guard rect.intersects(region) else { continue }
            visible.insert(offset)
            #if GLANCY_BENCH
            let type: Double = attachment.diagram != nil ? 3 : attachment.math != nil ? 4 : block.kind == .table ? 1 : 2
            ScrollProbe.active?.live?.block(offset, type: type, rect: rect, visible: region.insetBy(dx: 0, dy: 100))
            if let stages = ScrollProbe.active?.stages {
                stages.record(rect.intersects(visibleRect) ? "visible" : "nearby", offset, rect.height)
            }
            #endif
            if mounted[offset] == nil {
                let provider = BlockProvider(textAttachment: attachment, parentView: self,
                                             textLayoutManager: layout, location: location)
                mounted[offset] = provider
                if attachment.diagram != nil, let sparePanel {
                    self.sparePanel = nil
                    provider.reusablePanel = sparePanel
                }
                #if GLANCY_BENCH
                ScrollProbe.active?.mount(offset)
                let loading = ScrollProbe.active?.start()
                defer {
                    ScrollProbe.active?.note("provider", loading, type)
                    ScrollProbe.active?.stages?.record("mount", offset, type, since: loading)
                }
                #endif
                if let view = provider.view as? NSScrollView {
                    view.frame = rect
                    addSubview(view)
                    attachment.mount(in: view)
                    schedulePointerUpdate()
                }
            }
            if let view = mounted[offset]?.view as? NSScrollView, view.frame != rect {
                attachment.resize(view, to: rect)
            }
            if block.kind == .table { attachment.syncTableViewport() }
        }
        for (index, provider) in mounted where !visible.contains(index) {
            if sparePanel == nil { sparePanel = provider.detachPanel() }
            (provider.textAttachment as? BlockAttachment)?.unmount()
            provider.view?.removeFromSuperview()
            mounted[index] = nil
            #if GLANCY_BENCH
            ScrollProbe.active?.unmount(index)
            #endif
            schedulePointerUpdate()
        }
    }
    #if GLANCY_BENCH
    var didPaint = false
    var resizeSamples: [[Double]]?
    private var syncCount = 0
    private var syncY: CGFloat = -1
    private var draws = 0
    var mountedProviders: [BlockProvider] { Array(mounted.values) }
    var embedInfo: [String: Any] {
        let views = subviews.compactMap { $0 as? NSScrollView }
        return ["y": visibleRect.minY, "height": visibleRect.height, "sync": syncCount, "last": syncY,
                "draw": draws, "mounted": mounted.keys.sorted(), "views": views.map { $0.frame.minY },
                "contents": views.map { $0.documentView?.superview === $0.contentView },
                "heights": views.map { $0.frame.height }]
    }
    #endif

    fileprivate var didShowContent = false

    override func draw(_ dirtyRect: NSRect) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("draw", timing) }
        #endif
        super.draw(dirtyRect)
        if let item = focusedFormula, let frame = formulaFrame(item) {
            NSColor.keyboardFocusIndicatorColor.setStroke()
            let ring = NSBezierPath(roundedRect: frame.insetBy(dx: -2, dy: -2), xRadius: 4, yRadius: 4)
            ring.lineWidth = 2
            ring.stroke()
        }
        syncAttachments()
        didShowContent = model != nil
        if let reader { reader.geometry?.schedule(in: reader) }
        #if GLANCY_BENCH
        draws += 1
        if inLiveResize, let stages = ScrollProbe.active?.stages {
            stages.record("livePaint", Int(frame.width), visibleRect.minY)
            stages.record("liveExtent", Int(frame.width), frame.height)
            if let reader {
                let clip = reader.view.contentView
                stages.recordRange(reader.view, frameHeight: frame.height)
                stages.record("liveScrollRange", Int(clip.documentRect.height), reader.view.verticalScroller?.doubleValue ?? -1)
            }
            if let layout = textLayoutManager, let manager = layout.textContentManager,
               let range = layout.textViewportLayoutController.viewportRange {
                stages.record("liveRange", manager.offset(from: manager.documentRange.location, to: range.location),
                              Double(manager.offset(from: manager.documentRange.location, to: range.endLocation)))
            }
        }
        // Observe a draw of the first network image's laid-out area. No
        // ensureLayout, forced paint or viewport change on this path.
        if let stages = ScrollProbe.active?.stages, let reader,
           let offset = reader.imageBatch?.firstRemoteOffset, !mathMap.isHidden(offset),
           let picture = reader.inlineImages[offset], let layout = textLayoutManager,
           let manager = layout.textContentManager, let viewport = layout.textViewportLayoutController.viewportRange,
           let pos = manager.location(manager.documentRange.location, offsetBy: mathMap.display(offset)),
           pos.compare(viewport.location) != .orderedAscending, pos.compare(viewport.endLocation) == .orderedAscending,
           let fragment = layout.textLayoutFragment(for: pos), fragment.state == .layoutAvailable {
            let origin = fragment.layoutFragmentFrame.origin
            let frame = fragment.frameForTextAttachment(at: pos)
                .offsetBy(dx: origin.x + textContainerOrigin.x, dy: origin.y + textContainerOrigin.y)
            if frame.intersects(visibleRect) {
                stages.record("imageVisible", offset, frame.minY)
                if frame.intersects(dirtyRect), !picture.loading, picture.failure == nil {
                    stages.record("imagePaint", offset, frame.height)
                }
            }
        }
        if !didPaint && model != nil && dirtyRect.intersects(visibleRect) {
            didPaint = true
            ScrollProbe.active?.live?.painted(self)
        }
        #endif
    }

    override func copy(_ sender: Any?) {
        writePlainText(to: .general)
    }

    func writePlainText(to pasteboard: NSPasteboard) {
        guard let model, selectedRange().length > 0 else { return }
        pasteboard.clearContents()
        let range = mathMap.source(selectedRange())
        var start = range.location
        var copy = ""
        for fold in mathMap.hidden where fold.location >= start && fold.location < NSMaxRange(range) {
            copy += model.plainText(in: NSRange(location: start, length: fold.location - start))
            start = NSMaxRange(fold)
        }
        if start < NSMaxRange(range) {
            copy += model.plainText(in: NSRange(location: start, length: NSMaxRange(range) - start))
        }
        pasteboard.setString(copy, forType: .string)
    }
}

final class MarkdownReader {
    let view = NSScrollView()
    let text = ReadingText(usingTextLayoutManager: true)
    #if GLANCY_BENCH
    let initialTextKit2: Bool
    var interceptResult: ((@escaping () -> Void) -> Void)?
    #endif
    private(set) var restoration: ReadingDocument.Destination?
    // Each window owns one reader. Replacing its model invalidates the same
    // generation as changing the query or closing the window.
    private enum Target {
        case first(origin: NSPoint, selection: NSRange)
        case restore(ReadingDocument, ReadingDocument.Hit, manualOffset: CGFloat?, revealSource: Bool)
        case countOnly
    }
    private var pending: Target?
    var searching: Bool { pending != nil }
    var changed: (() -> Void)?
    private(set) var query = ""
    private(set) var hits: [ReadingDocument.Hit] = []
    private(set) var current = -1
    private var highlights = MarkdownHighlights()
    private weak var highlighted: BlockAttachment?
    private let search = OperationQueue()
    private var generation = 0

    init() {
        #if GLANCY_BENCH
        initialTextKit2 = text.textLayoutManager != nil
        #endif
        view.contentView = ReadingClip()
        view.hasVerticalScroller = true
        view.hasHorizontalScroller = false
        view.horizontalScrollElasticity = .none
        view.autohidesScrollers = true
        text.isEditable = false
        text.isSelectable = true
        text.isRichText = true
        text.configureReadingText()
        text.allowsUndo = false
        text.isVerticallyResizable = true
        text.isHorizontallyResizable = false
        text.autoresizingMask = .width
        text.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        text.textContainer?.widthTracksTextView = false
        text.textContainer?.lineFragmentPadding = 0
        text.textContainerInset = NSSize(width: 0, height: 26)
        text.backgroundColor = MarkdownStyle.paper
        view.backgroundColor = MarkdownStyle.paper
        text.reader = self
        view.documentView = text
        view.contentView.postsBoundsChangedNotifications = true
        NotificationCenter.default.addObserver(text, selector: #selector(ReadingText.viewportChanged),
            name: NSView.boundsDidChangeNotification, object: view.contentView)
        NotificationCenter.default.addObserver(text, selector: #selector(ReadingText.beginLiveScroll),
            name: NSScrollView.willStartLiveScrollNotification, object: view)
        NotificationCenter.default.addObserver(text, selector: #selector(ReadingText.didScroll),
            name: NSScrollView.didLiveScrollNotification, object: view)
        NSWorkspace.shared.notificationCenter.addObserver(text, selector: #selector(ReadingText.updateColorContrast),
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
        search.maxConcurrentOperationCount = 1
        search.qualityOfService = .userInitiated
    }

    var settings: ReadingPreferences.Layout { text.style.settings }
    private(set) var temporarySize: Int?
    private var pinch: (base: CGFloat, remainder: CGFloat)?
    private var adjustment: (anchor: ReadingDocument.Anchor, origin: NSPoint, time: TimeInterval)?

    // Magnification is incremental. Accumulate sub-point deltas for one
    // gesture, and touch TextKit only after crossing a whole font-size step.
    func magnify(by delta: CGFloat, phase: NSEvent.Phase) {
        if phase.contains(.began) { pinch = nil }
        defer {
            if !phase.isDisjoint(with: [.ended, .cancelled]) { pinch = nil }
        }
        guard !phase.contains(.cancelled), delta.isFinite else { return }
        // The same gesture must produce the same size regardless of event batching.
        let base = pinch?.base ?? settings.bodySize
        let bounds = ReadingPreferences.Layout.sizes
        let amount = min(CGFloat(bounds.upperBound - settings.size),
                         max(CGFloat(bounds.lowerBound - settings.size), (pinch?.remainder ?? 0) + delta * base))
        let step = Int(amount)
        pinch = (base, amount - CGFloat(step))
        if step != 0 { adjustSize(by: step) }
    }

    // Window zoom is an absolute size and never enters UserDefaults.
    func adjustSize(by step: Int?) {
        if let step {
            let limits = ReadingPreferences.Layout.sizes
            temporarySize = min(limits.upperBound, max(limits.lowerBound, settings.size + step))
        } else {
            temporarySize = nil
        }
        applyPreferences(resetSize: false)
    }

    func applyPreferences(resetSize: Bool) {
        if resetSize { temporarySize = nil }
        var next = ReadingPreferences.layout
        if let temporarySize { next.size = temporarySize }
        let previous = settings
        guard next != previous, let container = text.textContainer else { return }
        let style = MarkdownStyle(next)
        let width = style.columnWidth(available: text.frame.width, windowWidth: text.window?.frame.width ?? text.frame.width)
        let restyle = next.size != previous.size || next.font != previous.font || next.spacing != previous.spacing
        let wrap = width != container.containerSize.width
        guard restyle || wrap else { text.style = style; return }
        cancelHeading()

        let now = ProcessInfo.processInfo.systemUptime
        let anchor: ReadingDocument.Anchor?
        if let adjustment, now - adjustment.time < 0.5, adjustment.origin == text.visibleRect.origin {
            anchor = adjustment.anchor
        } else {
            anchor = captureAnchor()
        }
        let follow = matchIsVisible
        geometry = nil
        text.style = style
        if wrap {
            text.textContainerInset.width = (text.frame.width - width) / 2
            container.containerSize.width = width
        }
        guard let model = text.model, let storage = text.textStorage else { return }
        if restyle {
            discardMeasurements()
            style.restyle(model, in: storage, map: text.mathMap)
        }
        // Finish synchronously so no queued restoration can override a later scroll.
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        if let anchor {
            if anchor.fraction == 0 { scroll(y: 0) }
            else {
                position(model.blocks[anchor.index], localOffset: anchor.localOffset,
                         viewportOffset: anchor.viewportOffset)
            }
        }
        text.syncAttachments()
        if follow { revealMatch() }
        text.setNeedsDisplay(text.visibleRect)
        adjustment = anchor.map { ($0, text.visibleRect.origin, ProcessInfo.processInfo.systemUptime) }
        prepareGeometry()
    }

    private(set) var disclosures: DisclosureState?
    private var cachedOutline: MarkdownOutline?
    var outline: MarkdownOutline? {
        if cachedOutline == nil { cachedOutline = text.model.map(MarkdownOutline.init) }
        return cachedOutline
    }

    // At EOF a visible heading need not be the block at the top of the
    // viewport. Only a reading action supersedes it, not layout notifications.
    var chapterChanged: (() -> Void)?
    private(set) var headingIndex: Int? {
        didSet { chapterChanged?() }
    }
    private var imageFallback: (fraction: Double, viewport: CGRect)?

    func cancelHeading() {
        text.cancelLiveAnchor()
        imageFallback = nil
        guard headingIndex != nil else { return }
        text.headingCheck?.cancel()
        text.headingCheck = nil
        #if GLANCY_BENCH
        ScrollProbe.active?.live?.finish("dropHeading", nil, Double(headingIndex ?? -1))
        #endif
        headingIndex = nil
    }

    private func visibleHeadingLine(_ block: Block) -> NSRect? {
        let range = NSRange(location: text.mathMap.display(block.range.location), length: 1)
        guard let line = rect(for: range), text.visibleRect.intersects(line) else { return nil }
        return line
    }

    func checkRewrappedHeading() {
        guard let headingIndex, let model = text.model else { return }
        let block = model.blocks[headingIndex]
        if let line = visibleHeadingLine(block) {
            let bottom = max(0, text.frame.height - view.contentSize.height)
            let destination = min(bottom, max(0, line.minY - headingInset))
            if abs(destination - text.visibleRect.minY) <= 0.5 { return }
        }
        #if GLANCY_BENCH
        ScrollProbe.active?.note("headingCorrection")
        #endif
        position(block, verifyPosition: true)
    }

    var chapterBlock: Int? {
        if let headingIndex, let block = text.model?.blocks[headingIndex],
           visibleHeadingLine(block) != nil { return headingIndex }
        return topBlock()
    }

    private var headingInset: CGFloat { view.bounds.width < 460 ? 18 : text.textContainerOrigin.y }

    func navigate(to entry: MarkdownOutline.Entry) {
        #if GLANCY_BENCH
        let started = ScrollProbe.active?.live?.start()
        defer { ScrollProbe.active?.live?.finish("navigate", started, Double(entry.block)) }
        #endif
        geometry = nil
        guard let model = text.model, model.blocks.indices.contains(entry.block) else { return }
        cancelHeading()
        let block = model.blocks[entry.block]
        // Entering the destination can extend the scroll range. Verify
        // against that viewport before accepting a bottom-clamped offset.
        position(block, verifyPosition: true)
        if visibleHeadingLine(block) != nil { headingIndex = entry.block }
    }

    var fraction: Double {
        text.visibleRect.minY / max(1, text.frame.height - view.contentSize.height)
    }

    private var topPosition: Int {
        // Sample just below the largest navigation inset in both layouts.
        // Moving this probe at the narrow breakpoint can pick the clipped
        // heading above the paragraph we just restored.
        let p = NSPoint(x: text.textContainerOrigin.x + 8, y: text.visibleRect.minY + 27)
        return text.mathMap.source(text.characterIndexForInsertion(at: p))
    }

    func topBlock() -> Int? { text.model?.index(at: topPosition) }

    func rect(for range: NSRange, resolveOffscreen: Bool = false) -> NSRect? {
        guard let window = text.window else { return nil }
        let screen = text.firstRect(forCharacterRange: range, actualRange: nil)
        let rect = text.convert(window.convertFromScreen(screen), from: nil)
        // At the leading margin of a wrapped quote, the insertion point
        // can refer to a clipped or entirely hidden first line. firstRect
        // then reports the clip edge or NSZeroRect in screen coordinates.
        let offscreen = resolveOffscreen && rect.height <= 0
        guard offscreen || (!query.isEmpty && (rect.isEmpty || rect.minY <= text.visibleRect.minY + 0.5)),
              let layout = text.textLayoutManager, let manager = layout.textContentManager,
              let start = manager.location(manager.documentRange.location, offsetBy: range.location),
              let end = manager.location(start, offsetBy: 1),
              let span = NSTextRange(location: start, end: end) else { return rect }
        // A bounded rewrap may end before the selected heading. If AppKit
        // still has no screen rect, resolve just its first text segment.
        if offscreen {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("offscreenTarget")
            #endif
            layout.ensureLayout(for: span)
        }
        return segmentRect(in: layout, span: span) ?? (rect.height > 0 ? rect : nil)
    }

    // Unlike firstRect, this gives the actual row even when it is clipped.
    private func segmentRect(in layout: NSTextLayoutManager, span: NSTextRange) -> NSRect? {
        var line: NSRect?
        layout.enumerateTextSegments(in: span, type: .standard, options: .rangeNotRequired) { _, part, _, _ in
            let origin = self.text.textContainerOrigin
            if part.height > 0 { line = part.offsetBy(dx: origin.x, dy: origin.y) }
            return false
        }
        return line
    }

    func backToTop() { scroll(y: 0) }

    fileprivate func scroll(y: CGFloat) {
        #if GLANCY_BENCH
        ScrollProbe.active?.note("restore", nil, y - view.contentView.bounds.minY)
        #endif
        view.contentView.scroll(to: NSPoint(x: 0, y: min(max(0, y), max(0, text.frame.height - view.contentSize.height))))
        view.reflectScrolledClipView(view.contentView)
    }

    var diagramWindows: [DiagramWindow] = []
    lazy var diagramCache = DiagramCache()
    private weak var temporarySource: BlockAttachment?

    // The diagram is still below the viewport. Let the bounded geometry pass
    // remeasure it without synchronously laying out or moving the visible text.
    func reserveDiagram(_ item: BlockAttachment, drawing: DiagramSVG) {
        guard let diagram = item.diagram, !diagram.showingSource else { return }
        text.sparePanel?.prepareSymbols()
        let previous = diagram.chartHeight
        diagram.reserve(drawing)
        #if GLANCY_BENCH
        ScrollProbe.active?.stages?.record("chartReserved", item.block.range.location, diagram.chartHeight)
        #endif
        reserveHeight(item, previous: previous)
    }

    func reserveHeight(_ item: BlockAttachment, previous: CGFloat) {
        let delta = item.blockHeight - previous
        #if GLANCY_BENCH
        ScrollProbe.active?.note(item.math == nil ? "diagramAhead" : "mathAhead", nil, delta)
        #endif
        guard delta != 0, let storage = text.textStorage else { return }
        invalidateGeometry(at: item.block.range.location, heightChange: delta)
        storage.edited(.editedAttributes, range: text.mathMap.display(item.block.range), changeInLength: 0)
    }

    func reflowBlock(_ item: BlockAttachment, manualSwitch: Bool = false, previousHeight: CGFloat? = nil) {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        let previous = text.frame.height
        defer {
            ScrollProbe.active?.note("reflow", timing, text.frame.height - previous)
            if item.math != nil { ScrollProbe.active?.note("blockMath", nil, text.frame.height - previous) }
        }
        #endif
        guard let storage = text.textStorage, !text.mathMap.isHidden(item.block.range.location),
              text.mathMap.display(item.block.range.location) < storage.length,
              attachment(item.block) === item else { return }
        invalidateGeometry(at: item.block.range.location, heightChange: previousHeight.map { item.blockHeight - $0 })
        let follow = !manualSwitch && headingIndex == nil && matchIsVisible
        let y = text.visibleRect.minY
        func layout() {
            storage.edited(.editedAttributes, range: text.mathMap.display(item.block.range), changeInLength: 0)
            view.layoutSubtreeIfNeeded()
            text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        }
        if manualSwitch { cancelHeading() }
        let frame = item.content?.enclosingScrollView?.frame
        let belowTop = (frame?.minY ?? -.infinity) >= y
        if manualSwitch || (belowTop && headingIndex == nil) {
            // A manual toggle must not reveal a clipped preceding diagram.
            layout()
            if text.visibleRect.minY != y { scroll(y: y) }
        } else if item.diagram != nil, headingIndex == nil, !follow, !text.inLiveResize,
                  let frame, frame.maxY <= y,
                  let manager = text.textLayoutManager, let content = manager.textContentManager,
                  let start = content.location(content.documentRange.location,
                                               offsetBy: text.mathMap.display(item.block.range.location)),
                  let graphic = manager.textLayoutFragment(for: start), graphic.state == .layoutAvailable,
                  let next = manager.textLayoutFragment(for: graphic.rangeInElement.endLocation),
                  next.state == .layoutAvailable {
            // A diagram mounted just above the clip can finish before the
            // next scroll step. Keep the following fragment in place without
            // hit testing the still estimated prefix.
            let location = next.rangeInElement.location
            let offset = next.layoutFragmentFrame.minY + text.textContainerOrigin.y - y
            layout()
            text.alignTop(location, offset: offset)
        } else {
            preservePosition(during: layout)
        }
        text.syncAttachments()
        if follow && !matchIsVisible { revealMatch() }
    }

    private(set) var math: MarkdownMath?

    private var measured: [(width: CGFloat, body: CGFloat)] = []

    func discardMeasurements() {
        text.discardColumn()
        measured.removeAll()
    }
    var geometry: MarkdownGeometry?

    func height(for width: CGFloat) -> CGFloat? {
        measured.first { $0.width == width }?.body
    }

    func rememberHeight(_ body: CGFloat, for width: CGFloat) {
        measured.removeAll { $0.width == width }
        if measured.count == 2 { measured.removeFirst() }
        measured.append((width, body))
    }

    private func invalidateGeometry(at offset: Int, heightChange: CGFloat? = nil) {
        discardMeasurements()
        if let geometry, let index = text.model?.index(at: offset) {
            geometry.invalidate(index, in: self, heightChange: heightChange)
        }
    }

    func documentHeight(_ body: CGFloat) -> CGFloat {
        let scale = text.window?.backingScaleFactor ?? 1
        let height = body + 2 * text.textContainerInset.height
        return max(view.contentSize.height, ceil(height * scale) / scale)
    }

    fileprivate func prepareGeometry(afterDrag: Bool = false) {
        geometry = nil
        // Rewrapping at the first block cannot move the target by laying out
        // earlier text. Allow the usual top-of-document estimate even when
        // the previous traversal didn't cover enough text to cache a height.
        let atStart = !afterDrag && headingIndex == 0 && text.visibleRect.minY <= 1
        let skipHeading = headingIndex != nil && measured.isEmpty && !atStart
        #if GLANCY_BENCH
        if let trace = ScrollProbe.active, let count = text.model?.blocks.count {
            if count == 0 { trace.note("skipSize", nil, Double(count)) }
            if !query.isEmpty { trace.note("skipFind") }
            if text.inLiveResize { trace.note("skipResize") }
            if skipHeading { trace.note("skipHeading") }
        }
        #endif
        guard let count = text.model?.blocks.count, count > 0,
              query.isEmpty, !text.inLiveResize, !skipHeading else { return }
        // A code listing or table can be a single character in the initial
        // viewport estimate. Defer its actual layout until after first paint.
        guard text.frame.height > 2 * view.contentSize.height ||
            MarkdownGeometry.needsAttachmentPass(text.embedded, map: text.mathMap,
                                                 width: text.textContainer?.containerSize.width,
                                                 attachment: attachment) else {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("skipShort")
            #endif
            return
        }
        #if GLANCY_BENCH
        ScrollProbe.active?.note("prepareStart", nil, Double(count))
        #endif
        geometry = MarkdownGeometry()
        if !afterDrag && text.didShowContent { geometry?.schedule(in: self) }
    }

    weak var imageBatch: MarkdownImages?
    private(set) var inlineImages: [Int: Illustration] = [:]
    // Bound the AppKit drawing cache separately from decoded image data.
    // Multiple references to the same bitmap count individually here.
    private var cachedPictureArea: CGFloat = 0

    // AppKit can move the clip again after live resize ends, removing
    // the top inset or shifting the first visible row of a table.
    private var fullScreenTransition: (anchor: ReadingDocument.Anchor, follow: Bool)?

    func beginFullScreenTransition() {
        guard view.contentView.bounds.minY == 0 || text.hasVisibleTable,
              let anchor = captureAnchor() else { return }
        fullScreenTransition = (anchor, matchIsVisible)
    }

    func cancelFullScreenTransition() { fullScreenTransition = nil }

    func finishFullScreenTransition() {
        guard let saved = fullScreenTransition else { return }
        fullScreenTransition = nil
        if saved.anchor.fraction == 0 { backToTop() }
        else { _ = restoreAnchor(saved.anchor) }
        text.syncAttachments()
        if saved.follow { revealMatch() }
    }

    // firstRect clips a tall attachment to the viewport. Its actual frame
    // preserves the distance already read inside the image or chart.
    private func attachmentTop(_ range: NSRange) -> CGFloat? {
        guard let storage = text.textStorage, range.location < storage.length,
              storage.attribute(.attachment, at: range.location, effectiveRange: nil) != nil,
              let layout = text.textLayoutManager, let manager = layout.textContentManager,
              let location = manager.location(manager.documentRange.location, offsetBy: range.location),
              let fragment = layout.textLayoutFragment(for: location), fragment.state == .layoutAvailable else { return nil }
        let frame = fragment.frameForTextAttachment(at: location)
        guard !frame.isEmpty else { return nil }
        return fragment.layoutFragmentFrame.minY + frame.minY + text.textContainerOrigin.y
    }

    func captureAnchor(forResize: Bool = false) -> ReadingDocument.Anchor? {
        guard let model = text.model, !model.blocks.isEmpty else { return nil }
        if let anchor = text.tableAnchor(in: model, fraction: fraction) { return anchor }
        let point = topPosition
        guard let index = model.index(at: point) else { return nil }
        let block = model.blocks[index].range
        // The insertion point can land on the separator after a wrapped line or attachment.
        let location = min(point, NSMaxRange(block) - 1)
        let range = NSRange(location: text.mathMap.display(location), length: 1)
        var lineY = attachmentTop(range)
        if lineY == nil, forResize, let layout = text.textLayoutManager, let manager = layout.textContentManager,
           let start = manager.location(manager.documentRange.location, offsetBy: range.location),
           let end = manager.location(start, offsetBy: 1), let span = NSTextRange(location: start, end: end) {
            lineY = segmentRect(in: layout, span: span)?.minY
        }
        guard let y = lineY ?? rect(for: range)?.minY else { return nil }
        return model.anchor(at: index, localOffset: location - block.location,
                            viewportOffset: y - text.visibleRect.minY, fraction: fraction)
    }

    func restoreAnchor(_ anchor: ReadingDocument.Anchor) -> ReadingDocument.Destination {
        guard let model = text.model else { return .fraction }
        let destination = model.restore(anchor)
        place(destination, localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset, fraction: anchor.fraction)
        return destination
    }

    func resume(_ marker: ReadingDocument.Position, at destination: ReadingDocument.Destination) {
        cancelHeading()
        geometry = nil
        restoration = destination
        place(destination, localOffset: marker.localOffset, viewportOffset: marker.viewportOffset, fraction: marker.fraction)
    }

    private func place(_ destination: ReadingDocument.Destination, localOffset: Int, viewportOffset: Double, fraction: Double) {
        guard let model = text.model else { return }
        imageFallback = nil
        switch destination {
        case .block(let index):
            position(model.blocks[index], localOffset: localOffset, viewportOffset: viewportOffset,
                     verifyPosition: !query.isEmpty)
        case .section(let index):
            position(model.blocks[index])
        case .fraction:
            // TextKit refines its height estimate as the destination enters the viewport.
            let height = text.frame.height
            scroll(y: fraction * max(0, height - view.contentSize.height))
            text.textLayoutManager?.textViewportLayoutController.layoutViewport()
            if text.frame.height != height {
                scroll(y: fraction * max(0, text.frame.height - view.contentSize.height))
            }
            // If the original chapter disappeared, the destination is a
            // fraction. The placeholder under the probe is not an anchor.
            if query.isEmpty && inlineImages.values.contains(where: \.loading) {
                imageFallback = (fraction, text.visibleRect)
            }
        }
    }

    func refreshLanguage(images: MarkdownImages?) {
        refreshSummaries(images: images)
        text.refreshLanguage()
        diagramWindows.forEach { $0.refreshLanguage() }
        guard let storage = text.textStorage else { return }
        for (offset, image) in inlineImages {
            guard let localized = image.localized() else { continue }
            inlineImages[offset] = localized
            guard !text.mathMap.isHidden(offset) else { continue }
            storage.addAttributes([.attachment: localized.attachment, .toolTip: localized.label],
                                  range: NSRange(location: text.mathMap.display(offset), length: 1))
        }
        for block in text.embedded where block.kind == .table && !block.spans.isEmpty {
            guard attachment(block)?.refreshImageLabels() == true,
                  !text.mathMap.isHidden(block.range.location) else { continue }
            storage.edited(.editedAttributes, range: text.mathMap.display(block.range), changeInLength: 0)
        }
    }

    private var searchTarget: Target {
        guard let old = text.model, hits.indices.contains(current) else { return pending ?? .countOnly }
        return .restore(old, hits[current], manualOffset: highlighted?.manualOffset,
                        revealSource: highlighted?.diagram?.followingHit == true || highlighted?.math?.temporary == true)
    }

    // Only generated <details> titles may change length. Preserve the original
    // file revision, local fold choices, loaded attachments and pending work.
    private func refreshSummaries(images: MarkdownImages?) {
        guard let state = disclosures, let old = text.model, let storage = text.textStorage,
              let updated = old.replacingDefaultSummary(with: L10n.text("html.defaultSummary")) else { return }
        func move(_ offset: Int) -> Int {
            guard let index = old.index(at: offset) else { return offset }
            let from = old.blocks[index].range, to = updated.blocks[index].range
            if offset >= NSMaxRange(from) { return NSMaxRange(to) + (offset - NSMaxRange(from)) }
            return to.location + min(offset - from.location, to.length)
        }

        let anchor = captureAnchor()
        let selected = text.mathMap.source(text.selectedRange())
        let automatic = text.automaticSelection
        let target = searchTarget
        if !query.isEmpty { cancelSearch() }
        geometry = nil
        discardMeasurements()
        adjustment = nil
        storage.beginEditing()
        for block in text.embedded {
            if let index = old.index(at: block.range.location) {
                attachment(block)?.move(to: updated.blocks[index])
            }
        }
        images?.moveTargets(move)
        inlineImages = Dictionary(uniqueKeysWithValues: inlineImages.map { (move($0.key), $0.value) })
        math?.moveTargets(move)
        state.updateSummaries(from: old, to: updated, storage: storage, map: text.mathMap)
        text.moveContent(to: updated, folds: state.hidden, move: move)
        storage.endEditing()
        let start = move(selected.location)
        let range = NSRange(location: start, length: move(NSMaxRange(selected)) - start)
        // A translated title may no longer match. Only the new search can
        // select an automatic hit. Explicit text selections remain intact.
        let restored = automatic ? NSRange(location: start, length: 0) : range
        text.setSelectedRange(text.mathMap.display(restored))
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        if let anchor {
            position(updated.blocks[anchor.index], localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset)
        }
        text.syncAttachments()
        if query.isEmpty { prepareGeometry() } else { request(target) }
    }

    func display(_ model: ReadingDocument, content: MarkdownStyle.Content, relocating: Bool) throws {
        guard let storage = text.textStorage else { throw ReadError.invalid }
        cancelFullScreenTransition()
        let anchor = captureAnchor().map { relocating ? $0 : model.remappedTableAnchor($0) ?? $0 }
        let target = searchTarget
        let selection = userSelection(in: model)
        temporarySource = nil
        cancelSearch()
        #if GLANCY_BENCH
        text.didPaint = false
        #endif
        geometry = nil
        discardMeasurements()
        text.didShowContent = false
        cachedOutline = nil
        adjustment = nil
        if relocating {
            closeDiagrams()
            diagramCache = DiagramCache()
        } else if text.embedded.contains(where: { $0.isMermaid }) {
            let old = text.embedded.filter { $0.isMermaid }
            let new = model.blocks.filter { $0.isMermaid }
            for window in diagramWindows { window.refresh(from: old, to: new) }
            // Carry viewing state only for unambiguous, unchanged diagrams.
            let previous = Dictionary(grouping: old, by: \.section)
            for (section, blocks) in Dictionary(grouping: new, by: \.section) {
                guard blocks.count == 1, let past = previous[section], past.count == 1,
                      blocks[0].text.utf8.elementsEqual(past[0].text.utf8),
                      let before = attachment(past[0])?.diagram,
                      let item = content.text.attribute(.attachment, at: blocks[0].range.location,
                                                        effectiveRange: nil) as? BlockAttachment else { continue }
                item.diagram?.restoreView(from: before)
            }
        }
        if !relocating, math != nil {
            // Only restore an explicit choice when unchanged source and section
            // identify a unique block on both sides of a save.
            let old = Dictionary(grouping: text.embedded.filter { $0.displayMath != nil }, by: \.text)
            for (value, blocks) in Dictionary(grouping: model.blocks.filter { $0.displayMath != nil }, by: \.text) {
                guard blocks.count == 1, let past = old[value], past.count == 1,
                      blocks[0].section == past[0].section, attachment(past[0])?.math?.source == true,
                      let item = content.text.attribute(.attachment, at: blocks[0].range.location,
                                                        effectiveRange: nil) as? BlockAttachment else { continue }
                item.math?.source = true
            }
        }
        if !relocating, let old = text.model {
            for block in text.embedded where block.kind == .table {
                guard let previous = attachment(block), previous.hasTableState,
                      let index = old.index(at: block.range.location),
                      case .block(let moved) = model.restore(old.anchor(at: index, fraction: 0)) else { continue }
                let next = model.blocks[moved]
                guard next.kind == .table, next.text.utf8.elementsEqual(block.text.utf8),
                      let item = content.text.attribute(.attachment, at: next.range.location,
                                                        effectiveRange: nil) as? BlockAttachment else { continue }
                item.restoreTableState(from: previous)
            }
        }
        let state = DisclosureState(model, content: content.text, restoring: relocating ? nil : disclosures, from: text.model)
        disclosures?.detach()
        disclosures = nil
        text.model = model
        disclosures = state
        math = MarkdownMath(reader: self, runs: content.math)
        cachedPictureArea = 0
        inlineImages = content.inlineImages
        if let state {
            text.mathMap.fold(state.hidden)
            storage.setAttributedString(state.visiblePart(NSRange(location: 0, length: content.text.length), in: text.mathMap))
        } else {
            storage.setAttributedString(content.text)
        }
        // A pending open or refresh may have been prepared before the latest change.
        if content.settings != settings { text.style.restyle(model, in: storage, map: text.mathMap) }
        text.setSelectedRange(selection.map(text.mathMap.display) ?? NSRange(location: 0, length: 0))
        view.layoutSubtreeIfNeeded()
        restoration = anchor.map(restoreAnchor)
        prepareGeometry()
        math?.schedule()
        if !query.isEmpty { request(target) }
    }

    // Change only the formula characters, in reverse order. Keep the source
    // selection and anchor through TextKit edits, including delayed replies.
    func replaceMath(removing: [MathRun], adding: [InlineMath]) {
        guard !removing.isEmpty || !adding.isEmpty, let storage = text.textStorage,
              let model = text.model else { return }
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start(), previous = text.frame.height
        defer { ScrollProbe.active?.note("inlineMath", timing, text.frame.height - previous) }
        #endif
        let old = text.mathMap
        let selection = old.source(text.selectedRange())
        let automatic = text.automaticSelection
        let y = text.visibleRect.minY
        let anchor = y > 0 ? captureAnchor() : nil
        let edits: [(MathRun, InlineMath?)] = removing.map { ($0, nil) } + adding.map { ($0.run, $0) }
        storage.beginEditing()
        for (run, attachment) in edits.sorted(by: { $0.0.range.location > $1.0.range.location }) {
            let range = old.display(run.range)
            var attrs = storage.attributes(at: range.location, effectiveRange: nil)
            attrs[.attachment] = attachment
            let value = attachment == nil ? (model.blocks[run.block].text as NSString).substring(with:
                NSRange(location: run.range.location - model.blocks[run.block].range.location,
                        length: run.range.length)) : "\u{fffc}"
            storage.replaceCharacters(in: range, with: NSAttributedString(string: value, attributes: attrs))
        }
        if let offset = edits.map({ $0.0.range.location }).min() { invalidateGeometry(at: offset) }
        text.mathMap.replace(removing, with: adding)
        storage.endEditing()
        let restored = text.mathMap.display(selection)
        if automatic { text.selectHit(restored) } else { text.setSelectedRange(restored) }
        updateHighlights()
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        if let anchor, edits.contains(where: { $0.0.block <= anchor.index }) {
            position(model.blocks[anchor.index], localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset)
        } else if text.visibleRect.minY != y { scroll(y: y) }
        text.syncAttachments()
        text.setNeedsDisplay(text.visibleRect)
    }

    #if GLANCY_BENCH
    var tableFillTimes: [Double] = []
    #endif

    func displayImage(_ result: MarkdownImages.Bitmap?, at targets: [MarkdownStyle.Target],
                      access: Illustration.Access? = nil) {
        guard let storage = text.textStorage, !targets.isEmpty else { return }
        #if GLANCY_BENCH
        let start = DispatchTime.now().uptimeNanoseconds
        let timing = ScrollProbe.active?.start(), previous = text.frame.height
        defer {
            ScrollProbe.active?.note("image", timing, text.frame.height - previous)
            if targets.contains(where: { $0.cell != nil }), tableFillTimes.count < 512 {
                tableFillTimes.append(Double(DispatchTime.now().uptimeNanoseconds - start) / 1e6)
            }
        }
        #endif
        let follow = headingIndex == nil && matchIsVisible
        func fill() {
            // An editing transaction across distant references would invalidate
            // the entire intervening range. Edit just the affected characters.
            for (offset, group) in Dictionary(grouping: targets, by: \.offset) {
                let range = NSRange(location: text.mathMap.display(offset), length: 1)
                let hidden = text.mathMap.isHidden(offset)
                if let old = inlineImages[offset] {
                    let item = Illustration(result, alt: old.alt, options: old.options,
                                            standalone: old.standalone, access: access)
                    if case .success = result, let picture = item.attachment.image {
                        let area = picture.size.width * picture.size.height
                        if cachedPictureArea + area <= 2 * 1024 * 1024 {
                            picture.cacheMode = .always
                            cachedPictureArea += area
                        }
                    }
                    inlineImages[offset] = item
                    if hidden { continue }
                    storage.addAttributes([.attachment: item.attachment, .toolTip: item.label], range: range)
                } else if let table = hidden ? disclosures?.attachment(at: offset)
                            : storage.attribute(.attachment, at: range.location, effectiveRange: nil) as? BlockAttachment {
                    table.replaceImages(at: group.compactMap(\.cell), with: result, access: access)
                    if !hidden { storage.edited(.editedAttributes, range: range, changeInLength: 0) }
                }
            }
            // A fast read can finish in the same turn as a refresh. Resolve
            // the changed fragment heights before measuring the anchor again.
            if let earliest = targets.map(\.offset).min(),
               targets.count != 1 || geometry?.remeasureImage(earliest, in: self) != true {
                invalidateGeometry(at: earliest)
            }
            view.layoutSubtreeIfNeeded()
            text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        }
        if let saved = imageFallback, saved.viewport == text.visibleRect {
            fill()
            place(.fraction, localOffset: 0, viewportOffset: 0, fraction: saved.fraction)
        } else {
            imageFallback = nil
            preservePosition(during: fill)
        }
        text.syncAttachments()
        imageBatch?.viewportChanged()
        if follow && !matchIsVisible { revealMatch() }
    }

    // Images and warnings change geometry without changing the block mapping.
    func preservePosition(during layout: () -> Void) {
        if let headingIndex, let model = text.model {
            layout()
            // Reapply the preferred inset against the new scroll limit. The
            // selected chart itself can grow after a bottom-clamped jump.
            position(model.blocks[headingIndex], verifyPosition: true)
            return
        }
        guard let anchor = captureAnchor(), let model = text.model else { layout(); return }
        layout()
        // scrollRangeToVisible would first reveal the whole upper attachment
        // and then scroll back to its clipped edge, even for an edit below it.
        if let current = captureAnchor(), current.index == anchor.index,
           current.localOffset == anchor.localOffset, abs(current.viewportOffset - anchor.viewportOffset) <= 0.5 {
            return
        }
        position(model.blocks[anchor.index], localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset)
    }

    // Align to the text segment without first exposing a whole attachment.
    // Recheck once if a newly reached fragment refined its origin.
    fileprivate func placeLive(_ anchor: ReadingDocument.Anchor, block: Block) {
        func fallback() {
            position(block, localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset)
        }
        let offset = block.range.location + min(anchor.localOffset, block.range.length - 1)
        guard !text.mathMap.isHidden(offset), let layout = text.textLayoutManager,
              let manager = layout.textContentManager else { return fallback() }
        let range = NSRange(location: text.mathMap.display(offset), length: 1)
        guard let start = manager.location(manager.documentRange.location, offsetBy: range.location),
              let end = manager.location(start, offsetBy: 1),
              let span = NSTextRange(location: start, end: end) else { return fallback() }
        func positionY() -> CGFloat? {
            if let top = attachmentTop(range) {
                if block.kind == .table, let table = attachment(block)?.metrics.table {
                    return top + table.y(for: anchor.localOffset)
                }
                return top
            }
            return segmentRect(in: layout, span: span)?.minY
        }
        let viewport = layout.textViewportLayoutController
        func containsAnchor() -> Bool {
            guard let visible = viewport.viewportRange else { return false }
            return start.compare(visible.location) != .orderedAscending &&
                start.compare(visible.endLocation) == .orderedAscending
        }
        // Relocating a visible fragment can first discard its current
        // origin and expose a different paragraph during the same drag.
        if !containsAnchor() { _ = viewport.relocateViewport(to: start) }
        for attempt in 0..<2 {
            guard let y = positionY() else { return fallback() }
            let wanted = max(0, y - anchor.viewportOffset)
            if wanted + view.contentSize.height > text.frame.height {
                text.setFrameSize(NSSize(width: text.frame.width, height: wanted + view.contentSize.height))
            }
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("anchorOrigin", range.location, y)
            #endif
            scroll(y: wanted)
            viewport.layoutViewport()
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("liveAligned", Int(text.frame.width), text.visibleRect.minY)
            #endif
            if containsAnchor() {
                if let current = positionY(), abs(current - anchor.viewportOffset - text.visibleRect.minY) <= 0.5 {
                    text.estimateColumnHeight(at: start)
                    return
                }
            } else if attempt == 0 {
                _ = viewport.relocateViewport(to: start)
            }
        }
        // A large change to the preceding estimate can leave even the
        // corrected viewport entirely outside the target paragraph.
        if !containsAnchor() {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("missedAnchor", nil, Double(range.location))
            #endif
            position(block, localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset, verifyPosition: true)
            viewport.layoutViewport()
        }
    }

    func position(_ block: Block, localOffset: Int = 0, viewportOffset: Double? = nil,
                  verifyPosition: Bool = false) {
        if text.mathMap.isHidden(block.range.location), let model = text.model,
           let group = disclosures?.groups.first(where: {
               NSLocationInRange(block.range.location, $0.range) && disclosures?.expanded($0.summary) == false
           }) {
            position(model.blocks[group.summary], viewportOffset: viewportOffset)
            return
        }
        let offset = min(localOffset, block.range.length - 1)
        let range = NSRange(location: text.mathMap.display(block.range.location + offset), length: 1)
        text.scrollRangeToVisible(range)
        // A distant anchor may still use TextKit's estimated fragment heights.
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        func anchorY() -> CGFloat? {
            if let top = attachmentTop(range) {
                if block.kind == .table, let table = attachment(block)?.metrics.table {
                    return top + table.y(for: localOffset)
                }
                return top
            }
            guard let bounds = rect(for: range, resolveOffscreen: verifyPosition), bounds.height > 0 else { return nil }
            return bounds.minY
        }
        let target = viewportOffset ?? headingInset
        if let y = anchorY() {
            #if GLANCY_BENCH
            if text.inLiveResize, let stages = ScrollProbe.active?.stages {
                stages.record("anchorOrigin", range.location, y)
                stages.record("beforeCorrection", Int(text.frame.width), text.visibleRect.minY)
            }
            #endif
            // Keep a new destination below the fade and inside the topPosition
            // sample. Restoring a saved position always retains its exact offset.
            scroll(y: y - target)
        }
        // A distant target may extend the scroll range. If the first
        // correction still hit the old bottom, verify the newly exposed
        // viewport once more. Never defer a scroll past the user's input.
        if verifyPosition {
            for _ in 0..<2 {
                text.textLayoutManager?.textViewportLayoutController.layoutViewport()
                guard let y = anchorY() else { break }
                let bottom = max(0, text.frame.height - view.contentSize.height)
                let destination = min(bottom, max(0, y - target))
                guard abs(destination - text.visibleRect.minY) > 0.5 else { break }
                scroll(y: destination)
                if y - target <= bottom { break }
            }
        }
    }

    func attachment(_ block: Block) -> BlockAttachment? {
        guard block.embedded else { return nil }
        if text.mathMap.isHidden(block.range.location) { return disclosures?.attachment(at: block.range.location) }
        return text.textStorage?.attribute(.attachment, at: text.mathMap.display(block.range.location), effectiveRange: nil) as? BlockAttachment
    }

    func unload() {
        cancelFullScreenTransition()
        temporarySource = nil
        closeDiagrams()
        changed = nil
        chapterChanged = nil
        #if GLANCY_BENCH
        interceptResult = nil
        #endif
        cancelSearch()
        query = ""
        diagramCache = DiagramCache()
        let largeDocument = (text.textStorage?.length ?? 0) > 1_000_000
        inlineImages.removeAll()
        geometry = nil
        discardMeasurements()
        text.didShowContent = false
        cachedOutline = nil
        adjustment = nil
        math = nil
        disclosures?.detach()
        disclosures = nil
        text.model = nil
        view.documentView = nil
        text.textStorage?.setAttributedString(NSAttributedString())
        // Retire reusable allocator pages after large TextKit snapshots go away.
        #if GLANCY_BENCH
        if Probe.shared?.skipRelief == true { return }
        #endif
        if largeDocument {
            DispatchQueue.global(qos: .utility).asyncAfter(deadline: .now() + .milliseconds(100)) {
                malloc_zone_pressure_relief(malloc_default_zone(), 0)
            }
        }
    }

    private var selectedHitRange: NSRange? {
        guard hits.indices.contains(current), let model = text.model else { return nil }
        let hit = hits[current]
        let block = model.blocks[hit.block]
        guard !block.embedded, !text.mathMap.isHidden(block.range.location) else { return nil }
        return text.mathMap.display(NSRange(location: block.range.location + hit.local.location, length: hit.local.length))
    }

    // A floating control can avoid a visible match without scrolling to it.
    var visibleMatchRect: NSRect? {
        if let highlighted, let content = highlighted.content, let rect = highlighted.matchRect {
            guard content.visibleRect.intersects(rect) else { return nil }
            return text.convert(rect, from: content)
        }
        return visibleBodyMatch
    }

    private var visibleBodyMatch: NSRect? {
        guard let range = selectedHitRange,
              let layout = text.textLayoutManager, let viewport = layout.textViewportLayoutController.viewportRange,
              let manager = layout.textContentManager,
              let start = manager.location(manager.documentRange.location, offsetBy: range.location), viewport.contains(start),
              let bounds = rect(for: range), bounds.maxY > text.visibleRect.minY,
              bounds.minY < text.visibleRect.maxY else { return nil }
        return bounds
    }

    fileprivate var hasAttachmentMatch: Bool { highlighted != nil }

    // Never bring back a hit the reader has scrolled away from or selected over.
    fileprivate var matchIsVisible: Bool {
        // The outer clip may already be narrower than the old lines. Only the
        // block's own horizontal scroll position can indicate a manual pan.
        if let highlighted {
            return text.selectedRange().length == 0 && highlighted.isMatchVisible
        }
        return !text.hasExplicitSelection && visibleBodyMatch != nil
    }

    fileprivate func revealMatch() {
        if let highlighted {
            text.syncAttachments()
            // Providers are mounted up to 100 pt beyond the viewport. Their
            // estimated outer positions can still refer to the previous layout.
            if highlighted.content?.visibleRect.isEmpty != false {
                // Resolve the outer fragment before measuring the actual hit line.
                position(highlighted.block)
                text.textLayoutManager?.textViewportLayoutController.layoutViewport()
                text.syncAttachments()
            }
            highlighted.revealTableMatch()
            // A block can be taller than the viewport. Follow the actual line, not the whole attachment.
            if let content = highlighted.content, let rect = highlighted.matchRect {
                let line = text.convert(rect, from: content).insetBy(dx: 0, dy: -6)
                text.scrollToVisible(line.union(line.offsetBy(dx: 0, dy: -12)))
                text.textLayoutManager?.textViewportLayoutController.layoutViewport()
                text.syncAttachments()
            }
        } else if let range = selectedHitRange {
            revealBodyMatch(range)
        }
    }

    private func revealBodyMatch(_ range: NSRange) {
        let previous = text.visibleRect
        text.scrollRangeToVisible(range)
        if let bounds = rect(for: range), text.visibleRect.minY > 0, bounds.minY < text.visibleRect.minY + 17 {
            scroll(y: bounds.minY - 18)
        }
        // AppKit can scroll cached glyphs without advancing the viewport range
        // used by decorations, accessibility and search overlays.
        if previous != text.visibleRect {
            text.textLayoutManager?.textViewportLayoutController.layoutViewport()
            text.setNeedsDisplay(text.visibleRect)
        }
    }

    private func userSelection(in model: ReadingDocument) -> NSRange? {
        let range = text.mathMap.source(text.selectedRange())
        guard range.length > 0, (!text.automaticSelection || text.selectedRange() != selectedHitRange), let old = text.model,
              let first = old.index(at: range.location),
              case .block(let restored) = model.restore(old.anchor(at: first, fraction: fraction)) else { return nil }
        let start = model.blocks[restored].range.location + range.location - old.blocks[first].range.location
        let moved = NSRange(location: start, length: range.length)
        guard let last = model.blocks.last, NSMaxRange(moved) <= NSMaxRange(last.range) + 1,
              model.plainText(in: moved) == old.plainText(in: range) else { return nil }
        return moved
    }

    private func updateHighlights(previous: Int? = nil) {
        guard let blocks = text.model?.blocks else { return }
        let active = hits.indices.contains(current) ? hits[current] : nil
        let body = text.mathMap.isEmpty ? highlights.body : highlights.body.compactMap { mark -> NSRange? in
            text.mathMap.isHidden(mark.location) ? nil : text.mathMap.display(mark)
        }
        text.setHighlights(body, current: selectedHitRange)
        func update(_ index: Int) {
            guard let marks = highlights.embedded[index] else { return }
            attachment(blocks[index])?.setHighlights(marks, current: index == active?.block ? active?.local : nil)
        }
        if let previous {
            if hits.indices.contains(previous) { update(hits[previous].block) }
            if let active { update(active.block) }
        } else {
            highlights.embedded.keys.forEach(update)
        }
    }

    func toggleDisclosure(_ index: Int) {
        cancelHeading()
        guard let state = disclosures, let group = state.groups.first(where: { $0.summary == index }) else { return }
        changeDisclosure(group, open: !state.expanded(index), searching: false)
    }

    private func changeDisclosure(_ group: HTMLDisclosure, open: Bool, searching: Bool) {
        guard let state = disclosures, let model = text.model, let storage = text.textStorage else { return }
        let old = text.mathMap
        #if GLANCY_BENCH
        ScrollProbe.active?.note("fold", nil, open ? 1 : 0)
        #endif
        let summary = model.blocks[group.summary]
        let selection = old.source(text.selectedRange())
        let automatic = text.automaticSelection
        let y = text.visibleRect.minY
        let anchor = searching && !open ? captureAnchor() : nil
        let buttonY = state.buttons[group.summary].map { $0.frame.minY - y }
        state.set(group.summary, open: open, searching: searching)
        state.buttons[group.summary]?.update(open)
        if old.isHidden(summary.range.location) || group.range.length == 0 { return }
        adjustment = nil
        geometry = nil
        discardMeasurements()
        let range = old.display(group.range)
        var map = old
        map.fold(state.hidden)
        storage.beginEditing()
        text.mathMap = map
        if open {
            storage.replaceCharacters(in: range, with: state.visiblePart(group.range, in: map))
            let indices = (group.summary + 1)..<group.end
            text.style.restyle(model, in: storage, map: map, indices: indices)
            for index in indices {
                let block = model.blocks[index]
                guard !block.embedded, !map.isHidden(block.range.location) else { continue }
                for (span, style) in block.spans {
                    let key = block.range.location + span.location
                    guard case .image = style, let item = inlineImages[key] else { continue }
                    storage.addAttributes([.attachment: item.attachment, .toolTip: item.label],
                                          range: NSRange(location: map.display(key), length: 1))
                }
            }
        } else {
            if let item = highlighted, map.isHidden(item.block.range.location) {
                item.setMatch(nil)
                highlighted = nil
            }
            storage.deleteCharacters(in: range)
        }
        storage.endEditing()
        let restored = map.display(selection)
        if automatic && restored.length > 0 { text.selectHit(restored) } else { text.setSelectedRange(restored) }
        updateHighlights()
        view.layoutSubtreeIfNeeded()
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        text.syncAttachments()
        if let anchor, anchor.index >= group.end {
            position(model.blocks[anchor.index], localOffset: anchor.localOffset, viewportOffset: anchor.viewportOffset)
        } else if let buttonY, let button = state.buttons[group.summary] {
            scroll(y: button.frame.minY - buttonY)
        } else if text.visibleRect.minY != y { scroll(y: y) }
        text.syncAttachments()
        text.setNeedsDisplay(text.visibleRect)
        imageBatch?.viewportChanged()
        if !searching { prepareGeometry() }
    }

    private func hideTemporarySource() {
        if let item = temporarySource {
            temporarySource = nil
            item.diagram?.revealSource(false, in: self, item: item)
            if item.math?.temporary == true {
                item.math?.temporary = false
                item.updateMath()
                reflowBlock(item)
            }
        }
    }

    private func cancelSearch() {
        cancelHeading()
        generation += 1
        search.cancelAllOperations()
        pending = nil
        if text.automaticSelection && text.selectedRange() == selectedHitRange {
            text.setSelectedRange(NSRange(location: 0, length: 0))
        }
        text.setHighlights([], current: nil)
        if let blocks = text.model?.blocks {
            for index in highlights.embedded.keys { attachment(blocks[index])?.setHighlights([], current: nil) }
        }
        highlights = MarkdownHighlights()
        math?.reveal([])
        hits = []
        current = -1
        highlighted?.setMatch(nil)
        highlighted = nil
        hideTemporarySource()
    }

    func find(_ query: String) {
        geometry = nil
        cancelSearch()
        if let state = disclosures, !state.temporary.isEmpty {
            for group in state.groups.reversed() where state.temporary.contains(group.summary) {
                changeDisclosure(group, open: false, searching: true)
            }
        }
        self.query = query
        if query.isEmpty { prepareGeometry() }
        // Keep the starting intent even if a save restarts this unfinished query.
        request(.first(origin: text.visibleRect.origin, selection: text.mathMap.source(text.selectedRange())))
    }

    private func request(_ target: Target) {
        guard !query.isEmpty, let model = text.model else { changed?(); return }
        pending = target
        changed?()
        let request = generation
        let selection = text.mathMap.source(text.selectedRange())
        let operation = BlockOperation()
        operation.addExecutionBlock { [weak self, weak operation, query] in
            let hits = model.matches(query) { operation?.isCancelled != false }
            guard operation?.isCancelled == false else { return }
            let marks = MarkdownHighlights(matches: hits, in: model.blocks)
            let index: Int?
            switch target {
            case .first: index = hits.indices.first
            case let .restore(old, hit, _, _): index = model.restoredIndex(of: hit, from: old, in: hits)
            case .countOnly: index = nil
            }
            let accept = { [weak self] in
                guard let self, self.generation == request, let target = self.pending else { return }
                self.pending = nil
                self.hits = hits
                self.highlights = marks
                let before = self.text.visibleRect.origin
                let unchanged = self.text.mathMap.source(self.text.selectedRange()) == selection
                self.math?.reveal(marks.body)
                defer { self.updateHighlights(); self.changed?() }
                guard let index else { return }
                self.current = index
                guard unchanged else { return }
                if case let .first(origin, originalSelection) = target,
                   before == origin, selection == originalSelection {
                    self.highlight(scroll: true)
                } else {
                    if case let .restore(_, _, saved, reveal) = target {
                        self.highlight(scroll: false, restoring: saved, revealSource: reveal)
                    } else { self.highlight(scroll: false) }
                }
            }
            DispatchQueue.main.async { [weak self] in
                #if GLANCY_BENCH
                if let intercept = self?.interceptResult { intercept(accept); return }
                #endif
                accept()
            }
        }
        search.addOperation(operation)
    }

    func step(_ direction: Int) {
        cancelHeading()
        geometry = nil
        guard let model = text.model, !hits.isEmpty else { return }
        highlighted?.setMatch(nil)
        highlighted = nil
        let previous = current
        if current < 0 {
            let start = topPosition
            let next = hits.firstIndex { hit in
                let block = model.blocks[hit.block]
                return block.range.location + (block.embedded ? 0 : hit.local.location) >= start
            } ?? hits.count
            current = (next + (direction < 0 ? hits.count - 1 : 0)) % hits.count
        } else {
            current = (current + direction + hits.count) % hits.count
        }
        highlight(scroll: true)
        updateHighlights(previous: previous)
    }

    private func highlight(scroll: Bool, restoring offset: CGFloat? = nil, revealSource: Bool = false) {
        guard let model = text.model else { return }
        let hit = hits[current]
        let block = model.blocks[hit.block]
        if text.mathMap.isHidden(block.range.location) {
            guard scroll, let state = disclosures else { return }
            for group in state.groups where NSLocationInRange(block.range.location, group.range) && !state.expanded(group.summary) {
                changeDisclosure(group, open: true, searching: true)
            }
        }
        let item = attachment(block)
        if temporarySource !== item {
            hideTemporarySource()
        }
        if let attachment = item {
            if scroll || revealSource, let diagram = attachment.diagram {
                temporarySource = attachment
                diagram.revealSource(true, in: self, item: attachment)
            }
            if scroll || revealSource, let math = attachment.math, !math.source {
                temporarySource = attachment
                math.temporary = true
                attachment.updateMath()
                reflowBlock(attachment)
            }
            highlighted = attachment
            attachment.setMatch(hit.local, restoring: offset)
            guard scroll else { return }
            if !text.hasExplicitSelection {
                text.setSelectedRange(NSRange(location: text.mathMap.display(block.range.location), length: 0))
            }
            revealMatch()
        } else if let range = selectedHitRange {
            if !text.hasExplicitSelection { text.selectHit(range) }
            if scroll { revealBodyMatch(range) }
        }
    }
}
