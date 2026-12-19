import Foundation
import Security

// Two launches of the same ad hoc executable. Never query either application service.
func checkKeychain(_ action: String, id: UUID, directory: URL) async throws {
    let keychain = ReadingHistoryKey(service: "org.glancy.history-check.\(id.uuidString)")
    let history = ReadingHistory(directory: directory.appendingPathComponent("relaunch"), loadKey: keychain.load)
    let url = directory.appendingPathComponent("PrivateReport9.pdf")
    func status() -> OSStatus {
        var query = keychain.query
        query[kSecReturnAttributes] = true
        var value: CFTypeRef?
        return SecItemCopyMatching(query as CFDictionary, &value)
    }
    switch action {
    case "create":
        guard status() == errSecItemNotFound else { throw CheckFailure("expected unused test service, status \(status())") }
        let ticket = try require(await history.ticket(for: url))
        try check(await history.save(ticket.capture(pdf()), immediately: true), "save with system Keychain")
    case "read":
        let ticket = try require(await history.ticket(for: url))
        try check(page(await history.load(ticket))?.page == 42, "recover page 42 across processes")
    case "delete":
        let result = SecItemDelete(keychain.query as CFDictionary)
        guard [errSecSuccess, errSecItemNotFound].contains(result), status() == errSecItemNotFound else {
            throw CheckFailure("test key cleanup failed, status \(result)")
        }
    default: throw CheckFailure("unknown Keychain operation")
    }
}
