import Foundation

/// Syntax only. Never decode a signed URL as a file name.
public enum ImageSource: Hashable {
    case local(String), remote(String), invalid

    public init(_ source: String) {
        guard !source.isEmpty, source.utf8.count <= 8192,
              source.rangeOfCharacter(from: .controlCharacters) == nil,
              !source.unicodeScalars.contains("\\") else { self = .invalid; return }
        let prefix = source.prefix(10).lowercased()
        if prefix.hasPrefix("//") || prefix.hasPrefix("https://") || prefix.hasPrefix("http://") {
            let suffix = source.dropFirst(prefix.hasPrefix("//") ? 0 : (prefix.hasPrefix("https:") ? 6 : 5))
            self = .remote("https:" + suffix)
            return
        }
        var local = source
        if prefix.hasPrefix("file://") {
            guard let url = URLComponents(string: source), url.user == nil, url.password == nil,
                  url.port == nil, url.query == nil, url.fragment == nil,
                  ["", "localhost"].contains(url.host?.lowercased() ?? ""),
                  url.percentEncodedPath.hasPrefix("/") else { self = .invalid; return }
            local = url.percentEncodedPath
        }
        guard let path = local.removingPercentEncoding, !path.isEmpty else { self = .invalid; return }
        let scalars = path.unicodeScalars
        guard !scalars.contains("\0"), !scalars.contains("\\"), !scalars.contains(":"),
              !scalars.starts(with: "//".unicodeScalars), scalars.last != "/",
              scalars.first != "/" || local.unicodeScalars.first == "/" else { self = .invalid; return }
        self = .local(path)
    }
}

public struct ImageOptions {
    public let width: Int?
    public let height: Int?
    public let title: String?

    public init(width: Int? = nil, height: Int? = nil, title: String? = nil) {
        self.width = width
        self.height = height
        self.title = title
    }
}

/// Accept only a complete image tag. Never hand HTML to a browser or a rich-text importer.
struct HTMLImage {
    let source: ImageSource
    let alt: String
    let options: ImageOptions

    private static func unescape(_ value: String) -> String {
        guard value.contains("&") else { return value }
        let named = ["amp": "&", "quot": "\"", "apos": "'", "lt": "<", "gt": ">", "nbsp": "\u{a0}"]
        var remaining = value[...], output = ""
        while let amp = remaining.firstIndex(of: "&") {
            output += remaining[..<amp]
            remaining = remaining[remaining.index(after: amp)...]
            if let end = remaining.prefix(12).firstIndex(of: ";") {
                let key = String(remaining[..<end])
                var replacement = named[key]
                if key.hasPrefix("#") {
                    let hex = key.lowercased().hasPrefix("#x")
                    if let code = UInt32(key.dropFirst(hex ? 2 : 1), radix: hex ? 16 : 10),
                       let scalar = UnicodeScalar(code) { replacement = String(scalar) }
                }
                if let replacement {
                    output += replacement
                    remaining = remaining[remaining.index(after: end)...]
                    continue
                }
            }
            output += "&"
        }
        return output + remaining
    }

    init?(_ html: String) {
        let scanner = Scanner(string: html.trimmingCharacters(in: .whitespacesAndNewlines))
        scanner.charactersToBeSkipped = nil
        let space = CharacterSet(charactersIn: " \t\r\n")
        guard scanner.scanString("<img") != nil else { return nil }
        var values: [String: String] = [:]
        while scanner.scanCharacters(from: space) != nil {
            guard let key = scanner.scanCharacters(from: .letters)?.lowercased() else { break }
            guard ["src", "alt", "title", "width", "height"].contains(key), values[key] == nil else { return nil }
            _ = scanner.scanCharacters(from: space)
            guard scanner.scanString("=") != nil else { return nil }
            _ = scanner.scanCharacters(from: space)
            if let quote = scanner.scanString("\"") ?? scanner.scanString("'") {
                values[key] = scanner.scanUpToString(quote) ?? ""
                guard scanner.scanString(quote) != nil else { return nil }
            } else {
                let stop = space.union(CharacterSet(charactersIn: "\"'`=<>"))
                guard let value = scanner.scanUpToCharacters(from: stop) else { return nil }
                values[key] = value
            }
        }
        guard (scanner.scanString("/>") ?? scanner.scanString(">")) != nil, scanner.isAtEnd else { return nil }
        values = values.mapValues(Self.unescape)
        guard let path = values["src"] else { return nil }
        source = ImageSource(path)
        guard source != .invalid else { return nil }
        alt = values["alt"] ?? ""
        var dimensions: [String: Int] = [:]
        for key in ["width", "height"] {
            guard let raw = values[key] else { continue }
            let number = raw.trimmingCharacters(in: .whitespaces)
            guard number.utf8.allSatisfy({ (48...57).contains($0) }),
                  let size = Int(number), (1...16384).contains(size) else { return nil }
            dimensions[key] = size
        }
        options = ImageOptions(width: dimensions["width"], height: dimensions["height"], title: values["title"])
    }
}
