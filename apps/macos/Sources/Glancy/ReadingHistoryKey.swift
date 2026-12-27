import CryptoKit
import Foundation
import LocalAuthentication
import Security

/// The ad hoc build uses a local generic password in the default macOS keychain.
struct ReadingHistoryKey {
    enum Access { case silent, requestExisting }
    struct Request {
        let access: Access
        let hasRecords: Bool
    }

    enum Failure: Error, Equatable {
        case locked
        case permission
        case missing
        case unavailable(OSStatus)
    }

    let service: String
    private static let interactionLock = NSLock()

    private var attributes: [CFString: Any] {
        [kSecClass: kSecClassGenericPassword, kSecAttrService: service, kSecAttrAccount: "reading-positions"]
    }

    var query: [CFString: Any]? {
        let context = LAContext()
        context.interactionNotAllowed = true
        guard context.interactionNotAllowed else { return nil }
        var query = attributes
        query[kSecUseAuthenticationContext] = context
        return query
    }

    func load(_ request: Request) throws -> SymmetricKey {
        try load(request, from: {
            var chain: SecKeychain?
            let result = SecKeychainCopyDefault(&chain)
            guard result == errSecSuccess else { throw Failure.unavailable(result) }
            return chain
        })
    }

    func load(_ request: Request, from select: () throws -> SecKeychain?) throws -> SymmetricKey {
        // Resolve once inside the scoped query and check the lock before each operation.
        var selected: SecKeychain?
        func unlocked() throws -> SecKeychain {
            if selected == nil { selected = try select() }
            guard let chain = selected else { throw Failure.unavailable(errSecNoDefaultKeychain) }
            var status: SecKeychainStatus = 0
            let result = SecKeychainGetStatus(chain, &status)
            guard result == errSecSuccess else { throw Failure.unavailable(result) }
            guard status & UInt32(kSecUnlockStateStatus) != 0 else { throw Failure.locked }
            return chain
        }
        return try load(request, copy: { query, value in
            var lookup = query
            lookup[kSecMatchSearchList] = [try unlocked()]
            return SecItemCopyMatching(lookup as CFDictionary, &value)
        }, add: { query in
            var item = query
            item[kSecUseKeychain] = try unlocked()
            return SecItemAdd(item as CFDictionary, nil)
        })
    }

    func load(_ request: Request, copy: ([CFString: Any], inout CFTypeRef?) throws -> OSStatus,
              add: ([CFString: Any]) throws -> OSStatus) throws -> SymmetricKey {
        // LAContext alone doesn't cover file-based Keychain ACL prompts.
        // The legacy switch is process-wide. Never turn it on for an explicit request.
        Self.interactionLock.lock()
        defer { Self.interactionLock.unlock() }
        let fields: [CFString: Any]
        var allowed: DarwinBoolean = false
        guard SecKeychainGetUserInteractionAllowed(&allowed) == errSecSuccess else {
            throw Failure.unavailable(errSecNotAvailable)
        }
        switch request.access {
        case .silent:
            guard let query, SecKeychainSetUserInteractionAllowed(false) == errSecSuccess else {
                throw Failure.unavailable(errSecNotAvailable)
            }
            fields = query
        case .requestExisting:
            guard allowed.boolValue else { throw Failure.permission }
            fields = attributes
        }
        defer { if request.access == .silent { SecKeychainSetUserInteractionAllowed(allowed.boolValue) } }
        return try Self.resolve(request, fields: fields, copy: copy, add: add)
    }

    static func resolve(_ request: Request, fields: [CFString: Any],
                        copy: ([CFString: Any], inout CFTypeRef?) throws -> OSStatus,
                        add: ([CFString: Any]) throws -> OSStatus) throws -> SymmetricKey {
        var lookup = fields
        lookup[kSecReturnData] = true
        var value: CFTypeRef?
        var status = try copy(lookup, &value)
        if status == errSecItemNotFound {
            guard !request.hasRecords else { throw Failure.missing }
            // The confirmed access request is exactly one read, even for an empty store.
            guard request.access == .silent else { throw Failure.unavailable(status) }
            let key = SymmetricKey(size: .bits256)
            var item = fields
            item[kSecValueData] = key.withUnsafeBytes { Data($0) }
            status = try add(item)
            if status == errSecSuccess { return key }
            guard status == errSecDuplicateItem else { throw Failure.unavailable(status) }
            status = try copy(lookup, &value)
        }
        switch status {
        case errSecAuthFailed, errSecInteractionNotAllowed, errSecInteractionRequired, errSecUserCanceled:
            throw Failure.permission
        case errSecSuccess:
            guard let bytes = value as? Data, bytes.count == 32 else { throw Failure.unavailable(errSecDecode) }
            return SymmetricKey(data: bytes)
        default:
            throw Failure.unavailable(status)
        }
    }
}
