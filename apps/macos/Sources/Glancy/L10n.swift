import Foundation

enum AppLanguage: String {
    case english = "en", simplifiedChinese = "zh-Hans"
}

enum L10n {
    static let system = Bundle.main.preferredLocalizations.first.flatMap(AppLanguage.init(rawValue:)) ?? .english
    private(set) static var current = system
    private static var bundle = Bundle.main

    // Set once on the main thread, before creating menus, windows or reader tasks.
    // Changing the saved preference cannot change the running process.
    static func start(_ language: AppLanguage?) {
        guard let language, language != system,
              let path = Bundle.main.path(forResource: language.rawValue, ofType: "lproj"),
              let resources = Bundle(path: path) else { return }
        current = language
        bundle = resources
    }

    static func text(_ key: String) -> String {
        bundle.localizedString(forKey: key, value: nil, table: nil)
    }

    static func format(_ key: String, _ arguments: CVarArg...) -> String {
        String(format: text(key), arguments: arguments)
    }
}
