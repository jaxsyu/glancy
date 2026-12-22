import CryptoKit
import Foundation

/// One writer per application. No reader, document URL or anchor is kept in the queue.
actor ReadingHistory {
    #if GLANCY_BENCH
    static let identifier = "org.glancy.reader.bench"
    #else
    static let identifier = "org.glancy.reader"
    #endif
    static let namespace = identifier + ".positions"
    static let shared = ReadingHistory(directory: URL.applicationSupportDirectory.appendingPathComponent(namespace),
                                       loadKey: ReadingHistoryKey(service: namespace).load)

    private let identity = UUID()
    private let directory: URL
    private let loadKey: () -> SymmetricKey?
    private var key: SymmetricKey?
    private var keyUnavailable = false
    private var database: ReadingHistoryDatabase?
    private var failedClear = false
    private var pending: [Data: (update: ReadingTicket.Update, timer: Task<Void, Never>)] = [:]

    init(directory: URL, loadKey: @escaping () -> SymmetricKey?) {
        self.directory = directory
        self.loadKey = loadKey
    }

    private func connection() -> ReadingHistoryDatabase? {
        if database == nil { database = try? ReadingHistoryDatabase(directory: directory) }
        return database
    }

    private var generation: Int64? {
        guard !failedClear, let state = try? connection()?.settings(), state.enabled else { return nil }
        return state.generation
    }

    var isEnabled: Bool { generation != nil }

    func isCurrent(_ ticket: ReadingTicket) -> Bool {
        ticket.owner == identity && ticket.generation == generation
    }

    /// Request on authorized open or deliberate reading only. Never renew on
    /// passive layout, delayed save, refresh or window close.
    func ticket(for url: URL) -> ReadingTicket? {
        guard !keyUnavailable, url.isFileURL, let generation else { return nil }
        if key == nil { key = loadKey() }
        guard let key else {
            // Other windows share this store. Retry only on the next launch.
            keyUnavailable = true
            return nil
        }
        return ReadingTicket(path: url.standardizedFileURL.path, owner: identity, generation: generation, master: key)
    }

    func load(_ ticket: ReadingTicket) -> ReadingPosition? {
        guard isCurrent(ticket) else { return nil }
        if let item = pending[ticket.id], item.update.ticket.generation == ticket.generation {
            return item.update.position
        }
        guard let data = try? connection()?.read(id: ticket.id, generation: ticket.generation) else { return nil }
        return ticket.decode(data)
    }

    /// A queued result means accepted. Pass immediately on close to commit the
    /// last sample, or flush the pending sample when there is no newer one.
    @discardableResult
    func save(_ update: ReadingTicket.Update, immediately: Bool = false) -> Bool {
        let ticket = update.ticket
        guard isCurrent(ticket), update.position.isValid else { return false }
        pending.removeValue(forKey: ticket.id)?.timer.cancel()
        if immediately { return write(update) }
        let id = ticket.id
        let timer = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 400_000_000)
            guard !Task.isCancelled else { return }
            await self?.commitPending(id)
        }
        pending[id] = (update, timer)
        return true
    }

    private func commitPending(_ id: Data) {
        guard !Task.isCancelled, let item = pending.removeValue(forKey: id) else { return }
        _ = write(item.update)
    }

    @discardableResult
    func flush(_ ticket: ReadingTicket) -> Bool {
        guard isCurrent(ticket), let item = pending.removeValue(forKey: ticket.id) else { return false }
        item.timer.cancel()
        return write(item.update)
    }

    private func write(_ update: ReadingTicket.Update) -> Bool {
        let ticket = update.ticket
        return (try? connection()?.write(update.encoded(), id: ticket.id, generation: ticket.generation)) == true
    }

    var hasRecords: Bool? {
        if !pending.isEmpty { return true }
        return try? connection()?.hasRecords()
    }

    // No suspension between detecting a pending/durable record and disabling.
    func disableIfEmpty() -> Bool? {
        guard hasRecords == false else { return nil }
        return clear(disable: true)
    }

    func clear() -> Bool { clear(disable: false) }

    func setEnabled(_ enabled: Bool) -> Bool {
        if !enabled { return clear(disable: true) }
        guard !failedClear, let db = connection() else { return false }
        do {
            try db.enable()
            return true
        } catch { return false }
    }

    private func clear(disable: Bool) -> Bool {
        for item in pending.values { item.timer.cancel() }
        pending.removeAll()
        key = nil
        failedClear = true
        guard let db = connection() else { return false }
        do {
            try db.clear(disable: disable)
            failedClear = false
            return true
        } catch { return false }
    }
}
