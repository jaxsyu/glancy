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

    private static let text = ["", "txt", "text", "log", "csv", "tsv", "json"]
    private static let images = ["jpg", "jpeg", "png", "gif", "webp", "tif", "tiff", "heic", "bmp"]

    static func supports(_ suffix: String) -> Bool {
        text.contains(suffix.lowercased()) || images.contains(suffix.lowercased())
    }

    init(_ url: URL) throws {
        self.url = url
        let ext = url.pathExtension.lowercased()
        guard Self.supports(ext) else { throw ImageFailure.unsupported }
        let (info, handle) = try DocumentDirectory.openFile(url.path)
        defer { try? handle.close() }
        guard info.st_mode & 0o111 == 0 else { throw ImageFailure.unsafe }
        let attributes = try url.resourceValues(forKeys: [.isAliasFileKey, .contentTypeKey, .isExecutableKey])
        guard attributes.isAliasFile == false, attributes.isExecutable == false,
              let type = attributes.contentType,
              ![UTType.executable, .script, .application, .bundle, .aliasFile, .symbolicLink, .url, .archive]
                .contains(where: { type.conforms(to: $0) }) else { throw ImageFailure.unsafe }
        let isText = Self.text.contains(ext)
        let limit = (isText ? 4 : 32) * 1024 * 1024
        guard info.st_size > 0, info.st_size <= limit,
              let data = try handle.read(upToCount: limit + 1), data.count == info.st_size else {
            throw ImageFailure.unsupported
        }
        if isText {
            guard type.conforms(to: .text) || (ext.isEmpty && type == .data),
                  let string = String(data: data, encoding: .utf8),
                  !data.contains(where: { $0 < 32 && $0 != 9 && $0 != 10 && $0 != 13 }) else {
                throw ImageFailure.unsupported
            }
            let start = string.drop(while: { $0.isWhitespace || $0 == "\u{feff}" }).prefix(80).lowercased()
            guard !start.isEmpty, !["#!", "<?", "<html", "<script", "<!doctype", "[internetshortcut]", "%pdf-",
                                    "{\\rtf", "bplist00", "begin tell", "tell application"].contains(where: start.hasPrefix)
            else { throw ImageFailure.unsafe }
        } else {
            guard let expected = UTType(filenameExtension: ext), expected.conforms(to: .image),
                  type.conforms(to: expected),
                  let image = CGImageSourceCreateWithData(data as CFData, nil),
                  let actual = CGImageSourceGetType(image), actual as String == expected.identifier,
                  CGImageSourceGetStatus(image) == .statusComplete, CGImageSourceGetCount(image) > 0,
                  CGImageSourceCopyPropertiesAtIndex(image, 0, nil) != nil else { throw ImageFailure.unsupported }
        }
        device = info.st_dev
        inode = info.st_ino
        stamp = try FileMonitor.Stamp(at: url, noFollow: true)
        changed = info.st_ctimespec
        application = ExternalApplication.forAttachment(url, plainText: isText && ext.isEmpty)
        guard isCurrent else { throw ImageFailure.unsafe }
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
