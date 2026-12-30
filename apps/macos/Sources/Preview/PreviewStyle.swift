import AppKit

// The extension uses its own localization and the shared layout defaults.
// No app preferences, bookmarks, histories, handlers or external navigation.
enum L10n {
    static func text(_ key: String) -> String { NSLocalizedString(key, comment: "") }
    static func format(_ key: String, _ args: CVarArg...) -> String {
        String(format: text(key), arguments: args)
    }
}

extension NSAppearance {
    var previewContrast: Bool {
        let match = bestMatch(from: [.accessibilityHighContrastAqua, .accessibilityHighContrastDarkAqua, .aqua, .darkAqua])
        return match == .accessibilityHighContrastAqua || match == .accessibilityHighContrastDarkAqua
    }
}

extension NSMutableAttributedString {
    func addMarkdownLink(_ destination: String, in range: NSRange) {
        // In particular, do not set .link, even in an HTML table cell.
        addAttribute(.foregroundColor, value: MarkdownStyle.link, range: range)
    }
}
