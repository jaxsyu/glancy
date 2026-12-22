import Foundation
import Network

/// Only the origin is interpreted. The request keeps the escaped path and query.
struct ImageEndpoint {
    let url: URL
    let host: String
    let addresses: Set<Data>

    // Pure syntax checks are safe while preparing the first screen, even
    // when the privacy switch is off. No resolver is consulted here.
    static func validURL(_ raw: String) -> Bool {
        guard let url = URL(string: raw), let host = url.host?.lowercased(),
              url.user == nil, url.password == nil else { return false }
        return !host.hasSuffix(".invalid")
    }

    init(_ url: URL) throws {
        guard url.scheme?.lowercased() == "https", url.user == nil, url.password == nil,
              let origin = url.host?.lowercased(), !origin.isEmpty, !origin.contains("%"),
              url.absoluteString.utf8.count <= 8192, (1...65535).contains(url.port ?? 443),
              let parts = URLComponents(url: url, resolvingAgainstBaseURL: true),
              parts.percentEncodedHost?.contains("%") == false else { throw ImageFailure.remote }
        self.url = url
        host = origin.trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
        addresses = try Self.resolve(host)
        // A Mac can itself have a globally routable address, especially IPv6.
        var interfaces: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&interfaces) == 0, let first = interfaces else { throw ImageFailure.remote }
        defer { freeifaddrs(first) }
        while let current = interfaces?.pointee {
            interfaces = current.ifa_next
            guard let address = current.ifa_addr,
                  [AF_INET, AF_INET6].contains(Int32(address.pointee.sa_family)) else { continue }
            var name = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            guard getnameinfo(address, socklen_t(address.pointee.sa_len), &name, socklen_t(name.count),
                              nil, 0, NI_NUMERICHOST) == 0 else { throw ImageFailure.remote }
            if matchesAddress(String(cString: name)) { throw ImageFailure.remote }
        }
    }

    // Also reject legacy numeric spellings that the system resolver could
    // interpret as e.g. a shortened, octal or hexadecimal IPv4 address.
    static func resolve(_ host: String) throws -> Set<Data> {
        if let address = address(host) { return [address] }
        var numeric = in_addr()
        let labels = host.split(separator: ".", omittingEmptySubsequences: false)
        guard inet_aton(host, &numeric) == 0, labels.count > 1, host.utf8.count <= 253,
              let last = labels.last, last.contains(where: { $0.isLetter }),
              !["local", "localhost", "localdomain", "internal", "home", "lan", "corp", "invalid",
                "onion", "arpa", "test", "example"].contains(String(last)),
              labels.allSatisfy({ label in
                  (1...63).contains(label.utf8.count) && label.first != "-" && label.last != "-" &&
                  label.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-") }
              }) else { throw ImageFailure.remote }
        #if GLANCY_BENCH
        let answers = BenchImageProtocol.resolve(host)
        #else
        var hints = addrinfo()
        hints.ai_socktype = SOCK_STREAM
        hints.ai_family = AF_UNSPEC
        var list: UnsafeMutablePointer<addrinfo>?
        guard getaddrinfo(host + ".", nil, &hints, &list) == 0, let first = list else { throw ImageFailure.network }
        defer { freeaddrinfo(first) }
        var answers: [String] = []
        var buffer = [CChar](repeating: 0, count: Int(NI_MAXHOST))
        while let current = list?.pointee {
            guard getnameinfo(current.ai_addr, current.ai_addrlen, &buffer, socklen_t(buffer.count),
                              nil, 0, NI_NUMERICHOST) == 0 else { throw ImageFailure.remote }
            answers.append(String(cString: buffer))
            list = current.ai_next
        }
        #endif
        guard !answers.isEmpty else { throw ImageFailure.network }
        // A transparent proxy may return synthetic addresses for a DNS name.
        // Keep the original HTTPS hostname for routing and certificate checks.
        // Never accept these as URL literals or mixed with other answers.
        let mappings = answers.compactMap(proxyMapping)
        if !mappings.isEmpty {
            guard mappings.count == answers.count else { throw ImageFailure.remote }
            return Set(mappings)
        }
        return try Set(answers.map {
            guard let value = address($0) else { throw ImageFailure.remote }
            return value
        })
    }

    private static func proxyMapping(_ literal: String) -> Data? {
        guard let b = IPv4Address(literal)?.rawValue,
              b[0] == 198, (18...19).contains(b[1]) else { return nil }
        return b
    }

    // Conservative subset of global unicast. Exclude special-use, transition,
    // documentation and mapped addresses rather than trying to route them.
    static func address(_ literal: String) -> Data? {
        guard !literal.contains("%") else { return nil }
        if let v4 = IPv4Address(literal) {
            let b = v4.rawValue
            switch (b[0], b[1], b[2]) {
            case (0, _, _), (10, _, _), (100, 64...127, _), (127, _, _), (169, 254, _),
                 (172, 16...31, _), (192, 0, 0), (192, 0, 2), (192, 88, 99), (192, 168, _),
                 (198, 18...19, _), (198, 51, 100), (203, 0, 113), (224..., _, _): return nil
            default: return b
            }
        }
        guard let b = IPv6Address(literal)?.rawValue, b[0] & 0xe0 == 0x20 else { return nil }
        switch (b[0], b[1], b[2], b[3]) {
        case (0x20, 1, 0...1, _), (0x20, 1, 0x0d, 0xb8), (0x20, 2, _, _),
             (0x3f, 0xff, 0...0x0f, _): return nil
        default: return b
        }
    }

    private func matchesAddress(_ peer: String) -> Bool {
        guard let value = Self.address(peer) ?? Self.proxyMapping(peer) else { return false }
        return addresses.contains(value)
    }

    func acceptsPeer(_ peer: String?, isProxy: Bool) -> Bool {
        // For a system proxy this address identifies the intermediary, not
        // the origin. URL and TLS validation still apply to every hop.
        isProxy || peer.map(matchesAddress) == true
    }
}
