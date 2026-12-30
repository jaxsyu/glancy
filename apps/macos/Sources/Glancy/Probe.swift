#if GLANCY_BENCH
import AppKit
import CryptoKit
import PDFKit
import ReaderCore
import os.log

// No Bench build (even without a driver) reads or registers system recents.
final class BenchRecentDocuments {
    var maximumRecentDocumentCount = 20
    private(set) var recentDocumentURLs: [URL] = []
    private(set) var notes = 0

    func noteNewRecentDocumentURL(_ url: URL) {
        notes += 1
        recentDocumentURLs.removeAll { $0 == url }
        recentDocumentURLs.insert(url, at: 0)
        if recentDocumentURLs.count > maximumRecentDocumentCount { recentDocumentURLs.removeLast() }
    }

    func remove(_ url: URL) { recentDocumentURLs.removeAll { $0 == url } }

    func clearRecentDocuments(_ sender: Any?) { recentDocumentURLs.removeAll() }
}

// Hold the first read of a fixture after open, so a replacement can race a
// real descriptor. A missing driver must not leave a worker parked forever.
final class ImageReadGate {
    private let condition = NSCondition()
    private var reads = 0
    private var preceding = 0
    private var waiting = false
    private var start: UInt64 = 0
    private var end: UInt64 = 0

    func beforeRead(_ path: String) {
        condition.lock()
        defer { condition.unlock() }
        guard path.hasSuffix("/slow.png") else {
            if waiting && reads == 0 { preceding += 1 }
            return
        }
        reads += 1
        guard waiting, reads == 1 else { return }
        start = DispatchTime.now().uptimeNanoseconds
        let deadline = Date(timeIntervalSinceNow: 12)
        while waiting && condition.wait(until: deadline) {}
        waiting = false
        end = DispatchTime.now().uptimeNanoseconds
    }

    func command(_ action: String) -> [String: Any] {
        condition.lock()
        defer { condition.unlock() }
        if action == "arm", !waiting, start == 0 || end != 0 {
            preceding = 0
            reads = 0
            start = 0
            end = 0
            waiting = true
        } else if action == "release" {
            waiting = false
            condition.broadcast()
        }
        return ["reads": reads, "preceding": preceding, "start": start, "end": end, "held": waiting && start != 0]
    }
}

/// Opt-in instrumentation for Scripts/bench.py. No timer or observer on ordinary launches.
final class Probe {
    static let shared = ProcessInfo.processInfo.environment["GLANCY_BENCH_DIR"].flatMap(Probe.init)
    private weak var app: AppDelegate?
    private let dir: URL
    // Scope automated relaunches to one test run without creating extra plist files.
    weak var pointerWindow: NSWindow?
    var pointer: NSPoint?
    var linkSelection: URL?
    weak var documentPicker: NSOpenPanel?
    var noAttachmentHandler = false
    var sampleHome: URL { dir.appendingPathComponent("data", isDirectory: true) }
    var themeKey: String { dir.lastPathComponent + ".theme" }
    // Only the window-size group opts into writes. Other drags must not seed later cases.
    var windowSizeWrites: Int?
    lazy var history = ReadingHistory(directory: dir.appendingPathComponent("history")) { [dir] request in
        let access = request.access
        let requests = dir.appendingPathComponent(access == .silent ? "key-requests" : "access-requests")
        if let count = (try? String(contentsOf: requests)).flatMap(Int.init) {
            try? String(count + 1).write(to: requests, atomically: true, encoding: .utf8)
        }
        func exists(_ name: String) -> Bool { FileManager.default.fileExists(atPath: dir.appendingPathComponent(name).path) }
        if exists("key-locked") { throw ReadingHistoryKey.Failure.locked }
        if access == .requestExisting ? !exists("allow-existing") : exists("no-key") {
            throw ReadingHistoryKey.Failure.permission
        }
        let data = try Data(contentsOf: dir.appendingPathComponent("memory-key"))
        guard data.count == 32 else { throw ReadingHistoryKey.Failure.unavailable(errSecDecode) }
        return SymmetricKey(data: data)
    }
    private let trace: Bool
    let skipRelief = ProcessInfo.processInfo.environment["GLANCY_BENCH_NO_RELIEF"] == "1"
    private let log = OSLog(subsystem: "org.glancy.reader", category: "first-frame")
    private var signalSource: DispatchSourceSignal?
    private var seq = 0
    private let closedObjects = NSHashTable<AnyObject>.weakObjects()
    private let trackedLines = NSHashTable<NSView>.weakObjects()
    private(set) var simulateContrast = false
    private let closedBlocks = NSHashTable<BlockAttachment>.weakObjects()
    let pasteboard = NSPasteboard.withUniqueName()
    private(set) var copyDestination: NSPasteboard?
    private var handoffs = 0
    private var handedTarget = ""
    private var menuAction = ""
    var noHandlers: Bool { menuAction == "empty" }
    private var menuResult: [String: Any] = [:]
    private var deferredHandoff: (() -> Void)?
    private var simulateFailure = false
    func interceptHandoff(_ target: URL, original: URL) -> Bool {
        handoffs += 1
        handedTarget = target == original ? "original" : target.absoluteString
        return simulateFailure
    }
    func simulateHandoff(_ target: URL, original: URL, completion: @escaping (Bool) -> Void) {
        let failed = interceptHandoff(target, original: original)
        if menuAction == "hold" { deferredHandoff = { completion(!failed) } }
        else { DispatchQueue.main.async { completion(!failed) } }
    }

    // Run inside AppKit's menu tracking loop. A timeout never counts as a user cancellation.
    func track(_ menu: NSMenu, in window: NSWindow) {
        let entries = menu.items.filter(\.isEnabled)
        let applications = entries.compactMap { ($0.representedObject as? (URL, ExternalApplication))?.1 }
        let ids = applications.map(\.id)
        let reader = window.windowController as? ReaderWindow
        let own = Bundle.main.bundleURL.deletingLastPathComponent().appendingPathComponent("Glancy.app")
        menuResult = ["menu": menu.items.map(\.title), "ids": ids,
                      "checked": entries.indices.filter { entries[$0].state == .on },
                      "tracking": reader?.bar.choose.isAccessibilityExpanded() == true || reader?.bar.external.isAccessibilityExpanded() == true,
                      "icons": entries.allSatisfy { $0.image?.isTemplate == false && $0.image?.size.width == 19 },
                      "excludesSelf": ExternalApplication(Bundle.main.bundleURL) == nil && ExternalApplication(own) == nil
                          && ids.count == entries.count && Set(ids).count == ids.count
                          && !ids.contains("org.glancy.reader") && !ids.contains("org.glancy.reader.bench")]
        func schedule(_ delay: TimeInterval, _ block: @escaping (NSMenu) -> Void) {
            let timer = Timer(fire: Date(timeIntervalSinceNow: delay), interval: 0, repeats: false) { [weak menu, weak reader] _ in
                guard let menu, reader?.applicationMenu === menu else { return }
                block(menu)
            }
            RunLoop.main.add(timer, forMode: .common)
        }
        func post(_ code: UInt16, _ chars: String) {
            if let event = NSEvent.keyEvent(with: .keyDown, location: window.mouseLocationOutsideOfEventStream,
                modifierFlags: code == 125 ? [.function, .numericPad] : [], timestamp: ProcessInfo.processInfo.systemUptime,
                windowNumber: window.windowNumber, context: nil, characters: chars, charactersIgnoringModifiers: chars,
                isARepeat: false, keyCode: code) {
                NSApp.postEvent(event, atStart: true)
            }
        }
        if menuAction == "key" {
            // AppKit can consume the first arrow while switching from pointer tracking.
            for delay in [0.32, 0.45, 0.6] {
                schedule(delay) { [weak self] menu in
                    guard self?.menuResult["highlighted"] == nil else { return }
                    if let item = menu.highlightedItem, item.isEnabled {
                        self?.menuResult["highlighted"] = item.title
                        post(36, "\r")
                    } else {
                        post(125, "\u{f701}")
                    }
                }
            }
        }
        let existing = Set(NSWindow.windowNumbers(options: []) ?? [])
        schedule(0.25) { [weak self, weak window] menu in
            guard let self, let window else { return }
            if self.menuAction == "shot" { self.captureMenu(in: window, excluding: existing) }
            if self.menuAction == "key" { post(125, "\u{f701}"); return }
            if self.menuAction == "cancel" { post(53, "\u{1b}"); return }
            if ["select", "fail", "hold", "second"].contains(self.menuAction) {
                let index = self.menuAction == "second" ? 1 : 0
                if entries.indices.contains(index) { menu.performActionForItem(at: menu.index(of: entries[index])) }
            }
            menu.cancelTracking()
        }
        schedule(2) { [weak self] menu in
            self?.menuResult["timedOut"] = true
            menu.cancelTracking()
        }
    }

    private func captureMenu(in window: NSWindow, excluding existing: Set<NSNumber>) {
        // Only the test process's new popup and the current document are eligible.
        let added = (NSWindow.windowNumbers(options: []) ?? []).filter {
            !existing.contains($0) && $0.intValue != window.windowNumber
        }
        guard let ids = CFArrayCreateMutable(nil, 0, nil) else { return }
        for number in added { CFArrayAppendValue(ids, UnsafeRawPointer(bitPattern: number.intValue)) }
        CFArrayAppendValue(ids, UnsafeRawPointer(bitPattern: window.windowNumber))
        guard !added.isEmpty, let image = CGImage(windowListFromArrayScreenBounds: .null, windowArray: ids,
            imageOption: [.boundsIgnoreFraming, .bestResolution]) else { return }
        save(image, name: "check-\(seq)")
    }

    private weak var pendingReader: ReaderWindow?
    private weak var pendingWindow: NSWindow?
    private var heldResult: (() -> Void)?
    let imageRead = ImageReadGate()
    private(set) var deniedImage: String?

    private init?(_ path: String) {
        // Foundation can shorten /private/var to /var. Keep the driver's
        // physical path for SQLite, which refuses links in any component.
        guard let physical = realpath(path, nil) else { return nil }
        defer { free(physical) }
        dir = URL(fileURLWithPath: path, isDirectory: true)
        let resolved = dir.resolvingSymlinksInPath()
        // Match BenchOpen's single permitted bundle name for each workspace.
        let bundleName = dir.lastPathComponent.hasPrefix("glancy-bench-异地 ") ? "改名 阅读器.app" : "GlancyBench.app"
        guard String(cString: physical) == path, dir.lastPathComponent.hasPrefix("glancy-bench-"),
              resolved.deletingLastPathComponent().path == FileManager.default.temporaryDirectory.resolvingSymlinksInPath().path,
              Bundle.main.bundleIdentifier == "org.glancy.reader.bench",
              Bundle.main.bundleURL.resolvingSymlinksInPath().path == resolved.appendingPathComponent(bundleName).path
        else { return nil }
        if FileManager.default.fileExists(atPath: dir.appendingPathComponent("deny-image").path) {
            deniedImage = DocumentDirectory.canonical(dir.appendingPathComponent("more/outside.png"))
        }
        trace = ProcessInfo.processInfo.environment["GLANCY_TRACE"] != nil
    }

    func install(_ app: AppDelegate) {
        self.app = app
        signal(SIGUSR1, SIG_IGN)
        signalSource = DispatchSource.makeSignalSource(signal: SIGUSR1, queue: .main)
        signalSource?.setEventHandler { [weak self] in self?.command() }
        signalSource?.resume()
    }

    private func emit(_ event: String, _ reader: ReaderWindow?, _ fields: [String: Any] = [:]) {
        var data = fields
        var vm = task_vm_info_data_t()
        var count = mach_msg_type_number_t(MemoryLayout.size(ofValue: vm) / MemoryLayout<integer_t>.stride)
        let status = withUnsafeMutablePointer(to: &vm) { pointer in
            pointer.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                task_info(mach_task_self_, task_flavor_t(TASK_VM_INFO), $0, &count)
            }
        }
        if status == KERN_SUCCESS {
            data["footprint"] = vm.phys_footprint
            data["peakFootprint"] = vm.ledger_phys_footprint_peak
        }
        data["event"] = event
        data["pid"] = getpid()
        data["file"] = reader?.url.lastPathComponent ?? ""
        data["time"] = DispatchTime.now().uptimeNanoseconds
        data["windows"] = app?.readers.count
        data["readerID"] = reader?.probeID
        data["version"] = reader?.version
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        data["peakBytes"] = usage.ru_maxrss
        data["cpuSeconds"] = Double(usage.ru_utime.tv_sec + usage.ru_stime.tv_sec)
            + Double(usage.ru_utime.tv_usec + usage.ru_stime.tv_usec) / 1e6
        if let bytes = try? JSONSerialization.data(withJSONObject: data, options: [.sortedKeys]) {
            seq += 1
            try? bytes.write(to: dir.appendingPathComponent("\(getpid())-\(seq).json"), options: .atomic)
        }
    }

    func empty(_ window: NSWindow) {
        let button = window.initialFirstResponder as? NSButton
        emit("empty", nil, ["visible": window.isVisible, "button": button?.title ?? "",
                            "hint": button?.superview?.subviews.compactMap { ($0 as? NSTextField)?.stringValue }.first ?? "",
                            "menus": NSApp.mainMenu?.items.compactMap { $0.submenu?.title } ?? [],
                            "commands": NSApp.mainMenu?.items.flatMap { $0.submenu?.items.map(\.title) ?? [] } ?? [],
                            "systemLanguage": L10n.system.rawValue, "currentLanguage": L10n.current.rawValue,
                            "language": ReadingPreferences.language?.rawValue ?? "system",
                            "keyboard": button?.keyEquivalent == "\r"])
    }

    func emptyDocument(_ reader: ReaderWindow) {
        emit("emptyDocument", reader, ["reason": reader.announcement])
    }

    func error(_ reader: ReaderWindow) { emit("error", reader, ["reason": reader.announcement]) }
    func focused(_ reader: ReaderWindow) { emit("focused", reader) }

    func loaded(_ reader: ReaderWindow, received: UInt64?, start: UInt64, prepared: UInt64) {
        // Launch Services can canonicalize /private/tmp to /tmp.
        let parent = reader.url.deletingLastPathComponent().deletingLastPathComponent()
        let root = dir.resolvingSymlinksInPath()
        let actual = parent.resolvingSymlinksInPath()
        guard actual.path == root.path || actual.pathComponents.starts(with: root.appendingPathComponent("data").pathComponents) else {
            emit("unrecognized", nil)
            return
        }
        if let probe = ScrollProbe.active, let live = probe.live {
            live.attach(reader) { [weak self, weak reader] in
                guard let self, let reader else { return }
                self.emit("liveReady", reader, ["originNS": probe.zero, "memory": self.app?.remember.state == .on,
                                               "front": reader.window?.isKeyWindow == true])
            }
            return
        }
        let version = reader.version
        let isUpdate = version > 1
        let applied = DispatchTime.now().uptimeNanoseconds
        os_log("view applied %{public}llu", log: log, type: .default, applied)
        let expected = (try? String(contentsOf: dir.appendingPathComponent("target"), encoding: .utf8))?.split(separator: "|")
        let target = expected?.count == 2 && expected?.first == Substring(reader.url.lastPathComponent)
            ? expected.flatMap { Int($0[1]) } : nil
        var frame = 0
        func check() {
            guard version == reader.version, let w = reader.window, w.isVisible else { return }
            frame += 1
            let scrollable: Bool
            if let md = reader.markdown {
                // TextKit can update a fragment without calling NSTextView.draw again.
                // Initial opens still require draw. Updates are checked against the
                // visible text, captured window and a real page scroll by the driver.
                scrollable = (isUpdate || md.text.didPaint) && md.text.frame.height > md.view.contentSize.height
            } else if let pdf = reader.pdf, let doc = pdf.view.documentView {
                scrollable = pdf.pageNumber > 0 && doc.frame.height > pdf.view.bounds.height
            } else { scrollable = false }
            // Check the specified first line/page in the live viewport AND
            // the text band in the WindowServer image, excluding the toolbar.
            var band: CGRect?
            if let target {
                if let md = reader.markdown, md.topBlock() == target, let doc = md.text.model,
                   doc.blocks.indices.contains(target),
                   let rect = md.rect(for: NSRange(location: md.text.mathMap.display(doc.blocks[target].range.location), length: 1)) {
                    band = md.text.convert(rect, to: nil)
                } else if let pdf = reader.pdf, pdf.pageNumber == target, let page = pdf.view.currentPage {
                    let rect = pdf.view.convert(CGRect(x: 46, y: 605, width: 450, height: 130), from: page)
                    let visible = rect.intersection(pdf.viewport)
                    if !visible.isEmpty { band = pdf.view.convert(visible, to: nil) }
                }
            }
            let image = scrollable && (target == nil || band != nil) ? capture(w) : nil
            let strokes = image.map { contrast($0, band: band) } ?? -1
            let now = DispatchTime.now().uptimeNanoseconds
            os_log("window sample %{public}llu transitions %{public}d", log: log, type: .default, now, strokes)
            let name = "\(reader.url.lastPathComponent)-\(version)-\(frame)"
            if trace, let image { save(image, name: name) }
            if strokes >= 22 || frame >= 150 {
                var fields: [String: Any] = [
                    "start": start, "prepared": prepared, "applied": applied, "observed": now,
                    "frames": frame, "contrast": strokes, "scrollable": scrollable
                ]
                fields["received"] = received
                // Read environment metadata only after the measured sample.
                fields["windowFrame"] = [w.frame.width, w.frame.height]
                fields["active"] = NSApp.isActive
                fields["language"] = L10n.current.rawValue
                fields["memory"] = self.app?.remember.state == .on
                fields["target"] = target
                fields["page"] = reader.pdf?.pageNumber
                fields["topBlock"] = reader.markdown?.topBlock()
                if let md = reader.markdown { ScrollProbe.active?.sample(md) }
                if isUpdate, let md = reader.markdown {
                    fields["drawCalled"] = md.text.didPaint
                    if trace, image != nil { fields["image"] = name + ".png" }
                    let text = md.text.string as NSString
                    let marker = text.range(of: "VISIBLE [A-Za-z]+", options: .regularExpression)
                    if marker.location != NSNotFound, let rect = md.rect(for: marker),
                       !rect.isEmpty, md.text.visibleRect.contains(rect) {
                        fields["visibleMarker"] = text.substring(with: marker)
                    }
                }
                let event = isUpdate ? "updated" : "ready"
                self.emit(strokes >= 22 ? event : "timeout", reader, fields)
            } else {
                DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(12), execute: check)
            }
        }
        DispatchQueue.main.async { check() }
    }

    // WindowServer composite of this test window only. Ignore chrome and edges.
    private func capture(_ window: NSWindow) -> CGImage? {
        CGWindowListCreateImage(.null, .optionIncludingWindow, CGWindowID(window.windowNumber),
                                [.boundsIgnoreFraming, .nominalResolution])
    }

    private func contrast(_ image: CGImage, band: CGRect?) -> Int {
        let w = image.width, h = image.height
        guard w > 200, h > 180 else { return 0 }
        var pixels = [UInt8](repeating: 0, count: w * h)
        return pixels.withUnsafeMutableBytes { data in
            guard let ctx = CGContext(data: data.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w,
                                      space: CGColorSpaceCreateDeviceGray(), bitmapInfo: 0) else { return 0 }
            ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
            var best = 0
            let first = band.map { max(75, h - Int($0.maxY) - 2) } ?? 94
            let end = band.map { min(h - 2, h - Int($0.minY) + 2) } ?? min(390, h - 2)
            guard first < end else { return 0 }
            for y in first..<end {
                var crossings = 0
                for x in 26..<(w - 26) {
                    let offset = y * w + x
                    if abs(Int(data[offset]) - Int(data[offset - 1])) > 65 { crossings += 1 }
                }
                best = max(best, crossings)
            }
            return best
        }
    }

    private func save(_ image: CGImage, name: String) {
        let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
        try? png?.write(to: dir.appendingPathComponent(name + ".png"))
    }

    // Count separate rows of the four-colour fixture in the actual window.
    // A decoded bitmap in text storage alone does not prove it was painted.
    private func visibleCards(_ image: CGImage) -> Int {
        let width = image.width
        guard let context = CGContext(data: nil, width: width, height: image.height, bitsPerComponent: 8,
                                      bytesPerRow: width * 4, space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
              let pixels = context.data?.assumingMemoryBound(to: UInt8.self) else { return 0 }
        context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: image.height))
        defer { withExtendedLifetime(context) {} }
        let colors = [(32, 83, 95), (63, 147, 142), (240, 186, 99), (203, 94, 78)]
        var rows = 0
        var previous = false
        for y in 0..<image.height {
            let found = stride(from: 0, to: image.width - 165, by: 12).contains { x in
                colors.enumerated().allSatisfy { index, rgb in
                    let p = (y * width + x + 55 * index) * 4
                    return abs(Int(pixels[p]) - rgb.0) < 28
                        && abs(Int(pixels[p + 1]) - rgb.1) < 28
                        && abs(Int(pixels[p + 2]) - rgb.2) < 28
                }
            }
            if found && !previous { rows += 1 }
            previous = found
        }
        return rows
    }

    private func mainCommand(_ action: Selector) -> NSMenuItem? {
        NSApp.mainMenu?.items.lazy.compactMap { $0.submenu?.items.first { $0.action == action } }.first
    }

    private func recentMenu(_ app: AppDelegate, reader: ReaderWindow?, action: String) {
        guard let file = mainCommand(#selector(AppDelegate.choose))?.menu,
              let menu = file.items.compactMap(\.submenu).first(where: { $0.delegate === app.recent })
        else { emit("missing", nil); return }
        let store = app.recent.store
        if action.hasPrefix("limit "), let count = Int(action.dropFirst(6)), count >= 0 {
            store.maximumRecentDocumentCount = count
        }
        if action.hasPrefix("fail "), let failure = RecentDocuments.Failure(rawValue: String(action.dropFirst(5))) {
            app.recent.simulateFailure(failure)
        }
        menu.delegate?.menuNeedsUpdate?(menu)
        let removal = menu.items.compactMap(\.submenu).first
        if ["shot", "removalShot"].contains(action), let window = reader?.window, let view = window.contentView {
            let popup = action == "removalShot" ? removal ?? menu : menu
            let existing = Set(NSWindow.windowNumbers(options: []) ?? [])
            let timer = Timer(fire: Date(timeIntervalSinceNow: 0.3), interval: 0, repeats: false) { _ in
                self.captureMenu(in: window, excluding: existing)
                popup.cancelTracking()
            }
            RunLoop.main.add(timer, forMode: .common)
            popup.popUp(positioning: nil, at: NSPoint(x: 40, y: view.isFlipped ? 60 : view.bounds.height - 60), in: view)
            timer.invalidate()
        }
        let removable = removal?.items.filter { $0.representedObject is URL } ?? []
        let entries = menu.items.filter { $0.representedObject is URL }
        let urls = entries.compactMap { $0.representedObject as? URL }
        let clear = menu.items.last
        emit("recent", reader, ["names": urls.map(\.lastPathComponent), "titles": entries.map(\.title),
                                "paths": zip(entries, urls).allSatisfy { $0.toolTip == $1.path },
                                "empty": app.emptyWindow != nil, "enabled": app.recent.enabled,
                                "removal": removable.map(\.title), "removalTitle": removal?.title ?? "",
                                "failure": app.recent.failure?.message ?? "",
                                "notes": store.notes, "clear": clear?.title == "清除菜单" && clear?.isEnabled == true])
        if action == "clear", let clear, clear.isEnabled { menu.performActionForItem(at: menu.index(of: clear)) }
        if action == "retry", let item = menu.items.first(where: { $0.action == #selector(RecentDocuments.retry) }) {
            menu.performActionForItem(at: menu.index(of: item))
        }
        if action.hasPrefix("remove "), let index = Int(action.dropFirst(7)),
           let removal, removable.indices.contains(index) {
            removal.performActionForItem(at: removal.index(of: removable[index]))
        }
        if let index = Int(action), entries.indices.contains(index) {
            menu.performActionForItem(at: menu.index(of: entries[index]))
        }
    }

    private func holdLoad(_ reader: ReaderWindow?) {
        reader?.session.interceptLoad = { [weak self, weak reader] commit in
            reader?.session.interceptLoad = nil
            self?.heldResult = commit
        }
    }

    // Local events only. AppKit routes them through DocumentWindow and the native scroll view.
    private func scrollInput(_ input: String, in window: NSWindow, scroll: NSScrollView) -> [String: Any] {
        let clip = scroll.contentView
        let start = clip.bounds.minY
        if input == "drag" || input == "dragFar" {
            scroll.scrollerStyle = .legacy
            scroll.tile()
            guard let bar = scroll.verticalScroller else { return [:] }
            let knob = bar.rect(for: .knob)
            func mouse(_ type: NSEvent.EventType, _ offset: CGFloat) -> NSEvent {
                let point = bar.convert(NSPoint(x: knob.midX, y: knob.midY + offset), to: nil)
                return NSEvent.mouseEvent(with: type, location: point, modifierFlags: [],
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                    context: nil, eventNumber: 1, clickCount: 1, pressure: 1)!
            }
            let distance: CGFloat = input == "dragFar" ? bar.bounds.height * 0.65 : 154
            NSApp.postEvent(mouse(.leftMouseUp, distance), atStart: true)
            NSApp.postEvent(mouse(.leftMouseDragged, distance), atStart: true)
            window.sendEvent(mouse(.leftMouseDown, 0))
        } else {
            let point = clip.convert(NSPoint(x: clip.bounds.midX, y: clip.bounds.midY), to: nil)
            let wheel = input == "wheel"
            // CGScrollPhase and CGMomentumScrollPhase have different end values.
            let phase, momentum: Int64
            let delta: Int32
            switch input {
            case "wheel": (phase, momentum, delta) = (0, 0, -8)
            case "trackpad": (phase, momentum, delta) = (1, 0, -137)
            case "move": (phase, momentum, delta) = (2, 0, -125)
            case "lift": (phase, momentum, delta) = (4, 0, 0)
            case "momentum": (phase, momentum, delta) = (0, 1, -111)
            case "coast": (phase, momentum, delta) = (0, 2, -92)
            case "stop": (phase, momentum, delta) = (0, 3, 0)
            default: return [:]
            }
            guard let cg = CGEvent(scrollWheelEvent2Source: nil, units: wheel ? .line : .pixel,
                                   wheelCount: 1, wheel1: delta, wheel2: 0, wheel3: 0) else { return [:] }
            cg.timestamp = DispatchTime.now().uptimeNanoseconds
            // A local CGEvent has no associated window. Supply window coordinates.
            cg.location = CGPoint(x: point.x, y: (NSScreen.screens.first?.frame.maxY ?? 0) - point.y)
            // Only the leading precise event enters AppKit's asynchronous scroll
            // pipeline without a hardware device. Deliver later deltas synchronously.
            if !wheel && phase != 1 { cg.setIntegerValueField(.scrollWheelEventIsContinuous, value: 0) }
            cg.setIntegerValueField(.scrollWheelEventScrollPhase, value: phase)
            cg.setIntegerValueField(.scrollWheelEventMomentumPhase, value: momentum)
            guard let event = NSEvent(cgEvent: cg),
                  event.momentumPhase.isEmpty == (momentum == 0),
                  event.phase.isEmpty == (phase == 0) else { return [:] }
            if momentum == 2 {
                // Local events have no WindowServer momentum target. Follow the
                // key window's responder chain for the coasting delta.
                guard window.isKeyWindow,
                      NSApp.sendAction(#selector(NSResponder.scrollWheel(with:)), to: nil, from: event) else { return [:] }
            } else {
                window.sendEvent(event)
            }
        }
        return ["distance": abs(clip.bounds.minY - start)]
    }

    // Local events only. Capture the actual hit view and AppKit cursor without
    // moving the system pointer or asking for Accessibility privileges.
    private func inspectPointer(_ arg: String, in reader: MarkdownReader) -> [String: Any] {
        let text = reader.text
        let items = text.mountedProviders.compactMap { $0.textAttachment as? BlockAttachment }
        let standalone = arg.hasPrefix("window-")
        let panel = standalone ? reader.diagramWindows.last?.panel : items.compactMap(\.diagramView).first
        let arg = standalone ? String(arg.dropFirst(7)) : arg
        let math = items.compactMap(\.mathControls).first
        var point: NSPoint?
        var view: NSView?
        switch arg {
        case "current": point = pointer
        case "margin": point = text.convert(NSPoint(x: 6, y: text.visibleRect.midY), to: nil)
        case "canvas", "drag": view = panel?.canvas
        case "picture":
            if let storage = text.textStorage, let window = text.window {
                let offset = (storage.string as NSString).range(of: "\u{fffc}")
                if offset.location != NSNotFound {
                    let rect = window.convertFromScreen(text.firstRect(forCharacterRange: offset, actualRange: nil))
                    point = NSPoint(x: rect.midX, y: rect.midY)
                }
            }
        case "copy": view = items.first { $0.copyTitle != nil }?.content?.enclosingScrollView?.subviews.first { $0 is NSButton }
        case "math":
            math?.hover(true)
            view = math?.copyButton
        case "disclosure": view = reader.disclosures?.buttons.values.first
        default:
            if arg.hasPrefix("button"), let index = Int(arg.dropFirst(6)), let panel, panel.tabOrder.indices.contains(index) { view = panel.tabOrder[index] }
            else {
                for target in items.compactMap(\.content) + [text] {
                    let range = (target.string as NSString).range(of: arg)
                    guard range.location != NSNotFound, let window = target.window else { continue }
                    let rect = window.convertFromScreen(target.firstRect(forCharacterRange: range, actualRange: nil))
                    point = NSPoint(x: rect.midX, y: rect.midY)
                    break
                }
            }
        }
        if let view, !view.isHiddenOrHasHiddenAncestor, !view.visibleRect.isEmpty {
            point = view.convert(NSPoint(x: view.visibleRect.midX, y: view.visibleRect.midY), to: nil)
        }
        guard let point, let window = view?.window ?? text.window, let hit = window.contentView?.hitTest(point) else { return [:] }
        pointerWindow = window
        pointer = point
        func event(_ type: NSEvent.EventType, dx: CGFloat = 0) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: NSPoint(x: point.x + dx, y: point.y), modifierFlags: [],
                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                context: nil, eventNumber: 1, clickCount: 1, pressure: 1)!
        }
        if arg != "current" {
            NSCursor.crosshair.set()
            window.sendEvent(event(.mouseMoved))
            if standalone { hit.cursorUpdate(with: event(.mouseMoved)) }
            else { text.mouseMoved(with: event(.mouseMoved)) }
        }
        if arg == "drag", hit is DiagramCanvas {
            window.sendEvent(event(.leftMouseDown))
            window.sendEvent(event(.leftMouseDragged, dx: 6))
        }
        let cursors: [(NSCursor, String)] = [(.iBeam, "text"), (.arrow, "arrow"), (.pointingHand, "link"),
            (.openHand, "open"), (.closedHand, "closed"), (.resizeLeftRight, "resize")]
        let value = cursors.first { $0.0 == NSCursor.current }?.1 ?? "unknown"
        if arg == "drag", hit is DiagramCanvas { window.sendEvent(event(.leftMouseUp, dx: 6)) }
        return ["cursor": value, "hit": String(describing: type(of: hit)), "target": hit === view,
                "point": [point.x, window.frame.height - point.y]]
    }

    private func command() {
        guard let cmd = try? String(contentsOf: dir.appendingPathComponent("command"), encoding: .utf8),
              let app else { return }
        let args = cmd.components(separatedBy: "|")
        if args[0] == "quit" {
            pasteboard.releaseGlobally()
            NSApp.terminate(nil)
            return
        }
        if let live = ScrollProbe.active?.live {
            // All synthetic input, capture and layout inspection commands are disabled.
            if args[0] == "stopLive" {
                emit("stopLive", nil, ["trace": live.finish(), "historyOff": HistoryWrites.status?.enabled == false])
            }
            return
        }
        guard args.count >= 2 else { return }
        // A file may have several candidates, including an unloaded controller.
        // Select an explicit instance only when requested by the driver.
        let target = args[1].hasPrefix("@") ? Int(args[1].dropFirst()) : nil
        func matches(_ reader: ReaderWindow) -> Bool {
            if let target { return reader.probeID == target }
            return reader.url.lastPathComponent == args[1] || reader.url.path.hasSuffix("/" + args[1])
        }
        let reader = app.readers.values.first(where: matches)
        if args[0] == "registry" {
            let entries = app.readers.compactMap { key, candidate -> [String: Any]? in
                guard matches(candidate) else { return nil }
                return ["id": candidate.probeID, "version": candidate.version,
                        "key": key.path.hasPrefix(dir.path + "/") ? "workspace" : "alias",
                        "attached": candidate.opener != nil, "monitor": candidate.session.monitor != nil,
                        "visible": candidate.isWindowLoaded && candidate.window?.isVisible == true]
            }
            emit("registry", reader, ["entries": entries])
            return
        }
        if args[0] == "theme", let window = reader?.window ?? app.emptyWindow,
           let menu = NSApp.mainMenu?.items.first?.submenu?.items.compactMap(\.submenu)
            .first(where: { $0.items.first?.representedObject is ReadingPreferences.Theme }) {
            if let title = args.last, let item = menu.item(withTitle: title), item.isEnabled {
                menu.performActionForItem(at: menu.index(of: item))
            }
            let body: NSView? = reader?.markdown?.text ?? reader?.pdf?.view
            let appearance = body?.effectiveAppearance ?? window.effectiveAppearance
            emit("theme", reader, ["checked": menu.items.filter { $0.state == .on }.map(\.title),
                                   "system": NSApp.appearance == nil,
                                   "dark": appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua])
            return
        }
        if args[0] == "recent" {
            recentMenu(app, reader: reader, action: args.last ?? "")
            return
        }
        if args[0] == "drop" || args[0] == "holdDrop" {
            let window = reader?.window ?? app.emptyWindow
            guard let root = window?.contentView as? FileDropView else { emit("missing", nil); return }
            pasteboard.clearContents()
            if args.last == "text" {
                pasteboard.setString("sample.md", forType: .string)
            } else {
                let urls = args.last!.components(separatedBy: "~").map { dir.appendingPathComponent($0) }
                guard urls.allSatisfy({ $0.standardizedFileURL.deletingLastPathComponent()
                    .deletingLastPathComponent() == dir.standardizedFileURL }) else { emit("missing", nil); return }
                pasteboard.writeObjects(urls as [NSURL])
            }
            let accepted = root.acceptFiles(from: pasteboard)
            if args[0] == "holdDrop", let first = args.last?.components(separatedBy: "~").first {
                holdLoad(app.readers[dir.appendingPathComponent(first).readerKey])
            }
            emit(args[0], reader, ["registered": root.registeredDraggedTypes.contains(.fileURL),
                                  "accepted": accepted, "empty": app.emptyWindow != nil])
            return
        }
        guard let r = reader else {
            emit("missing", nil)
            return
        }
        let arg = args.last ?? ""
        let md = r.markdown
        let pdf = r.pdf
        var result: [String: Any] = [:]
        switch args[0] {
        case "scrollSeries":
            guard let trace = ScrollProbe.active else { break }
            trace.run(arg, reader: r) { self.emit("scrollSeries", r) }
            return
        case "scrollLog":
            if let md { result = ScrollProbe.active?.take(md) ?? [:] }
        case "exhaustAfterMeasurement":
            result["finished"] = md?.geometry?.exhaustAfterMeasurement() == true
        case "clickChapter":
            result = ScrollProbe.active?.click(arg, in: r) ?? [:]
        case "clickBoundary":
            result = ScrollProbe.active?.clickBoundary(arg, in: r) ?? [:]
        case "chapterTarget":
            result = ScrollProbe.active?.target(arg, in: r) ?? [:]
        case "holdDiagram":
            DiagramRenderer.shared.intercept = { [weak self] deliver in
                DiagramRenderer.shared.intercept = nil
                self?.heldResult = deliver
            }
        case "html":
            result = md?.htmlInspection(arg, pasteboard: pasteboard) ?? [:]
        case "math":
            guard let md else { break }
            result = md.mathInspection(arg, pasteboard: pasteboard)
        case "holdMath":
            md?.math?.intercept = { [weak self, weak md] deliver in
                md?.math?.intercept = nil
                self?.heldResult = deliver
            }
        case "pointer":
            if let md { result = inspectPointer(arg, in: md) }
        case "diagram":
            guard let md else { break }
            result = md.diagramInspection(arg, pasteboard: pasteboard)
            if arg == "window:shot", let window = md.diagramWindows.last, let image = capture(window) {
                save(image, name: "check-\(seq)")
            }
        case "syntax":
            guard let md else { break }
            let blocks = md.text.mountedProviders.compactMap { ($0.textAttachment as? BlockAttachment)?.syntaxInspection }
            let visible = blocks.filter { $0["visible"] as? Bool == true && $0["eligible"] as? Bool == true }
            let times = visible.compactMap { $0["painted"] as? UInt64 }
            result["blocks"] = blocks
            result["complete"] = !visible.isEmpty && times.count == visible.count && !times.contains(0)
            result["painted"] = times.max() ?? 0
            result["started"] = CodeSyntax.shared.started
            result["queued"] = CodeSyntax.shared.queueSize
            result["cached"] = CodeSyntax.shared.cached
        case "syntaxSelect":
            if let md, let block = md.text.model?.blocks.first(where: { $0.kind == .code && $0.text.contains(arg) }),
               let item = md.attachment(block) {
                pasteboard.clearContents()
                item.inspectSelection(arg, to: pasteboard)
                result["copy"] = pasteboard.string(forType: .string)
            }
        case "resizeTiming":
            if arg == "start" {
                md?.text.resizeSamples = []
            } else {
                result["samples"] = md?.text.resizeSamples
                md?.text.resizeSamples = nil
            }
        case "resizeEdge":
            if let w = r.window, let frame = w.screen?.visibleFrame {
                let x = arg == "left" ? frame.maxX - w.frame.width - 44 : frame.minX + 44
                w.setFrameOrigin(NSPoint(x: x, y: frame.maxY - w.frame.height - 25))
                result["limit"] = frame.width - 88
                result["window"] = w.windowNumber
            }
        case "decorations", "resizeFrame":
            // Capture WindowServer pixels before inspecting even the viewport range.
            guard let text = md?.text, let window = r.window, let image = capture(window),
                  let space = CGColorSpace(name: CGColorSpace.sRGB),
                  let bitmap = CGContext(data: nil, width: image.width, height: image.height,
                      bitsPerComponent: 8, bytesPerRow: image.width * 4, space: space,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue),
                  let pixels = bitmap.data else { break }
            if arg.contains("save") { save(image, name: "check-\(seq)") }
            bitmap.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
            withExtendedLifetime(bitmap) {
                try? Data(bytes: pixels, count: bitmap.bytesPerRow * image.height)
                    .write(to: dir.appendingPathComponent("window.rgba"))
            }
            result = text.embedInfo
            result["pixels"] = [image.width, image.height]
            if args[0] == "resizeFrame" {
                result["window"] = window.frame.width
                result["live"] = window.inLiveResize
                result["textLive"] = text.inLiveResize
                result["preserve"] = [window.preservesContentDuringLiveResize, text.preservesContentDuringLiveResize]
                result["clip"] = md?.view.contentSize.width
                result["column"] = text.textContainer?.containerSize.width
                result["inset"] = text.textContainerInset.width
                result["origin"] = text.textContainerOrigin.x
                let x = text.convert(NSPoint.zero, to: nil).x
                result["area"] = x
                result["blocks"] = text.mountedProviders.compactMap { p -> [CGFloat]? in
                    guard let f = p.view?.frame else { return nil }
                    return [x + f.minX, f.minY - text.visibleRect.minY, f.width, f.height]
                }
                if let mark = md?.visibleMatchRect { result["mark"] = x + mark.minX }
            }
            result["tracked"] = trackedLines.allObjects.count
            result["lines"] = text.lines.keys.sorted().compactMap { key -> [CGFloat]? in
                guard let line = text.lines[key], line.superview === text else { return nil }
                let rect = text.convert(line.frame, to: nil)
                return [CGFloat(key), rect.minX, CGFloat(image.height) - rect.maxY, rect.width, rect.height]
            }
            if arg.contains("track") {
                trackedLines.removeAllObjects()
                text.lines.values.forEach { trackedLines.add($0) }
            }
            if let layout = text.textLayoutManager, let content = layout.textContentManager,
               let range = layout.textViewportLayoutController.viewportRange {
                result["range"] = [range.location, range.endLocation].map {
                    text.mathMap.source(content.offset(from: content.documentRange.location, to: $0))
                }
            }
        case "embedInfo":
            // Sample the compositor first. Hit testing and range queries can repair a stale viewport.
            guard let md, let window = r.window, let image = capture(window) else { break }
            if arg == "save" { save(image, name: "check-\(seq)") }
            result = md.text.embedInfo
            var ink: [String: Int] = [:]
            for provider in md.text.mountedProviders {
                guard let item = provider.textAttachment as? BlockAttachment,
                      let view = provider.view as? NSScrollView, view.superview === md.text,
                      let content = item.content, content === view.documentView,
                      content.superview === view.contentView else { continue }
                let block = item.block
                let band = view.convert(view.bounds, to: nil)
                // Exclude the code toolbar or table header, and partially visible bodies.
                let body = CGRect(x: band.minX, y: band.minY + 3, width: band.width, height: band.height - 48)
                guard body.minY >= 0, body.maxY <= md.view.convert(md.view.bounds, to: nil).maxY else { continue }
                ink[block.language ?? "table-\(block.alignments.count)"] = contrast(image, band: body)
            }
            result["ink"] = ink
        case "windowSize":
            if let window = r.window {
                if arg == "record" { windowSizeWrites = 0 }
                if arg == "zoom" { window.performZoom(nil) }
                result["frame"] = [window.frame.width, window.frame.height]
                result["saved"] = ReadingPreferences.windowSize
                result["writes"] = windowSizeWrites
                result["live"] = window.inLiveResize
                result["key"] = window.isKeyWindow && NSApp.isActive
                result["full"] = r.probeFullScreen
            }
        case "readingFocus":
            guard let surface = r.surface else { break }
            if arg == "menu", let item = mainCommand(#selector(ReaderWindow.toggleReadingFocus)), let menu = item.menu {
                menu.update()
                if item.isEnabled { menu.performActionForItem(at: menu.index(of: item)) }
            }
            if arg == "exit" { surface.focusExit?.button.performClick(nil) }
            if let exit = surface.focusExit { closedObjects.add(exit) }
            surface.layoutSubtreeIfNeeded()
            result["active"] = surface.readingFocus
            result["hidden"] = r.bar.isHidden
            result["exit"] = surface.focusExit?.button.isHiddenOrHasHiddenAncestor == false
            result["sidebar"] = surface.visibleSidebar != nil
            result["remembered"] = ReadingPreferences.sidebarOpen
            result["fullscreen"] = r.window?.styleMask.contains(.fullScreen)
            result["searching"] = r.bar.searching
            if let text = md?.text {
                result["selection"] = (text.string as NSString).substring(with: text.selectedRange())
            }
        case "fullscreen":
            if let window = r.window {
                if arg == "toggle" { window.toggleFullScreen(nil) }
                result["full"] = window.styleMask.contains(.fullScreen)
            }
        case "networkImages": result = BenchImageProtocol.stats
        case "imageRead": result = imageRead.command(arg)
        case "retryImage": r.session.images?.retry(arg.isEmpty ? "gone.png" : arg)
        case "toggleMemory", "clearMemory":
            let item = args[0] == "toggleMemory" ? app.remember : app.clearMemory
            if let menu = item.menu, item.isEnabled {
                menu.performActionForItem(at: menu.index(of: item))
                result["title"] = item.title
            }
        case "close":
            if arg == "columns" || arg == "layouts" {
                let managers = md?.text.textLayoutManager?.textContentManager?.textLayoutManagers ?? []
                managers.forEach { closedObjects.add($0) }
                result["trackedLayouts"] = managers.count
            }
            if arg == "attachments" || arg == "columns", let md, let model = md.text.model {
                md.text.lines.values.forEach { closedObjects.add($0) }
                closedObjects.add(md.math)
                closedObjects.add(md.geometry)
                closedObjects.add(md.text.sparePanel)
                closedObjects.add(md.disclosures)
                md.disclosures?.buttons.values.forEach { closedObjects.add($0) }
                for block in model.blocks where block.embedded { closedBlocks.add(md.attachment(block)) }
                for provider in md.text.mountedProviders {
                    closedObjects.add(provider)
                    closedObjects.add(provider.view)
                    closedObjects.add((provider.view as? NSScrollView)?.documentView)
                }
            }
            closedObjects.add(r)
            closedObjects.add(r.window)
            closedObjects.add(r.bar)
            closedObjects.add(r.preferencesPanel)
            closedObjects.add(r.locationPanel)
            closedObjects.add(r.morePanel)
            closedObjects.add(r.surface?.focusExit)
            closedObjects.add(r.surface?.sidebar)
            closedObjects.add(r.surface?.sidebar?.outline)
            closedObjects.add(r.surface?.sidebar?.tree)
            closedObjects.add(r.window?.contentView)
            closedObjects.add(r.session)
            closedObjects.add(r.session.monitor)
            closedObjects.add(r.session.images)
            closedObjects.add(r.session.history)
            md?.diagramWindows.forEach {
                closedObjects.add($0)
                closedObjects.add($0.panel)
                closedObjects.add($0.panel.canvas.drawing)
            }
            closedObjects.add(md)
            closedObjects.add(pdf)
            closedObjects.add(r.markdown?.text)
            closedObjects.add(r.pdf?.view)
            closedObjects.add(r.pdf?.view.subviews.first { $0 is PDFHighlights })
            closedObjects.add(r.pdf?.view.document)
            let document = pdf?.view.document
            r.window?.close()
            result["detached"] = r.session.monitor == nil && r.markdown == nil && r.pdf == nil
                && document?.delegate == nil && pdf?.view.document == nil
                && md?.text.model == nil && md?.hits.isEmpty != false && pdf?.hits.isEmpty != false
        case "find":
            r.field.stringValue = arg
            r.find(arg)
            if pdf != nil { result["count"] = r.countLabel }
        case "rapid":
            for word in ["记录", "Notes", "Station", arg] { r.field.stringValue = word; r.find(word) }
        case "hold":
            md?.interceptResult = { [weak self, weak md] accept in
                md?.interceptResult = nil
                self?.heldResult = accept
            }
            r.field.stringValue = arg
            r.find(arg)
        case "holdLoad":
            holdLoad(r)
        case "releaseOnChange":
            r.session.onInvalidation = { [weak self, weak r] in
                r?.session.onInvalidation = nil
                self?.heldResult?()
                self?.heldResult = nil
            }
        case "replayPDF":
            // Keep the original callback target, even across cancellation.
            if let delegate = pdf?.view.document?.delegate, let match = pdf?.hits.first {
                heldResult = { delegate.didMatchString?(match) }
            }
        case "release":
            heldResult?()
            heldResult = nil
        case "reload": r.session.retryRead()
        case "notice":
            result["action"] = r.noticeButton
            r.clickNotice()
        case "foldNotice": r.surface?.banner?.fold.performClick(nil)
        case "relocate":
            if arg == "panel" { r.locateOriginal() }
            else if ["moved.md", "bad.md", "second.markdown", "moved.pdf"].contains(arg) {
                r.session.relocate(to: dir.appendingPathComponent("data").appendingPathComponent(arg))
            }
        case "recheck": r.windowDidBecomeKey(Notification(name: NSWindow.didBecomeKeyNotification, object: r.window))
        case "navigation":
            result["filename"] = r.bar.filename.title
            result["title"] = r.window?.title
            result["front"] = NSApp.orderedWindows.first === r.window
            result["active"] = NSApp.isActive
            result["onActiveSpace"] = r.window?.isOnActiveSpace
            result["key"] = r.window?.isKeyWindow
            result["main"] = r.window?.isMainWindow
            result["samePending"] = pendingReader === r && pendingWindow != nil && pendingWindow === r.window
            result["subtitle"] = r.window?.subtitle
            result["empty"] = app.emptyWindow != nil
            if let root = r.window?.contentView {
                var view = root.hitTest(NSPoint(x: root.bounds.midX, y: root.bounds.midY))
                while let item = view, !item.registeredDraggedTypes.contains(.fileURL) {
                    view = item.superview
                }
                result["dropTarget"] = view === root
            }
        case "heading", "lastHeading", "holdHeading", "outline":
            let tree = r.surface?.visibleSidebar?.tree ?? NavigationTree(r)
            let index = (args[0] == "lastHeading" ? tree.items.lastIndex { $0.title == arg }
                : tree.items.firstIndex { $0.title == arg }) ?? -1
            if args[0] == "outline" {
                result["titles"] = tree.items.map(\.title)
                result["levels"] = tree.items.map { $0.level - 1 }
            } else if index >= 0 {
                let target = tree.items[index]
                if args[0] == "holdHeading" { heldResult = { [weak r] in r?.navigate(target) } }
                else { r.navigate(target) }
            }
            result["index"] = index
        case "hoverRow":
            guard let panel = r.surface?.visibleSidebar, let window = r.window else { break }
            let list = panel.outline
            if arg == "scroll" { list.scrollRowToVisible(list.numberOfRows - 1); break }
            if arg == "top" { list.scrollRowToVisible(0); break }
            if let index = Int(arg), let row = list.rowView(atRow: index, makeIfNecessary: false) {
                pointer = row.convert(NSPoint(x: row.bounds.midX, y: row.bounds.midY), to: nil)
            } else if arg == "exit" { pointer = .zero }
            if !arg.isEmpty, let pointer {
                pointerWindow = window
                let event = NSEvent.mouseEvent(with: .mouseMoved, location: pointer, modifierFlags: [],
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                    context: nil, eventNumber: 1, clickCount: 0, pressure: 0)!
                panel.mouseMoved(with: event)
            }
            if let pointer { result["under"] = list.row(at: list.convert(pointer, from: nil)) }
            let rows = list.rows(in: list.visibleRect)
            result["samples"] = (rows.location..<NSMaxRange(rows)).compactMap { index -> [Int]? in
                let rect = list.convert(list.rect(ofRow: index), to: nil)
                guard list.visibleRect.contains(list.rect(ofRow: index)) else { return nil }
                return [index, Int(rect.minX + 8), Int(window.frame.height - rect.midY)]
            }
            if let divider = r.surface?.divider {
                let rect = divider.convert(divider.bounds, to: nil)
                result["divider"] = divider.toolTip == "拖动调整宽度，双击还原" && rect.width == 13 &&
                    [-1, 0, 1].map { window.contentView?.hitTest(NSPoint(x: rect.midX + CGFloat($0 * 7), y: rect.midY)) === divider }
                    == [false, true, false]
            }
        case "sidebar":
            if arg == "toggle" { r.showOutline(nil) }
            if arg == "reveal" { r.surface?.visibleSidebar?.reveal() }
            if let width = Double(arg) { r.surface?.resizeSidebar(width) }
            if let root = r.surface {
                root.layoutSubtreeIfNeeded()
                result["remembered"] = ReadingPreferences.sidebarOpen
                result["open"] = root.visibleSidebar != nil
                if let panel = root.visibleSidebar {
                    let list = panel.outline
                    result["block"] = panel.current?.heading?.block
                    result["selected"] = list.selectedRow
                    result["rows"] = list.numberOfRows
                    if list.numberOfRows > 0 {
                        result["rowWidth"] = list.rect(ofRow: 0).width
                        result["clipWidth"] = list.enclosingScrollView?.contentSize.width
                    }
                    result["current"] = panel.current?.title
                    result["marked"] = panel.marked?.title
                    result["floating"] = panel.floating
                    result["width"] = panel.frame.width
                    result["top"] = root.bounds.height - panel.frame.maxY
                    result["focused"] = r.window?.firstResponder === list
                    result["divider"] = r.window?.firstResponder === root.divider
                }
            }
        case "activate": r.focus()
        case "link", "clickLink":
            if let md, let block = md.text.model?.blocks.first(where: { $0.text.contains(arg) }) {
                md.text.syncAttachments()
                let location = (block.text as NSString).range(of: arg).location
                let offset = block.embedded ? location : md.text.mathMap.display(block.range.location + location)
                let text = block.embedded ? md.attachment(block)?.content : md.text
                if let text, let value = text.textStorage?.attribute(.link, at: offset, effectiveRange: nil) {
                    result["activated"] = true
                    if args[0] == "clickLink", let window = r.window {
                        let range = NSRange(location: offset, length: 1)
                        let rect = window.convertFromScreen(text.firstRect(forCharacterRange: range, actualRange: nil))
                        func event(_ type: NSEvent.EventType) -> NSEvent {
                            NSEvent.mouseEvent(with: type, location: NSPoint(x: rect.midX, y: rect.midY),
                                modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                windowNumber: window.windowNumber, context: nil, eventNumber: 1,
                                clickCount: 1, pressure: 1)!
                        }
                        NSApp.postEvent(event(.leftMouseUp), atStart: true)
                        if r.activePanel != nil { window.sendEvent(event(.leftMouseDown)) }
                        else { text.mouseDown(with: event(.leftMouseDown)) }
                    } else {
                        text.clicked(onLink: value, at: offset)
                    }
                }
            }
        case "handoff":
            let words = arg.components(separatedBy: " ")
            menuAction = words.last ?? ""
            menuResult = [:]
            simulateFailure = menuAction == "fail"
            switch words.first {
            case "main": r.bar.external.performClick(nil)
            case "arrow": r.bar.choose.performClick(nil)
            case "file":
                if let item = mainCommand(#selector(ReaderWindow.chooseApplication(_:))), let menu = item.menu {
                    menu.update()
                    if item.isEnabled { menu.performActionForItem(at: menu.index(of: item)) }
                }
            case "more", "other":
                r.showMore()
                let action = words.first == "more" ? #selector(r.openExternally) : #selector(r.chooseApplication(_:))
                r.morePanel?.rows.first { $0.item.action == action }?.performClick(nil)
            case "error":
                r.surface?.opening?.buttons.first { $0.action == #selector(r.chooseApplication) }?.performClick(nil)
            case "release":
                deferredHandoff?()
                deferredHandoff = nil
            case "state": break
            default: r.chooseApplication(nil)
            }
            simulateFailure = false
            menuAction = ""
            result = menuResult
            result["original"] = r.url.lastPathComponent
            result["handoffs"] = handoffs
            result["held"] = deferredHandoff != nil
            result["button"] = r.bar.external.toolTip
            result["label"] = r.bar.external.accessibilityLabel()
            result["color"] = r.bar.external.image?.isTemplate == false && r.bar.external.contentTintColor == nil
            result["preferred"] = ReadingPreferences.externalID(pdf: pdf != nil) ?? ""
            result["icon"] = r.bar.externalID ?? ""
            result["expanded"] = r.bar.choose.isAccessibilityExpanded() || r.bar.external.isAccessibilityExpanded()
            result["sheet"] = r.window?.attachedSheet != nil
        case "dismiss", "confirm":
            if let window = r.window, let sheet = window.attachedSheet ?? app.rejectedWindow {
                func labels(_ view: NSView) -> [String] {
                    if let text = view as? NSTextView { return [text.string] }
                    if let label = view as? NSTextField { return [label.stringValue] }
                    return view.subviews.flatMap(labels)
                }
                result["labels"] = sheet.contentView.map(labels)
                result["visible"] = sheet.isVisible
                result["modal"] = window.attachedSheet != nil
                if sheet === app.rejectedWindow { sheet.close() }
                else { window.endSheet(sheet, returnCode: args[0] == "confirm" ? .alertSecondButtonReturn : .cancel) }
            }
        case "attachmentHandler":
            noAttachmentHandler = arg == "none"
        case "linkSelection":
            guard ["拒绝.md", "方案.md", ""].contains(arg) else { break }
            linkSelection = arg.isEmpty ? nil : sampleHome.appendingPathComponent(arg)
        case "panelResult":
            guard ["cancel", "second.markdown", "空 白.md"].contains(arg) else { return }
            app.finishChoosing(arg == "cancel" ? [] : [sampleHome.appendingPathComponent(arg)])
        case "openSample", "holdOpen", "holdRestore":
            guard ["sample.md", "sample.pdf", "second.markdown", "bookmarks.pdf"].contains(arg) else { return }
            let url = dir.appendingPathComponent("data").appendingPathComponent(arg)
            app.openDocuments([url])
            if args[0] == "holdRestore" {
                app.readers[url.readerKey]?.session.history.intercept = { [weak self] in self?.heldResult = $0 }
                break
            }
            guard args[0] == "holdOpen" else { break }
            let loading = app.readers[url.readerKey]
            holdLoad(loading)
            pendingReader = loading
            pendingWindow = loading?.window
            result["window"] = loading?.window?.windowNumber
        case "reopen":
            r.window?.close()
            app.openDocuments([r.url])
            // Close before the main queue can commit the intermediate load.
            app.readers[r.url.readerKey]?.window?.close()
            app.openDocuments([r.url])
        case "next": r.nextMatch()
        case "back": r.previous()
        case "focus": r.focusSearch()
        case "key":
            // Local NSEvents exercise menu dispatch and the real first responder.
            if arg == "c", let panel = r.locationPanel {
                let target = NSApp.target(forAction: #selector(NSText.copy(_:)))
                guard target as? LocationPanel === panel || (target as? LocationText)?.panel === panel else { break }
                pasteboard.clearContents()
                copyDestination = pasteboard
            } else if arg == "c" {
                guard let editor = r.field.currentEditor() as? SearchEditor,
                      editor === r.window?.firstResponder, editor.selectedRange().length == 0,
                      !editor.hasMarkedText() else { break }
                pasteboard.clearContents()
                copyDestination = pasteboard
            }
            defer {
                if copyDestination != nil {
                    result["copy"] = pasteboard.string(forType: .string) ?? ""
                    copyDestination = nil
                }
            }
            let keys: [String: (UInt16, String)] = [
                ",": (43, ","), "c": (8, "c"), "w": (13, "w"), "q": (12, "q"),
                "o": (31, "o"), "f": (3, "f"), "l": (37, "l"), "g": (5, "g"), "=": (24, "="), "+": (24, "+"),
                "-": (27, "-"), "0": (29, "0"), "return": (36, "\r"), "esc": (53, "\u{1b}"),
                "space": (49, " "), "tab": (48, "\t"), "down": (125, "\u{f701}"), "up": (126, "\u{f700}"),
                "left": (123, "\u{f702}"), "home": (115, "\u{f729}"), "end": (119, "\u{f72b}"),
                "right": (124, "\u{f703}"), "pgup": (116, "\u{f72c}"), "pgdn": (121, "\u{f72d}")
            ]
            let name = arg.replacingOccurrences(of: "shift-", with: "")
            result["delivered"] = false
            let target = md?.diagramWindows.first(where: { $0.isKeyWindow }) ?? (app.settings?.window?.isKeyWindow == true ? app.settings?.window : r.window)
            let sheet = app.settings?.window?.attachedSheet
            if let (code, chars) = keys[name], let window = sheet ?? target, window.isKeyWindow {
                var flags: NSEvent.ModifierFlags = name.count == 1 ? [.command] : []
                if code >= 116 { flags.insert(.function) }
                if arg.hasPrefix("shift-") || name == "+" { flags.insert(.shift) }
                let value = flags.contains(.shift) ? chars.uppercased() : chars
                if let key = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags,
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                    context: nil, characters: value, charactersIgnoringModifiers: value, isARepeat: false,
                    keyCode: code) {
                    if name == "q" {
                        if let writes = windowSizeWrites {
                            emit("quitSize", r, ["frame": [window.frame.width, window.frame.height],
                                                 "live": window.inLiveResize, "writes": writes,
                                                 "pressed": NSEvent.pressedMouseButtons])
                        }
                        pasteboard.releaseGlobally()
                    }
                    NSApp.sendEvent(key)
                    result["delivered"] = true
                }
            }
        case "type", "mark":
            let target = app.settings?.window?.isKeyWindow == true ? app.settings?.window : r.window
            if let editor = target?.firstResponder as? NSTextView, editor.isFieldEditor {
                let range = NSRange(location: NSNotFound, length: 0)
                if args[0] == "mark" {
                    editor.setMarkedText(arg, selectedRange: NSRange(location: arg.utf16.count, length: 0),
                                         replacementRange: range)
                } else { editor.insertText(arg, replacementRange: range) }
            }
        case "pdfHitPaint":
            // Inspect the WindowServer composite without forcing another display pass.
            // The report fixture has a single horizontal hit over a cool paper tint.
            if let pdf, let hit = pdf.currentHit, let page = hit.pages.first,
               let window = r.window, let image = capture(window) {
                let line = pdf.view.convert(hit.bounds(for: page), from: page)
                let rect = pdf.view.convert(line, to: nil)
                let area = CGRect(x: rect.minX, y: CGFloat(image.height) - rect.maxY,
                                  width: rect.width, height: rect.height + 1).integral
                if let tile = image.cropping(to: area) {
                    let bitmap = NSBitmapImageRep(cgImage: tile)
                    var wash = 0, rule = 0
                    for y in 0..<tile.height {
                        var row = 0
                        for x in 0..<tile.width {
                            guard let color = bitmap.colorAt(x: x, y: y)?.usingColorSpace(.sRGB) else { continue }
                            let r = color.redComponent, g = color.greenComponent, b = color.blueComponent
                            if y < tile.height - 4 {
                                if r > 0.74 && r - b > 0.10 && g - b > 0.06 { wash += 1 }
                            } else if r - g > 0.09 && g - b > 0.08 { row += 1 }
                        }
                        rule = max(rule, row)
                    }
                    result["wash"] = wash
                    result["rule"] = rule
                    result["width"] = tile.width
                }
            }
        case "copyHit":
            pasteboard.clearContents()
            (r.field.currentEditor() as? SearchEditor)?.copyHit(to: pasteboard)
            result["copy"] = pasteboard.string(forType: .string) ?? ""
        case "pinch":
            let values = arg.split(separator: " ").compactMap { Double($0) }
            md?.magnify(by: 0, phase: .began)
            for value in values { md?.magnify(by: CGFloat(value), phase: .changed) }
            md?.magnify(by: 0, phase: .ended)
        case "material":
            let contrast = arg == "contrast" || arg == "contrastLight"
            simulateContrast = contrast
            r.window?.appearance = contrast ? NSAppearance(named: arg == "contrastLight"
                ? .accessibilityHighContrastAqua : .accessibilityHighContrastDarkAqua) : nil
            md?.text.updateColorContrast()
            let workspace = NSWorkspace.shared
            for provider in md?.text.mountedProviders ?? [] {
                (provider.textAttachment as? BlockAttachment)?.inspectContrast(contrast || workspace.accessibilityDisplayShouldIncreaseContrast)
            }
            r.bar.applyMaterial(reduceTransparency: arg != "reset" || workspace.accessibilityDisplayShouldReduceTransparency,
                                increaseContrast: contrast || workspace.accessibilityDisplayShouldIncreaseContrast)
            result["solid"] = r.bar.solidGroups
        case "table": result = md?.tableInspection(arg, pasteboard: pasteboard) ?? [:]
        case "tableMetrics":
            guard let md else { break }
            result["fills"] = md.tableFillTimes
            result["tables"] = md.text.mountedProviders.compactMap { provider -> [String: Any]? in
                guard let table = provider.textAttachment as? BlockAttachment, table.block.kind == .table,
                      let content = table.content, let view = provider.view else { return nil }
                return ["offset": table.block.range.location, "width": content.frame.width, "clip": view.frame.width,
                        "pin": table.pinnedWidth, "height": view.frame.height, "rows": table.metrics.rowBottoms,
                        "y": view.frame.minY - md.text.visibleRect.minY]
            }
        case "motion":
            guard let window = r.window, let root = window.contentView,
                  let clip = md?.view.contentView ?? pdf?.view.documentView?.enclosingScrollView?.contentView else { break }
            var times: [Double] = []
            for i in 0..<24 {
                let start = DispatchTime.now().uptimeNanoseconds
                if arg == "remount" {
                    var bounds = clip.bounds
                    bounds.origin.y = i % 2 == 0 ? 1_000_000 : 0
                    clip.scroll(to: clip.constrainBoundsRect(bounds).origin)
                } else if arg == "center" {
                    window.setContentSize(NSSize(width: CGFloat(900 + (i < 12 ? i : 24 - i) * 32), height: root.bounds.height))
                } else if arg == "resize" {
                    window.setContentSize(NSSize(width: CGFloat(540 + (i % 12) * 12), height: root.bounds.height))
                } else {
                    var bounds = clip.bounds
                    bounds.origin.y += (clip.isFlipped ? 1 : -1) * (i < 12 ? 25 : -25)
                    clip.scroll(to: clip.constrainBoundsRect(bounds).origin)
                }
                root.layoutSubtreeIfNeeded()
                window.displayIfNeeded()
                times.append(Double(DispatchTime.now().uptimeNanoseconds - start) / 1e6)
            }
            result["ms"] = times
        case "settings":
            if arg == "menu", let item = mainCommand(#selector(AppDelegate.showSettings)), let menu = item.menu {
                menu.performActionForItem(at: menu.index(of: item))
            }
            if let settings = app.settings {
                closedObjects.add(settings)
                result = settings.inspect(arg, pasteboard: pasteboard)
                if arg == "snapshot", let window = settings.window, let image = capture(window.attachedSheet ?? window) {
                    save(image, name: "check-\(seq)")
                }
            } else { result["open"] = false }
        case "morePanel":
            if arg == "toggle" { r.bar.more.performClick(nil) }
            if arg == "cancelPicker" { documentPicker?.cancel(nil) }
            if arg == "stationary", let row = r.morePanel?.rows.last, let window = r.window {
                let p = row.convert(NSPoint(x: row.bounds.midX, y: row.bounds.midY), to: nil)
                if let event = NSEvent.enterExitEvent(with: .mouseEntered, location: p, modifierFlags: [],
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                    context: nil, eventNumber: 1, trackingNumber: 1, userData: nil) {
                    row.mouseEntered(with: event)
                    result["entered"] = true
                }
            }
            if arg == "cancel" { result["cancelled"] = r.morePanel?.accessibilityPerformCancel() }
            if let index = Int(arg), let panel = r.morePanel, panel.rows.indices.contains(index) {
                panel.rows[index].performClick(nil)
            }
            r.surface?.layoutSubtreeIfNeeded()
            result["picker"] = documentPicker?.isVisible == true
            result["open"] = r.morePanel != nil
            result["expanded"] = r.bar.more.isAccessibilityExpanded()
            if let panel = r.morePanel, let surface = r.surface {
                closedObjects.add(panel)
                result["labels"] = panel.rows.map(\.title)
                result["shortcuts"] = panel.rows.map(\.shortcut)
                result["selected"] = panel.current?.title ?? ""
                result["icons"] = panel.rows.allSatisfy {
                    $0.item.action == #selector(r.showPreferences(_:)) || $0.item.image != nil
                }
                result["accessible"] = panel.rows.allSatisfy { $0.accessibilityLabel() == $0.title }
                result["fits"] = surface.bounds.insetBy(dx: 12, dy: 12).contains(panel.frame)
                    && panel.rows.allSatisfy { $0.frame.width >= $0.neededWidth && $0.frame.height == MorePanel.rowHeight }
                let groups = r.bar.subviews.compactMap { $0 as? ReaderMaterial }
                result["toolbarFinish"] = panel.toolbarFinish && !groups.isEmpty && groups.allSatisfy {
                    $0.toolbarFinish && $0.radius == panel.radius && $0.background == panel.background
                        && $0.solid == panel.solid && $0.contrast == panel.contrast
                }
                result["rowHeight"] = MorePanel.rowHeight
                result["width"] = panel.frame.width
                result["height"] = panel.frame.height
                result["groups"] = panel.rows.indices.filter { index in
                    index == 0 || panel.rows[index - 1].frame.maxY < panel.rows[index].frame.minY
                }
                if let row = panel.current {
                    // NSButton.visibleRect may include the drawing outset. Check the
                    // whole hit target against the actual scroll viewport instead.
                    let clip = panel.scroll.contentView
                    let rowRect = row.convert(row.bounds, to: clip)
                    result["rowRect"] = [rowRect.minX, rowRect.minY, rowRect.width, rowRect.height]
                    result["clip"] = [clip.bounds.minX, clip.bounds.minY, clip.bounds.width, clip.bounds.height]
                    result["visible"] = row.window === r.window && !row.isHiddenOrHasHiddenAncestor
                        && clip.bounds.contains(rowRect)
                }
            }
        case "mousePanel":
            let target: NSView?
            switch arg {
            case "copyName": target = r.locationPanel?.copyName
            case "copyPath": target = r.locationPanel?.copyPath
            case "name": target = r.bar.filename
            case "more": target = r.bar.more
            case "exit": target = r.surface?.focusExit?.button
            default:
                if let index = Int(arg), let panel = r.morePanel, panel.rows.indices.contains(index) {
                    target = panel.rows[index]
                } else { target = r.bar.preferences }
            }
            guard let window = r.window, let view = target else { break }
            let rect = view.convert(view.bounds, to: nil)
            let point = NSPoint(x: rect.midX, y: rect.midY)
            func click(_ type: NSEvent.EventType) -> NSEvent {
                NSEvent.mouseEvent(with: type, location: point, modifierFlags: [],
                    timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                    context: nil, eventNumber: 1, clickCount: 1, pressure: 1)!
            }
            NSApp.postEvent(click(.leftMouseUp), atStart: true)
            window.sendEvent(click(.leftMouseDown))
            result["open"] = r.activePanel != nil
            result["body"] = window.firstResponder === (md?.text ?? pdf?.view as NSView?)
            result["rect"] = [rect.minX, window.frame.height - rect.maxY, rect.width, rect.height]
        case "location":
            guard let root = r.surface else { break }
            if arg == "toggle" { r.bar.filename.performClick(nil) }
            if arg == "close" { result["cancelled"] = r.locationPanel?.accessibilityPerformCancel() }
            if arg == "more" {
                r.showMore()
                r.morePanel?.rows.first { $0.item.action == #selector(r.showPath) }?.performClick(nil)
            }
            root.layoutSubtreeIfNeeded()
            result["open"] = r.locationPanel != nil
            result["expanded"] = r.bar.filename.isAccessibilityExpanded()
            result["tooltip"] = r.bar.filename.toolTip == r.url.lastPathComponent
            if let panel = r.locationPanel {
                closedObjects.add(panel)
                result["name"] = panel.name.string
                if arg == "copy" || arg == "copyName" {
                    pasteboard.clearContents()
                    (arg == "copy" ? panel.copyPath : panel.copyName).performClick(nil)
                }
                if arg == "deselect" {
                    r.window?.makeFirstResponder(panel.folder)
                    panel.folder.setSelectedRange(NSRange(location: 0, length: 0))
                }
                let parent = r.url.deletingLastPathComponent()
                result["directory"] = panel.folder.string.hasSuffix(parent.lastPathComponent)
                result["absolute"] = panel.folder.string.utf8.elementsEqual(parent.path.utf8)
                result["root"] = ["Desktop", "Documents", "Downloads", "桌面", "测试 100% #1"].allSatisfy { component in
                    let folder = URL.homeDirectory.appendingPathComponent(component, isDirectory: true)
                    return LocationPanel.directory(folder.appendingPathComponent("书.md", isDirectory: false)) == folder.path
                }
                result["volume"] = LocationPanel.directory(URL(fileURLWithPath: "/Volumes/测试 #1/书 库/方案.md", isDirectory: false)) == "/Volumes/测试 #1/书 库"
                result["path"] = panel.folder.toolTip == r.url.path && panel.name.toolTip == r.url.path
                result["copyTitle"] = panel.copyPath.accessibilityLabel()
                result["nameTitle"] = panel.copyName.accessibilityLabel()
                let actions: [NSButton] = [panel.copyName, panel.copyPath]
                let icons = actions.allSatisfy { (button: NSButton) -> Bool in
                    button.title.isEmpty && button.image != nil && button.imagePosition == .imageOnly
                        && button.toolTip == button.accessibilityLabel()
                }
                result["iconOnly"] = icons
                result["copyFocused"] = r.window?.firstResponder === panel.copyPath
                result["fullCopy"] = pasteboard.string(forType: .string)?.utf8.elementsEqual(r.url.path.utf8) == true
                    && pasteboard.types?.contains(.fileURL) == false
                result["nameCopy"] = pasteboard.string(forType: .string)?.utf8.elementsEqual(r.url.lastPathComponent.utf8) == true
                    && pasteboard.types?.contains(.fileURL) == false
                result["directoryCopy"] = pasteboard.string(forType: .string)?.utf8.elementsEqual(parent.path.utf8) == true
                result["solid"] = panel.solid
                result["contrast"] = panel.contrast
                result["focused"] = r.window?.firstResponder === panel.copyName
                result["width"] = panel.frame.width
                result["height"] = panel.frame.height
                result["rows"] = [panel.name.frame.height, panel.folder.frame.height]
                result["fits"] = root.bounds.insetBy(dx: 12, dy: 12).contains(panel.frame)
                    && panel.frame.maxY == r.bar.frame.minY + 4 && panel.name.frame.maxY < panel.separator
                    && panel.copyName.frame.maxY < panel.separator && panel.copyPath.frame.minY > panel.separator
                    && panel.folder.frame.minY > panel.separator
                    && panel.name.frame.maxX < panel.copyName.frame.minX
                    && panel.folder.frame.maxX < panel.copyPath.frame.minX
                    && actions.allSatisfy { $0.frame.width >= 26 && $0.frame.height >= 26
                        && $0.superview?.bounds.contains($0.frame) == true }
                result["columns"] = panel.documentIcon.frame.midX == panel.folderIcon.frame.midX
                    && panel.name.frame.minX == panel.folder.frame.minX
                    && panel.copyName.frame.midX == panel.copyPath.frame.midX
                    && panel.documentIcon.frame.midY == panel.copyName.frame.midY
                    && panel.folderIcon.frame.midY == panel.copyPath.frame.midY
                    && panel.name.frame.minY + 11 == panel.copyName.frame.midY
                    && panel.folder.frame.minY + 10 == panel.copyPath.frame.midY
                if let layout = panel.name.layoutManager, layout.numberOfGlyphs > 0 {
                    // AppKit marks middle-elided glyphs as hidden even when
                    // truncatedGlyphRange reports NSNotFound on macOS 15.
                    let last = layout.numberOfGlyphs
                    let suffix = max(0, last - r.url.pathExtension.utf16.count - 1)
                    result["truncated"] = (0..<last).contains { layout.notShownAttribute(forGlyphAt: $0) }
                    result["suffix"] = !layout.notShownAttribute(forGlyphAt: 0)
                        && (suffix..<last).allSatisfy { !layout.notShownAttribute(forGlyphAt: $0) }
                    result["single"] = layout.lineFragmentRect(forGlyphAt: 0, effectiveRange: nil) ==
                        layout.lineFragmentRect(forGlyphAt: layout.numberOfGlyphs - 1, effectiveRange: nil)
                }
                if let text = r.window?.firstResponder as? NSTextView, text === panel.name || text === panel.folder {
                    pasteboard.clearContents()
                    result["selected"] = text.selectedRange().length
                    result["wrote"] = text.writeSelection(to: pasteboard, types: text.writablePasteboardTypes)
                    let expected = text === panel.name ? r.url.lastPathComponent : parent.path
                    result["copied"] = text.string == expected && pasteboard.string(forType: .string)?.utf8.elementsEqual(expected.utf8) == true
                    result["types"] = pasteboard.types?.map(\.rawValue)
                }
            }
        case "panel":
            if arg == "toolbar" { r.bar.preferences.performClick(nil) }
            if arg == "menu", let item = mainCommand(#selector(ReaderWindow.showPreferences(_:))), let menu = item.menu {
                menu.update()
                if item.isEnabled { menu.performActionForItem(at: menu.index(of: item)) }
            }
            if let panel = r.preferencesPanel {
                closedObjects.add(panel)
                result = panel.controls.inspect(arg)
            } else { result["open"] = false }
        case "toolbar":
            guard let root = r.window?.contentView, let frame = root.superview else { break }
            let bar = r.bar
            root.layoutSubtreeIfNeeded()
            result["width"] = root.bounds.width
            result["height"] = bar.bounds.height
            result["top"] = root.bounds.maxY - (md?.view.frame.maxY ?? pdf?.view.frame.maxY ?? 0)
            result["name"] = !bar.filename.isHidden
            result["outline"] = !bar.outline.isHiddenOrHasHiddenAncestor
            result["aa"] = !bar.preferences.isHiddenOrHasHiddenAncestor
            result["external"] = !bar.external.isHiddenOrHasHiddenAncestor
            result["search"] = bar.searching
            result["findLabel"] = bar.field.accessibilityLabel()
            result["placeholder"] = bar.field.placeholderAttributedString?.string
            result["pageLabel"] = bar.page.accessibilityLabel()
            result["done"] = bar.done.title
            result["countWidth"] = bar.count.frame.width
            result["countNeeded"] = bar.count.intrinsicContentSize.width
            result["pageError"] = (root as? ReaderSurface)?.pageErrorFrame
            result["fade"] = (root as? ReaderSurface)?.showsFade
            var rects: [NSRect] = []
            var blocked: [String] = []
            let buttons = [NSWindow.ButtonType.closeButton, .miniaturizeButton, .zoomButton]
                .compactMap { r.window?.standardWindowButton($0) }
            result["lights"] = buttons.map { root.bounds.height - $0.convert($0.bounds, to: root).midY }
            if let titleBar = buttons.first?.siblingContainer(of: root) {
                result["titleInset"] = root.bounds.height - titleBar.convert(titleBar.bounds, to: root).maxY
            }
            for control in bar.tabOrder + buttons where !control.isHiddenOrHasHiddenAncestor {
                let box = control.convert(control.bounds, to: frame)
                let hit = frame.hitTest(NSPoint(x: box.midX, y: box.midY))
                if box.isEmpty || !frame.bounds.contains(box) || rects.contains(where: { $0.intersects(box) })
                    || (hit !== control && hit?.isDescendant(of: control) != true &&
                        (control as? NSTextField)?.currentEditor() == nil) {
                    blocked.append(String(describing: type(of: control)) + " hit " + String(describing: type(of: hit as Any)))
                }
                rects.append(box)
            }
            result["blocked"] = blocked
        case "keyboard":
            let focus = r.window?.firstResponder
            result["body"] = focus === md?.text || focus === pdf?.view
            result["automatic"] = md?.text.automaticSelection
            result["focus"] = (focus as? NSView)?.toolTip ?? String(describing: type(of: focus as Any))
            if let editor = focus as? NSTextView, editor.isFieldEditor {
                result["editor"] = editor === r.field.currentEditor() ? "find" : (r.preferencesPanel != nil ? "width" : "page")
                result["input"] = editor.string
                result["marked"] = editor.hasMarkedText()
                result["length"] = editor.selectedRange().length
                result["caret"] = editor.selectedRange().location
            }
            var items: [String: Bool] = [:]
            for action in [#selector(ReaderWindow.focusSearch), #selector(ReaderWindow.showOutline(_:))] {
                guard let menu = mainCommand(action)?.menu else { continue }
                menu.update()
                for entry in menu.items where !entry.title.isEmpty {
                    items[entry.title] = entry.isEnabled
                }
            }
            result["menu"] = items
        case "escape":
            if let window = r.window, let key = NSEvent.keyEvent(with: .keyDown, location: .zero,
                modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                windowNumber: window.windowNumber, context: nil, characters: "\u{1b}",
                charactersIgnoringModifiers: "\u{1b}", isARepeat: false, keyCode: 53) {
                NSApp.postEvent(key, atStart: false)
            }
        case "top": r.backToTop()
        case "width":
            if let w = r.window, let width = Double(arg) {
                w.setContentSize(NSSize(width: width, height: w.contentView!.bounds.height))
            }
        case "size":
            let dimensions = arg.split(separator: "x").compactMap { Double($0) }
            if dimensions.count == 2 {
                r.window?.setContentSize(NSSize(width: dimensions[0], height: dimensions[1]))
            }
        case "pdfMarker":
            // Measure a fixture point against the actual clip, independent of the reader's anchor.
            let values = arg.split(separator: " ").compactMap { Double($0) }
            if let pdf, values.count == 3, let page = pdf.view.document?.page(at: Int(values[0]) - 1),
               let clip = pdf.view.documentView?.enclosingScrollView?.contentView {
                let point = pdf.view.convert(NSPoint(x: values[1], y: values[2]), from: page)
                let local = pdf.view.convert(point, to: nil)
                let area = clip.convert(clip.bounds, to: nil)
                result["xy"] = [local.x - area.minX, area.maxY - local.y]
                result["windowY"] = (r.surface?.bounds.height ?? 0) - local.y
            }
        case "scrollInput":
            if let window = r.window, let scroll = md?.view ?? pdf?.view.documentView?.enclosingScrollView {
                result = scrollInput(arg, in: window, scroll: scroll)
            }
        case "mdScroll":
            if let md, let delta = Double(arg) {
                if let step = Int(exactly: delta) {
                    ScrollProbe.active?.stages?.record("mdDelta", step, md.view.contentView.bounds.minY)
                }
                md.cancelHeading()
                r.session.history.userAction()
                let clip = md.view.contentView
                clip.scroll(to: clip.constrainBoundsRect(clip.bounds.offsetBy(dx: 0, dy: delta)).origin)
                md.view.reflectScrolledClipView(clip)
            }
        case "pdfScroll":
            r.session.history.userAction()
            let delta = arg.split(separator: " ").compactMap { Double($0) }
            if let scroll = pdf?.view.documentView?.enclosingScrollView, delta.count == 2 {
                let clip = scroll.contentView
                let area = clip.convert(clip.bounds, to: nil)
                let moved = clip.convert(area.offsetBy(dx: delta[0], dy: -delta[1]), from: nil)
                clip.scroll(to: clip.constrainBoundsRect(moved).origin)
                scroll.reflectScrolledClipView(clip)
            }
        case "scrollLeft":
            if let md, md.hits.indices.contains(md.current),
               let block = md.text.model?.blocks[md.hits[md.current].block] {
                md.attachment(block)?.content?.enclosingScrollView?.contentView.scroll(to: .zero)
            }
        case "panX":
            if let md, md.hits.indices.contains(md.current),
               let block = md.text.model?.blocks[md.hits[md.current].block],
               let scroll = md.attachment(block)?.content?.enclosingScrollView,
               let x = Double(arg) {
                scroll.contentView.scroll(to: NSPoint(x: CGFloat(x), y: 0))
                scroll.reflectScrolledClipView(scroll.contentView)
            }
        case "pageDown", "pageUp":
            md?.cancelHeading()
            r.session.history.userAction()
            if args[0] == "pageDown" { md?.text.scrollPageDown(nil) }
            else { md?.text.scrollPageUp(nil) }
        case "layout":
            guard let md else { break }
            let started = ProcessInfo.processInfo.systemUptime
            for command in arg.split(separator: " ") {
                if command == "reset" { app.changeLayout(.reset) }
                else if command == "global" { md.adjustSize(by: nil) }
                else if command == "+" || command == "-" { md.adjustSize(by: command == "+" ? 1 : -1) }
                else if let number = Int(command) { app.changeLayout(number > 100 ? .width(number) : .size(number)) }
                else if let face = ReadingPreferences.Typeface(rawValue: String(command)) { app.changeLayout(.font(face)) }
                else if let line = ReadingPreferences.Spacing(rawValue: String(command)) { app.changeLayout(.spacing(line)) }
            }
            result["ms"] = (ProcessInfo.processInfo.systemUptime - started) * 1000
            result["settings"] = md.settings.values
            result["global"] = ReadingPreferences.layout.values
            result["origin"] = md.text.visibleRect.minY
            result["column"] = md.text.textContainer?.containerSize.width
            result["latin"] = md.text.style.bodyFont.fontName
            let chinese = CTFontCreateForString(md.text.style.bodyFont, "宋" as CFString, CFRange(location: 0, length: 1))
            result["chinese"] = CTFontCopyPostScriptName(chinese)
            result["images"] = md.inlineImages.values.map { ObjectIdentifier($0).hashValue }.sorted()
        case "overlap":
            if let md, let doc = md.text.model, md.hits.indices.contains(md.current) {
                let hit = md.hits[md.current]
                let block = doc.blocks[hit.block]
                let target = md.attachment(block)?.content ?? md.text
                let offset = block.embedded ? 0 : block.range.location
                let range = NSRange(location: offset + hit.local.location, length: arg == "clear" ? 0 : hit.local.length)
                target.setSelectedRange(block.embedded ? range : md.text.mathMap.display(range), affinity: .downstream, stillSelecting: false)
                result["explicit"] = !target.automaticSelection
                result["length"] = target.selectedRange().length
            }
        case "typography":
            // Both design fixtures open with a heading and two ordinary paragraphs.
            guard let md, let blocks = md.text.model?.blocks, blocks.count >= 3,
                  let storage = md.text.textStorage else { break }
            let text = md.text
            result["window"] = r.window?.frame.width
            result["origin"] = md.view.contentView.bounds.minY
            result["top"] = r.bar.bounds.height + text.textContainerOrigin.y
            guard let layout = text.textLayoutManager, let manager = layout.textContentManager else { break }
            result["area"] = text.frame.width
            result["column"] = text.textContainer?.containerSize.width
            result["left"] = text.textContainerOrigin.x
            result["padding"] = text.textContainer?.lineFragmentPadding
            let offset = blocks[1].range.location
            result["size"] = (storage.attribute(.font, at: offset, effectiveRange: nil) as? NSFont)?.pointSize
            result["baselines"] = blocks[1...2].map { block -> [CGFloat] in
                guard let location = manager.location(manager.documentRange.location, offsetBy: block.range.location),
                      let fragment = layout.textLayoutFragment(for: location) else { return [] }
                return fragment.textLineFragments.map {
                    fragment.layoutFragmentFrame.minY + $0.typographicBounds.minY + $0.glyphOrigin.y
                }
            }
        case "measure":
            if let md, let window = r.window {
                let range = (md.text.string as NSString).range(of: arg)
                if range.location != NSNotFound {
                    let rect = md.text.firstRect(forCharacterRange: range, actualRange: nil)
                    let clip = md.view.contentView
                    let local = clip.convert(window.convertFromScreen(rect), from: nil)
                    result["y"] = local.minY - clip.bounds.minY
                    result["windowY"] = window.frame.maxY - rect.maxY
                    result["visible"] = clip.bounds.intersects(local)
                }
            }
        case "anchor":
            if let md, let block = md.text.model?.blocks.first(where: { $0.text.hasPrefix(arg) }) {
                // Direct jumps bypass DocumentWindow's input handling.
                md.cancelHeading()
                md.geometry = nil
                r.session.history.userAction()
                md.position(block)
            }
        case "enterPage": r.enterPage(arg)
        case "abandonPage": r.abandonPage(arg)
        case "turnPage": r.turnPage(arg == "next")
        case "findThenNavigate":
            r.field.stringValue = "Page 3"
            r.find(r.field.stringValue)
            if arg == "next" { r.turnPage(true) }
            else {
                if let item = NavigationTree(r).items.first(where: { $0.title == arg }) { r.navigate(item) }
            }
        case "jump": if pdf?.jump(Int(arg) ?? 0) == true { r.session.history.userAction() }
        case "zoom": r.enlarge()
        case "zoomOut": r.shrink()
        case "fitWidth": r.selectZoom(.width)
        case "fitPage": r.selectZoom(.page)
        case "nativeNext": pdf?.view.goToNextPage(nil)
        case "copy":
            pasteboard.clearContents()
            if let md, let doc = md.text.model {
                let parts = arg.components(separatedBy: "~")
                if let first = doc.blocks.first(where: { $0.text.contains(parts[0]) }),
                   let last = doc.blocks.first(where: { $0.text.contains(parts.last!) }) {
                    md.text.setSelectedRange(md.text.mathMap.display(NSUnionRange(first.range, last.range)))
                    md.text.writePlainText(to: pasteboard)
                }
            }
            if let pdf, pdf.view.document?.allowsCopying == true,
               let page = pdf.view.currentPage, let text = page.string as NSString? {
                let range = text.range(of: arg)
                if range.location != NSNotFound {
                    pdf.view.currentSelection = page.selection(for: range)
                    pdf.view.writePlainText(to: pasteboard)
                }
            }
            result["copy"] = pasteboard.string(forType: .string) ?? ""
        case "codeCopy", "codeStatus":
            if let md, let block = md.text.model?.blocks.first(where: { $0.kind == .code && $0.text.contains(arg) }),
               let item = md.attachment(block) {
                if args[0] == "codeCopy" {
                    result["copied"] = item.copyCode(to: pasteboard)
                    result["copy"] = pasteboard.string(forType: .string)
                }
                result["button"] = item.copyTitle
                result["language"] = block.language
            }
        case "pinThresholds":
            let cases: [(CGFloat, CGFloat, CGFloat)] = [(160, 481, 480), (160, 482, 480),
                                                        (159, 482, 479), (161, 482, 480)]
            result["pinned"] = cases.map { TableLayout.pinnedWidth(first: $0.0, total: $0.1, viewport: $0.2) }
        case "tasks":
            if let text = md?.text {
                let boxes = text.accessibleTaskBoxes()
                result["labels"] = boxes.compactMap { $0.accessibilityLabel() }
                result["enabled"] = boxes.contains { $0.isAccessibilityEnabled() }
            }
        case "copySelection":
            pasteboard.clearContents()
            pasteboard.setString("unchanged", forType: .string)
            if arg == "block" {
                if let md, md.hits.indices.contains(md.current), let block = md.text.model?.blocks[md.hits[md.current].block],
                   let inner = md.attachment(block)?.content, inner.hasExplicitSelection {
                    pasteboard.setString(block.plainText(in: inner.selectedRange()), forType: .string)
                }
            } else {
                md?.text.writePlainText(to: pasteboard)
                pdf?.view.writePlainText(to: pasteboard)
            }
            result["copy"] = pasteboard.string(forType: .string) ?? ""
            // AppKit also publishes the legacy alias of public.utf8-plain-text.
            result["plain"] = pasteboard.types?.allSatisfy {
                $0 == .string || $0.rawValue == "NSStringPboardType"
            } == true && pasteboard.types?.contains(.string) == true
        case "trackImages":
            r.session.images?.grants.values.forEach { closedObjects.add($0.selection) }
            func track(_ item: Illustration) {
                closedObjects.add(item)
                closedObjects.add(item.attachment.image)
            }
            if let md {
                md.inlineImages.values.forEach(track)
                for block in md.text.model?.blocks ?? [] where block.kind == .table {
                    md.attachment(block)?.images.values.forEach(track)
                }
            }
            result["tracked"] = closedObjects.count
        case "cards":
            if let window = r.window, let image = capture(window) {
                let rows = visibleCards(image)
                result["rows"] = rows
                if let expected = Int(arg), rows != expected {
                    // Keep the exact failing frame. A second capture can already look different.
                    save(image, name: "cards-\(seq)-\(rows)")
                }
            }
        case "chooseFixture":
            let selected = arg == "wrong" ? "wrong.png" : "outside.png"
            r.session.chooseImage { complete in
                complete(arg == "cancel" ? nil : dir.appendingPathComponent("more").appendingPathComponent(selected))
            } mismatch: { [weak self] in self?.emit("chooseFixture", nil, ["mismatch": true]) }
            if arg == "wrong" { return }
        case "htmlPanel":
            if let window = r.window, let popup = md?.text.htmlPopover?.contentViewController?.view.window,
               let ids = CFArrayCreateMutable(nil, 0, nil) {
                for number in [popup.windowNumber, window.windowNumber] {
                    CFArrayAppendValue(ids, UnsafeRawPointer(bitPattern: number))
                }
                if let image = CGImage(windowListFromArrayScreenBounds: .null, windowArray: ids,
                                       imageOption: [.boundsIgnoreFraming, .nominalResolution]) {
                    save(image, name: "check-\(seq)")
                }
            }
        case "snapshot":
            if let window = r.window, let image = CGWindowListCreateImage(.null, .optionIncludingWindow,
                CGWindowID(window.windowNumber), [.boundsIgnoreFraming, arg == "retina" ? .bestResolution : .nominalResolution]) {
                save(image, name: "check-\(seq)")
            }
        case "state":
            result["memory"] = app.remember.state == .on
            result["menuReady"] = app.remember.isEnabled && app.clearMemory.isEnabled
            result["handoffs"] = handoffs
            result["handedTarget"] = handedTarget
            result["held"] = heldResult != nil
            result["retained"] = closedObjects.allObjects.map { String(describing: type(of: $0)) }
            if arg == "attachments" {
                let blocks = closedBlocks.allObjects
                result["oldBlocks"] = blocks.count
                result["detachedBlocks"] = blocks.allSatisfy { $0.content == nil && $0.images.isEmpty }
            }
            result["focused"] = r.field.currentEditor() != nil
            result["count"] = r.countLabel
            result["spoken"] = r.bar.count.accessibilityLabel()
            result["canStep"] = r.bar.nextHit.isEnabled && r.bar.previousHit.isEnabled
            result["warning"] = !r.announcement.isEmpty
            result["bannerCount"] = r.surface?.bannerCount
            result["maxBannerInset"] = r.surface?.maxBannerInset
            result["message"] = r.announcement
            result["action"] = r.noticeButton
            result["feedback"] = (r.surface?.banner?.buttons ?? r.surface?.opening?.buttons ?? []).map(\.title)
            if let banner = r.surface?.banner {
                result["collapsed"] = banner.collapsed
                result["gap"] = r.bar.frame.minY - banner.frame.maxY
                result["toolbarHeight"] = r.bar.frame.height
                result["height"] = banner.frame.height
            }
            result["attempts"] = r.session.attempts
            result["window"] = r.window?.windowNumber
            result["sheet"] = r.window?.attachedSheet != nil
            if let md, let doc = md.text.model {
                result["beforeTK2"] = md.initialTextKit2
                result["afterTK2"] = md.text.textLayoutManager != nil
                result["columns"] = md.text.textLayoutManager?.textContentManager?.textLayoutManagers.count
                result["fraction"] = md.fraction
                result["topBlock"] = md.topBlock()
                result["top"] = md.topBlock().map { String(doc.blocks[$0].text.prefix(36)) }
                result["hint"] = r.positionHint
                switch md.restoration {
                case .block: result["mode"] = "block"
                case .section: result["mode"] = "section"
                case .fraction: result["mode"] = "fraction"
                case nil: result["mode"] = "initial"
                }
                result["hits"] = md.hits.count
                result["index"] = md.current
                result["width"] = md.text.frame.width
                result["viewport"] = md.view.contentSize.width
                result["outerX"] = md.view.contentView.bounds.minX
                result["bodySelection"] = md.text.selectedRange().length
                result["height"] = md.text.frame.height
                result["hasTable"] = doc.blocks.contains { $0.kind == .table }
                var loading = 0
                var imageSizes: [[CGFloat]] = []
                var pictures: [Bool] = []
                var reasons: [String] = []
                for block in doc.blocks {
                    for (range, style) in block.spans {
                        guard case .image = style else { continue }
                        let attachment: Illustration?
                        if block.embedded {
                            attachment = md.attachment(block)?.images[range.location]
                        } else {
                            let offset = block.range.location + range.location
                            let item = md.inlineImages[offset]
                            let value = md.text.mathMap.isHidden(offset) ? item?.attachment :
                                md.text.textStorage?.attribute(.attachment, at: md.text.mathMap.display(offset), effectiveRange: nil)
                            attachment = (value as? NSTextAttachment) === item?.attachment ? item : nil
                        }
                        let size = attachment?.attachment.bounds.size ?? .zero
                        imageSizes.append([size.width, size.height])
                        if attachment?.loading == true { loading += 1 }
                        pictures.append(attachment?.attachment.image != nil && attachment?.failure == nil
                                        && attachment?.loading == false)
                        reasons.append(attachment.map { $0.failure?.message ?? "" } ?? "附件缺失")
                    }
                }
                result["imageSizes"] = imageSizes
                result["pendingImages"] = loading
                result["picture"] = pictures
                result["imageReasons"] = reasons
                if md.hits.indices.contains(md.current) {
                    let hit = md.hits[md.current]
                    let block = doc.blocks[hit.block]
                    result["local"] = hit.local.location
                    result["block"] = hit.block
                    result["mounted"] = md.attachment(block)?.content?.superview != nil
                    result["otherOffsets"] = doc.blocks.filter { $0.embedded && $0.range != block.range }
                        .compactMap { md.attachment($0)?.content?.enclosingScrollView?.contentView.bounds.minX }
                    let target = md.attachment(block)?.content ?? md.text
                    result["selection"] = (target.string as NSString).substring(with: target.selectedRange())
                    // An explicit selection can be several screens away from
                    // the current match. Measure the match independently.
                    let range = block.embedded ? hit.local :
                        md.text.mathMap.display(NSRange(location: block.range.location + hit.local.location, length: hit.local.length))
                    result["currentMarkdown"] = block.plainText(in: hit.local)
                    result["offset"] = target.visibleRect.minX
                    let rect = block.embedded && target === md.text ? NSRect.zero :
                        target.firstRect(forCharacterRange: range, actualRange: nil)
                    if let window = r.window {
                        var local = target.convert(window.convertFromScreen(rect), from: nil)
                        var viewport = target.visibleRect
                        if let item = md.attachment(block) {
                            let width = item.pinnedWidth
                            result["pinned"] = width
                            // firstRect returns zero when the original cell is offscreen.
                            // Measure the separately drawn pinned segment in the clip.
                            if let table = target.table, let box = table.bounds(for: range) {
                                local = box
                            } else if width > 0, target !== md.text, let layout = target.textLayoutManager,
                               let manager = layout.textContentManager,
                               let start = manager.location(manager.documentRange.location, offsetBy: range.location),
                               let end = manager.location(start, offsetBy: range.length),
                               let span = NSTextRange(location: start, end: end) {
                                layout.enumerateTextSegments(in: span, type: .standard, options: .rangeNotRequired) {
                                    _, frame, _, _ in
                                    let origin = target.textContainerOrigin
                                    if frame.maxX + origin.x <= width {
                                        local = frame.offsetBy(dx: origin.x, dy: origin.y)
                                    }
                                    return false
                                }
                            }
                            if local.maxX <= width {
                                local.origin.x += viewport.minX
                            } else {
                                viewport = viewport.divided(atDistance: width, from: .minXEdge).remainder
                            }
                        }
                        result["visible"] = !local.isEmpty && viewport.intersects(local)
                        result["fullyVisible"] = !local.isEmpty && viewport.contains(local)
                    }
                }
            }
            if let pdf {
                result["page"] = pdf.pageNumber
                result["markedPages"] = pdf.view.subviews.contains { $0 is PDFHighlights }
                result["explicitPDF"] = pdf.explicitSelection != nil
                result["currentPDF"] = pdf.currentHit?.string ?? ""
                result["textNotice"] = r.pdfTextNotice
                result["bodyFocused"] = r.window?.firstResponder === pdf.view
                result["allowsCopy"] = pdf.view.document?.allowsCopying
                result["checkedText"] = pdf.textLayer != nil
                result["controls"] = r.pageControls
                result["zoomMode"] = String(describing: pdf.zoomMode)
                if let page = pdf.view.currentPage {
                    result["pageTop"] = pdf.view.convert(pdf.view.bounds, to: page).maxY
                    let rect = pdf.view.convert(page.bounds(for: pdf.view.displayBox), from: page)
                    let area = pdf.viewport
                    result["pageRect"] = [rect.minX - area.minX, rect.minY - area.minY, rect.width, rect.height]
                    result["area"] = [area.width, area.height]
                    result["rotation"] = page.rotation
                    if let selection = pdf.view.currentSelection, selection.pages.contains(page) {
                        result["matchVisible"] = area.intersects(pdf.view.convert(selection.bounds(for: page), from: page))
                    }
                    if let hit = pdf.currentHit, hit.pages.contains(page) {
                        let rect = pdf.view.convert(hit.bounds(for: page), from: page)
                        result["hitClearance"] = area.maxY - rect.maxY
                        result["hitVisible"] = area.contains(rect)
                    }
                }
                result["pages"] = pdf.view.document?.pageCount
                result["finding"] = pdf.searching || pdf.view.document?.isFinding == true
                result["zoom"] = pdf.view.scaleFactor
                result["selection"] = pdf.view.document?.allowsCopying == true ? pdf.view.currentSelection?.string ?? "" : ""
                result["hits"] = pdf.hits.count
            }
        default: break
        }
        emit(args[0], r, result)
    }
}
#endif
