import CryptoKit
import Foundation
import LocalAuthentication
import Security

/// The ad hoc build has no provisioned keychain access group. Use a local
/// generic password in the default macOS keychain, without authentication UI.
struct ReadingHistoryKey {
    let service: String

    var query: [CFString: Any] {
        let context = LAContext()
        context.interactionNotAllowed = true
        return [kSecClass: kSecClassGenericPassword, kSecAttrService: service,
                kSecAttrAccount: "reading-positions", kSecUseAuthenticationContext: context]
    }

    func load() -> SymmetricKey? {
        var lookup = query
        lookup[kSecReturnData] = true
        var value: CFTypeRef?
        var status = SecItemCopyMatching(lookup as CFDictionary, &value)
        if status == errSecItemNotFound {
            let key = SymmetricKey(size: .bits256)
            var item = query
            item[kSecValueData] = key.withUnsafeBytes { Data($0) }
            status = SecItemAdd(item as CFDictionary, nil)
            if status == errSecSuccess { return key }
            guard status == errSecDuplicateItem else { return nil }
            status = SecItemCopyMatching(lookup as CFDictionary, &value)
        }
        guard status == errSecSuccess, let bytes = value as? Data, bytes.count == 32 else { return nil }
        return SymmetricKey(data: bytes)
    }
}
