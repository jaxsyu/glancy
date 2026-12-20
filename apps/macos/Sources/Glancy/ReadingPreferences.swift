import AppKit

enum ReadingPreferences {
    static let bodySize: CGFloat = 16
    static let lineHeight = bodySize * 1.7
    static let paragraphGap = bodySize * 0.8
    static let maximumColumnWidth: CGFloat = 630

    enum Theme: String {
        case system, light, dark

        var appearance: NSAppearance? {
            switch self {
            case .system: return nil
            case .light: return NSAppearance(named: .aqua)
            case .dark: return NSAppearance(named: .darkAqua)
            }
        }
    }

    // The two app bundles have distinct UserDefaults domains.
    private static var themeKey: String {
        #if GLANCY_BENCH
        if let probe = Probe.shared { return probe.themeKey }
        #endif
        return "reading.theme"
    }

    static var theme: Theme {
        get { UserDefaults.standard.string(forKey: themeKey).flatMap(Theme.init(rawValue:)) ?? .system }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: themeKey) }
    }
}
