import AppKit
import ReaderCore

/// Main-thread submission order matters: a reopen can arrive in the very
/// same event as close, and termination must also drain already closed windows.
enum HistoryWrites {
    #if GLANCY_BENCH
    static let store = Probe.shared?.history ?? ReadingHistory.shared
    #else
    static let store = ReadingHistory.shared
    #endif
    // Main-thread snapshot only skips work. The actor still checks every ticket.
    static var status: ReadingHistory.Status?
    static var canAccess: Bool {
        guard let status else { return true } // Startup preference read may still be in flight.
        return status.enabled == true && !status.unavailable
    }
    private(set) static var last: Task<Void, Never>?

    static func submit(_ operation: @escaping (ReadingHistory) async -> Void) {
        last = Task.detached { [last, store] in
            await last?.value
            await operation(store)
        }
    }
}

enum ResumePosition {
    case markdown(ReadingDocument.Position, ReadingDocument.Destination)
    case pdf(PDFReader.Anchor)
}

/// Per-window intent. Only the first successful open may restore. A passive
/// layout or refresh may refine a sample but can never grant write access.
final class SessionHistory {
    private weak var session: ReaderSession?
    private var access: Task<ReadingTicket?, Never>?
    private var lookup: Task<Void, Never>?
    private var display: ((ResumePosition?) -> Void)?
    private var sample: DispatchWorkItem?
    private var observation: NSObjectProtocol?
    private var requestID = 0
    private var mayRestore = true
    private var active = false
    #if GLANCY_BENCH
    var intercept: ((@escaping () -> Void) -> Void)?
    #endif

    init(_ session: ReaderSession) { self.session = session }

    private func request(_ url: URL) -> Task<ReadingTicket?, Never> {
        if let access { return access }
        let last = HistoryWrites.last
        let task = Task.detached {
            await last?.value
            return await HistoryWrites.store.ticket(for: url)
        }
        access = task
        return task
    }

    func prepare(model: ReadingDocument?, display: @escaping (ResumePosition?) -> Void) {
        guard HistoryWrites.canAccess, let session, mayRestore, session.revision == 0, model?.blocks.isEmpty != true else {
            display(nil)
            return
        }
        let id = requestID
        self.display = display
        let permission = request(session.url)
        lookup = Task.detached { [weak self] in
            let store = HistoryWrites.store
            var target: ResumePosition?
            if let ticket = await permission.value, !Task.isCancelled, let saved = await store.load(ticket) {
                switch saved {
                case .markdown(let marker):
                    if let model { target = .markdown(marker, ticket.resolve(marker, in: model)) }
                case .pdf(let position):
                    if model == nil, let anchor = position.anchor { target = .pdf(anchor) }
                }
                if await !store.isCurrent(ticket) { target = nil }
            }
            guard !Task.isCancelled else { return }
            DispatchQueue.main.async { [weak self, target] in
                guard let self, self.requestID == id else { return }
                #if GLANCY_BENCH
                if let intercept = self.intercept {
                    intercept { [weak self] in self?.complete(target, id: id) }
                    return
                }
                #endif
                self.complete(target, id: id)
            }
        }
        // Slow Keychain / disk must not keep a prepared document off screen.
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(60)) { [weak self] in
            if self?.requestID == id { self?.present(nil) }
        }
    }

    private func present(_ target: ResumePosition?) {
        let commit = display
        display = nil
        commit?(target)
    }

    private func complete(_ target: ResumePosition?, id: Int) {
        guard id == requestID, mayRestore, let session else { return }
        lookup = nil
        if display != nil {
            present(target)
        } else if let target, session.revision == 1, session.state == .ready {
            session.resume(target)
        }
        mayRestore = false
    }

    func cancelLookup() {
        requestID += 1
        display = nil
        lookup?.cancel()
        lookup = nil
    }

    private func observe(_ clip: NSClipView?) {
        if let observation { NotificationCenter.default.removeObserver(observation) }
        observation = nil
        guard let clip else { return }
        clip.postsBoundsChangedNotifications = true
        observation = NotificationCenter.default.addObserver(forName: NSView.boundsDidChangeNotification,
                                                              object: clip, queue: nil) { [weak self] _ in
            self?.schedule()
        }
    }

    func userAction() {
        guard session != nil else { return }
        mayRestore = false
        lookup?.cancel()
        present(nil)
        guard HistoryWrites.canAccess else { return }
        if active { schedule() }
        else {
            active = true
            displayed()
        }
    }

    func displayed() {
        guard active, let session, session.revision > 0 else { return }
        observe(session.markdown?.view.contentView ?? session.pdf?.view.documentView?.enclosingScrollView?.contentView)
        if access == nil { _ = request(session.url) }
        schedule()
    }

    private func schedule() {
        guard HistoryWrites.canAccess, active, access != nil else { return }
        sample?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.save(final: false) }
        sample = item
        // Avoid capturing TextKit/PDFKit geometry on every scrolling frame.
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(80), execute: item)
    }

    func save(final: Bool) {
        sample?.cancel()
        sample = nil
        guard HistoryWrites.canAccess, active, let access, let session, session.revision > 0 else { return }
        let markdown = session.markdown?.captureAnchor()
        let pdf = session.pdf?.captureAnchor()
        // Project off the main thread, independently of the disk queue. Its
        // ordered writes only receive the already digested value.
        let projected = Task.detached { () -> ReadingTicket.Update? in
            guard let ticket = await access.value else { return nil }
            if let markdown { return ticket.capture(markdown) }
            if let pdf { return ticket.capture(pdf) }
            return nil
        }
        HistoryWrites.submit { store in
            if let update = await projected.value {
                await store.save(update, immediately: final)
            } else if final, let ticket = await access.value {
                await store.flush(ticket)
            }
        }
    }

    func forget() {
        observe(nil)
        mayRestore = false
        active = false
        access = nil
        sample?.cancel()
        sample = nil
        lookup?.cancel()
        present(nil)
    }

    func close() {
        save(final: true)
        cancelLookup()
        forget()
        session = nil
    }
}
