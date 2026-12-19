import Foundation

/// Syntax only. The platform reader checks the resolved target before opening it.
public enum ImageSource: Equatable {
    case local(String), remote, invalid, unsupported

    public init(_ source: String) {
        guard let path = source.removingPercentEncoding, !path.isEmpty else { self = .invalid; return }
        let scalars = path.unicodeScalars
        guard !scalars.contains("\0"), !scalars.contains("\\") else { self = .invalid; return }
        if scalars.starts(with: "//".unicodeScalars) {
            self = .remote
            return
        }
        if let colon = scalars.firstIndex(of: ":") {
            let scheme = String(scalars[..<colon]).lowercased()
            self = ["http", "https", "ftp"].contains(scheme) ? .remote : .invalid
            return
        }
        guard scalars.first != "/", scalars.last != "/" else {
            self = .invalid
            return
        }
        guard ["png", "jpg", "jpeg", "webp"].contains((path as NSString).pathExtension.lowercased()) else {
            self = .unsupported
            return
        }
        self = .local(path)
    }
}

/// Accept only a complete image tag. Never hand HTML to a browser or a rich-text importer.
struct HTMLImage {
    let source: ImageSource
    let alt: String

    init?(_ html: String) {
        let scanner = Scanner(string: html.trimmingCharacters(in: .whitespacesAndNewlines))
        scanner.charactersToBeSkipped = nil
        let space = CharacterSet(charactersIn: " \t\r\n")
        guard scanner.scanString("<img") != nil else { return nil }
        var values: [String: String] = [:]
        while scanner.scanCharacters(from: space) != nil {
            guard let key = scanner.scanCharacters(from: .letters)?.lowercased() else { break }
            guard (key == "src" || key == "alt"), values[key] == nil else { return nil }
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
        guard (scanner.scanString("/>") ?? scanner.scanString(">")) != nil, scanner.isAtEnd,
              let path = values["src"], path.rangeOfCharacter(from: .controlCharacters) == nil else { return nil }
        source = ImageSource(path)
        guard source != .invalid else { return nil }
        alt = values["alt"] ?? ""
    }
}
