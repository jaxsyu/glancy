#if GLANCY_BENCH
import AppKit
import ReaderCore
import os.signpost

// A separate opt-in pass for correlating simulated input with individual
// attachments. Workers share only timestamps and numeric metadata.
final class ScrollStages {
    private let zero: UInt64
    private let lock = NSLock()
    private var events: [String: [[Double]]] = [:]
    private var count = 0
    init(_ zero: UInt64) { self.zero = zero }

    func record(_ name: String, _ offset: Int = -1, _ value: Double = 0,
                since: Double? = nil, at: UInt64 = DispatchTime.now().uptimeNanoseconds) {
        let end = (Double(at) - Double(zero)) / 1e6
        append(name, [end, since.map { end - $0 } ?? 0, Double(offset), value])
    }

    func recordRange(_ view: NSScrollView, frameHeight: CGFloat) {
        let now = Double(DispatchTime.now().uptimeNanoseconds - zero) / 1e6
        let clip = view.contentView, bounds = clip.bounds, rect = clip.documentRect
        let bar = view.verticalScroller
        append("liveGeometry", [now, bounds.minY, bounds.height, rect.minY, rect.height,
                                frameHeight, bar?.doubleValue ?? -1, bar?.knobProportion ?? -1])
    }

    private func append(_ name: String, _ row: [Double]) {
        lock.withLock {
            count += 1
            guard count <= 32000 else { return }
            events[name, default: []].append(row)
        }
    }

    func drain() -> [String: [[Double]]] {
        lock.withLock {
            if count > 32000 { events["overflow"] = [[Double(count)]] }
            defer { events = [:]; count = 0 }
            return events
        }
    }
}

// Opt in for a single foreground Bench window. Buffer timestamps in memory
// until the driver asks for them. No display/layout calls in the sampler.
final class ScrollProbe {
    static let active = ProcessInfo.processInfo.environment["GLANCY_SCROLL"].map(ScrollProbe.init)
    private let width: CGFloat
    private let height: CGFloat
    private var spans: [String: [[Double]]] = [:]
    private var frames: [[Double]] = []
    private var mounted = Set<Int>()
    private var seen = Set<Int>()
    private let points = OSLog(subsystem: "org.glancy.reader.bench", category: .pointsOfInterest)
    let live: TrackpadProbe?
    let stages: ScrollStages?
    private let marginInput: Bool
    private let step: Int32
    let zero = DispatchTime.now().uptimeNanoseconds
    private var clock: Double { Double(DispatchTime.now().uptimeNanoseconds - zero) / 1e6 }

    private init(_ value: String) {
        live = ProcessInfo.processInfo.environment["GLANCY_BENCH_TRACKPAD"] == "1" ? TrackpadProbe(zero) : nil
        let env = ProcessInfo.processInfo.environment
        stages = live == nil && env["GLANCY_SCROLL_DETAIL"] == "1" ? ScrollStages(zero) : nil
        marginInput = live == nil && env["GLANCY_SCROLL_MARGIN"] == "1"
        step = live == nil && env["GLANCY_SCROLL_READING"] == "1" ? 32 : 125
        let dimensions = value.split(separator: "x").compactMap { Int($0) }
        width = CGFloat(dimensions.first ?? 920)
        height = CGFloat(dimensions.dropFirst().first ?? 790)
    }

    func configure(_ window: NSWindow) {
        window.appearance = NSAppearance(named: ProcessInfo.processInfo.environment["GLANCY_SCROLL_LIGHT"] == "1" ? .aqua : .darkAqua)
        window.setContentSize(NSSize(width: width, height: height))
    }

    func start() -> Double { clock }

    func note(_ name: String, _ start: Double? = nil, _ value: Double = 0) {
        let t = clock
        if let live { live.note(name, t, start, value); return }
        spans[name, default: []].append([t, start.map { t - $0 } ?? 0, value])
    }

    func mount(_ offset: Int) {
        mounted.insert(offset)
        note(seen.insert(offset).inserted ? "mount" : "remount", nil, Double(mounted.count))
    }

    func unmount(_ offset: Int) {
        live?.remove(offset)
        mounted.remove(offset)
        note("unmount")
    }

    func sample(_ md: MarkdownReader, phase: Int = 0, delta: Double = 0, hit: Int = 0) {
        let bar = md.view.verticalScroller
        let clip = md.view.contentView.bounds
        if let stages, phase != 0, let layout = md.text.textLayoutManager, let manager = layout.textContentManager {
            let viewport = layout.textViewportLayoutController.viewportRange
            let first = viewport.map { manager.offset(from: manager.documentRange.location, to: $0.location) } ?? -1
            stages.record("visibleStart", first, clip.minY)
        }
        frames.append([clock, clip.minY, md.text.frame.height, clip.height,
                       bar?.knobProportion ?? -1, bar?.doubleValue ?? -1,
                       Double(phase), delta, Double(hit),
                       Double(clock_gettime_nsec_np(CLOCK_THREAD_CPUTIME_ID)) / 1e6])
    }

    func take(_ md: MarkdownReader) -> [String: Any] {
        sample(md)
        defer { spans = [:]; frames = [] }
        return ["spans": spans, "frames": frames, "layout": md.settings.values, "stages": stages?.drain() ?? [:],
                "originNS": zero, "maxHz": md.view.window?.screen?.maximumFramesPerSecond ?? 0,
                "light": md.text.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .aqua, "column": md.text.textContainer?.containerSize.width ?? 0,
                "blocks": md.text.model?.blocks.count ?? 0, "mounted": md.text.mountedProviders.count]
    }

    // Separate sampled-composite run only. Look at this Bench window's
    // body, excluding the scroller. Store counts and durations, never pixels.
    private func sampleBody(_ window: NSWindow) -> DispatchSourceTimer? {
        guard let stages, window.isKeyWindow, window.isVisible,
              ProcessInfo.processInfo.environment["GLANCY_SCROLL_COMPOSITES"] == "1" else { return nil }
        let number = CGWindowID(window.windowNumber), base = zero
        let timer = DispatchSource.makeTimerSource(queue: DispatchQueue(label: "org.glancy.bench.composite"))
        var previous: [UInt8] = []
        timer.setEventHandler {
            autoreleasepool {
                let start = DispatchTime.now().uptimeNanoseconds
                guard let image = CGWindowListCreateImage(.null, .optionIncludingWindow, number,
                                                          [.boundsIgnoreFraming, .nominalResolution]),
                      image.bitsPerPixel == 32, image.width > 120, image.height > 160,
                      let data = image.dataProvider?.data, let bytes = CFDataGetBytePtr(data),
                      CFDataGetLength(data) >= image.bytesPerRow * image.height else { return }
                var sample: [UInt8] = []
                sample.reserveCapacity(image.width * image.height / 16)
                var different = 0, ink = 0
                for y in stride(from: 80, to: image.height - 20, by: 4) {
                    let row = bytes.advanced(by: y * image.bytesPerRow)
                    for x in stride(from: 48, to: image.width - 48, by: 4) {
                        let value = row[4 * x + 1]
                        if value < 150 { ink += 1 }
                        if sample.count < previous.count, abs(Int(value) - Int(previous[sample.count])) > 20 {
                            different += 1
                        }
                        sample.append(value)
                    }
                }
                stages.record("bodyChange", different, Double(ink), since: Double(start - base) / 1e6)
                previous = sample
            }
        }
        timer.schedule(deadline: .now(), repeating: .milliseconds(8))
        timer.activate()
        return timer
    }

    // Local pixel events, paced on the main queue. A late callback leaves a
    // gap instead of sending a burst to catch up. No global event injection.
    func run(_ command: String, reader: ReaderWindow, finish: @escaping () -> Void) {
        guard let window = reader.window, let md = reader.markdown else { finish(); return }
        let clip = md.view.contentView
        let reverse = command == "reverse", flick = command == "flick"
        let middle = command == "middle"
        let lower = command == "lower", nearEnd = command == "lastScreen"
        let approachEnd = command == "approachEnd"
        let read = command == "readUp" || command == "readDown" || approachEnd
        var n = 0, lifted = false
        let direction: Int32 = command == "up" || command == "readUp" ? 1 : -1
        let tick: UInt64 = 16_667_000
        let id = OSSignpostID(log: points)
        let sampler = read ? sampleBody(window) : nil
        func done() {
            sampler?.cancel()
            os_signpost(.end, log: points, name: "Scroll", signpostID: id)
            finish()
        }
        func next() {
            let time = DispatchTime.now()
            let y = clip.bounds.minY
            let edge = direction > 0 ? y < 1 : clip.bounds.maxY >= md.text.frame.height - 1
            let rest = md.text.frame.height - clip.bounds.maxY
            let remaining = direction > 0 ? y : rest
            let reached = (lower && y >= 0.70 * (md.text.frame.height - clip.bounds.height))
                || (nearEnd && rest <= clip.bounds.height)
            let phase, coast: Int64
            let dy: Int32
            if lifted && read {
                // A local finger lift, decaying momentum, then a reversal
                // without waiting for the document to finish preparation.
                guard n <= 28 else { done(); return }
                phase = 0
                coast = n == 0 ? 1 : n == 28 ? 3 : 2
                dy = coast == 3 ? 0 : direction * Int32(min(max(remaining, 0).rounded(.up),
                                                            195 * pow(0.85, Double(n))))
            } else if lifted {
                guard flick, n <= 45 else { done(); return }
                phase = 0
                coast = n == 0 ? 1 : n == 45 ? 3 : 2
                dy = coast == 3 ? 0 : -Int32(240 * pow(0.91, Double(n)))
            } else if n >= (flick ? 9 : reverse ? 42 : 550) || (n > 1 && !reverse && !flick &&
                       (edge || reached || (read && remaining <= 970) || (middle && clip.bounds.midY >= md.text.frame.height / 2))) {
                (phase, coast, dy) = (4, 0, 0)
                lifted = true
                n = -1
            } else {
                phase = n == 0 ? 1 : 2
                coast = 0
                dy = reverse ? (n < 24 ? -165 : 165) : flick ? -240 : direction * (read || lower || nearEnd ? 200 : step)
            }
            let x = marginInput ? clip.bounds.minX + 8 : clip.bounds.midX
            let point = clip.convert(NSPoint(x: x, y: clip.bounds.midY), to: nil)
            guard let hit = window.contentView?.hitTest(point),
                  let cg = CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 1,
                                   wheel1: dy, wheel2: 0, wheel3: 0) else { done(); return }
            cg.timestamp = time.uptimeNanoseconds
            cg.location = CGPoint(x: point.x, y: (NSScreen.screens.first?.frame.maxY ?? 0) - point.y)
            // Keep the pre-drag approach discrete throughout. Starting a
            // precise gesture for just the first step leaves AppKit tracking
            // the old origin until mouse-up. Preserve the actual read series.
            if lower || nearEnd || approachEnd || phase != 1 {
                cg.setIntegerValueField(.scrollWheelEventIsContinuous, value: 0)
            }
            cg.setIntegerValueField(.scrollWheelEventScrollPhase, value: phase)
            cg.setIntegerValueField(.scrollWheelEventMomentumPhase, value: coast)
            guard let event = NSEvent(cgEvent: cg) else { done(); return }
            note("input", nil, Double(dy))
            let kind = hit is DiagramCanvas ? 2 : (hit as? LinkedText)?.table != nil ? 1 : 0
            let code = Int(coast == 0 ? phase : 10 + coast)
            sample(md, phase: code, delta: event.scrollingDeltaY, hit: kind)
            let start = clock
            // A local momentum event has no hardware target for the coasting deltas.
            if coast == 2 { hit.scrollWheel(with: event) }
            else { window.sendEvent(event) }
            note("event", start, clip.bounds.minY - y)
            n += 1
            DispatchQueue.main.asyncAfter(deadline: time + .nanoseconds(Int(tick)), execute: next)
        }
        os_signpost(.begin, log: points, name: "Scroll", signpostID: id)
        next()
    }

    func click(_ title: String, in reader: ReaderWindow) -> [String: Any] {
        if reader.surface?.visibleSidebar == nil { reader.showOutline(nil) }
        guard let item = reader.surface?.visibleSidebar?.tree.items.first(where: { $0.title == title }) else { return [:] }
        return click(item, in: reader)
    }

    // Resolve the endpoint on the current revision. A title alone can
    // identify a different chapter, including when validating the result.
    func clickBoundary(_ edge: String, in reader: ReaderWindow) -> [String: Any] {
        guard edge == "first" || edge == "last", let md = reader.markdown,
              let entries = md.outline?.entries, let entry = edge == "first" ? entries.first : entries.last,
              let tree = reader.surface?.visibleSidebar?.tree, tree.revision == reader.session.revision,
              let item = tree.items.first(where: { $0.heading == entry }) else { return [:] }
        var result = click(item, in: reader)
        guard !result.isEmpty else { return [:] }
        result["revision"] = tree.revision
        result["entries"] = entries.count
        result["occurrence"] = entry.occurrence
        result["block"] = entry.block
        result["range"] = [entry.range.location, entry.range.length]
        result["selectedBlock"] = md.headingIndex
        return result
    }

    private func click(_ item: NavigationTree.Item, in reader: ReaderWindow) -> [String: Any] {
        guard let window = reader.window, let panel = reader.surface?.visibleSidebar else { return [:] }
        let list = panel.outline
        let row = list.row(forItem: item)
        guard row >= 0 else { return [:] }
        list.scrollRowToVisible(row)
        let rect = list.rect(ofRow: row)
        let point = list.convert(NSPoint(x: rect.midX, y: rect.midY), to: nil)
        func mouse(_ type: NSEvent.EventType) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: point, modifierFlags: [],
                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                context: nil, eventNumber: 1, clickCount: 1, pressure: 1)!
        }
        let height = reader.markdown?.text.frame.height ?? 0
        let start = clock
        NSApp.postEvent(mouse(.leftMouseUp), atStart: true)
        window.sendEvent(mouse(.leftMouseDown))
        return ["row": row, "floating": panel.floating, "before": height, "clickMs": clock - start,
                "after": reader.markdown?.text.frame.height ?? 0]
    }

    func target(_ title: String, in reader: ReaderWindow) -> [String: Any] {
        guard let md = reader.markdown, let panel = reader.surface?.sidebar,
              let item = panel.tree.items.first(where: { $0.title == title }), let index = item.heading?.block,
              let block = md.text.model?.blocks[index] else { return [:] }
        let clip = md.view.contentView.bounds
        let range = NSRange(location: md.text.mathMap.display(block.range.location), length: 1)
        var result: [String: Any] = ["origin": clip.minY, "height": md.text.frame.height, "clip": clip.height,
                                     "top": md.topBlock() ?? -1, "block": index, "rowLit": panel.highlighted(item),
                                     "open": reader.surface?.visibleSidebar != nil]
        result["current"] = panel.current?.title
        result["marked"] = panel.marked?.title
        result["model"] = panel.tree.current(in: reader)?.title
        if let rect = md.rect(for: range) {
            result["y"] = rect.minY - clip.minY
            result["visible"] = !rect.isEmpty && clip.intersects(rect)
        }
        return result
    }
}
#endif
