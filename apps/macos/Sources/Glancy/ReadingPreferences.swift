import AppKit

enum ReadingPreferences {
    static let remoteChanged = Notification.Name("org.glancy.reader.remote-images.changed")
    #if GLANCY_PREVIEW
    static var loadsRemoteImages: Bool {
        let domain = "org.glancy.reader" as CFString
        guard CFPreferencesAppSynchronize(domain) else { return false }
        return CFPreferencesCopyAppValue("reading.remoteImages" as CFString, domain) as? Bool ?? true
    }
    #endif

    enum Typeface: String, CaseIterable {
        case system, georgia, song

        var title: String {
            switch self {
            case .system: return L10n.text("reading.systemFont")
            case .georgia: return L10n.text("reading.georgia")
            case .song: return L10n.text("reading.song")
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
            case .compact: return L10n.text("reading.compact")
            case .standard: return L10n.text("reading.standard")
            case .loose: return L10n.text("reading.loose")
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

    #if !GLANCY_PREVIEW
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
            case .system: return L10n.text("theme.system")
            case .light: return L10n.text("theme.light")
            case .dark: return L10n.text("theme.dark")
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

    // Store frame dimensions in points. A smaller screen limits this opening only.
    static let minimumFrame = NSSize(width: 360, height: 320)

    static func windowFrame(_ values: [String: Any]?, fitting available: NSSize?) -> NSSize {
        var size = NSSize(width: 860, height: 710)
        if let width = values?["width"] as? NSNumber, let height = values?["height"] as? NSNumber {
            let candidate = NSSize(width: width.doubleValue, height: height.doubleValue)
            if validFrame(candidate) { size = candidate }
        }
        guard let available else { return size }
        return NSSize(width: max(minimumFrame.width, min(size.width, available.width)),
                      height: max(minimumFrame.height, min(size.height, available.height)))
    }

    private static func validFrame(_ size: NSSize) -> Bool {
        // Reject corrupt values independently of the currently attached displays.
        (minimumFrame.width...32768).contains(size.width) && (minimumFrame.height...32768).contains(size.height)
    }

    static var windowSize: [String: Any]? { UserDefaults.standard.dictionary(forKey: key("windowSize")) }

    static func rememberWindowSize(_ size: NSSize) {
        guard validFrame(size) else { return }
        #if GLANCY_BENCH
        if let probe = Probe.shared {
            guard probe.windowSizeWrites != nil else { return }
            probe.windowSizeWrites? += 1
        }
        #endif
        UserDefaults.standard.set(["width": size.width, "height": size.height], forKey: key("windowSize"))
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

    // A missing override follows macOS for this app.
    static var language: AppLanguage? {
        get { UserDefaults.standard.string(forKey: key("language")).flatMap(AppLanguage.init(rawValue:)) }
        set {
            if let newValue { UserDefaults.standard.set(newValue.rawValue, forKey: key("language")) }
            else { UserDefaults.standard.removeObject(forKey: key("language")) }
        }
    }

    static var loadsRemoteImages: Bool {
        get { UserDefaults.standard.object(forKey: key("remoteImages")) as? Bool ?? true }
        set {
            UserDefaults.standard.set(newValue, forKey: key("remoteImages"))
            #if !GLANCY_BENCH
            CFPreferencesAppSynchronize(kCFPreferencesCurrentApplication)
            DistributedNotificationCenter.default().postNotificationName(remoteChanged, object: nil,
                userInfo: nil, deliverImmediately: true)
            #endif
        }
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
    #endif
}
