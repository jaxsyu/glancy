import AppKit
import ImageIO
import ReaderCore
import UniformTypeIdentifiers

/// Only reached by an explicit relative-link click. File associations alone
/// do not establish that the bytes describe an ordinary document.
struct LocalAttachment {
    let url: URL
    let application: ExternalApplication?
    private let stamp: FileMonitor.Stamp
    private let device: dev_t
    private let inode: ino_t
    private let changed: timespec

    // This allowlist only applies to explicit link clicks, never Open or drop.
    private enum Kind {
        case text, plist, image, markup, rtf, compound, package

        init?(_ ext: String) {
            switch ext.lowercased() {
            case "", "txt", "text", "log", "csv", "tsv", "json", "jsonc", "yaml", "yml", "toml", "ini", "conf", "cfg",
                 "swift", "h", "hpp", "c", "cc", "cpp", "cxx", "m", "mm", "cs", "go", "rs", "java", "kt", "scala":
                self = .text
            case "plist": self = .plist
            case "jpg", "jpeg", "png", "gif", "webp", "tif", "tiff", "heic", "bmp": self = .image
            case "html", "htm", "xml", "svg", "css": self = .markup
            case "rtf": self = .rtf
            case "doc", "xls", "ppt": self = .compound
            case "docx", "xlsx", "pptx", "pages", "numbers", "key", "odt", "ods", "odp": self = .package
            default: return nil
            }
        }
    }

    static func supports(_ suffix: String) -> Bool { Kind(suffix) != nil }

    let revealOnly: Bool

    init(_ url: URL) throws {
        self.url = url
        let ext = url.pathExtension.lowercased()
        guard let kind = Kind(ext) else { throw ImageFailure.unsupported }
        let (info, handle) = try DocumentDirectory.openFile(url.path)
        defer { try? handle.close() }
        guard info.st_mode & 0o111 == 0 else { throw ImageFailure.unsafe }
        let attributes = try url.resourceValues(forKeys: [.isAliasFileKey, .contentTypeKey, .isExecutableKey])
        guard attributes.isAliasFile == false, attributes.isExecutable == false,
              let type = attributes.contentType, type.conforms(to: .data),
              ![UTType.executable, .script, .application, .bundle, .aliasFile, .symbolicLink, .url]
                .contains(where: { type.conforms(to: $0) }),
              kind == .package || !type.conforms(to: .archive) else { throw ImageFailure.unsafe }

        let limit = (kind == .image ? 32 : 4) * 1024 * 1024
        let inspectOnly = [.markup, .compound, .package].contains(kind) || info.st_size > limit
        let length = inspectOnly ? min(4096, Int(info.st_size)) : Int(info.st_size)
        guard length > 0, let data = try handle.read(upToCount: length), data.count == length else {
            throw ImageFailure.unsupported
        }
        let expected = UTType(filenameExtension: ext)
        switch kind {
        case .text:
            guard type.conforms(to: .text) || (ext.isEmpty && type == .data) || (type.isDynamic && type == expected),
                  let text = inspectOnly ? String(decoding: data, as: UTF8.self) : String(data: data, encoding: .utf8),
                  !data.contains(where: { $0 < 32 && $0 != 9 && $0 != 10 && $0 != 13 }) else {
                throw ImageFailure.unsupported
            }
            let start = Self.start(text)
            guard !start.isEmpty, !["#!", "<?", "<html", "<script", "<!doctype", "[internetshortcut]", "%pdf-",
                                    "{\\rtf", "bplist00", "begin tell", "tell application"].contains(where: start.hasPrefix)
            else { throw ImageFailure.unsafe }
        case .plist:
            guard type.conforms(to: .propertyList) else { throw ImageFailure.unsupported }
            if inspectOnly {
                // A recognizable header suffices for a reveal, never for opening.
                let header = String(decoding: data, as: UTF8.self).drop(while: { $0.isWhitespace || $0 == "\u{feff}" })
                guard data.starts(with: "bplist00".utf8) || ["<plist ", "<plist>"].contains(where: {
                    header.hasPrefix($0) || (header.hasPrefix("<?xml ") && header.contains($0))
                }) else { throw ImageFailure.unsupported }
            } else {
                var format = PropertyListSerialization.PropertyListFormat.xml
                guard (try? PropertyListSerialization.propertyList(from: data, format: &format)) != nil,
                      format == .xml || format == .binary else { throw ImageFailure.unsupported }
            }
        case .image:
            guard let expected, expected.conforms(to: .image), type.conforms(to: expected),
                  let image = CGImageSourceCreateWithData(data as CFData, nil),
                  let actual = CGImageSourceGetType(image), actual as String == expected.identifier,
                  inspectOnly || (CGImageSourceGetStatus(image) == .statusComplete && CGImageSourceGetCount(image) > 0
                    && CGImageSourceCopyPropertiesAtIndex(image, 0, nil) != nil) else { throw ImageFailure.unsupported }
        case .rtf:
            guard type.conforms(to: .rtf), data.starts(with: "{\\rtf1".utf8) else { throw ImageFailure.unsupported }
        // Containers may carry macros, embedded objects or external references.
        // Only identify their envelope for Finder. Never launch a handler.
        case .compound:
            guard type == expected, data.starts(with: [208, 207, 17, 224, 161, 177, 26, 225]) else {
                throw ImageFailure.unsupported
            }
        case .package:
            guard type == expected, data.starts(with: [80, 75, 3, 4]) else { throw ImageFailure.unsupported }
        case .markup:
            guard type == expected, !data.contains(0), !Self.start(String(decoding: data, as: UTF8.self)).hasPrefix("#!") else {
                throw ImageFailure.unsafe
            }
        }
        revealOnly = inspectOnly || (kind == .rtf && !Self.simpleRTF(data))
        device = info.st_dev
        inode = info.st_ino
        stamp = try FileMonitor.Stamp(at: url, noFollow: true)
        changed = info.st_ctimespec
        application = revealOnly ? nil : ExternalApplication.forAttachment(url, plainText: ext.isEmpty)
        guard isCurrent else { throw ImageFailure.unsafe }
    }

    private static func start(_ text: String) -> String {
        text.drop(while: { $0.isWhitespace || $0 == "\u{feff}" }).prefix(80).lowercased()
    }

    // Pass through only formatting and literal text. An unknown control word,
    // field, embedded file or non-text destination falls back to Finder.
    private static func simpleRTF(_ data: Data) -> Bool {
        let allowed: Set<String> = ["rtf", "ansi", "ansicpg", "deff", "fonttbl", "f", "fnil", "fswiss", "froman",
                                    "fmodern", "fcharset", "colortbl", "red", "green", "blue", "cf", "fs", "b",
                                    "i", "ul", "ulnone", "plain", "pard", "par", "line", "tab", "uc", "u", "lang"]
        var depth = 0, index = 0
        while index < data.count {
            let byte = data[index]
            index += 1
            switch byte {
            case 123: depth += 1
            case 125: depth -= 1
            case 92:
                guard index < data.count else { return false }
                if [92, 123, 125].contains(data[index]) { index += 1; continue }
                let start = index
                while index < data.count, (65...90).contains(data[index]) || (97...122).contains(data[index]) { index += 1 }
                guard allowed.contains(String(decoding: data[start..<index], as: UTF8.self)) else { return false }
            case 9, 10, 13, 32...126: break
            default: return false
            }
            if depth == 0 { return data[index...].allSatisfy { [9, 10, 13, 32].contains($0) } }
            if depth > 64 { return false }
        }
        return false
    }

    // Check again after Launch Services lookup, immediately before dispatch,
    // and before a delayed Finder reveal. Do not follow an exchanged symlink.
    var isCurrent: Bool {
        var info = stat()
        return fstatat(AT_FDCWD, url.path, &info, AT_SYMLINK_NOFOLLOW_ANY) == 0
            && info.st_dev == device && info.st_ino == inode
            && info.st_ctimespec.tv_sec == changed.tv_sec && info.st_ctimespec.tv_nsec == changed.tv_nsec
            && info.st_flags & UInt32(SF_DATALESS) == 0 && info.st_mode & 0o111 == 0
            && (try? FileMonitor.Stamp(at: url, noFollow: true)) == stamp
    }
}
