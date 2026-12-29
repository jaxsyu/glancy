import Foundation

enum AppLanguage: String {
    case english = "en", simplifiedChinese = "zh-Hans"
}

enum L10n {
    static let system = Bundle.main.preferredLocalizations.first.flatMap(AppLanguage.init(rawValue:)) ?? .english
    // Reader and rendering tasks also use these resources. Keep lookups
    // outside the lock. A generation catches a switch away and back mid-read.
    private static let lock = NSLock()
    private static var resources = (language: system, bundle: Bundle.main, generation: 0)
    static var generation: Int { lock.withLock { resources.generation } }
    static var current: AppLanguage { lock.withLock { resources.language } }

    @discardableResult
    static func apply(_ preference: AppLanguage?) -> Bool {
        let language = preference ?? system
        guard language != current else { return false }
        var bundle = Bundle.main
        if language != system {
            guard let url = bundle.url(forResource: language.rawValue, withExtension: "lproj"),
                  let selected = Bundle(url: url) else { return false }
            bundle = selected
        }
        lock.withLock { resources = (language, bundle, resources.generation + 1) }
        return true
    }

    static func text(_ key: String) -> String {
        let bundle = lock.withLock { resources.bundle }
        return bundle.localizedString(forKey: key, value: nil, table: nil)
    }

    static func format(_ key: String, _ arguments: CVarArg...) -> String {
        String(format: text(key), arguments: arguments)
    }
}
