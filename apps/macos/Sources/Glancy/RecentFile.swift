import Foundation
#if !GLANCY_BENCH
import Security
#endif

extension URL {
    static func supportsDocumentExtension(_ value: String) -> Bool {
        ["md", "markdown", "pdf"].contains(value.lowercased())
    }

    var isSupportedDocument: Bool {
        isFileURL && !hasDirectoryPath && Self.supportsDocumentExtension(pathExtension)
    }
}

enum RecentList {
    // Pure URL operations only. Never resolve a bookmark, alias or volume to build a menu.
    static func entries(_ urls: [URL], maximum: Int) -> [URL] {
        let limit = min(10, maximum)
        guard limit > 0 else { return [] }
        var seen = Set<URL>()
        var items: [URL] = []
        for url in urls where url.isSupportedDocument && (url.host ?? "").isEmpty && seen.insert(url).inserted {
            items.append(url)
            if items.count == limit { break }
        }
        return items
    }

    private static func isLocalPath(_ url: URL) -> Bool {
        let path = url.path.lowercased()
        return !["/volumes/", "/net/", "/network/"].contains(where: path.hasPrefix)
            && !path.contains("/library/cloudstorage/") && !path.contains("/library/mobile documents/")
    }

    #if !GLANCY_BENCH
    // An ad hoc build's designated requirement is tied to the signed code,
    // even if its marketing version and build number stayed the same.
    static let adHocOwner: Data? = {
        var process: SecCode?
        var code: SecStaticCode?
        var result: CFDictionary?
        let flags = SecCSFlags()
        guard SecCodeCopySelf(flags, &process) == errSecSuccess, let process,
              SecCodeCopyStaticCode(process, flags, &code) == errSecSuccess, let code,
              SecCodeCopySigningInformation(code, flags, &result) == errSecSuccess,
              let signature = result as? [String: Any],
              let bits = signature[kSecCodeInfoFlags as String] as? UInt32,
              bits & SecCodeSignatureFlags.adhoc.rawValue != 0 else { return nil }
        return signature[kSecCodeInfoUnique as String] as? Data
    }()

    // Only after display, off the main thread. Inspect metadata without
    // opening old files, following links or removing unavailable menu items.
    static func dockCandidates(_ files: [URL]) -> Set<URL> {
        guard !files.isEmpty, let mounts = LocalMounts() else { return [] }
        return Set(files.filter { url in
            let path = url.path
            var info = stat()
            return isLocalPath(url) && !path.contains("/../") && !path.contains("/./")
                && !path.contains("//") && mounts.allows(path)
                && fstatat(AT_FDCWD, path, &info, AT_SYMLINK_NOFOLLOW_ANY) == 0
                && info.st_mode & S_IFMT == S_IFREG && info.st_mode & 0o444 != 0
                && info.st_flags & UInt32(SF_DATALESS) == 0
        })
    }
    #endif

    // Called off the main thread only after a menu selection. A temporarily
    // missing mount or a cloud placeholder is not evidence of deletion.
    static func confirmedMissing(_ url: URL) -> Bool {
        guard isLocalPath(url) else { return false }
        let parent = url.deletingLastPathComponent().path
        var info = stat(), volume = statfs()
        guard lstat(url.path, &info) != 0, errno == ENOENT,
              statfs(parent, &volume) == 0,
              volume.f_flags & UInt32(MNT_LOCAL | MNT_AUTOMOUNTED) == UInt32(MNT_LOCAL),
              stat(parent, &info) == 0, info.st_flags & UInt32(SF_DATALESS) == 0 else { return false }
        let placeholder = (parent as NSString).appendingPathComponent("." + url.lastPathComponent + ".icloud")
        var current = stat()
        guard lstat(placeholder, &current) != 0, errno == ENOENT else { return false }
        // Give a save-by-replacement a chance to finish.
        Thread.sleep(forTimeInterval: 0.15)
        return stat(parent, &current) == 0 && current.st_dev == info.st_dev && current.st_ino == info.st_ino
            && current.st_flags & UInt32(SF_DATALESS) == 0
            && lstat(placeholder, &current) != 0 && errno == ENOENT
            && lstat(url.path, &current) != 0 && errno == ENOENT
    }
}

#if !GLANCY_BENCH
/// A missing file permits a single import. An empty array means the user has
/// no entries, including after Clear. Never interpret read errors as absence.
struct RecentFile {
    let directory: URL
    private let name = "recent-v1.plist"
    private enum Failure: Error { case unavailable }

    private func openDirectory() throws -> Int32 {
        guard mkdir(directory.path, 0o700) == 0 || errno == EEXIST else { throw Failure.unavailable }
        let fd = open(directory.path, O_RDONLY | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC)
        var info = stat()
        guard fd >= 0, fstat(fd, &info) == 0, info.st_uid == getuid(), info.st_mode & 0o077 == 0 else {
            if fd >= 0 { close(fd) }
            throw Failure.unavailable
        }
        return fd
    }

    func read() throws -> [URL]? {
        let dir = try openDirectory()
        defer { close(dir) }
        let fd = openat(dir, name, O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC)
        if fd < 0 && errno == ENOENT { return nil }
        guard fd >= 0 else { throw Failure.unavailable }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        defer { try? file.close() }
        var info = stat()
        guard fstat(fd, &info) == 0, info.st_mode & S_IFMT == S_IFREG, info.st_nlink == 1,
              info.st_mode & 0o077 == 0, info.st_uid == getuid(), info.st_size <= 131072,
              let data = try file.read(upToCount: 131073), data.count == info.st_size else { throw Failure.unavailable }
        let paths = try PropertyListDecoder().decode([String].self, from: data)
        guard paths.count <= 10, paths.allSatisfy({ $0.hasPrefix("/") && !$0.utf8.contains(0) }) else {
            throw Failure.unavailable
        }
        return paths.map { URL(fileURLWithPath: $0, isDirectory: false) }
    }

    func write(_ urls: [URL]) throws {
        let data = try PropertyListEncoder().encode(urls.map(\.path))
        let dir = try openDirectory()
        defer { close(dir) }
        let pending = "." + UUID().uuidString
        let fd = openat(dir, pending, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, 0o600)
        guard fd >= 0 else { throw Failure.unavailable }
        defer { unlinkat(dir, pending, 0) }
        let file = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        try file.write(contentsOf: data)
        try file.close()
        guard renameat(dir, pending, dir, name) == 0 else { throw Failure.unavailable }
    }
}
#endif
