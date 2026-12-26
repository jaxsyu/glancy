import AppKit
import CoreVideo
import ReaderCore

// A pass belongs to one reader, projection and column. TextKit retains its
// own fragments. Measuring a range never mounts views or requests resources.
final class MarkdownGeometry {
    private static let budget: TimeInterval = 0.060
    private static let earlyLimit = 4
    private static let sampleLimit = 512
    private static let batchBytes = 4096
    private var hasGap = false
    private var estimateOnly = false
    private var overtaken = false
    private var rewrappedY: CGFloat?
    var waitingForTop: Bool { estimateOnly && overtaken && provisionalHeight == nil }
    private var coveredThrough = 0
    private var pendingPrefix: Int?
    private var next = 0
    private var spent: TimeInterval = 0
    private var scheduled = false
    private var finished = false
    private var initial = true
    private(set) var provisionalHeight: CGFloat?

    // An interrupted pass can still account for known block height changes.
    // This projection is never a reusable column measurement.
    private var projectedBody: CGFloat?
    private var estimatedStarts: [CGFloat] = []

    private var clock: CVDisplayLink?
    private var graphics: [(index: Int, y: CGFloat, equation: Bool)] = []
    private var previousY: CGFloat = 0
    private var attempted = Set<Int>()
    private var nearby = Set<Int>()
    private var ahead: DiagramRenderer.Ticket?
    private var readingFirstScreens = false

    #if GLANCY_BENCH
    // Exercise a late attachment change without relying on the machine
    // landing exactly on the budget at the end of the initial pass.
    func exhaustAfterMeasurement() -> Bool {
        guard finished else { return false }
        spent = Self.budget
        return true
    }
    #endif

    // Only start on forward motion. While reading the first two screens,
    // resolve a small number of unknown heights where the thumb is still
    // close to the top. Keep the controls on the shorter viewport horizon.
    func scrolled(in reader: MarkdownReader, aligning: Bool = false) {
        // A change of fragment coordinates is not a reversal of user input.
        if aligning {
            previousY = reader.view.contentView.bounds.minY
            return
        }
        if estimateOnly {
            if provisionalHeight != nil { reader.text.needsLayout = true }
            let y = reader.view.contentView.bounds.minY
            let returning = rewrappedY.map { previousY < y && y < $0 } ?? false
            previousY = y
            if overtaken, y <= 1 || returning, spent < Self.budget,
               reader.headingIndex == nil, reader.query.isEmpty, !reader.text.inLiveResize {
                // On an early reversal continue beyond the measured prefix.
                // advance checks that the viewport hasn't already passed it.
                overtaken = false
                estimateOnly = false
                rewrappedY = nil
                if y <= 1 {
                    initial = true
                    hasGap = false
                    next = 0
                }
                schedule(in: reader)
            }
            return
        }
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
        reader.discardMeasurements()
        let following = graphics.first { blocks[$0.index].range.location > offset }
        invalidate(following?.index ?? last, in: reader)
        return true
    }

    deinit {
        ahead?.receive = nil
        pause()
    }

    func pause() {
        if let clock { CVDisplayLinkStop(clock) }
        clock = nil
        scheduled = false
    }

    func schedule(in reader: MarkdownReader) {
        guard !scheduled, !finished, !estimateOnly else { return }
        scheduled = true
        DispatchQueue.main.async { [weak self, weak reader] in
            guard let self, let reader, reader.geometry === self else { return }
            guard !self.finished else { self.pause(); return }
            if self.advance(in: reader) { self.continueOnRefresh(in: reader) }
            else { self.pause() }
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
            if !self.advance(in: reader) { self.pause() }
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

    // Count only a continuous, unedited prefix. The last ensured fragment
    // gives its actual start without laying out any of the remaining text.
    private func prefixGrowth(in text: ReadingText) -> CGFloat {
        guard next > 0, next < estimatedStarts.count,
              let block = text.model?.blocks[next - 1], !text.mathMap.isHidden(block.range.location),
              let layout = text.textLayoutManager, let manager = layout.textContentManager,
              let from = manager.location(manager.documentRange.location,
                                          offsetBy: text.mathMap.display(block.range.location)),
              let fragment = layout.textLayoutFragment(for: from), fragment.state == .layoutAvailable
        else { return 0 }
        return max(0, fragment.layoutFragmentFrame.minY - estimatedStarts[next - 1])
    }

    // Reserve known growth now rather than leaving TextKit to report all
    // earlier chart changes together as the last tables enter the viewport.
    private func stopMeasuring(in reader: MarkdownReader, includePrefix: Bool = false) {
        if includePrefix, !hasGap, reader.headingIndex == nil, let body = projectedBody {
            let adjusted = body + prefixGrowth(in: reader.text)
            projectedBody = adjusted
            apply(adjusted, in: reader, provisional: true)
        } else {
            projectedBody = nil
        }
        estimatedStarts = []
        guard provisionalHeight != nil || overtaken else { reader.geometry = nil; return }
        graphics.removeAll()
        ahead?.receive = nil
        ahead = nil
        estimateOnly = true
        if provisionalHeight != nil { reader.text.needsLayout = true }
    }

    // A live rewrap may temporarily have no viewport range. Do not start a
    // pass at block zero behind the reader, or discard the chance to resume.
    func waitForTop(in reader: MarkdownReader, includePrefix: Bool = false) {
        guard !finished else { return }
        #if GLANCY_BENCH
        ScrollProbe.active?.note("overtaken", nil, Double(next))
        #endif
        overtaken = true
        if includePrefix, !estimateOnly, !hasGap, next > 0 {
            previousY = reader.view.contentView.bounds.minY
            rewrappedY = previousY
        }
        stopMeasuring(in: reader, includePrefix: includePrefix)
    }

    func didLayout(in reader: MarkdownReader) {
        guard !finished, let layout = reader.text.textLayoutManager,
              let manager = layout.textContentManager else { return }
        let document = manager.documentRange
        let viewport = layout.textViewportLayoutController.viewportRange
        if let range = viewport, !range.isEmpty {
            if manager.offset(from: document.location, to: range.location) <= coveredThrough {
                coveredThrough = max(coveredThrough, manager.offset(from: document.location, to: range.endLocation))
            }
            if manager.offset(from: range.endLocation, to: document.endLocation) > 0 { return }
        }
        guard estimateOnly, provisionalHeight != nil || viewport?.isEmpty == false else { return }
        let body = layout.usageBoundsForTextContainer.height
        guard body > 0, body.isFinite else { reader.geometry = nil; return }
        // Neither a jump to the end nor an empty viewport proves a full read.
        if viewport?.isEmpty == false, coveredThrough == reader.text.textStorage?.length,
           let width = reader.text.textContainer?.containerSize.width {
            reader.rememberHeight(body, for: width)
            reader.geometry = nil
            #if GLANCY_BENCH
            ScrollProbe.active?.note("readHeight", nil, body)
            #endif
        }
        // Release the floor even if an earlier image edit left a gap. In
        // that case observe ordinary layouts on a later read, without a
        // display link, extra layout requests or further frame changes.
        if provisionalHeight != nil { apply(body, in: reader) }
    }

    func invalidate(_ index: Int, in reader: MarkdownReader, heightChange: CGFloat? = nil) {
        // An edit above the viewport can invalidate already visited text.
        // Rewind in the old projection before an inline formula replaces it.
        if coveredThrough > 0, let block = reader.text.model?.blocks[index] {
            coveredThrough = min(coveredThrough, reader.text.mathMap.display(block.range.location))
        }
        // An edit invalidates the starting positions. Only a known block
        // delta can carry the provisional total through the edit.
        estimatedStarts = []
        if let heightChange, let body = projectedBody {
            projectedBody = body + heightChange
            if estimateOnly, provisionalHeight != nil, heightChange > 0 {
                apply(body + heightChange, in: reader, provisional: true)
            }
        } else { projectedBody = nil }
        if estimateOnly { return }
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

    static func needsAttachmentPass(_ embedded: [Block], map: MathProjection, width: CGFloat?,
                                    attachment: (Block) -> BlockAttachment?) -> Bool {
        // Never scan an arbitrarily large set of folded attachments on open.
        if embedded.count > sampleLimit { return true }
        return embedded.contains { block in
            guard !map.isHidden(block.range.location) else { return false }
            if block.kind == .table { return attachment(block)?.metrics.table?.viewport != width }
            return attachment(block)?.content == nil
        }
    }

    // The reader already counted embedded blocks. A stratum's representative
    // may give them too much or too little weight. Use the two capped means
    // to correct just that difference, without another pass over the document.
    private struct SampleMix {
        var weight = 0
        var items: CGFloat = 0
        var text: CGFloat = 0

        mutating func add(_ value: CGFloat, embedded: Bool, count: Int) {
            if embedded {
                weight += count
                items += CGFloat(count) * value
            } else {
                text += CGFloat(count) * value
            }
        }

        func correction(embedded: Int, total: Int) -> CGFloat {
            guard weight > 0, weight < total else { return 0 }
            let difference = items / CGFloat(weight) - text / CGFloat(total - weight)
            return CGFloat(embedded - weight) * difference
        }
    }

    // Limit the cost of the initial estimate, not the length of the document.
    // Sample one block per stratum. Never replicate a single unusually tall
    // attachment or paragraph at every unsampled position.
    static func estimate(_ blocks: [Block], embeddedCount: Int, storage: NSAttributedString, map: MathProjection,
                         bodySize: CGFloat, images: [Int: Illustration], width: CGFloat, viewportHeight: CGFloat,
                         recordStart: ((CGFloat) -> Void)? = nil) -> CGFloat? {
        guard !blocks.isEmpty, width > 0 else { return nil }
        var height: CGFloat = 0
        var remainingBytes = 64 * 1024
        let samples = min(sampleLimit, blocks.count)
        let mixed = samples < blocks.count && embeddedCount > 0 && embeddedCount < blocks.count
        var content = SampleMix(), gaps = SampleMix()
        for i in 0..<samples {
            // A sampled stratum cannot locate an individual block.
            if samples == blocks.count { recordStart?(height) }
            let lower = i * blocks.count / samples
            let count = (i + 1) * blocks.count / samples - lower
            // A fixed cycle can miss every listing in a repeating document.
            // i + 2i(i + 1) permutes the power-of-two slots, keeping both ends.
            let slot = i * (2 * i + 3) % sampleLimit
            let position = mixed ? slot * count / samples : i % count
            let index = lower + position
            let block = blocks[index]
            let offset = block.range.location
            // MarkdownStyle charges the margin before a listing or table
            // to the preceding paragraph. Hidden samples contribute zero.
            let precedesItem = mixed && index + 1 < blocks.count && blocks[index + 1].embedded
            if map.isHidden(offset) {
                if mixed {
                    content.add(0, embedded: block.embedded, count: count)
                    gaps.add(0, embedded: precedesItem, count: count)
                }
                continue
            }
            let display = map.display(offset)
            guard display < storage.length else { return nil }
            let before = height
            let attrs = storage.attributes(at: display, effectiveRange: nil)
            guard let style = attrs[.paragraphStyle] as? NSParagraphStyle else { return nil }
            height += style.paragraphSpacing + style.paragraphSpacingBefore
            if let item = attrs[.attachment] as? BlockAttachment {
                if block.kind == .table && item.metrics.table?.viewport != width {
                    let rows = item.tableRows
                    let area = max(width / 2, width - CGFloat(block.alignments.count) * 24)
                    let lines = max(CGFloat(rows), ceil(CGFloat(block.text.utf8.count) * item.metrics.tableSize / (2 * area)))
                    height += item.metrics.tableLine * lines + CGFloat(rows) * BlockLayout.rowSpace
                } else {
                    height += item.blockHeight
                }
            } else if let picture = images[offset], block.range.length == 1 {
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
                let size = (attrs[.font] as? NSFont)?.pointSize ?? bodySize
                let bytes = block.text.utf8.count
                let units = CGFloat(bytes + block.range.length) / 4
                let line = block.isRule ? 1 : max(style.minimumLineHeight, size)
                let area = max(size, width - style.headIndent + min(0, style.tailIndent))
                // Literal multiline text has full paragraph gaps and rounds
                // up at each newline. Bound the scan independently of file size.
                if bytes > 0, bytes <= remainingBytes, units * size > area {
                    remainingBytes -= bytes
                    let ratio = units * size / (area * CGFloat(bytes))
                    var length = 0
                    for byte in block.text.utf8 {
                        if byte == 10 {
                            height += line * max(1, ceil(CGFloat(length) * ratio)) + style.paragraphSpacing
                            length = 0
                        } else { length += 1 }
                    }
                    height += line * max(1, ceil(CGFloat(length) * ratio))
                } else {
                    height += line * max(1, ceil(units * size / area))
                }
            }
            let capped = min(height - before, max(bodySize, viewportHeight))
            height += CGFloat(count - 1) * capped
            if mixed {
                let gap = min(capped, style.paragraphSpacing)
                content.add(capped - gap, embedded: block.embedded, count: count)
                gaps.add(gap, embedded: precedesItem, count: count)
            }
        }
        if mixed {
            let preceded = embeddedCount - (blocks[0].embedded ? 1 : 0)
            height += content.correction(embedded: embeddedCount, total: blocks.count)
            height += gaps.correction(embedded: preceded, total: blocks.count)
        }
        return height
    }

    // Return the exclusive upper bound. An oversized block remains under
    // viewport control. The next batch can still prepare its neighbours.
    static func batchEnd(_ blocks: [Block], from first: Int, through index: Int?) -> Int {
        let block = blocks[first]
        var bytes = block.text.utf8.count
        guard bytes <= batchBytes else { return first }
        var end = first + 1
        while end < blocks.count, end - first < 8,
              index.map({ end <= $0 }) ?? (!block.embedded && !blocks[end].embedded),
              bytes + blocks[end].text.utf8.count <= batchBytes {
            bytes += blocks[end].text.utf8.count
            end += 1
        }
        return end
    }

    private func apply(_ body: CGFloat, in reader: MarkdownReader, provisional: Bool = false) {
        let text = reader.text
        let measured = reader.documentHeight(body)
        guard measured.isFinite else { return }
        provisionalHeight = provisional ? measured : nil
        // The opening viewport may already contain an entire long paragraph.
        // Shrinking it to a coarse estimate can put the last lines beyond
        // the scroll limit, with no new fragment to trigger a correction.
        if provisional, measured < text.frame.height, let width = text.textContainer?.containerSize.width,
           reader.height(for: width) == nil { return }
        if measured != text.frame.height {
            text.setFrameSize(NSSize(width: text.frame.width, height: measured))
        }
        // Dragging the native thumb can exceed TextKit's current extent.
        // Once the floor is gone, lay out only the now reachable viewport.
        if !provisional, let viewport = text.textLayoutManager?.textViewportLayoutController,
           viewport.viewportRange?.isEmpty != false {
            viewport.layoutViewport()
        }
    }

    // Never shrink TextKit's current extent to fit a projected suffix.
    func reserveTail(to height: CGFloat, in reader: MarkdownReader) {
        guard waitingForTop, height > reader.text.frame.height else { return }
        apply(height - 2 * reader.text.textContainerInset.height, in: reader, provisional: true)
    }

    // Reuse a measured column immediately. Only resolve a prefix if
    // the user hasn't taken over.
    func reserveAfterDrag(through index: Int?, in reader: MarkdownReader) {
        _ = advance(in: reader, through: index, afterDrag: true)
    }

    private func advance(in reader: MarkdownReader, through index: Int? = nil, afterDrag: Bool = false) -> Bool {
        guard !estimateOnly else { return false }
        let text = reader.text
        guard !text.inLiveResize, let window = text.window, window.isVisible, !window.isMiniaturized,
              let blocks = text.model?.blocks, let layout = text.textLayoutManager,
              let manager = layout.textContentManager, let width = text.textContainer?.containerSize.width,
              next < blocks.count else {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("inactive")
            #endif
            reader.geometry = nil
            return false
        }
        if spent >= Self.budget {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("budget")
            #endif
            stopMeasuring(in: reader, includePrefix: true)
            return false
        }
        let document = manager.documentRange
        let start = ProcessInfo.processInfo.systemUptime
        defer { spent += ProcessInfo.processInfo.systemUptime - start }
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("prepare", timing, Double(next)) }
        #endif
        var rewrappedEstimate: CGFloat?
        if initial {
            initial = false
            didLayout(in: reader)
            if let body = reader.height(for: width) {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("reuse", nil, body)
                #endif
                projectedBody = body
                apply(body, in: reader, provisional: true)
            } else if afterDrag || text.visibleRect.minY <= 1, let storage = text.textStorage,
                      let body = Self.estimate(blocks, embeddedCount: text.embeddedCount,
                                               storage: storage, map: text.mathMap,
                                               bodySize: text.style.settings.bodySize,
                                               images: reader.inlineImages, width: width,
                                               viewportHeight: reader.view.contentSize.height,
                                               recordStart: { self.estimatedStarts.append($0) }) {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("seed", nil, body)
                #endif
                if !estimatedStarts.isEmpty { projectedBody = body }
                // An unresolved prefix shortens the anchor coordinate too.
                // Applying a full column estimate now would put all of the
                // missing distance below a reader already near the end.
                if afterDrag, index != nil { rewrappedEstimate = body }
                else { apply(body, in: reader, provisional: true) }
            }
        }
        if afterDrag && index == nil { return false }
        let map = text.mathMap
        // Only an active, unchanged heading may finish its prefix later.
        // Never lay out behind a reader who has moved on.
        if let pendingPrefix, pendingPrefix != reader.headingIndex {
            stopMeasuring(in: reader)
            return false
        }
        if index == nil, pendingPrefix == nil, let visible = layout.textViewportLayoutController.viewportRange,
           !visible.isEmpty, manager.offset(from: document.location, to: visible.location) > map.display(blocks[next].range.location) {
            waitForTop(in: reader)
            return false
        }
        if index == nil, ProcessInfo.processInfo.systemUptime - start >= 0.002 { return true }
        while next < blocks.count {
            let first = next
            let block = blocks[first]
            next = Self.batchEnd(blocks, from: first, through: index ?? pendingPrefix)
            let begin = map.display(block.range.location)
            let end = next == blocks.count ? text.textStorage?.length ?? 0 : map.display(blocks[next].range.location)
            if next == first {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("skipBlock", nil, Double(first))
                #endif
                if !map.isHidden(block.range.location) { hasGap = true }
                next += 1
            } else if begin != end {
                guard end > begin, let from = manager.location(document.location, offsetBy: begin),
                      let to = manager.location(from, offsetBy: end - begin),
                      let span = NSTextRange(location: from, end: to) else { reader.geometry = nil; return false }
                layout.ensureLayout(for: span)
                if block.embedded, block.isMermaid || block.displayMath != nil, !map.isHidden(block.range.location),
                   let fragment = layout.textLayoutFragment(for: from), fragment.state == .layoutAvailable {
                    graphics.append((first, fragment.layoutFragmentFrame.minY + text.textContainerOrigin.y, block.displayMath != nil))
                }
            }
            let elapsed = ProcessInfo.processInfo.systemUptime - start
            if let pendingPrefix, next > pendingPrefix || spent + elapsed >= Self.budget {
                self.pendingPrefix = nil
                stopMeasuring(in: reader)
                reader.checkRewrappedHeading()
                return false
            }
            if next == blocks.count { break }
            if let index {
                if next > index {
                    if let rewrappedEstimate { apply(rewrappedEstimate, in: reader, provisional: true) }
                    return true
                }
                // Reserve at least half the total for later, interruptible
                // work. A large prefix falls back to ordinary viewport layout.
                if elapsed >= Self.budget / 2 {
                    #if GLANCY_BENCH
                    ScrollProbe.active?.note("prefixBudget", nil, Double(next))
                    #endif
                    // When revisiting a measured column, a gap before the
                    // target makes TextKit shorten the whole page at EOF.
                    // Continue only to the selected heading, in normal slices.
                    if index == reader.headingIndex, reader.height(for: width) != nil {
                        pendingPrefix = index
                        return true
                    }
                    if rewrappedEstimate != nil { waitForTop(in: reader) }
                    else { stopMeasuring(in: reader) }
                    return false
                }
            } else if elapsed >= 0.002 {
                if spent + elapsed < Self.budget { return true }
                #if GLANCY_BENCH
                ScrollProbe.active?.note("budget")
                #endif
                stopMeasuring(in: reader, includePrefix: true)
                return false
            }
        }
        // A partial pass improves TextKit's estimates around the gap. Never
        // cache it as a measured column or prefetch from speculative positions.
        if hasGap {
            #if GLANCY_BENCH
            ScrollProbe.active?.note("partial", nil, Double(next))
            #endif
            stopMeasuring(in: reader)
            return false
        }
        let body = layout.usageBoundsForTextContainer.height
        #if GLANCY_BENCH
        ScrollProbe.active?.note("measured", nil, body + 2 * text.textContainerInset.height)
        #endif
        finished = true
        estimatedStarts = []
        projectedBody = body
        reader.rememberHeight(body, for: width)
        apply(body, in: reader)
        return false
    }
}
