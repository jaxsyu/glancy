import CryptoKit
import Foundation
import Security

/// One writer per application. No reader, document URL or anchor is kept in the queue.
actor ReadingHistory {
    #if GLANCY_BENCH
    static let identifier = "org.glancy.reader.bench"
    #else
    static let identifier = "org.glancy.reader"
    #endif
    static let namespace = identifier + ".positions"
    static let shared = ReadingHistory(directory: URL.applicationSupportDirectory.appendingPathComponent(namespace)) { request in
        #if GLANCY_BENCH
        throw ReadingHistoryKey.Failure.unavailable(errSecNotAvailable) // No default Keychain in Bench.
        #else
        return try ReadingHistoryKey(service: namespace).load(request)
        #endif
    }

    private let identity = UUID()
    private let directory: URL
    private let loadKey: (ReadingHistoryKey.Request) throws -> SymmetricKey
    private var key: SymmetricKey?
    private var keyFailure: Failure?

    enum Failure: Equatable {
        case storage
        case key(ReadingHistoryKey.Failure)
    }

    // The stored choice and the ability to honour it are independent.
    // A failed initial read must not be presented as an explicit opt-out.
    struct Status: Equatable {
        var enabled: Bool?
        var failure: Failure?
        var unavailable: Bool { failure != nil }
        var canRequestAccess: Bool { enabled == true && failure == .key(.permission) }
    }
    private var changed: ((Status) -> Void)?
    private(set) var status = Status() {
        didSet { if status != oldValue { changed?(status) } }
    }
    private var database: ReadingHistoryDatabase?
    private var failedClear = false
    private var pending: [Data: (update: ReadingTicket.Update, timer: Task<Void, Never>?)] = [:]

    init(directory: URL, loadKey: @escaping (ReadingHistoryKey.Request) throws -> SymmetricKey) {
        self.directory = directory
        self.loadKey = loadKey
    }

    private func connection() -> ReadingHistoryDatabase? {
        if database == nil { database = try? ReadingHistoryDatabase(directory: directory) }
        return database
    }

    func observe(_ changed: @escaping (Status) -> Void) {
        _ = settings()
        self.changed = changed
        changed(status)
    }

    private func settings() -> (enabled: Bool, generation: Int64)? {
        guard let state = try? connection()?.settings() else {
            status.failure = .storage
            return nil
        }
        if status.enabled != state.enabled { status.enabled = state.enabled }
        return state
    }

    private var generation: Int64? {
        guard !failedClear, !status.unavailable, let state = settings(), state.enabled else { return nil }
        return state.generation
    }

    var isEnabled: Bool { settings()?.enabled == true }

    private func requestKey(_ access: ReadingHistoryKey.Access = .silent) {
        key = nil
        // All callers have confirmed opt-in. Only a known empty store can start a new key.
        guard let hasRecords else {
            status = Status(enabled: true, failure: .storage)
            return
        }
        do {
            key = try loadKey(.init(access: access, hasRecords: hasRecords))
            keyFailure = nil
        } catch {
            keyFailure = .key(error as? ReadingHistoryKey.Failure ?? .unavailable(errSecNotAvailable))
        }
        status = Status(enabled: true, failure: keyFailure)
        if key != nil {
            // Resume only writes whose debounce elapsed while access was paused.
            for (id, item) in pending where item.timer == nil { commitPending(id) }
        }
    }

    // Visiting privacy can check an enabled service before the first open.
    // Only explicit retry or re-enabling may repeat a failed silent request.
    func checkAccess() {
        if generation != nil, key == nil { requestKey() }
    }

    func retry(_ access: ReadingHistoryKey.Access = .silent) {
        guard !failedClear, access == .silent || status.canRequestAccess else { return }
        database = nil
        key = nil
        guard let db = connection(), let state = try? db.settings(),
              (try? db.checkWritable()) != nil else {
            status.failure = .storage
            return
        }
        if state.enabled { requestKey(access) }
        else { status = Status(enabled: false) }
    }

    func isCurrent(_ ticket: ReadingTicket) -> Bool {
        ticket.owner == identity && ticket.generation == generation
    }

    /// Request on authorized open or deliberate reading only. Never renew on
    /// passive layout, delayed save, refresh or window close.
    func ticket(for url: URL) -> ReadingTicket? {
        guard url.isFileURL, let generation else { return nil }
        if key == nil { requestKey() }
        guard let key else { return nil }
        return ReadingTicket(path: url.standardizedFileURL.path, owner: identity, generation: generation, master: key)
    }

    func load(_ ticket: ReadingTicket) -> ReadingPosition? {
        guard isCurrent(ticket) else { return nil }
        if let item = pending[ticket.id], item.update.ticket.generation == ticket.generation {
            return item.update.position
        }
        do {
            return try connection()?.read(id: ticket.id, generation: ticket.generation).flatMap(ticket.decode)
        } catch {
            status.failure = .storage
            return nil
        }
    }

    /// A queued result means accepted. Pass immediately on close to commit the
    /// last sample, or flush the pending sample when there is no newer one.
    @discardableResult
    func save(_ update: ReadingTicket.Update, immediately: Bool = false) -> Bool {
        let ticket = update.ticket
        guard isCurrent(ticket), update.position.isValid else { return false }
        pending.removeValue(forKey: ticket.id)?.timer?.cancel()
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
        guard !Task.isCancelled else { return }
        // Keep the record visible to hasRecords until recovery or a confirmed clear.
        guard !status.unavailable else {
            pending[id]?.timer = nil
            return
        }
        if let item = pending.removeValue(forKey: id) { _ = write(item.update) }
    }

    @discardableResult
    func flush(_ ticket: ReadingTicket) -> Bool {
        guard isCurrent(ticket), let item = pending.removeValue(forKey: ticket.id) else { return false }
        item.timer?.cancel()
        return write(item.update)
    }

    private func write(_ update: ReadingTicket.Update) -> Bool {
        let ticket = update.ticket
        guard !status.unavailable else { return false }
        do {
            return try connection()?.write(update.encoded(), id: ticket.id, generation: ticket.generation) == true
        } catch {
            status.failure = .storage
            return false
        }
    }

    var hasRecords: Bool? {
        if !pending.isEmpty { return true }
        let saved = try? connection()?.hasRecords()
        if saved == nil { status.failure = .storage }
        return saved
    }

    // No suspension between detecting a pending/durable record and disabling.
    func disableIfEmpty() -> Bool? {
        guard hasRecords == false else { return nil }
        return clear(disable: true)
    }

    func clear() -> Bool { clear(disable: false) }

    func setEnabled(_ enabled: Bool) -> Bool {
        if !enabled { return clear(disable: true) }
        guard !failedClear else { return false }
        guard let db = connection(), (try? db.enable()) != nil else {
            status.failure = .storage
            return false
        }
        requestKey()
        return true
    }

    private func clear(disable: Bool) -> Bool {
        for item in pending.values { item.timer?.cancel() }
        pending.removeAll()
        key = nil
        failedClear = true
        guard let db = connection(), (try? db.clear(disable: disable)) != nil else {
            status.failure = .storage
            return false
        }
        failedClear = false
        if disable {
            keyFailure = nil
            status = Status(enabled: false)
        } else {
            // Clearing is independent of key access and never initiates a retry.
            if keyFailure == .key(.missing) { keyFailure = nil }
            status.failure = keyFailure
        }
        return true
    }
}
