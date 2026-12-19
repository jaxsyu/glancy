import AppKit
import ReaderCore

private let destinationKey = NSAttributedString.Key("GlancyDestination")

extension NSMutableAttributedString {
    func addMarkdownLink(_ destination: String, in range: NSRange) {
        // Only an inert fragment reaches AppKit's link previews and contextual actions.
        addAttributes([.link: "#glancy-\(range.location)", destinationKey: destination,
                       .foregroundColor: NSColor.linkColor], range: range)
    }
}

class LinkedText: NSTextView {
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

final class ReadingText: LinkedText {
    var model: ReadingDocument? {
        didSet {
            for block in embedded where !block.spans.isEmpty {
                let value = textStorage?.attribute(.attachment, at: block.range.location, effectiveRange: nil)
                (value as? BlockAttachment)?.releaseImages()
            }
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
                    attachment.mount(in: view)
                }
            }
            if let view = mounted[offset]?.view as? NSScrollView, view.frame != rect {
                attachment.resize(view, to: rect)
            }
        }
        for (index, provider) in mounted where !visible.contains(index) {
            (provider.textAttachment as? BlockAttachment)?.unmount()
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
    var interceptResult: ((@escaping () -> Void) -> Void)?
    #endif
    // Each window owns one reader. Replacing its model invalidates the same
    // generation as changing the query or closing the window.
    private enum Target {
        case first
        case restore(ReadingDocument, ReadingDocument.Hit, manualOffset: CGFloat?)
        case countOnly
    }
    private var pending: Target?
    var searching: Bool { pending != nil }
    var changed: (() -> Void)?
    private(set) var query = ""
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

    private var cachedOutline: MarkdownOutline?
    var outline: MarkdownOutline? {
        if cachedOutline == nil { cachedOutline = text.model.map(MarkdownOutline.init) }
        return cachedOutline
    }

    func navigate(to entry: MarkdownOutline.Entry) {
        guard let model = text.model, model.blocks.indices.contains(entry.block) else { return }
        position(model.blocks[entry.block])
    }

    var fraction: Double {
        text.visibleRect.minY / max(1, text.frame.height - view.contentSize.height)
    }

    private var topPosition: Int {
        let p = NSPoint(x: text.textContainerOrigin.x + 8, y: max(text.textContainerOrigin.y + 1, text.visibleRect.minY + 8))
        return text.characterIndexForInsertion(at: p)
    }

    func topBlock() -> Int? { text.model?.index(at: topPosition) }

    func rect(for range: NSRange) -> NSRect? {
        guard let window = text.window else { return nil }
        let screen = text.firstRect(forCharacterRange: range, actualRange: nil)
        return text.convert(window.convertFromScreen(screen), from: nil)
    }

    private func scroll(y: CGFloat) {
        view.contentView.scroll(to: NSPoint(x: 0, y: min(max(0, y), max(0, text.frame.height - view.contentSize.height))))
        view.reflectScrolledClipView(view.contentView)
    }

    private(set) var inlineImages: [Int: Illustration] = [:]

    func display(_ model: ReadingDocument, content: MarkdownStyle.Content) throws {
        guard let storage = text.textStorage else { throw ReadError.invalid }
        let anchor = topBlock().flatMap { text.model?.anchor(at: $0, fraction: fraction) }
        var target = pending ?? .countOnly
        if let old = text.model, hits.indices.contains(current) {
            target = .restore(old, hits[current], manualOffset: highlighted?.manualOffset)
        }
        let selection = userSelection(in: model)
        cancelSearch()
        #if GLANCY_BENCH
        text.didPaint = false
        #endif
        cachedOutline = nil
        text.model = model
        inlineImages = content.inlineImages
        storage.setAttributedString(content.text)
        text.setSelectedRange(selection ?? NSRange(location: 0, length: 0))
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
        if !query.isEmpty { request(target) }
    }

    func displayImage(_ result: Result<NSImage, ImageFailure>, at targets: [MarkdownStyle.Target]) {
        guard let storage = text.textStorage else { return }
        preservePosition {
            storage.beginEditing()
            for target in targets {
                let offset = target.offset
                if let cell = target.cell,
                   let table = storage.attribute(.attachment, at: offset, effectiveRange: nil) as? BlockAttachment {
                    table.replaceImage(at: cell, with: result)
                    storage.edited(.editedAttributes, range: NSRange(location: offset, length: 1), changeInLength: 0)
                    continue
                }
                guard let old = inlineImages[offset] else { continue }
                let item = Illustration(result, alt: old.alt)
                inlineImages[offset] = item
                storage.addAttributes([.attachment: item.attachment, .toolTip: item.label],
                                      range: NSRange(location: offset, length: 1))
            }
            storage.endEditing()
        }
    }

    // Showing the warning changes viewport height. TextKit may revise
    // estimated fragment heights above the viewport during this layout.
    func preservePosition(during layout: () -> Void) {
        guard let top = topBlock() else { layout(); return }
        layout()
        text.textLayoutManager?.textViewportLayoutController.layoutViewport()
        if topBlock() != top, let block = text.model?.blocks[top] {
            position(block)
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
        changed = nil
        #if GLANCY_BENCH
        interceptResult = nil
        #endif
        cancelSearch()
        query = ""
        let largeDocument = (text.textStorage?.length ?? 0) > 1_000_000
        inlineImages.removeAll()
        cachedOutline = nil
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
        guard !block.embedded else { return nil }
        return NSRange(location: block.range.location + hit.local.location, length: hit.local.length)
    }

    private func userSelection(in model: ReadingDocument) -> NSRange? {
        let range = text.selectedRange()
        guard range.length > 0, range != selectedHitRange, let old = text.model,
              let first = old.index(at: range.location),
              let restored = model.restore(old.anchor(at: first, fraction: fraction)),
              model.blocks[restored].text == old.blocks[first].text else { return nil }
        let start = model.blocks[restored].range.location + range.location - old.blocks[first].range.location
        let moved = NSRange(location: start, length: range.length)
        guard let last = model.blocks.last, NSMaxRange(moved) <= NSMaxRange(last.range) + 1,
              model.plainText(in: moved) == old.plainText(in: range) else { return nil }
        return moved
    }

    private func cancelSearch() {
        generation += 1
        search.cancelAllOperations()
        pending = nil
        if text.selectedRange() == selectedHitRange {
            text.setSelectedRange(NSRange(location: 0, length: 0))
        }
        hits = []
        current = -1
        highlighted?.setMatch(nil)
        highlighted = nil
    }

    func find(_ query: String) {
        cancelSearch()
        self.query = query
        request(.first)
    }

    private func request(_ target: Target) {
        guard !query.isEmpty, let model = text.model else { changed?(); return }
        pending = target
        changed?()
        let request = generation
        let origin = text.visibleRect.origin
        let selection = text.selectedRange()
        let operation = BlockOperation()
        operation.addExecutionBlock { [weak self, weak operation, query] in
            let hits = model.matches(query) { operation?.isCancelled != false }
            guard operation?.isCancelled == false else { return }
            let index: Int?
            switch target {
            case .first: index = hits.indices.first
            case let .restore(old, hit, _): index = model.restoredIndex(of: hit, from: old, in: hits)
            case .countOnly: index = nil
            }
            let accept = { [weak self] in
                guard let self, self.generation == request, let target = self.pending else { return }
                self.pending = nil
                self.hits = hits
                defer { self.changed?() }
                guard let index else { return }
                self.current = index
                guard self.text.selectedRange() == selection else { return }
                if case .first = target, self.text.visibleRect.origin == origin {
                    self.highlight(scroll: true)
                } else if selection.length == 0 {
                    var offset: CGFloat?
                    if case let .restore(_, _, saved) = target { offset = saved }
                    self.highlight(scroll: false, restoring: offset)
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
        guard let model = text.model, !hits.isEmpty else { return }
        highlighted?.setMatch(nil)
        highlighted = nil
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
    }

    private func highlight(scroll: Bool, restoring offset: CGFloat? = nil) {
        guard let model = text.model else { return }
        let hit = hits[current]
        let block = model.blocks[hit.block]
        if let attachment = attachment(block) {
            highlighted = attachment
            attachment.setMatch(hit.local, restoring: offset)
            guard scroll else { return }
            text.setSelectedRange(NSRange(location: block.range.location, length: 0))
            text.scrollRangeToVisible(block.range)
            text.syncAttachments()
            // Taller blocks need vertical navigation in the outer view.
            let row = (block.text as NSString).substring(to: hit.local.location).filter { $0 == "\n" }.count
            if let rect = rect(for: block.range) {
                text.scrollToVisible(NSRect(x: rect.minX, y: rect.minY + CGFloat(row) * 22, width: 1, height: 38))
            }
        } else if let range = selectedHitRange {
            text.setSelectedRange(range)
            if scroll { text.scrollRangeToVisible(range) }
        }
    }
}
