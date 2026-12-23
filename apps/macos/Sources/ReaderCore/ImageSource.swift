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

struct HTMLImage {
    let source: ImageSource
    let alt: String
    let options: ImageOptions

    init?(_ values: [String: String]) {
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
