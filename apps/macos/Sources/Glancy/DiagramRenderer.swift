import AppKit

enum DiagramFailure: String, Error {
    case syntax, unsupported, limit, unsafe, failed
    var message: String {
        switch self {
        case .syntax: return L10n.text("diagram.error.syntax")
        case .unsupported: return L10n.text("diagram.error.unsupported")
        case .limit: return L10n.text("diagram.error.limit")
        case .unsafe: return L10n.text("diagram.error.unsafe")
        case .failed: return L10n.text("diagram.error.failed")
        }
    }
}

// A single serial helper across documents. Subscribers and the queue live on
// the main thread. A reader may prepare one nearby drawing while idle.
final class DiagramRenderer {
    typealias Output = Result<DiagramSVG, DiagramFailure>
    final class Ticket {
        var receive: ((Output) -> Void)?
    }
    private final class Job {
        let source: String
        var tickets: [Ticket] = []
        init(_ source: String) { self.source = source }
    }
    static let shared = DiagramRenderer()
    private let worker = ScriptWorker("GlancyDiagram")
    private var pending: [Job] = []
    private var active: Job?
    var idle: Bool { active == nil && pending.isEmpty }
    #if GLANCY_BENCH
    var intercept: ((@escaping () -> Void) -> Void)?
    private(set) var started = 0
    var jobs: Int { pending.count + (active == nil ? 0 : 1) }
    #endif

    func submit(_ source: String, receive: @escaping (Output) -> Void) -> Ticket {
        let ticket = Ticket()
        ticket.receive = receive
        pending.removeAll { $0.tickets.allSatisfy { $0.receive == nil } }
        if source.utf8.count > 16384 || pending.count >= 16 {
            let error: DiagramFailure = source.utf8.count > 16384 ? .limit : .failed
            DispatchQueue.main.async { ticket.receive?(.failure(error)) }
            return ticket
        }
        let job: Job
        if let current = active, current.source.utf8.elementsEqual(source.utf8) { job = current }
        else if let queued = pending.first(where: { $0.source.utf8.elementsEqual(source.utf8) }) { job = queued }
        else { job = Job(source); pending.append(job) }
        job.tickets.append(ticket)
        advance()
        return ticket
    }

    private func advance() {
        guard active == nil else { return }
        while !pending.isEmpty {
            let job = pending.removeFirst()
            guard job.tickets.contains(where: { $0.receive != nil }) else { continue }
            active = job
            #if GLANCY_BENCH
            started += 1
            #endif
            let dark = NSApp.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            let contrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
            worker.queue.async { [self] in
                let result = autoreleasepool { render(job.source, dark: dark, contrast: contrast) }
                DispatchQueue.main.async { [self] in
                    active = nil
                    let deliver = {
                        for ticket in job.tickets { ticket.receive?(result); ticket.receive = nil }
                    }
                    #if GLANCY_BENCH
                    if let intercept { intercept(deliver); advance(); return }
                    #endif
                    deliver()
                    advance()
                }
            }
            return
        }
    }

    private func render(_ source: String, dark: Bool, contrast: Bool) -> Output {
        do {
            #if GLANCY_BENCH
            let requested = DispatchTime.now().uptimeNanoseconds
            #endif
            let data = try worker.request(source, limit: 600_000)
            #if GLANCY_BENCH
            let returned = DispatchTime.now().uptimeNanoseconds
            #endif
            let response = try JSONDecoder().decode(String.self, from: data)
            if let reason = DiagramFailure(rawValue: response) { return .failure(reason) }
            guard let drawing = DiagramSVG(response) else { return .failure(.unsafe) }
            // Decode once before handing sole ownership to the main thread.
            guard drawing.image(dark: dark, contrast: contrast) != nil else { return .failure(.failed) }
            #if GLANCY_BENCH
            drawing.requested = requested
            drawing.returned = returned
            drawing.decoded = DispatchTime.now().uptimeNanoseconds
            if let trace = ScrollProbe.active?.stages {
                trace.record("workerStart", at: requested)
                trace.record("workerReturn", at: returned)
                trace.record("workerDecode", at: drawing.decoded)
            }
            #endif
            return .success(drawing)
        } catch { return .failure(.failed) }
    }
}

// LRU scoped to the reading session. Eviction never retains a document or view.
final class DiagramCache {
    static let capacity = 32
    private var entries: [(Data, DiagramSVG)] = []
    private(set) var bytes = 0

    func drawing(_ source: String) -> DiagramSVG? {
        guard source.utf8.count <= 16384,
              let i = entries.firstIndex(where: { $0.0.elementsEqual(source.utf8) }) else { return nil }
        let hit = entries.remove(at: i)
        entries.append(hit)
        return hit.1
    }

    func insert(_ drawing: DiagramSVG, for source: String) {
        if self.drawing(source) != nil { return }
        let key = Data(source.utf8)
        entries.append((key, drawing))
        bytes += key.count + drawing.cost
        while bytes > 8 * 1024 * 1024 || entries.count > Self.capacity {
            let old = entries.removeFirst()
            bytes -= old.0.count + old.1.cost
        }
    }
}
