import Foundation
import LocalAuthentication
import ReaderCore
import Security

private func interactionAllowed() -> Bool? {
    var allowed: DarwinBoolean = false
    guard SecKeychainGetUserInteractionAllowed(&allowed) == errSecSuccess else { return nil }
    return allowed.boolValue
}

// Exercise both UI controls without submitting any queries to the system.
func checkSilentAccess() throws {
    let key = ReadingHistoryKey(service: "org.glancy.history-check.\(UUID())")
    let empty = ReadingHistoryKey.Request(access: .silent, hasRecords: false)
    let existing = ReadingHistoryKey.Request(access: .requestExisting, hasRecords: false)
    let original = try require(interactionAllowed())
    defer { SecKeychainSetUserInteractionAllowed(original) }
    for allowed in [true, false] {
        try check(SecKeychainSetUserInteractionAllowed(allowed) == errSecSuccess, "set initial process UI flag")
        var calls: [String] = []
        // Simulate the system response. No interactive call ever reaches a real Keychain.
        for response in [errSecSuccess, errSecUserCanceled, errSecAuthFailed, errSecItemNotFound] {
            var reads = 0
            var adds = 0
            var scoped = false
            let result = try? key.load(existing, copy: { query, value in
                reads += 1
                scoped = interactionAllowed() == true && query[kSecUseAuthenticationContext] == nil
                          && query[kSecAttrService] as? String == key.service
                          && query[kSecAttrAccount] as? String == "reading-positions"
                          && query[kSecReturnData] as? Bool == true
                if response == errSecSuccess { value = Data(repeating: 7, count: 32) as CFData }
                return response
            }, add: { _ in adds += 1; return errSecParam })
            try check(scoped == allowed && reads == (allowed ? 1 : 0) && adds == 0 && interactionAllowed() == allowed
                      && (result != nil) == (allowed && response == errSecSuccess),
                      "user request never forces interaction, retries or replaces an item (\(response))")
        }
        let context = LAContext()
        context.interactionNotAllowed = true
        if !context.interactionNotAllowed {
            let result = try? key.load(empty, from: {
                calls.append("unexpected keychain access")
                return nil
            })
            try check(result == nil && calls.isEmpty && interactionAllowed() == allowed,
                      "unavailable authentication service prevents even keychain selection")
            continue
        }
        func observe(_ operation: String, _ query: [CFString: Any]) {
            let context = query[kSecUseAuthenticationContext] as? LAContext
            let silent = interactionAllowed() == false && context?.interactionNotAllowed == true
            calls.append(silent ? operation : "interactive")
        }
        let value = try? key.load(empty, copy: { query, _ in
            observe("read", query)
            return calls.count == 1 ? errSecItemNotFound : errSecAuthFailed
        }, add: { query in
            observe("add", query)
            return errSecDuplicateItem
        })
        try check(value == nil && calls == ["read", "add", "read"] && interactionAllowed() == allowed,
                  "silent lookup, add and duplicate retry restore the process UI flag")
        calls.removeAll()
        let denied = try? key.load(empty, copy: { query, _ in
            observe("read", query)
            return errSecInteractionNotAllowed
        }, add: { _ in
            calls.append("unexpected add")
            return errSecSuccess
        })
        try check(denied == nil && calls == ["read"] && interactionAllowed() == allowed,
                  "denial never creates a replacement key or changes the process UI flag")
    }
}

// Drive the same lookup and creation decision even when LAContext is unavailable.
func missingKey(_ directory: URL, _ report: URL, _ other: URL) async throws {
    var item: Data?
    var competingItem: Data?
    var calls: [String] = []
    func store() -> ReadingHistory {
        ReadingHistory(directory: directory) { request in
            try ReadingHistoryKey.resolve(request, fields: [:], copy: { _, value in
                calls.append(request.access == .silent ? "read" : "prompt")
                guard let item else { return errSecItemNotFound }
                value = item as CFData
                return errSecSuccess
            }, add: { fields in
                calls.append("add")
                if let competingItem {
                    item = competingItem
                    return errSecDuplicateItem
                }
                item = try require(fields[kSecValueData] as? Data)
                return errSecSuccess
            })
        }
    }

    let first = store()
    try check(await first.setEnabled(true) && calls == ["read", "add"], "empty store: one lookup, one add")
    let original = try require(item)
    let ticket = try require(await first.ticket(for: report))
    try check(await first.save(ticket.capture(pdf(42)), immediately: true), "save page 42 with first key")
    let db = try ReadingHistoryDatabase(directory: directory)
    let saved = try require(db.read(id: ticket.id, generation: ticket.generation))

    item = nil
    calls = []
    let reopened = store()
    let blocked = await reopened.ticket(for: other)
    try check(blocked == nil && calls == ["read"], "existing PDF protects another path, calls: \(calls)")
    let status = await reopened.status
    try check(status.enabled == true && status.failure == .key(.missing) && !status.canRequestAccess,
              "missing original key pauses memory without offering authorization")
    await reopened.checkAccess()
    await reopened.retry(.requestExisting)
    try check(await reopened.ticket(for: report) == nil && calls == ["read"], "no automatic retry or prompt")
    try check(try db.read(id: ticket.id, generation: ticket.generation) == saved, "original bytes and generation intact")

    item = original
    await reopened.retry()
    let restored = try require(await reopened.ticket(for: report))
    try check(page(await reopened.load(restored))?.page == 42 && calls == ["read", "read"],
              "one silent retry with restored key recovers page 42")
    try check(await reopened.save(restored.capture(pdf(17)), immediately: true), "save after recovery")
    try check(page(await first.load(ticket))?.page == 17, "original key reads updated page 17")

    item = nil
    calls = []
    let privacy = store()
    await privacy.checkAccess()
    await privacy.checkAccess()
    try check(await privacy.status.failure == .key(.missing) && calls == ["read"], "privacy checks once")
    try check(await privacy.setEnabled(true), "repeat opt-in")
    try check(await privacy.status.failure == .key(.missing) && calls == ["read", "read"], "opt-in protects records")
    calls = []
    try check(await privacy.clear(), "confirm clear without key")
    try check(await privacy.status == .init(enabled: true) && calls.isEmpty, "clear removes missing-key error only")
    let fresh = try require(await privacy.ticket(for: report))
    try check(calls == ["read", "add"] && fresh.generation != ticket.generation, "initialize on next open after clear")
    let pendingKey = try require(item)
    try check(await privacy.save(fresh.capture(pdf(9))), "queue pending position")
    item = nil
    calls = []
    await privacy.retry()
    try check(try !db.hasRecords(), "no durable positions while pending")
    try check(await privacy.status.failure == .key(.missing) && calls == ["read"], "pending alone prevents creation")
    try check(await !privacy.flush(fresh), "missing key blocks pending write")
    try await Task.sleep(nanoseconds: 650_000_000)
    await privacy.retry()
    try check(await privacy.status.failure == .key(.missing) && calls == ["read", "read"],
              "expired timer cannot turn pending-only retry into first use")
    try check(try !db.hasRecords(), "no pending write while key is missing")
    item = pendingKey
    await privacy.retry()
    let persisted = try require(db.read(id: fresh.id, generation: fresh.generation))
    try check(page(fresh.decode(persisted))?.page == 9, "recovery commits the expired write to SQLite")
    try check(await privacy.save(fresh.capture(pdf(10))), "queue another position before clear")
    try check(await privacy.clear(), "clear pending position")
    try check(await !privacy.save(fresh.capture(pdf(8)), immediately: true), "clear invalidates pending ticket")

    item = nil
    competingItem = original
    calls = []
    let winner = try require(await privacy.ticket(for: report))
    try check(winner.id == ticket.id && calls == ["read", "add", "read"], "on duplicate, reread the winning key")
}

// Never query either application service or use the default keychain.
func checkKeychain(_ action: String, id: UUID, directory: URL) async throws {
    let path = directory.appendingPathComponent("\(id.uuidString).keychain").path
    let password = try require(readLine())
    var reference: SecKeychain?
    if action == "create" {
        let result = password.withCString {
            SecKeychainCreate(path, UInt32(password.utf8.count), $0, false, nil, &reference)
        }
        try check(result == errSecSuccess, "create private test keychain (\(result))")
    } else {
        try check(SecKeychainOpen(path, &reference) == errSecSuccess, "open private test keychain")
    }
    let chain = try require(reference)
    let unlocked = password.withCString { SecKeychainUnlock(chain, UInt32(password.utf8.count), $0, true) }
    try check(unlocked == errSecSuccess, "unlock private test keychain")
    if action == "locked" {
        try check(SecKeychainLock(chain) == errSecSuccess, "lock private test keychain")
    }
    let keychain = ReadingHistoryKey(service: "org.glancy.history-check.\(id.uuidString)")
    let original = try require(interactionAllowed())
    var requests = 0
    let history = ReadingHistory(directory: directory.appendingPathComponent("relaunch")) { request in
        guard request.access == .silent else { throw CheckFailure("unexpected interactive access") }
        return try keychain.load(request, from: {
            guard interactionAllowed() == false else { return nil }
            requests += 1
            return chain
        })
    }
    let url = directory.appendingPathComponent("PrivateReport9.pdf")
    let plan = directory.appendingPathComponent("PrivatePlan9.md")
    let document = ReadingDocument(markdown: "# Plan\n\nFirst\n\nSecond\n")
    var scoped = try require(keychain.query)
    scoped[kSecMatchSearchList] = [chain]
    func status() -> OSStatus {
        var query = scoped
        query[kSecReturnAttributes] = true
        var value: CFTypeRef?
        return SecItemCopyMatching(query as CFDictionary, &value)
    }
    switch action {
    case "create":
        guard status() == errSecItemNotFound else { throw CheckFailure("expected unused test service, status \(status())") }
        try check(await !history.isEnabled && requests == 0, "new private store leaves keychain alone")
        try check(await history.setEnabled(true), "opt in before saving")
        let ticket = try require(await history.ticket(for: url))
        try check(await history.save(ticket.capture(pdf()), immediately: true), "save with system Keychain")
        let markdown = try require(await history.ticket(for: plan))
        let position = markdown.capture(document.anchor(at: 2, fraction: 0.75))
        try check(await history.save(position, immediately: true), "save Markdown with system Keychain")
    case "read":
        let ticket = try require(await history.ticket(for: url))
        try check(page(await history.load(ticket))?.page == 42, "recover page 42 across processes")
        let markdown = try require(await history.ticket(for: plan))
        guard case .markdown(let marker) = await history.load(markdown) else { throw CheckFailure("Markdown missing") }
        try check(markdown.resolve(marker, in: document) == .block(2), "recover Markdown across processes")
    case "rebuilt", "locked":
        try check(await history.ticket(for: url) == nil, "no ticket on denied access")
        try check(await history.ticket(for: plan) == nil, "no second ticket")
        try check(requests == 1, "one silent request across formats")
        try check(await history.status.unavailable, "denial is visible")
        let failure = await history.status.failure
        try check(failure == .key(action == "locked" ? .locked : .permission),
                  "status distinguishes lock from signature denial (\(String(describing: failure)))")
        if action == "locked" {
            let result = password.withCString { SecKeychainUnlock(chain, UInt32(password.utf8.count), $0, true) }
            try check(result == errSecSuccess, "unlock without restarting")
        }
        await history.retry()
        let retried = await history.ticket(for: url)
        try check(requests == 2, "one silent retry")
        if action == "locked" {
            let ticket = try require(retried)
            try check(page(await history.load(ticket))?.page == 42, "retry after unlock restores the saved page")
        } else {
            try check(retried == nil, "retry cannot bypass a changed signature")
        }
    case "delete":
        let result = SecItemDelete(scoped as CFDictionary)
        guard [errSecSuccess, errSecItemNotFound].contains(result), status() == errSecItemNotFound else {
            throw CheckFailure("test key cleanup failed, status \(result)")
        }
    default: throw CheckFailure("unknown Keychain operation")
    }
    try check(interactionAllowed() == original, "process UI flag restored")
}
