import CryptoKit
import Foundation
import LocalAuthentication
import Security

/// The ad hoc build has no provisioned keychain access group. Use a local
/// generic password in the default macOS keychain, without authentication UI.
struct ReadingHistoryKey {
    let service: String
    private static let interactionLock = NSLock()

    var query: [CFString: Any]? {
        let context = LAContext()
        context.interactionNotAllowed = true
        guard context.interactionNotAllowed else { return nil }
        return [kSecClass: kSecClassGenericPassword, kSecAttrService: service,
                kSecAttrAccount: "reading-positions", kSecUseAuthenticationContext: context]
    }

    func load() -> SymmetricKey? {
        load(from: {
            var chain: SecKeychain?
            guard SecKeychainCopyDefault(&chain) == errSecSuccess else { return nil }
            return chain
        })
    }

    func load(from select: () -> SecKeychain?) -> SymmetricKey? {
        // Resolve once inside the no-UI scope. A previously opened keychain
        // may still try to prompt for unlock, so check before each operation.
        lazy var chain = select()
        func unlocked() -> SecKeychain? {
            var status: SecKeychainStatus = 0
            guard let chain, SecKeychainGetStatus(chain, &status) == errSecSuccess,
                  status & UInt32(kSecUnlockStateStatus) != 0 else { return nil }
            return chain
        }
        return load(copy: { query, value in
            guard let chain = unlocked() else { return errSecInteractionNotAllowed }
            var lookup = query
            lookup[kSecMatchSearchList] = [chain]
            return SecItemCopyMatching(lookup as CFDictionary, &value)
        }, add: { query in
            guard let chain = unlocked() else { return errSecInteractionNotAllowed }
            var item = query
            item[kSecUseKeychain] = chain
            return SecItemAdd(item as CFDictionary, nil)
        })
    }

    func load(copy: ([CFString: Any], inout CFTypeRef?) -> OSStatus,
              add: ([CFString: Any]) -> OSStatus) -> SymmetricKey? {
        guard let attributes = query else { return nil }
        // LAContext alone doesn't cover file-based Keychain ACL prompts.
        // The legacy switch is process-wide. Keep this scope synchronous.
        Self.interactionLock.lock()
        defer { Self.interactionLock.unlock() }
        var allowed: DarwinBoolean = false
        guard SecKeychainGetUserInteractionAllowed(&allowed) == errSecSuccess,
              SecKeychainSetUserInteractionAllowed(false) == errSecSuccess else { return nil }
        defer { SecKeychainSetUserInteractionAllowed(allowed.boolValue) }

        var lookup = attributes
        lookup[kSecReturnData] = true
        var value: CFTypeRef?
        var status = copy(lookup, &value)
        if status == errSecItemNotFound {
            let key = SymmetricKey(size: .bits256)
            var item = attributes
            item[kSecValueData] = key.withUnsafeBytes { Data($0) }
            status = add(item)
            if status == errSecSuccess { return key }
            guard status == errSecDuplicateItem else { return nil }
            status = copy(lookup, &value)
        }
        guard status == errSecSuccess, let bytes = value as? Data, bytes.count == 32 else { return nil }
        return SymmetricKey(data: bytes)
    }
}
