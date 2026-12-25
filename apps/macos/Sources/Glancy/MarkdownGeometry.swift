import AppKit
import CoreVideo
import ReaderCore

// A pass belongs to one reader, projection and column. TextKit retains its
// own fragments. Measuring a range never mounts views or requests resources.
final class MarkdownGeometry {
    private static let budget: TimeInterval = 0.060
    private static let earlyLimit = 4
    private var next = 0
    private var spent: TimeInterval = 0
    private var scheduled = false
    private var finished = false
    private var initial = true
    private(set) var provisionalHeight: CGFloat?

    private var clock: CVDisplayLink?
    private var graphics: [(index: Int, y: CGFloat, equation: Bool)] = []
    private var previousY: CGFloat = 0
    private var attempted = Set<Int>()
    private var nearby = Set<Int>()
    private var ahead: DiagramRenderer.Ticket?
    private var readingFirstScreens = false

    // Only start on forward motion. While reading the first two screens,
    // resolve a small number of unknown heights where the thumb is still
    // close to the top. Keep the controls on the shorter viewport horizon.
    func scrolled(in reader: MarkdownReader) {
        let clip = reader.view.contentView.bounds
        let delta = clip.minY - previousY
        previousY = clip.minY
        let forward = delta > 0 && delta < clip.height && clip.minY > 0
        readingFirstScreens = forward && clip.minY < 2 * clip.height
        guard finished, forward,
              !graphics.isEmpty, !reader.text.inLiveResize, reader.headingIndex == nil,
              reader.query.isEmpty, let model = reader.text.model else { return }
        let limit = clip.maxY + min(2 * clip.height, max(clip.height, 10 * delta))
        // In a continuous run of diagrams, resolving each height only a
        // screen ahead repeatedly lengthens the scroll range near its end.
        // Extend the early sizing window once per diagram reached, up to
        // half the cache. Never carry this lead over a gap in the run.
        var previous: CGFloat?
        var lead = 0
        for (order, entry) in graphics.enumerated() {
            let (index, y, equation) = entry
            let close = y <= limit
            guard !equation else { continue }
            if let previous, y - previous > 2 * clip.height { lead = 0 }
            previous = y
            if y <= clip.maxY + 100 {
                lead = min(lead + Self.earlyLimit, DiagramCache.capacity / 2)
                continue
            }
            if !close && (!readingFirstScreens || order >= Self.earlyLimit) && lead == 0 { break }
            lead = max(0, lead - 1)
            let panel = close && !nearby.contains(index)
            guard panel || !attempted.contains(index) else { continue }
            let block = model.blocks[index]
            guard let item = reader.attachment(block), item.content == nil,
                  let diagram = item.diagram, !diagram.showingSource else { continue }
            if panel {
                nearby.insert(index)
                preparePanel(in: reader, for: item, at: y)
            }
            guard ahead == nil, !attempted.contains(index), DiagramRenderer.shared.idle else { continue }
            attempted.insert(index)
            let receive: (DiagramRenderer.Output) -> Void = { [weak self, weak reader, weak item] result in
                guard case let .success(svg) = result, let self, let reader, let item, reader.geometry === self,
                      reader.attachment(block) === item, item.content == nil,
                      !reader.text.mathMap.isHidden(block.range.location) else { return }
                reader.diagramCache.insert(svg, for: block.text)
                guard self.finished, reader.headingIndex == nil, reader.query.isEmpty,
                      !reader.text.inLiveResize, self.graphics.contains(where: {
                          $0.index == index && $0.y > reader.view.contentView.bounds.maxY + 100
                      }) else {
                    self.attempted.remove(index)
                    return
                }
                reader.reserveDiagram(item, drawing: svg)
            }
            if let drawing = reader.diagramCache.drawing(block.text) {
                guard !diagram.measured else { continue }
                // An identical block may already be cached. Avoid editing
                // text storage from within a viewport change notification.
                DispatchQueue.main.async { receive(.success(drawing)) }
            } else {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("sizeRequest", nil, y - clip.maxY)
                ScrollProbe.active?.stages?.record("chartAhead", block.range.location, y - clip.maxY)
                #endif
                ahead = DiagramRenderer.shared.submit(block.text) { [weak self] result in
                    self?.ahead = nil
                    receive(result)
                }
            }
            break
        }
    }

    private func preparePanel(in reader: MarkdownReader, for item: BlockAttachment, at y: CGFloat) {
        guard reader.text.sparePanel == nil else { return }
        #if GLANCY_BENCH
        ScrollProbe.active?.note("aheadRequest", nil, y - reader.view.contentView.bounds.maxY)
        #endif
        DispatchQueue.main.async { [weak self, weak reader, weak item] in
            guard let self, let reader, let item, reader.geometry === self,
                  reader.text.window?.isVisible == true, !reader.text.inLiveResize,
                  item.content == nil, reader.headingIndex == nil, reader.query.isEmpty,
                  reader.view.contentView.bounds.maxY + 100 < y else { return }
            reader.text.preparePanel()
            if item.diagram?.measured == true, let panel = reader.text.sparePanel {
                RunLoop.main.perform { [weak panel] in panel?.prepareSymbols() }
            }
        }
    }

    func earlyEquations(in reader: MarkdownReader) -> [Int] {
        guard finished, readingFirstScreens, !reader.text.inLiveResize, reader.headingIndex == nil,
              reader.query.isEmpty else { return [] }
        let edge = reader.view.contentView.bounds.maxY + 100
        return graphics.prefix(Self.earlyLimit).compactMap { $0.equation && $0.y > edge ? $0.index : nil }
    }

    // Rewrapping a scrolled view needs the actual origin of its anchor
    // before NSTextView places it. This is never called by a scroll event.
    func measurePrefix(through index: Int, in reader: MarkdownReader) {
        _ = advance(in: reader, through: index)
    }

    // On an already measured page an image above the viewport can be
    // replaced without TextKit ever revisiting its fragment. Resolve just
    // the changed character before restoring the current reading position.
    func remeasureImage(_ offset: Int, in reader: MarkdownReader) -> Bool {
        let text = reader.text
        guard finished, spent < Self.budget, !text.inLiveResize, !text.mathMap.isHidden(offset),
              let layout = text.textLayoutManager, let manager = layout.textContentManager,
              let from = manager.location(manager.documentRange.location, offsetBy: text.mathMap.display(offset)),
              let to = manager.location(from, offsetBy: 1), let range = NSTextRange(location: from, end: to),
              let blocks = text.model?.blocks, let last = blocks.indices.last else { return false }
        let start = ProcessInfo.processInfo.systemUptime
        layout.ensureLayout(for: range)
        spent += ProcessInfo.processInfo.systemUptime - start
        // The last fragment and any diagram below the changed image may have
        // new origins. Drop stale distances before the next scroll callback.
        reader.measured.removeAll()
        let following = graphics.first { blocks[$0.index].range.location > offset }
        invalidate(following?.index ?? last, in: reader)
        return true
    }

    deinit {
        ahead?.receive = nil
        stop()
    }

    private func stop() {
        if let clock { CVDisplayLinkStop(clock) }
        clock = nil
        scheduled = false
    }

    func schedule(in reader: MarkdownReader) {
        guard !scheduled, !finished else { return }
        scheduled = true
        DispatchQueue.main.async { [weak self, weak reader] in
            guard let self, let reader, reader.geometry === self else { return }
            guard !self.finished else { self.stop(); return }
            if self.advance(in: reader) { self.continueOnRefresh(in: reader) }
            else { self.stop() }
        }
    }

    // Coalesce missed display ticks while input or painting occupies the
    // main thread. No queue of overdue work or fixed dispatch delay.
    private func continueOnRefresh(in reader: MarkdownReader) {
        var link: CVDisplayLink?
        guard CVDisplayLinkCreateWithActiveCGDisplays(&link) == kCVReturnSuccess, let link else {
            reader.geometry = nil
            return
        }
        let ticks = DispatchSource.makeUserDataAddSource(queue: .main)
        ticks.setEventHandler { [weak self, weak reader] in
            guard let self, let reader, reader.geometry === self, self.clock != nil else { return }
            if !self.advance(in: reader) { self.stop() }
        }
        ticks.activate()
        guard CVDisplayLinkSetOutputHandler(link, { _, _, _, _, _ in
            ticks.add(data: 1)
            return kCVReturnSuccess
        }) == kCVReturnSuccess, CVDisplayLinkStart(link) == kCVReturnSuccess else {
            reader.geometry = nil
            return
        }
        clock = link
    }

    func invalidate(_ index: Int, in reader: MarkdownReader) {
        #if GLANCY_BENCH
        ScrollProbe.active?.note("invalidate", nil, Double(index))
        #endif
        graphics.removeAll { $0.index >= index }
        next = min(next, index)
        finished = false
        // The first paint schedules the initial pass. A resource that
        // arrives earlier will already be part of its text storage.
        if !initial { schedule(in: reader) }
    }

    // An inexpensive first estimate from the actual paragraph styles and
    // block dimensions. Don't shape text or create tables on the paint path.
    private func estimate(_ blocks: [Block], text: ReadingText, width: CGFloat) -> CGFloat? {
        guard let storage = text.textStorage, width > 0 else { return nil }
        var height: CGFloat = 0
        for block in blocks {
            let offset = block.range.location
            if text.mathMap.isHidden(offset) { continue }
            let display = text.mathMap.display(offset)
            guard display < storage.length, block.text.utf8.count <= 4096 else { return nil }
            let attrs = storage.attributes(at: display, effectiveRange: nil)
            guard let style = attrs[.paragraphStyle] as? NSParagraphStyle else { return nil }
            height += style.paragraphSpacing + style.paragraphSpacingBefore
            if let item = attrs[.attachment] as? BlockAttachment {
                if block.kind == .table && item.metrics.table?.viewport != width {
                    let rows = block.text.utf8.reduce(1) { $1 == 10 ? $0 + 1 : $0 }
                    let area = max(width / 2, width - CGFloat(block.alignments.count) * 24)
                    let lines = max(CGFloat(rows), ceil(CGFloat(block.text.utf8.count) * item.metrics.tableSize / (2 * area)))
                    height += item.metrics.tableLine * lines + CGFloat(rows) * BlockLayout.rowSpace
                } else {
                    height += item.blockHeight
                }
            } else if let picture = text.reader?.inlineImages[offset], block.range.length == 1 {
                // Local thumbnails start decoding with the document. Only
                // the transient estimate uses a landscape aspect if neither
                // the intrinsic nor an author-specified height is known.
                if picture.loading, block.spans.contains(where: {
                    if case .image(.local, _, _) = $0.1 { return true }
                    return false
                }) {
                    let w = min(width, CGFloat(picture.options.width ?? Int(width)))
                    height += min(width, picture.options.height.map { CGFloat($0) } ?? w / 2)
                } else {
                    height += picture.tableSize(width: width).height
                }
            } else {
                // A half em for Latin, one em for CJK. TextKit will resolve
                // run-specific advances, line breaks and actual ascenders.
                let size = (attrs[.font] as? NSFont)?.pointSize ?? text.style.settings.bodySize
                let units = CGFloat(block.text.utf8.count + block.range.length) / 4
                let line = block.isRule ? 1 : max(style.minimumLineHeight, size)
                let area = max(size, width - style.headIndent + min(0, style.tailIndent))
                height += line * max(1, ceil(units * size / area))
            }
        }
        return height
    }

    private func apply(_ body: CGFloat, in reader: MarkdownReader, provisional: Bool = false) {
        let text = reader.text
        let height = body + 2 * text.textContainerInset.height
        let scale = text.window?.backingScaleFactor ?? 1
        let measured = max(reader.view.contentSize.height, ceil(height * scale) / scale)
        guard measured.isFinite else { return }
        provisionalHeight = provisional ? measured : nil
        if measured != text.frame.height {
            text.setFrameSize(NSSize(width: text.frame.width, height: measured))
        }
    }

    private func advance(in reader: MarkdownReader, through index: Int? = nil) -> Bool {
        let text = reader.text
        guard !text.inLiveResize, let window = text.window, window.isVisible, !window.isMiniaturized,
              let blocks = text.model?.blocks, let layout = text.textLayoutManager,
              let manager = layout.textContentManager, let width = text.textContainer?.containerSize.width,
              next < blocks.count, spent < Self.budget else {
            #if GLANCY_BENCH
            ScrollProbe.active?.note(spent >= Self.budget ? "budget" : "inactive")
            #endif
            reader.geometry = nil
            return false
        }
        let document = manager.documentRange
        let start = ProcessInfo.processInfo.systemUptime
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("prepare", timing, Double(next)) }
        #endif
        if initial {
            initial = false
            if let body = reader.measured[width] {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("reuse", nil, body)
                #endif
                apply(body, in: reader, provisional: true)
            } else if text.visibleRect.minY <= 1, let body = estimate(blocks, text: text, width: width) {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("seed", nil, body)
                #endif
                apply(body, in: reader, provisional: true)
            }
        }
        let map = text.mathMap
        // Once the user passes us, don't fill a gap above the current
        // viewport or run a deferred restoration.
        if index == nil, let top = layout.textViewportLayoutController.viewportRange?.location,
           manager.offset(from: document.location, to: top) > map.display(blocks[next].range.location) {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("overtaken", nil, Double(next))
            #endif
            reader.geometry = nil
            return false
        }
        defer { spent += ProcessInfo.processInfo.systemUptime - start }
        while next < blocks.count {
            let block = blocks[next]
            guard block.text.utf8.count <= 4096 else {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("skipBlock", nil, Double(next))
                #endif
                reader.geometry = nil
                return false
            }
            let begin = map.display(block.range.location)
            let first = next
            var bytes = 0
            // Avoid rediscovering the same run of adjacent paragraphs in
            // TextKit. Keep large blocks and tables individually interruptible.
            repeat {
                bytes += blocks[next].text.utf8.count
                next += 1
            } while next < blocks.count && next - first < 8 &&
                (index.map { next <= $0 } ?? (!block.embedded && !blocks[next].embedded)) &&
                bytes + blocks[next].text.utf8.count <= 4096
            let end = next == blocks.count ? text.textStorage?.length ?? 0 : map.display(blocks[next].range.location)
            if begin == end { continue }
            guard end > begin, let from = manager.location(document.location, offsetBy: begin),
                  let to = manager.location(from, offsetBy: end - begin),
                  let span = NSTextRange(location: from, end: to) else { reader.geometry = nil; return false }
            layout.ensureLayout(for: span)
            if block.embedded, block.isMermaid || block.displayMath != nil, !map.isHidden(block.range.location),
               let fragment = layout.textLayoutFragment(for: from), fragment.state == .layoutAvailable {
                graphics.append((first, fragment.layoutFragmentFrame.minY + text.textContainerOrigin.y, block.displayMath != nil))
            }
            let elapsed = ProcessInfo.processInfo.systemUptime - start
            if next == blocks.count { break }
            if let index {
                if next > index { return true }
                // Reserve at least half the total for later, interruptible
                // work. A large prefix falls back to ordinary viewport layout.
                if elapsed >= Self.budget / 2 {
                    #if GLANCY_BENCH
                    ScrollProbe.active?.note("prefixBudget", nil, Double(next))
                    #endif
                    reader.geometry = nil
                    return false
                }
            } else if elapsed >= 0.002 {
                #if GLANCY_BENCH
                if spent + elapsed >= Self.budget { ScrollProbe.active?.note("budget") }
                #endif
                if spent + elapsed >= Self.budget { reader.geometry = nil; return false }
                return true
            }
        }
        let body = layout.usageBoundsForTextContainer.height
        #if GLANCY_BENCH
        ScrollProbe.active?.note("measured", nil, body + 2 * text.textContainerInset.height)
        #endif
        finished = true
        if reader.measured.count >= 2 && reader.measured[width] == nil { reader.measured.removeAll() }
        reader.measured[width] = body
        apply(body, in: reader)
        return false
    }
}
