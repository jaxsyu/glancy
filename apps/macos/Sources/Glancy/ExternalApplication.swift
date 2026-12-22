import AppKit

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
}

extension AppDelegate {
    func setExternalApplication(_ id: String?, pdf: Bool) {
        ReadingPreferences.setExternalID(id, pdf: pdf)
        for reader in readers.values where (reader.pdf != nil) == pdf {
            reader.refreshExternalButton()
        }
    }
}
