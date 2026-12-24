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
            let result = try? key.load(.requestExisting, copy: { query, value in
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
            let result = try? key.load(from: {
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
        let value = try? key.load(copy: { query, _ in
            observe("read", query)
            return calls.count == 1 ? errSecItemNotFound : errSecAuthFailed
        }, add: { query in
            observe("add", query)
            return errSecDuplicateItem
        })
        try check(value == nil && calls == ["read", "add", "read"] && interactionAllowed() == allowed,
                  "silent lookup, add and duplicate retry restore the process UI flag")
        calls.removeAll()
        let denied = try? key.load(copy: { query, _ in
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
    let history = ReadingHistory(directory: directory.appendingPathComponent("relaunch")) { access in
        guard access == .silent else { throw CheckFailure("unexpected interactive access") }
        return try keychain.load(from: {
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
