#if GLANCY_BENCH
import AppKit
import os.signpost

// One reader, one trial. Times are relative to ScrollProbe's monotonic origin.
// No display link, event monitor, timer or document query drives the recording.
final class TrackpadProbe {
    struct Input {
        let arrival: Double
        let cpu: Double
        let body: Bool
    }

    private let origin: UInt64
    private let points = OSLog(subsystem: "org.glancy.reader.bench", category: .pointsOfInterest)
    private weak var reader: ReaderWindow?
    private var ready: (() -> Void)?
    private var inputs: [[Double]] = []
    private var viewport: [[Double]] = []
    private var markers: [[Double]] = []
    private var blocks: [[Double]] = []
    private var band: [Int: Int] = [:]
    private var overflow = false
    private var stopped = false
    private var firstPaint: Double?

    // ImageIO and image drawing can run outside the main thread.
    private let lock = NSLock()
    private var spans: [String: [[Double]]] = [:]
    private var spanCount = 0
    private var nextID = 0

    init(_ origin: UInt64) {
        self.origin = origin
        inputs.reserveCapacity(4096)
        viewport.reserveCapacity(4096)
    }

    private var time: Double { Double(DispatchTime.now().uptimeNanoseconds - origin) / 1e6 }
    private var cpu: Double { Double(clock_gettime_nsec_np(CLOCK_THREAD_CPUTIME_ID)) / 1e6 }
    private func timestamp(_ event: NSEvent) -> Double { event.timestamp * 1000 - Double(origin) / 1e6 }

    func start() -> Double { time }

    func finish(_ name: String, _ start: Double?, _ id: Double = 0) {
        note(name, time, start, id)
    }

    func identifier() -> Double {
        lock.withLock { nextID += 1; return Double(nextID) }
    }

    func note(_ name: String, _ end: Double, _ start: Double?, _ value: Double) {
        lock.withLock {
            guard spanCount < 120_000 else { spanCount = 120_001; return }
            spanCount += 1
            spans[name, default: []].append([end, start.map { end - $0 } ?? 0, value, Thread.isMainThread ? 1 : 0])
        }
    }

    func attach(_ reader: ReaderWindow, ready: @escaping () -> Void) {
        guard self.reader == nil, let md = reader.markdown else { return }
        self.reader = reader
        self.ready = ready
        if md.text.didPaint { painted(md.text) }
    }

    func painted(_ text: ReadingText) {
        if firstPaint == nil {
            firstPaint = time
            os_signpost(.event, log: points, name: "ReadingPaint")
        }
        guard reader?.markdown?.text === text, let ready else { return }
        self.ready = nil
        snapshot(reader?.markdown)
        DispatchQueue.main.async(execute: ready)
    }

    func snapshot(_ md: MarkdownReader?) {
        guard !stopped, let md, reader?.markdown === md else { return }
        guard viewport.count < 48_000 else { overflow = true; return }
        let bounds = md.view.contentView.bounds
        let bar = md.view.verticalScroller
        viewport.append([time, bounds.minY, md.text.frame.height, bounds.height,
                         bar?.knobProportion ?? -1, bar?.doubleValue ?? -1, cpu,
                         md.text.textContainer?.containerSize.width ?? 0,
                         reader?.surface?.visibleSidebar == nil ? 0 : 1])
    }

    func begin(_ event: NSEvent, in window: NSWindow) -> Input? {
        guard event.type == .scrollWheel, !stopped, reader?.window === window,
              let view = reader?.markdown?.view, window.isKeyWindow, window.attachedSheet == nil else { return nil }
        let t = time, c = cpu
        let p = view.convert(event.locationInWindow, from: nil)
        if inputs.isEmpty { os_signpost(.event, log: points, name: "ReadingScroll") }
        return Input(arrival: t, cpu: c, body: view.bounds.contains(p))
    }

    func end(_ input: Input, _ event: NSEvent) {
        let t = time, c = cpu
        guard inputs.count < 32_000 else { overflow = true; return }
        inputs.append([timestamp(event), input.arrival, t, c - input.cpu,
                       Double(event.phase.rawValue), Double(event.momentumPhase.rawValue),
                       event.hasPreciseScrollingDeltas ? 1 : 0, event.scrollingDeltaX, event.scrollingDeltaY,
                       input.body ? 1 : 0])
    }

    func mark(_ event: NSEvent, in window: NSWindow) -> Bool {
        guard event.type == .keyDown, event.keyCode == 46, !stopped, reader?.window === window,
              window.isKeyWindow, window.attachedSheet == nil, (window.firstResponder as? NSTextView)?.isFieldEditor != true,
              event.modifierFlags.intersection([.command, .control, .option]).isEmpty else { return false }
        if event.isARepeat { return true }
        guard markers.count < 256 else { overflow = true; return true }
        markers.append([timestamp(event), time])
        os_signpost(.event, log: points, name: "ReadingMark")
        return true
    }

    // Only use frames already computed by syncAttachments. No fragment lookup.
    func block(_ offset: Int, type: Double, rect: CGRect, visible: CGRect) {
        let zone = rect.intersects(visible) ? 1 : rect.minY >= visible.maxY ? 2 : -1
        if band[offset] == zone { return }
        guard blocks.count < 16_000 else { overflow = true; return }
        band[offset] = zone
        blocks.append([time, Double(offset), type, Double(zone), rect.minY, rect.height])
    }

    func remove(_ offset: Int) {
        guard band.removeValue(forKey: offset) != nil else { return }
        guard blocks.count < 16_000 else { overflow = true; return }
        blocks.append([time, Double(offset), 0, 0, 0, 0])
    }

    func finish() -> [String: Any] {
        guard !stopped, let md = reader?.markdown else { return [:] }
        snapshot(md)
        stopped = true
        let end = time
        let (work, full) = lock.withLock { () -> ([String: [[Double]]], Bool) in
            defer { spans = [:] }
            return (spans, spanCount > 120_000)
        }
        return ["inputs": inputs, "markers": markers, "viewport": viewport, "blocks": blocks, "spans": work,
                "paint": firstPaint ?? -1, "end": end, "overflow": overflow || full,
                "maxHz": reader?.window?.screen?.maximumFramesPerSecond ?? 0,
                "layout": md.settings.values, "light": md.text.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .aqua,
                "network": BenchImageProtocol.stats]
    }
}
#endif
