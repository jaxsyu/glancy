import AppKit
import UniformTypeIdentifiers

// Keep only the bundle identifier in preferences. Resolve the installed copy for each file.
struct ExternalApplication {
    let url: URL
    let id: String

    init?(_ url: URL) {
        guard url.isFileURL, url.pathExtension.lowercased() == "app", url != Bundle.main.bundleURL,
              let bundle = Bundle(url: url), let id = bundle.bundleIdentifier, !id.isEmpty,
              id != Bundle.main.bundleIdentifier, id.lowercased() != "org.glancy.reader", id.lowercased() != "org.glancy.reader.bench",
              let executable = bundle.executableURL, !executable.hasDirectoryPath,
              FileManager.default.isExecutableFile(atPath: executable.path) else { return nil }
        self.url = url
        self.id = id
    }

    var name: String {
        let title = FileManager.default.displayName(atPath: url.path)
        return title.hasSuffix(".app") ? String(title.dropLast(4)) : title
    }

    func icon(size: CGFloat) -> NSImage {
        let image = NSWorkspace.shared.icon(forFile: url.path).copy() as! NSImage
        image.isTemplate = false
        let scale = size / max(image.size.width, image.size.height, 1)
        image.size = NSSize(width: image.size.width * scale, height: image.size.height * scale)
        return image
    }

    static func choices(_ urls: [URL]) -> [Self] {
        var seen = Set<String>()
        return urls.compactMap(Self.init).filter { seen.insert($0.id.lowercased()).inserted }
    }

    static func forAttachment(_ url: URL, plainText: Bool) -> Self? {
        let workspace = NSWorkspace.shared
        func reader(_ app: URL?) -> Self? {
            guard let app, let choice = Self(app),
                  !["com.apple.terminal", "com.apple.scripteditor2", "com.apple.automator",
                    "com.apple.installer", "com.apple.finder", "com.apple.shortcuts", "com.apple.applescriptutility",
                    "com.googlecode.iterm2", "com.mitchellh.ghostty", "org.python.pythonlauncher", "com.apple.x11"].contains(choice.id.lowercased())
            else { return nil }
            return choice
        }
        if let preferred = reader(workspace.urlForApplication(toOpen: url)),
           !plainText || workspace.urlsForApplications(toOpen: UTType.plainText).contains(preferred.url) {
            return preferred
        }
        guard plainText else { return nil }
        return reader(workspace.urlForApplication(toOpen: UTType.plainText))
            ?? reader(workspace.urlForApplication(withBundleIdentifier: "com.apple.TextEdit"))
    }

    #if !GLANCY_BENCH
    func open(_ target: URL, completion: @escaping (Bool) -> Void) {
        let options = NSWorkspace.OpenConfiguration()
        options.allowsRunningApplicationSubstitution = false
        if target.isFileURL { options.addsToRecentItems = false }
        NSWorkspace.shared.open([target], withApplicationAt: url, configuration: options) { app, error in
            DispatchQueue.main.async { completion(error == nil && app?.bundleIdentifier == id) }
        }
    }
    #endif
}
