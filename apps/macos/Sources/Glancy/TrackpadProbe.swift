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
    private let reading = ProcessInfo.processInfo.environment["GLANCY_BENCH_READING"] == "1"
    private var monitor: Any?
    private var observers: [NSObjectProtocol] = []
    private var wheelTap: CFMachPort?
    private var wheelSource: CFRunLoopSource?
    private var quartz: [[Double]] = []
    private var markDown = false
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
        observe(md.view)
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
        // Optional reading diagnostics. Use the existing viewport, without
        // asking TextKit to lay out or resolve a fragment offscreen.
        guard reading else { return }
        let rect = md.view.contentView.documentRect
        var start = -1, end = -1
        if let layout = md.text.textLayoutManager, let manager = layout.textContentManager,
           let visible = layout.textViewportLayoutController.viewportRange {
            start = manager.offset(from: manager.documentRange.location, to: visible.location)
            end = manager.offset(from: manager.documentRange.location, to: visible.endLocation)
        }
        let extra = [Double(rect.minY), Double(rect.height), Double(start), Double(end),
                     Double(md.headingIndex ?? -1), md.geometry == nil ? 0 : 1]
        viewport[viewport.count - 1].append(contentsOf: extra)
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

    // Responsive scrolling continues after NSWindow stops receiving wheel
    // events. Observe only wheel events routed to this PID, never the session.
    // A missing tap leaves the AppKit measurements usable. Never request access.
    private func observe(_ scroll: NSScrollView) {
        let mask = CGEventMask(1) << CGEventType.scrollWheel.rawValue
        wheelTap = CGEvent.tapCreateForPid(pid: getpid(), place: .tailAppendEventTap, options: .listenOnly,
            eventsOfInterest: mask, callback: { _, type, event, _ in
                if type == .scrollWheel { ScrollProbe.active?.live?.wheel(event) }
                return Unmanaged.passUnretained(event)
            }, userInfo: nil)
        if let wheelTap, let source = CFMachPortCreateRunLoopSource(nil, wheelTap, 0) {
            wheelSource = source
            CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        }
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .keyUp]) { [weak self] event in
            guard let self, let w = self.reader?.window, w.isKeyWindow,
                  event.window == nil || event.window === w else { return event }
            return self.mark(event, in: w) ? nil : event
        }
        for (name, tag) in [(NSScrollView.willStartLiveScrollNotification, "liveStart"),
                            (NSScrollView.didLiveScrollNotification, "liveStep"),
                            (NSScrollView.didEndLiveScrollNotification, "liveEnd")] {
            observers.append(NotificationCenter.default.addObserver(forName: name, object: scroll, queue: nil) {
                [weak self, weak scroll] _ in
                guard let self, let scroll, scroll.window?.isKeyWindow == true else { return }
                self.note(tag, self.time, nil, scroll.contentView.bounds.minY)
            })
        }
    }

    private func wheel(_ event: CGEvent) {
        guard !stopped, let window = reader?.window, window.isKeyWindow, window.attachedSheet == nil else { return }
        guard quartz.count < 48_000 else { overflow = true; return }
        let stamp = (Double(event.timestamp) - Double(origin)) / 1e6
        func value(_ field: CGEventField) -> Double { Double(event.getIntegerValueField(field)) }
        quartz.append([stamp, time, value(.scrollWheelEventScrollPhase), value(.scrollWheelEventMomentumPhase),
                       value(.scrollWheelEventIsContinuous), value(.scrollWheelEventPointDeltaAxis2),
                       value(.scrollWheelEventPointDeltaAxis1)])
    }

    func mark(_ event: NSEvent, in window: NSWindow) -> Bool {
        guard event.type == .keyDown || event.type == .keyUp, !stopped, reader?.window === window,
              window.isKeyWindow, window.attachedSheet == nil,
              (window.firstResponder as? NSTextView)?.isFieldEditor != true,
              event.modifierFlags.intersection([.command, .control, .option]).isEmpty,
              event.keyCode == 46 || event.charactersIgnoringModifiers?.lowercased() == "m" else { return false }
        if event.isARepeat { return true }
        let down = event.type == .keyDown
        defer { markDown = down }
        if !down && markDown { return true }
        guard markers.count < 256 else { overflow = true; return true }
        markers.append([timestamp(event), time])
        if !down { note("markOnRelease", time, nil, 0) }
        os_signpost(.event, log: points, name: "ReadingMark")
        return true
    }

    func detach() {
        if let wheelSource { CFRunLoopRemoveSource(CFRunLoopGetMain(), wheelSource, .commonModes) }
        if let wheelTap { CFMachPortInvalidate(wheelTap) }
        wheelSource = nil
        wheelTap = nil
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        for observer in observers { NotificationCenter.default.removeObserver(observer) }
        observers = []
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
        let observing = wheelSource != nil && wheelTap.map { CGEvent.tapIsEnabled(tap: $0) } == true
        stopped = true
        detach()
        let end = time
        let (work, full) = lock.withLock { () -> ([String: [[Double]]], Bool) in
            defer { spans = [:] }
            return (spans, spanCount > 120_000)
        }
        return ["inputs": inputs, "quartz": quartz, "observing": observing, "markers": markers, "viewport": viewport, "blocks": blocks, "spans": work,
                "paint": firstPaint ?? -1, "end": end, "overflow": overflow || full,
                "maxHz": reader?.window?.screen?.maximumFramesPerSecond ?? 0,
                "layout": md.settings.values, "light": md.text.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .aqua,
                "network": BenchImageProtocol.stats]
    }
}
#endif
