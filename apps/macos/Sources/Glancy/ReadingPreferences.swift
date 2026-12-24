import AppKit

enum ReadingPreferences {
    enum Typeface: String, CaseIterable {
        case system, georgia, song

        var title: String {
            switch self {
            case .system: return "苹方 + SF Pro"
            case .georgia: return "苹方 + Georgia"
            case .song: return "宋体 + Georgia"
            }
        }
    }

    enum Spacing: String, CaseIterable {
        case compact, standard, loose

        var multiple: CGFloat {
            switch self {
            case .compact: return 1.5
            case .standard: return 1.7
            case .loose: return 1.9
            }
        }
        var title: String {
            switch self {
            case .compact: return "紧凑"
            case .standard: return "标准"
            case .loose: return "宽松"
            }
        }
    }

    struct Layout: Equatable {
        static let sizes = 12...32
        static let widths = 420...900
        static func parseWidth(_ input: String) -> Int? {
            let raw = input.trimmingCharacters(in: .whitespacesAndNewlines).precomposedStringWithCompatibilityMapping
            guard raw.utf8.allSatisfy({ (48...57).contains($0) }),
                  let width = Int(raw), widths.contains(width) else { return nil }
            return width
        }

        var font: Typeface = .system
        var size = 17
        var spacing: Spacing = .standard
        var width = 750
        var bodySize: CGFloat { CGFloat(size) }
        var lineHeight: CGFloat { bodySize * spacing.multiple }
        var paragraphGap: CGFloat { bodySize * 0.8 }

        init(_ values: [String: Any] = [:]) {
            if let raw = values["font"] as? String, let face = Typeface(rawValue: raw) { font = face }
            if let raw = values["spacing"] as? String, let value = Spacing(rawValue: raw) { spacing = value }
            if let value = values["size"] as? Int, Self.sizes.contains(value) { size = value }
            if let value = values["width"] as? Int, Self.widths.contains(value) { width = value }
        }

        var values: [String: Any] {
            ["font": font.rawValue, "size": size, "spacing": spacing.rawValue, "width": width]
        }
    }

    // Only the main thread owns the live settings. Background loads receive a value snapshot.
    private static var layoutKey: String { key("layout") }

    private(set) static var layout = Layout(UserDefaults.standard.dictionary(forKey: layoutKey) ?? [:])
    private static var pending: DispatchWorkItem?

    static func update(_ value: Layout) {
        guard value != layout else { return }
        layout = value
        pending?.cancel()
        let work = DispatchWorkItem { flush() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(250), execute: work)
    }

    static func flush() {
        guard let work = pending else { return }
        pending = nil
        work.cancel()
        UserDefaults.standard.set(layout.values, forKey: layoutKey)
    }

    enum Theme: String, CaseIterable {
        case system, light, dark

        var title: String {
            switch self {
            case .system: return "跟随系统"
            case .light: return "浅色"
            case .dark: return "深色"
            }
        }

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

    // Only explicit dock toggles seed new windows. Never persist file identity.
    private static var sidebarKey: String { key("sidebar") }

    static var remembersSidebar: Bool {
        get { UserDefaults.standard.object(forKey: sidebarKey + ".remember") as? Bool ?? true }
        set {
            UserDefaults.standard.set(newValue, forKey: sidebarKey + ".remember")
            if !newValue { UserDefaults.standard.removeObject(forKey: sidebarKey) }
        }
    }

    static var sidebarOpen: Bool {
        get { remembersSidebar && UserDefaults.standard.bool(forKey: sidebarKey) }
        set { if remembersSidebar { UserDefaults.standard.set(newValue, forKey: sidebarKey) } }
    }

    private static func key(_ suffix: String) -> String {
        #if GLANCY_BENCH
        if let probe = Probe.shared { return probe.themeKey + "." + suffix }
        #endif
        return "reading." + suffix
    }

    static var loadsRemoteImages: Bool {
        get { UserDefaults.standard.object(forKey: key("remoteImages")) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: key("remoteImages")) }
    }

    static var recordsRecentDocuments: Bool {
        get { UserDefaults.standard.object(forKey: key("recentDocuments")) as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: key("recentDocuments")) }
    }

    static var pdfFitPage: Bool {
        get { UserDefaults.standard.bool(forKey: key("pdfFitPage")) }
        set { UserDefaults.standard.set(newValue, forKey: key("pdfFitPage")) }
    }

    static func externalID(pdf: Bool) -> String? {
        UserDefaults.standard.string(forKey: key(pdf ? "pdfApp" : "markdownApp"))
    }

    // A newer handoff or an explicit Settings change supersedes pending callbacks of this format.
    private static var pendingChoice: [Bool: UUID] = [:]

    static func beginChoice(pdf: Bool) -> UUID {
        let token = UUID()
        pendingChoice[pdf] = token
        return token
    }

    static func isCurrent(_ token: UUID, pdf: Bool) -> Bool { pendingChoice[pdf] == token }

    static func setExternalID(_ id: String?, pdf: Bool) {
        pendingChoice[pdf] = nil
        UserDefaults.standard.set(id, forKey: key(pdf ? "pdfApp" : "markdownApp"))
    }

    static var theme: Theme {
        get { UserDefaults.standard.string(forKey: themeKey).flatMap(Theme.init(rawValue:)) ?? .system }
        set { UserDefaults.standard.set(newValue.rawValue, forKey: themeKey) }
    }
}
