import Foundation

/// Interpret only an activated Markdown destination. No URL loading or file access.
public enum MarkdownLink: Equatable {
    case heading(String)
    case document(String, heading: String?)
    case web(URL)
    case unsupported

    public init(_ destination: String) {
        self = .unsupported
        guard !destination.isEmpty, !destination.unicodeScalars.contains("\\"),
              destination.rangeOfCharacter(from: .controlCharacters) == nil else { return }
        if let url = URL(string: destination), let scheme = url.scheme {
            guard ["http", "https"].contains(scheme.lowercased()),
                  let host = url.host, !host.isEmpty, url.user == nil, url.password == nil,
                  !host.contains("%") else { return }
            self = .web(url)
            return
        }

        // Split before decoding so an escaped # remains part of a filename.
        let parts = destination.components(separatedBy: "#")
        guard parts.count <= 2, !parts[0].contains("?"),
              let path = parts[0].removingPercentEncoding, path.unicodeScalars.first != "/", path.unicodeScalars.last != "/",
              !path.unicodeScalars.contains(":"), !path.unicodeScalars.contains("\\"),
              path.rangeOfCharacter(from: .controlCharacters) == nil else { return }
        var heading: String?
        if parts.count == 2 {
            guard let value = parts[1].removingPercentEncoding, !value.isEmpty,
                  value.rangeOfCharacter(from: .controlCharacters) == nil else { return }
            heading = value
        }
        if path.isEmpty, let heading {
            self = .heading(heading)
        } else if !path.isEmpty {
            guard heading == nil || (path as NSString).pathExtension.lowercased() != "pdf" else { return }
            self = .document(path, heading: heading)
        }
    }
}
