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
