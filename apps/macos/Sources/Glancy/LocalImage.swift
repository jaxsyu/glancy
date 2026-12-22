import AppKit
import ImageIO
import ReaderCore
import UniformTypeIdentifiers

enum ImageFailure: String, Error {
    case unauthorized = "未授权 · 文件 → 选择文中图片…"
    case missing = "图片已缺失"
    case remote = "远程图片地址不符合安全要求"
    case disabled = "已关闭远程图片加载"
    case network = "当前网络不可用"
    case timeout = "图片加载超时"
    case tls = "无法建立安全连接"
    case response = "图片服务器响应异常"
    case invalid = "图片路径无效"
    case unsafe = "仅支持本地普通文件"
    case offline = "图片未下载到本机"
    case loop = "图片链接循环或层级过深"
    case unsupported = "不支持的图片格式"
    case unreadable = "无法读取图片"
    case limit = "图片超出安全加载限制"
    case decode = "图片解码失败"
    case mismatch = "所选文件与文中图片路径不符"

    var canRetry: Bool {
        switch self {
        case .missing, .network, .timeout, .tls, .response, .unreadable, .offline, .decode: return true
        default: return false
        }
    }

    static var accessError: Self {
        switch errno {
        case ENOENT, ENOTDIR: return .missing
        case EACCES, EPERM: return .unauthorized
        case ELOOP: return .loop
        default: return .unreadable
        }
    }
}

/// The open panel supplies implicit access. Discarding a rejected or stale
/// selection releases it just like closing the session does.
final class ImageSelection {
    let url: URL
    init(_ url: URL) { self.url = url }
    deinit { url.stopAccessingSecurityScopedResource() }
}

struct ImageGrant {
    let selection: ImageSelection
    private let device: dev_t
    private let inode: ino_t
    private let birth: timespec

    init(_ selection: ImageSelection, _ info: stat) {
        self.selection = selection
        device = info.st_dev
        inode = info.st_ino
        birth = info.st_birthtimespec
    }

    /// The path is resolved on the loader before opening. A panel grant is
    /// tied to the identity of the selected file, not just its name.
    static func read(_ path: String, width: Int, previous: ImageGrant? = nil) throws -> (stat, NSImage) {
        let (info, handle) = try DocumentDirectory.openFile(path) { info in
            guard let old = previous else { return }
            guard old.device == info.st_dev, old.inode == info.st_ino,
                  old.birth.tv_sec == info.st_birthtimespec.tv_sec,
                  old.birth.tv_nsec == info.st_birthtimespec.tv_nsec else { throw ImageFailure.unauthorized }
        }
        #if GLANCY_BENCH
        Probe.shared?.imageRead.beforeRead(path)
        #endif
        guard info.st_size <= ImageDecoder.maxBytes else { throw ImageFailure.limit }
        // The provider owns the handle until ImageIO releases its last reference.
        // ImageIO can fetch only the ranges it needs. Do not allocate the
        // full size of an arbitrary file just because its name ends in .png.
        var callbacks = CGDataProviderDirectCallbacks(version: 0, getBytePointer: nil, releaseBytePointer: nil,
            getBytesAtPosition: { context, buffer, offset, count in
                guard let context else { return 0 }
                let file = Unmanaged<FileHandle>.fromOpaque(context).takeUnretainedValue()
                return max(0, pread(file.fileDescriptor, buffer, count, offset))
            }, releaseInfo: { context in
                if let context { Unmanaged<FileHandle>.fromOpaque(context).release() }
            })
        let context = Unmanaged.passRetained(handle)
        guard let provider = CGDataProvider(directInfo: context.toOpaque(), size: info.st_size, callbacks: &callbacks) else {
            context.release()
            throw ImageFailure.unreadable
        }
        return (info, try ImageDecoder.decode(provider, width: width))
    }
}

enum ImageDecoder {
    static let maxBytes = 20 * 1024 * 1024

    static func decode(_ provider: CGDataProvider, width: Int) throws -> NSImage {
        guard let input = CGImageSourceCreateWithDataProvider(provider, nil),
              let type = CGImageSourceGetType(input) else { throw ImageFailure.decode }
        guard [UTType.png, .jpeg, .webP, .gif].contains(where: { $0.identifier == type as String }) else {
            throw ImageFailure.unsupported
        }
        guard let properties = CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [CFString: Any],
              let w = properties[kCGImagePropertyPixelWidth] as? Int,
              let h = properties[kCGImagePropertyPixelHeight] as? Int, w > 0, h > 0 else { throw ImageFailure.decode }
        guard max(w, h) <= 32768, w * h <= 48_000_000, max(w, h) <= 100 * min(w, h) else {
            throw ImageFailure.limit
        }
        // Decode once at twice the largest requested display width. Account
        // for EXIF rotation and bound the long edge of tall images as well.
        let orientation = properties[kCGImagePropertyOrientation] as? Int ?? 1
        let intrinsic = (5...8).contains(orientation) ? h : w
        let edge = min(1800, max(w, h) * 2 * width / intrinsic)
        guard let cg = CGImageSourceCreateThumbnailAtIndex(input, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceThumbnailMaxPixelSize: edge
        ] as [CFString: Any] as CFDictionary), CGImageSourceGetStatusAtIndex(input, 0) == .statusComplete else {
            throw ImageFailure.decode
        }
        let natural = CGFloat(min(intrinsic, ReadingPreferences.Layout.widths.upperBound))
        let size = NSSize(width: natural, height: natural * CGFloat(w * h) / CGFloat(intrinsic * intrinsic))
        return NSImage(cgImage: cg, size: size)
    }
}

/// Document links stay inside the tree. Only image references can traverse
/// outside it, with local-volume checks before reading the target.
struct DocumentDirectory {
    static func openFile(_ path: String, validate: (stat) throws -> Void = { _ in }) throws -> (stat, FileHandle) {
        var before = stat()
        guard fstatat(AT_FDCWD, path, &before, AT_SYMLINK_NOFOLLOW_ANY) == 0 else {
            throw ImageFailure.accessError
        }
        guard before.st_mode & S_IFMT == S_IFREG else { throw ImageFailure.unsafe }
        guard before.st_flags & UInt32(SF_DATALESS) == 0 else { throw ImageFailure.offline }
        try validate(before)
        let fd = open(path, O_RDONLY | O_NOFOLLOW_ANY | O_NONBLOCK | O_CLOEXEC)
        guard fd >= 0 else { throw ImageFailure.accessError }
        let handle = FileHandle(fileDescriptor: fd, closeOnDealloc: true)
        var info = stat()
        var volume = statfs()
        guard fstat(fd, &info) == 0, info.st_mode & S_IFMT == S_IFREG,
              info.st_dev == before.st_dev, info.st_ino == before.st_ino,
              fstatfs(fd, &volume) == 0, volume.f_flags & UInt32(MNT_LOCAL) != 0 else {
            throw ImageFailure.unsafe
        }
        guard info.st_flags & UInt32(SF_DATALESS) == 0 else { throw ImageFailure.offline }
        try validate(info)
        return (info, handle)
    }

    private let root: String

    // Foundation may shorten /private/tmp to /tmp, which would introduce
    // a symlink again before O_NOFOLLOW_ANY. Only use realpath on user URLs.
    static func canonical(_ url: URL) -> String? {
        guard url.isFileURL, (url.host ?? "").isEmpty, let path = realpath(url.path, nil) else { return nil }
        defer { free(path) }
        return String(validatingUTF8: path)
    }

    init(_ file: URL) {
        let parent = file.deletingLastPathComponent()
        root = Self.canonical(parent) ?? parent.path
    }

    func contains(_ path: String) -> Bool {
        root == "/" || path.utf8.starts(with: (root + "/").utf8)
    }

    func resolve(_ relative: String) throws -> String {
        try resolve(relative, image: false)
    }

    func resolveImage(_ reference: String) throws -> String {
        try resolve(reference, image: true)
    }

    private func resolve(_ relative: String, image: Bool) throws -> String {
        guard relative.utf8.count < PATH_MAX else { throw ImageFailure.invalid }
        // A combining mark can join "/" into a single Character, hiding a ".." component.
        func reversedComponents(_ path: String) -> [String] {
            path.unicodeScalars.split(separator: "/").reversed().map(String.init)
        }
        var pending = reversedComponents(relative)
        var directory = image && relative.unicodeScalars.first == "/" ? "/" : root
        let excluded = image ? try Self.excludedMounts() : []
        var links = 0
        while let part = pending.popLast() {
            if part == "." { continue }
            if part == ".." {
                directory = (directory as NSString).deletingLastPathComponent
                continue
            }
            let path = (directory == "/" ? "/" : directory + "/") + part
            guard path.utf8.count < PATH_MAX else { throw ImageFailure.invalid }
            guard image || contains(path) else {
                // No access to outside paths before the user selects a file.
                directory = path
                continue
            }
            if image && excluded.contains(where: { path.caseInsensitiveCompare($0) == .orderedSame ||
                path.lowercased().hasPrefix($0.lowercased() + "/") }) { throw ImageFailure.unsafe }
            var info = stat()
            guard lstat(path, &info) == 0 else {
                if errno == EACCES || errno == EPERM {
                    guard !pending.contains("..") else { throw ImageFailure.unauthorized }
                    return ([path] + pending.reversed()).joined(separator: "/")
                }
                throw ImageFailure.accessError
            }
            if info.st_mode & S_IFMT == S_IFLNK {
                links += 1
                guard links <= 32 else { throw ImageFailure.loop }
                guard let target = try? FileManager.default.destinationOfSymbolicLink(atPath: path)
                else { throw ImageFailure.unreadable }
                if target.unicodeScalars.first == "/" { directory = "/" }
                pending.append(contentsOf: reversedComponents(target))
            } else {
                if image {
                    var volume = statfs()
                    guard statfs(path, &volume) == 0 else { throw ImageFailure.accessError }
                    guard volume.f_flags & UInt32(MNT_LOCAL) != 0 else { throw ImageFailure.unsafe }
                }
                guard info.st_flags & UInt32(SF_DATALESS) == 0 else { throw ImageFailure.offline }
                guard pending.isEmpty || info.st_mode & S_IFMT == S_IFDIR else { throw ImageFailure.missing }
                directory = path
            }
        }
        return directory
    }

    // Consult the cached mount table before touching a mount point. Recheck
    // each resolved component and the actual descriptor after opening.
    private static func excludedMounts() throws -> [String] {
        var list: UnsafeMutablePointer<statfs>?
        let count = getmntinfo_r_np(&list, MNT_NOWAIT)
        guard count > 0, let list else { throw ImageFailure.unsafe }
        defer { free(list) }
        var paths = ["/net", "/Network/Servers"]
        for var mount in UnsafeBufferPointer(start: list, count: Int(count))
            where mount.f_flags & UInt32(MNT_LOCAL | MNT_AUTOMOUNTED) != UInt32(MNT_LOCAL) {
            paths.append(withUnsafeBytes(of: &mount.f_mntonname) {
                String(decoding: $0.prefix(while: { $0 != 0 }), as: UTF8.self)
            })
        }
        return paths
    }
}
