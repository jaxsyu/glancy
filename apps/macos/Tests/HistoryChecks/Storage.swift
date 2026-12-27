import CryptoKit
import Foundation
import SQLite3

func inspect(_ directory: URL, _ md: ReadingTicket, _ pdf: ReadingTicket, _ master: SymmetricKey, _ url: URL) throws {
    let db = try ReadingHistoryDatabase(directory: directory)
    let markdown = try require(db.read(id: md.id, generation: md.generation))
    let report = try require(db.read(id: pdf.id, generation: pdf.generation))
    let pathKey = Data(HMAC<SHA256>.authenticationCode(for: Data(url.standardizedFileURL.path.utf8), using: master))
    let id = HMAC<SHA256>.authenticationCode(for: Data("id".utf8), using: SymmetricKey(data: pathKey))
    try check(md.id == Data(id), "document ID requires the local key")
    for record in [markdown, report] {
        typealias Object = [String: Any]
        let body = try require(JSONSerialization.jsonObject(with: record.dropFirst(32)) as? Object)
        let position = try require(body["position"] as? Object)
        let format = record == markdown ? "markdown" : "pdf"
        let fields = try require((position[format] as? Object)?["_0"] as? Object)
        try check(Set(body.keys) == ["version", "position"] && body["version"] as? Int == 1
                  && position.count == 1, "v1 \(format) envelope")
        if record == markdown {
            try check(Set(fields.keys) == ["block", "path", "previous", "next", "index", "localOffset",
                                          "viewportOffset", "fraction"], "only Markdown digests and numbers")
            let path = try require(fields["path"] as? [String])
            let values = ["block", "previous", "next"].compactMap { fields[$0] as? String }
            try check(path.count == 2 && values.count == 3 && (path + values).allSatisfy {
                Data(base64Encoded: $0)?.count == 32
            }, "fixed-size heading, paragraph and neighbor digests")
        } else {
            try check(Set(fields.keys) == ["page", "point", "viewportOffset", "mode", "scale"], "only PDF numbers")
        }
    }
    let keys = [master.withUnsafeBytes { Data($0) }, pathKey]
    let forbidden = [url.path, "PrivateFolder9", "PrivatePlan9", "PrivateReport9", "SecretParent9", "SecretTitle9",
                     "Before9", "SecretBody9", "After9", "Query9", "Selection9"].map { Data($0.utf8) } + keys
    for file in try FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil) {
        let data = try Data(contentsOf: file)
        try check(forbidden.allSatisfy { data.range(of: $0) == nil && data.range(of: $0.base64EncodedData()) == nil },
                  "no source data, file names, search, selection or keys on disk")
        print("Storage bytes:", data.count, "Markdown:", markdown.count, "PDF:", report.count)
    }
}

func failures(_ dir: URL, _ history: ReadingHistory, _ plan: ReadingTicket, _ saved: ReadingTicket.Update,
              _ book: ReadingTicket, _ url: URL, _ key: SymmetricKey) async throws {
    let db = try ReadingHistoryDatabase(directory: dir)
    let record = try require(db.read(id: plan.id, generation: plan.generation))
    let other = try require(db.read(id: book.id, generation: book.generation))
    let seed = HMAC<SHA256>.authenticationCode(for: Data(url.standardizedFileURL.path.utf8), using: key)
    let payload = try require(String(data: record.dropFirst(32), encoding: .utf8))
    func replace(_ field: String, _ value: String) throws -> Data {
        let changed = Data(payload.replacingOccurrences(of: field, with: value).utf8)
        guard changed != record.dropFirst(32) else { throw CheckFailure("fixture did not change") }
        return Data(HMAC<SHA256>.authenticationCode(for: changed, using: SymmetricKey(data: seed))) + changed
    }
    for corrupt in try [Data([1]), Data(repeating: 1, count: 5000), other, record.dropLast(1),
                        replace("\"version\":1", "\"version\":2"), replace("\"index\":3", "\"index\":-1")] {
        try check(try db.write(corrupt, id: plan.id, generation: plan.generation), "inject malformed or incompatible row")
        try check(await history.load(plan) == nil, "ignore damaged record")
    }
    try check(page(await history.load(book))?.page == 42, "unrelated record survives corruption")
    try check(await history.save(saved, immediately: true), "replace damaged row on a new save")
    var attempts = 0
    var available = false
    let locked = ReadingHistory(directory: dir) { _ in
        attempts += 1
        guard available else { throw ReadingHistoryKey.Failure.locked }
        return key
    }
    try check(await locked.ticket(for: url) == nil, "unavailable Keychain never falls back")
    try check(await locked.ticket(for: url.appendingPathExtension("pdf")) == nil, "another window gets no ticket")
    try check(await locked.ticket(for: url) == nil, "reopen without a key")
    try check(attempts == 1, "only one failed key request across windows and reopens (got \(attempts))")
    try check(await locked.isEnabled, "unavailable key preserves the preference")
    try check(await locked.status.unavailable, "failure distinct from disabled")
    await locked.retry(.requestExisting)
    try check(await locked.status.failure == .key(.locked) && attempts == 1, "locked chain never prompts")
    await locked.checkAccess()
    try check(attempts == 1, "opening privacy does not repeat a failed request")
    await locked.retry()
    try check(await locked.status.unavailable && attempts == 2, "one request per explicit retry")
    available = true
    await locked.retry()
    let retried = try require(await locked.ticket(for: url))
    try check(await !locked.status.unavailable && attempts == 3, "same-process recovery")
    try check(await locked.load(retried) != nil, "retry reads original record")
    let retry = ReadingHistory(directory: dir) { _ in key }
    let recovered = try require(await retry.ticket(for: url))
    try check(await retry.load(recovered) != nil, "next launch can restore the original record")
    let wrong = ReadingHistory(directory: dir) { _ in SymmetricKey(size: .bits256) }
    let unknown = try require(await wrong.ticket(for: url))
    try check(await wrong.load(unknown) == nil, "replacement key cannot restore old record")

    var connection: OpaquePointer?
    let path = dir.appendingPathComponent("positions.sqlite").path
    guard sqlite3_open(path, &connection) == SQLITE_OK else { throw CheckFailure("open writer") }
    defer { sqlite3_close(connection) }
    try check(sqlite3_exec(connection, "BEGIN IMMEDIATE", nil, nil, nil) == SQLITE_OK, "hold independent write lock")
    try check(await !history.save(book.capture(pdf(7)), immediately: true), "write failure reported")
    try check(await history.status.unavailable, "failed write reports unavailable")
    await history.retry(.requestExisting)
    try check(await history.status.failure == .storage, "write failures cannot request Keychain access")
    await history.retry()
    try check(await history.status.unavailable, "retry during lock cannot report success")
    try check(sqlite3_exec(connection, "ROLLBACK", nil, nil, nil) == SQLITE_OK, "release write lock for retry")
    await history.retry()
    try check(await !history.status.unavailable, "writer available again")
    try check(page(await history.load(book))?.page == 42, "retry keeps existing page")
    try check(await history.save(book.capture(pdf(7))), "queue position before failed clear")
    try check(sqlite3_exec(connection, "BEGIN IMMEDIATE", nil, nil, nil) == SQLITE_OK, "lock before clear")
    try check(await !history.clear(), "failed clear reported")
    await history.retry()
    try check(await history.status.unavailable, "service retry cannot bypass a failed clear")
    try check(await history.load(plan) == nil, "failed clear blocks stale reads")
    try check(await !history.save(saved, immediately: true), "failed clear blocks stale writes")
    try check(sqlite3_exec(connection, "ROLLBACK", nil, nil, nil) == SQLITE_OK, "release write lock")
    try check(try db.read(id: book.id, generation: book.generation) == other, "failed update preserves previous value")
    try check(await history.clear(), "retry clear")
    try check(await !history.flush(book), "old queued position cannot return after retrying clear")
    try check(try db.read(id: plan.id, generation: plan.generation + 1) == nil, "retry removed record")
}

func clearing(_ directory: URL, _ history: ReadingHistory, _ second: ReadingHistory, _ old: ReadingTicket,
              _ oldSecond: ReadingTicket, _ url: URL, _ key: SymmetricKey) async throws {
    let book = try require(await history.ticket(for: url))
    let other = try require(await second.ticket(for: url))
    let stale = old.capture(pdf(9))
    try check(await !history.save(stale), "reject stale window")
    try check(await !second.save(oldSecond.capture(pdf()), immediately: true), "reject stale second instance")
    for n in 1...100 {
        guard await history.save(book.capture(pdf(n))) else { throw CheckFailure("enqueue save") }
    }
    try check(await history.hasRecords == true, "pending samples count before debounce")
    try check(await history.disableIfEmpty() == nil, "pending position needs confirmation")
    try check(page(await history.load(book))?.page == 100, "read latest pending sample")
    try check(await second.load(other) == nil, "no writes during burst")
    try await Task.sleep(nanoseconds: 650_000_000)
    try check(page(await second.load(other))?.page == 100, "idle timer commits latest page")
    try check(await history.disableIfEmpty() == nil, "stored position needs confirmation")
    try check(await history.save(book.capture(pdf(30))), "enqueue before close")
    try check(await history.flush(book), "close flush")
    try check(page(await second.load(other))?.page == 30, "close committed")
    try check(await history.save(book.capture(pdf(31))), "queue first window")
    try check(await second.save(other.capture(pdf(32))), "queue independent writer")
    try check(await history.clear(), "clear history")
    try check(await history.isEnabled, "clear keeps memory on")
    try check(await history.hasRecords == false, "clear removes both pending and stored samples")
    let database = directory.appendingPathComponent("positions.sqlite")
    try check(try Data(contentsOf: database).range(of: book.id) == nil, "cleared ID absent from database bytes")
    try check(await !second.save(other.capture(pdf()), immediately: true), "late close from other writer rejected")
    try await Task.sleep(nanoseconds: 650_000_000)
    let active = try require(await history.ticket(for: url))
    try check(await history.load(active) == nil, "neither timer resurrected history")
    try check(await history.save(active.capture(pdf(4))), "active reading after clear")
    try check(await !history.save(book.capture(pdf(8))), "old window cannot replace new pending record")
    try check(await history.flush(active), "new sample still pending")
    try check(page(await history.load(active))?.page == 4, "new sample retained")
    try check(await history.save(active.capture(pdf(5))), "pending before disable")
    let noKey = ReadingHistory(directory: directory) { _ in throw ReadingHistoryKey.Failure.locked }
    try check(await noKey.setEnabled(false), "disable and purge without Keychain")
    try check(try Data(contentsOf: database).range(of: active.id) == nil, "disable removed saved ID")
    let next = ReadingHistory(directory: directory) { _ in key }
    try check(await !next.isEnabled, "disabled across restart")
    try check(await next.ticket(for: url) == nil, "disabled does not issue tickets")
    try check(await !history.save(active.capture(pdf(6)), immediately: true), "disabled rejects writes")
    try check(await next.clear(), "clear when disabled")
    try check(await !next.isEnabled, "clear does not re-enable")
    try check(await next.setEnabled(true), "enable again")
    try check(await !history.flush(active), "old close rejected after enable")
    let fresh = try require(await next.ticket(for: url))
    try check(await next.load(fresh) == nil, "no history after re-enable")
    try check(await next.save(fresh.capture(pdf()), immediately: true), "resume saving")
    try await Task.sleep(nanoseconds: 650_000_000)
    try check(page(await next.load(fresh))?.page == 42, "pre-disable timer cannot overwrite new record")
}

func inaccessible(_ root: URL, _ docs: URL, _ url: URL, _ key: SymmetricKey) async throws {
    let files = FileManager.default
    var count = 0
    let transient = ReadingHistory(directory: root.appendingPathComponent("reenable")) { _ in
        count += 1
        if count == 1 { throw ReadingHistoryKey.Failure.permission }
        return key
    }
    try check(await transient.setEnabled(true), "store preference while key is unavailable")
    try check(await transient.status.unavailable && count == 1, "cannot silently save after denied enable")
    try check(await transient.clear(), "clear despite denial")
    try check(await transient.status.canRequestAccess && count == 1, "clear neither retries nor forgets denial")
    try check(await transient.disableIfEmpty() == true, "disable empty service without key")
    try check(await transient.setEnabled(true), "explicit re-enable rechecks key")
    try check(await transient.ticket(for: url) != nil && count == 2, "re-enable clears denial without restart")

    let link = root.appendingPathComponent("linked-directory")
    try files.createSymbolicLink(at: link, withDestinationURL: docs)
    let redirected = ReadingHistory(directory: link) { _ in key }
    try check(await redirected.ticket(for: url) == nil, "refuse redirected storage directory")
    let bad = root.appendingPathComponent("broken-database")
    try files.createDirectory(at: bad, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
    let file = bad.appendingPathComponent("positions.sqlite")
    let bytes = Data(repeating: 0xFA, count: 512)
    try bytes.write(to: file)
    let unavailable = ReadingHistory(directory: bad) { _ in key }
    try check(await unavailable.ticket(for: url) == nil, "corrupt database disables persistence")
    try check(await unavailable.status.enabled == nil, "unknown preference on unreadable database")
    await unavailable.retry()
    try check(await unavailable.status.unavailable, "storage corruption stays visible on retry")
    try check(try Data(contentsOf: file) == bytes, "do not overwrite unrecognized data")

    // Keep settings writable while making the positions query fail, including after reconnect.
    let broken = root.appendingPathComponent("unknown-records")
    var requests = 0
    let history = ReadingHistory(directory: broken) { _ in requests += 1; return key }
    try check(await !history.isEnabled, "create isolated settings before breaking the record query")
    var connection: OpaquePointer?
    let path = broken.appendingPathComponent("positions.sqlite").path
    guard sqlite3_open(path, &connection) == SQLITE_OK else { throw CheckFailure("open isolated database") }
    defer { sqlite3_close(connection) }
    let sql = "DROP TABLE positions; CREATE VIEW positions AS SELECT * FROM absent"
    try check(sqlite3_exec(connection, sql, nil, nil, nil) == SQLITE_OK, "simulate unknown record state")
    try check(await history.setEnabled(true), "preference remains writable")
    try check(await history.status == .init(enabled: true, failure: .storage) && requests == 0,
              "unknown records block key access and preserve storage failure on enable")
    await history.retry()
    try check(await history.status.failure == .storage && requests == 0, "retry cannot treat unknown as empty")
}

// D8 settings did not say whether enabled=1 was the default or an explicit choice.
func legacySettings(_ root: URL, _ url: URL, _ key: SymmetricKey) async throws {
    for enabled in [false, true] {
        let directory = root.appendingPathComponent(enabled ? "legacy-on" : "legacy-off")
        let original = try ReadingHistoryDatabase(directory: directory)
        if enabled { try original.enable() }
        let ticket = ReadingTicket(path: url.standardizedFileURL.path, owner: UUID(), generation: 0, master: key)
        let record = try ticket.capture(pdf()).encoded()
        if enabled {
            try check(try original.write(record, id: ticket.id, generation: 0), "legacy generation zero record")
        }
        var requests = 0
        let upgraded = ReadingHistory(directory: directory) { _ in
            requests += 1
            return key
        }
        try check(await upgraded.isEnabled == enabled, "preserve existing setting \(enabled)")
        let access = await upgraded.ticket(for: url)
        if enabled {
            let reopened = try require(access)
            try check(page(await upgraded.load(reopened))?.page == 42, "existing record is readable")
            try check(try original.read(id: ticket.id, generation: 0) == record, "unchanged v1 bytes")
        } else {
            try check(access == nil && requests == 0, "legacy opt-out never requests a key")
        }
    }
}
