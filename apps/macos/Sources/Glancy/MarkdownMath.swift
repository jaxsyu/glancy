import AppKit
import ReaderCore

struct MathRun {
    let block: Int
    var range: NSRange
    let request: MathRequest
}

// One outstanding request per visible document. Re-evaluate the viewport
// after every reply, including after a jump, resize or replacement.
final class MarkdownMath {
    private static let worker = ScriptWorker("GlancyMath")
    private weak var reader: MarkdownReader?
    private var runs: [MathRun]
    private var queued = false
    private var active: Int?
    private var cache: [MathRequest: MathDrawing] = [:]
    private var order: [MathRequest] = []
    private var failed = Set<Int>()
    private(set) var bytes = 0
    private var revealed = Set<Int>()
    #if GLANCY_BENCH
    private(set) var firstRequest: UInt64 = 0
    private(set) var firstReply: UInt64 = 0
    private(set) var started = 0
    private(set) var reused = 0
    var intercept: ((@escaping () -> Void) -> Void)?
    var busy: Bool { active != nil || queued }
    #endif

    init?(reader: MarkdownReader, runs: [MathRun]) {
        guard !runs.isEmpty else { return nil }
        self.reader = reader
        self.runs = runs
    }

    func moveTargets(_ move: (Int) -> Int) {
        for i in runs.indices { runs[i].range.location = move(runs[i].range.location) }
        revealed = Set(revealed.map(move))
    }

    func schedule() {
        guard !queued, active == nil else { return }
        queued = true
        DispatchQueue.main.async { [weak self] in
            self?.queued = false
            self?.advance()
        }
    }

    func reveal(_ marks: [NSRange]) {
        revealed.removeAll(keepingCapacity: true)
        if !marks.isEmpty {
            var i = 0
            for run in runs where !run.request.display {
                while i < marks.count && NSMaxRange(marks[i]) <= run.range.location { i += 1 }
                guard i < marks.count else { break }
                if marks[i].location < NSMaxRange(run.range) { revealed.insert(run.range.location) }
            }
        }
        if let reader {
            let hidden = reader.text.mathMap.items.filter { revealed.contains($0.run.range.location) }
            reader.replaceMath(removing: hidden.map(\.run), adding: [])
        }
        schedule()
    }

    private func advance() {
        guard active == nil, let reader, reader.math === self, let model = reader.text.model,
              let layout = reader.text.textLayoutManager, let manager = layout.textContentManager else { return }
        let text = reader.text
        let start = manager.documentRange.location
        let visible = text.visibleRect.insetBy(dx: 0, dy: -100)
        let lower: Int, upper: Int
        if let viewport = layout.textViewportLayoutController.viewportRange, !viewport.isEmpty {
            lower = text.mathMap.source(manager.offset(from: start, to: viewport.location))
            upper = text.mathMap.source(manager.offset(from: start, to: viewport.endLocation))
        } else {
            // A resized viewport can be temporarily empty even with visible text.
            let first = text.characterIndexForInsertion(at: visible.origin)
            let last = text.characterIndexForInsertion(at: NSPoint(x: visible.maxX, y: visible.maxY))
            lower = text.mathMap.source(first)
            upper = text.mathMap.source(last) + 1
        }
        var lo = 0, hi = runs.count
        while lo < hi {
            let mid = (lo + hi) / 2
            if NSMaxRange(runs[mid].range) <= lower { lo = mid + 1 } else { hi = mid }
        }
        var add: [InlineMath] = []
        var next: Int?
        let selected = text.hasExplicitSelection ? text.mathMap.source(text.selectedRange()) : nil
        var capacity = 512
        if text.mathMap.items.count > 448 {
            capacity -= text.mathMap.items.filter {
                $0.run.range.location >= lower && $0.run.range.location < upper
            }.count
        }
        for index in lo..<runs.count {
            let run = runs[index]
            if run.range.location >= upper || add.count >= 64 { break }
            let key = run.request
            if text.mathMap.isHidden(run.range.location) || failed.contains(index) || revealed.contains(run.range.location) { continue }
            let block = model.blocks[run.block]
            let item = key.display ? reader.attachment(block) : nil
            if key.display {
                guard let math = item?.math, item?.content != nil, math.drawing == nil else { continue }
            } else {
                guard add.count < capacity else { continue }
                if let selected, NSIntersectionRange(selected, run.range).length > 0,
                   !NSLocationInRange(run.range.location, selected) || NSMaxRange(run.range) > NSMaxRange(selected) {
                    continue
                }
                let offset = text.mathMap.display(run.range.location)
                guard let storage = text.textStorage, offset < storage.length,
                      storage.attribute(.attachment, at: offset, effectiveRange: nil) == nil,
                      let loc = manager.location(start, offsetBy: offset),
                      let fragment = layout.textLayoutFragment(for: loc), fragment.state == .layoutAvailable,
                      fragment.layoutFragmentFrame.offsetBy(dx: 0, dy: text.textContainerOrigin.y).intersects(visible)
                else { continue }
            }
            guard let drawing = cache[key] else {
                if next == nil { next = index }
                continue
            }
            #if GLANCY_BENCH
            reused += 1
            #endif
            if order.last != key {
                order.removeAll { $0 == key }
                order.append(key)
            }
            if let item {
                let previous = item.blockHeight
                item.math?.drawing = drawing
                if let math = item.math, math.showingSource {
                    item.mathControls?.update()
                } else {
                    item.updateMath()
                    if previous != item.blockHeight { reader.reflowBlock(item, previousHeight: previous) }
                }
            } else {
                add.append(InlineMath(run, drawing: drawing, size: reader.settings.bodySize))
            }
        }
        if !add.isEmpty {
            let excess = max(0, text.mathMap.items.count + add.count - 512)
            let remove = text.mathMap.items.lazy.filter {
                $0.run.range.location < lower || $0.run.range.location >= upper
            }.prefix(excess).map(\.run)
            reader.replaceMath(removing: Array(remove), adding: add)
            schedule()
        }
        // Give the visible runs first choice of the existing serial worker.
        // Only the scalar height survives eviction of the cached drawing.
        if next == nil, add.isEmpty, let geometry = reader.geometry {
            for block in geometry.earlyEquations(in: reader) {
                guard let item = reader.attachment(model.blocks[block]), item.content == nil,
                      let math = item.math, !math.measured, !math.source, !math.temporary,
                      let index = runs.firstIndex(where: { $0.block == block && $0.request.display }),
                      !failed.contains(index) else { continue }
                guard let drawing = cache[runs[index].request] else { next = index; break }
                let previous = item.blockHeight
                math.measure(drawing)
                reader.reserveHeight(item, previous: previous)
                break
            }
        }
        guard let index = next else { return }
        let key = runs[index].request
        active = index
        #if GLANCY_BENCH
        started += 1
        #endif
        Self.worker.queue.async { [weak self] in
            guard self != nil else { return }
            #if GLANCY_BENCH
            let sent = DispatchTime.now().uptimeNanoseconds
            #endif
            let drawing = autoreleasepool { () -> MathDrawing? in
                guard let data = try? Self.worker.request(key, limit: 2_800_000),
                      let raster = try? JSONDecoder().decode(MathRaster.self, from: data) else { return nil }
                return MathDrawing(raster)
            }
            #if GLANCY_BENCH
            let received = DispatchTime.now().uptimeNanoseconds
            #endif
            DispatchQueue.main.async { [weak self] in
                let deliver = { [weak self] in self?.finish(index, drawing: drawing) }
                #if GLANCY_BENCH
                if self?.firstRequest == 0 {
                    self?.firstRequest = sent
                    self?.firstReply = received
                }
                if let intercept = self?.intercept { intercept { deliver() }; return }
                #endif
                deliver()
            }
        }
    }

    private func finish(_ index: Int, drawing: MathDrawing?) {
        guard let reader, reader.math === self, active == index else { return }
        active = nil
        defer { schedule() }
        guard let drawing else {
            failed.insert(index)
            return
        }
        let key = runs[index].request
        cache[key] = drawing
        order.append(key)
        bytes += drawing.bytes
        while bytes > 12 * 1024 * 1024 || order.count > 128 {
            // Do not cycle through a single extremely dense visible paragraph.
            // Keep current attachments, leaving excess formulas as readable TeX.
            let visible = reader.text.textLayoutManager?.textViewportLayoutController.viewportRange
            let manager = reader.text.textLayoutManager?.textContentManager
            var pinned = Set<MathRequest>()
            if let visible, let manager {
                let start = manager.documentRange.location
                let lower = manager.offset(from: start, to: visible.location)
                let upper = manager.offset(from: start, to: visible.endLocation)
                for item in reader.text.mathMap.items where item.offset >= lower && item.offset < upper {
                    pinned.insert(item.run.request)
                }
            }
            let evict = order.firstIndex { !pinned.contains($0) } ?? order.count - 1
            let old = order.remove(at: evict)
            if old == key { failed.insert(index) }
            if let removed = cache.removeValue(forKey: old) {
                bytes -= removed.bytes
                let expand = reader.text.mathMap.items.filter { $0.drawing === removed }
                reader.replaceMath(removing: expand.map(\.run), adding: [])
            }
        }
    }
}
