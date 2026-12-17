import AppKit
import ReaderCore

final class ReadingText: NSTextView {
    var model: ReadingDocument? {
        didSet {
            for item in mounted.values { item.view?.removeFromSuperview() }
            mounted.removeAll()
            embedded = model?.blocks.filter { $0.embedded } ?? []
        }
    }
    private var embedded: [Block] = []
    private var mounted: [Int: BlockProvider] = [:]

    // AppKit reserves attachment space on macOS 15 but can leave a generic
    // file icon there. Host provider views for the current viewport explicitly.
    func syncAttachments() {
        guard !embedded.isEmpty, let layout = textLayoutManager,
              let manager = layout.textContentManager, let storage = textStorage else { return }
        var visible = Set<Int>()
        let start = manager.documentRange.location
        let region = visibleRect.insetBy(dx: 0, dy: -100)
        for block in embedded {
            let offset = block.range.location
            guard let location = manager.location(start, offsetBy: offset),
                  let fragment = layout.textLayoutFragment(for: location),
                  fragment.state == .layoutAvailable,
                  let attachment = storage.attribute(.attachment, at: offset, effectiveRange: nil) as? BlockAttachment
            else { continue }
            let origin = fragment.layoutFragmentFrame.origin
            let rect = fragment.frameForTextAttachment(at: location)
                .offsetBy(dx: origin.x + textContainerOrigin.x, dy: origin.y + textContainerOrigin.y)
            guard rect.intersects(region) else { continue }
            visible.insert(offset)
            if mounted[offset] == nil {
                let provider = BlockProvider(textAttachment: attachment, parentView: self,
                                             textLayoutManager: layout, location: location)
                mounted[offset] = provider
                if let view = provider.view as? NSScrollView {
                    view.frame = rect
                    addSubview(view)
                    attachment.content = view.documentView as? NSTextView
                    DispatchQueue.main.async { [weak attachment] in attachment?.reveal() }
                }
            }
            if let view = mounted[offset]?.view, view.frame != rect { view.frame = rect }
        }
        for (index, provider) in mounted where !visible.contains(index) {
            provider.view?.removeFromSuperview()
            mounted[index] = nil
        }
    }
    #if GLANCY_BENCH
    var didPaint = false
    #endif

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        syncAttachments()
        #if GLANCY_BENCH
        if model != nil && dirtyRect.intersects(visibleRect) { didPaint = true }
        #endif
    }

    override func copy(_ sender: Any?) {
        writePlainText(to: .general)
    }

    func writePlainText(to pasteboard: NSPasteboard) {
        guard let model, selectedRange().length > 0 else { return }
        pasteboard.clearContents()
        pasteboard.setString(model.plainText(in: selectedRange()), forType: .string)
    }
}

final class MarkdownReader {
    let view = NSScrollView()
    let text = ReadingText(usingTextLayoutManager: true)
    #if GLANCY_BENCH
    let initialTextKit2: Bool
    private(set) var restoration = "initial"
    #endif
    private(set) var hits: [ReadingDocument.Hit] = []
    private(set) var current = -1
    private weak var highlighted: BlockAttachment?
    private let search = OperationQueue()
    private var generation = 0

    init() {
        #if GLANCY_BENCH
        initialTextKit2 = text.textLayoutManager != nil
        #endif
        view.hasVerticalScroller = true
        view.hasHorizontalScroller = false
        view.horizontalScrollElasticity = .none
        view.autohidesScrollers = true
        text.isEditable = false
        text.isSelectable = true
        text.isRichText = true
        text.allowsUndo = false
        text.isVerticallyResizable = true
        text.isHorizontallyResizable = false
        text.autoresizingMask = .width
        text.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        text.textContainer?.widthTracksTextView = true
        text.textContainerInset = NSSize(width: 34, height: 20)
        view.documentView = text
        search.maxConcurrentOperationCount = 1
        search.qualityOfService = .userInitiated
    }

    var fraction: Double {
        text.visibleRect.minY / max(1, text.frame.height - view.contentSize.height)
    }

    func topBlock() -> Int? {
        let p = NSPoint(x: text.textContainerOrigin.x + 8, y: max(text.textContainerOrigin.y + 1, text.visibleRect.minY + 8))
        return text.model?.index(at: text.characterIndexForInsertion(at: p))
    }

    func rect(for range: NSRange) -> NSRect? {
        guard let window = text.window else { return nil }
        let screen = text.firstRect(forCharacterRange: range, actualRange: nil)
        return text.convert(window.convertFromScreen(screen), from: nil)
    }

    private func scroll(y: CGFloat) {
        view.contentView.scroll(to: NSPoint(x: 0, y: min(max(0, y), max(0, text.frame.height - view.contentSize.height))))
        view.reflectScrolledClipView(view.contentView)
    }

    func display(_ model: ReadingDocument, content: NSAttributedString) {
        let anchor = topBlock().flatMap { text.model?.anchor(at: $0, fraction: fraction) }
        resetSearch()
        #if GLANCY_BENCH
        text.didPaint = false
        #endif
        text.model = model
        text.textStorage?.setAttributedString(content)
        text.setSelectedRange(NSRange(location: 0, length: 0))
        view.layoutSubtreeIfNeeded()
        if let anchor {
            if let i = model.restore(anchor) {
                let block = model.blocks[i]
                #if GLANCY_BENCH
                restoration = "block"
                #endif
                position(block)
            } else {
                #if GLANCY_BENCH
                restoration = "fraction"
                #endif
                scroll(y: anchor.fraction * max(0, text.frame.height - view.contentSize.height))
            }
        }
    }

    func position(_ block: Block) {
        let range = NSRange(location: block.range.location, length: 1)
        text.scrollRangeToVisible(range)
        // A distant anchor may still use TextKit's estimated fragment heights.
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        if let bounds = rect(for: range) { scroll(y: bounds.minY - 3) }
    }

    func attachment(_ block: Block) -> BlockAttachment? {
        text.textStorage?.attribute(.attachment, at: block.range.location, effectiveRange: nil) as? BlockAttachment
    }

    func unload() {
        resetSearch()
        let largeDocument = (text.textStorage?.length ?? 0) > 1_000_000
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

    func resetSearch() {
        generation += 1
        search.cancelAllOperations()
        hits = []
        current = -1
        highlighted?.match = nil
        text.setSelectedRange(NSRange(location: 0, length: 0))
    }

    func find(_ query: String, autoJump: Bool = true, completion: @escaping () -> Void) {
        resetSearch()
        guard !query.isEmpty, let model = text.model else { completion(); return }
        let request = generation
        let operation = BlockOperation()
        operation.addExecutionBlock { [weak self, weak operation] in
            let hits = model.matches(query) { operation?.isCancelled != false }
            DispatchQueue.main.async {
                guard let self, self.generation == request else { return }
                self.hits = hits
                if autoJump { self.step(1) }
                completion()
            }
        }
        search.addOperation(operation)
    }

    func step(_ direction: Int) {
        guard let model = text.model, !hits.isEmpty else { return }
        highlighted?.match = nil
        if current == -1 && direction < 0 { current = 0 }
        current = (current + direction + hits.count) % hits.count
        let hit = hits[current]
        let block = model.blocks[hit.block]
        if let attachment = attachment(block) {
            highlighted = attachment
            text.setSelectedRange(NSRange(location: block.range.location, length: 0))
            text.scrollRangeToVisible(block.range)
            text.syncAttachments()
            attachment.match = hit.local
            DispatchQueue.main.async { [weak attachment] in attachment?.reveal() }
            // Taller blocks need vertical navigation in the outer view.
            let row = (block.text as NSString).substring(to: hit.local.location).filter { $0 == "\n" }.count
            if let rect = rect(for: block.range) {
                text.scrollToVisible(NSRect(x: rect.minX, y: rect.minY + CGFloat(row) * 22, width: 1, height: 38))
            }
        } else {
            let range = NSRange(location: block.range.location + hit.local.location, length: hit.local.length)
            text.setSelectedRange(range)
            text.scrollRangeToVisible(range)
        }
    }
}
