import AppKit
import ReaderCore

/// The signed extension can read more than the document URL grants. Only
/// resolve explicitly named rasters. Never scan for neighbouring files.
final class PreviewImages {
    private let folder: String
    private let task: Operation
    private lazy var mounts = LocalMounts()
    private var cache: [Data: Result<DecodedPicture, ImageFailure>] = [:]
    private var bytesLeft = 48 * 1024 * 1024
    private var bitmapBytesLeft = 48 * 1024 * 1024

    init(_ file: URL, task: Operation) {
        folder = file.deletingLastPathComponent().path
        self.task = task
    }

    // ImageSource has percent-decoded the path exactly once. Resolve at most
    // one leading parent to a sibling tree. Never fold "link/.." away, call
    // realpath, enumerate the directory or use URL resolution on user text.
    func path(for relative: String) throws -> String {
        let scalars = relative.unicodeScalars
        guard !relative.isEmpty, scalars.first != "/", scalars.last != "/",
              !scalars.contains("\\"), !scalars.contains(":"),
              relative.rangeOfCharacter(from: .controlCharacters) == nil else { throw ImageFailure.invalid }
        var parts = scalars.split(separator: "/", omittingEmptySubsequences: false)
            .map(String.init).filter { $0 != "." }
        var base = folder
        if parts.first == ".." {
            parts.removeFirst()
            base = (folder as NSString).deletingLastPathComponent
            guard parts.count >= 2, base != "/", !base.isEmpty else { throw ImageFailure.unsafe }
        }
        guard !parts.isEmpty, !parts.contains(".."), !parts.contains(""), !relative.hasSuffix("/.") else {
            throw ImageFailure.unsafe
        }
        let path = (base == "/" ? "" : base) + "/" + parts.joined(separator: "/")
        guard path.utf8.count < PATH_MAX else { throw ImageFailure.limit }
        return path
    }

    func picture(_ source: ImageSource, scale: CGFloat = 2) throws -> DecodedPicture {
        guard !task.isCancelled else { throw CancellationError() }
        if case .remote = source { throw ImageFailure.disabled }
        guard case let .local(relative) = source else { throw ImageFailure.invalid }
        let path = try path(for: relative)
        let key = Data(path.utf8)
        if let result = cache[key] { return try result.get() }
        guard cache.count < 128, bytesLeft > 0, bitmapBytesLeft > 0 else { throw ImageFailure.limit }
        guard mounts?.allows(path) == true else { throw ImageFailure.unsafe }
        do {
            let thumbnail = try read(path) { provider in
                // One decode covers subsequent wider occurrences and panel resizes.
                try ImageThumbnail(provider, pixels: Int(750 * min(3, max(1, scale))))
            }
            let value = try admit(thumbnail)
            cache[key] = .success(value)
            return value
        } catch let failure as ImageFailure {
            cache[key] = .failure(failure)
            throw failure
        }
    }

    // A short header can reserve the final aspect without decoding a bitmap.
    // Failure is inconclusive (e.g. a long EXIF segment). Never cache it as a
    // broken picture or skip the normal file and identity checks at decode.
    func dimensions(_ relative: String) throws -> CGSize {
        guard !task.isCancelled else { throw CancellationError() }
        let path = try path(for: relative)
        if let result = cache[Data(path.utf8)] { return try result.get().original.size }
        guard cache.count < 128, mounts?.allows(path) == true else { throw ImageFailure.unsafe }
        return try read(path, prefix: 16384) { provider in
            guard let input = CGImageSourceCreateWithDataProvider(provider,
                [kCGImageSourceShouldCache: false] as CFDictionary) else { throw ImageFailure.decode }
            return Self.displaySize(try ImageThumbnail.dimensions(input))
        }
    }

    private static func displaySize(_ original: CGSize) -> CGSize {
        let width = min(original.width, 750)
        return CGSize(width: width, height: width * original.height / original.width)
    }

    // The same serial queue enforces one decoded-pixel budget for local files
    // and remote responses, including images inside tables.
    private func admit(_ thumbnail: ImageThumbnail) throws -> DecodedPicture {
        let cost = thumbnail.image.bytesPerRow * thumbnail.image.height
        guard cost > 0, cost <= bitmapBytesLeft else { throw ImageFailure.limit }
        bitmapBytesLeft -= cost
        return DecodedPicture(thumbnail.image, size: Self.displaySize(thumbnail.size), coveredPixels: thumbnail.coveredPixels)
    }

    func downloaded(_ data: Data, scale: CGFloat) throws -> DecodedPicture {
        guard !task.isCancelled, data.count <= PreviewWebImages.singleLimit,
              bitmapBytesLeft > 0 else { throw ImageFailure.limit }
        guard let provider = CGDataProvider(data: data as CFData) else { throw ImageFailure.decode }
        return try admit(ImageThumbnail(provider, pixels: Int(750 * min(3, max(1, scale)))))
    }

    private func read<T>(_ path: String, prefix: Int = .max, decode: (CGDataProvider) throws -> T) throws -> T {
        do {
            let (info, handle) = try LocalFile.readOnly(path)
            defer { try? handle.close() }
            guard info.st_size > 0 else { throw ImageFailure.decode }
            guard info.st_size <= min(20 * 1024 * 1024, bytesLeft) else { throw ImageFailure.limit }
            let count = min(Int(info.st_size), prefix)
            bytesLeft -= count
            // Reject unrelated files after a small, fixed read. The image
            // decoder still validates the actual type, dimensions and data.
            guard let head = try handle.read(upToCount: 12), head.count == 12,
                  head.starts(with: [0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10]) ||
                  head.starts(with: [0xff, 0xd8, 0xff]) ||
                  head.starts(with: "GIF87a".utf8) || head.starts(with: "GIF89a".utf8) ||
                  (head.starts(with: "RIFF".utf8) && head.suffix(4).elementsEqual("WEBP".utf8)) else {
                throw ImageFailure.unsupported
            }
            try handle.seek(toOffset: 0)
            guard !task.isCancelled, let bytes = try handle.read(upToCount: count), bytes.count == count,
                  Self.unchanged(path, info), !task.isCancelled,
                  let provider = CGDataProvider(data: bytes as CFData) else { throw ImageFailure.unreadable }
            let value = try decode(provider)
            guard !task.isCancelled, Self.unchanged(path, info) else { throw ImageFailure.unreadable }
            return value
        } catch LocalFile.Failure.access(let code) {
            switch code {
            case EACCES, EPERM: throw ImageFailure.unauthorized
            case ENOENT, ENOTDIR: throw ImageFailure.missing
            case ELOOP: throw ImageFailure.unsafe
            default: throw ImageFailure.unreadable
            }
        } catch LocalFile.Failure.offline { throw ImageFailure.offline }
        catch LocalFile.Failure.unsafe { throw ImageFailure.unsafe }
        catch let error as ImageFailure { throw error }
        catch { throw ImageFailure.unreadable }
    }

    static func unchanged(_ path: String, _ info: stat) -> Bool {
        var after = stat()
        return fstatat(AT_FDCWD, path, &after, AT_SYMLINK_NOFOLLOW_ANY) == 0 &&
            after.st_mode & S_IFMT == S_IFREG && after.st_flags & UInt32(SF_DATALESS) == 0 &&
            after.st_dev == info.st_dev && after.st_ino == info.st_ino && after.st_size == info.st_size &&
            after.st_ctimespec.tv_sec == info.st_ctimespec.tv_sec && after.st_ctimespec.tv_nsec == info.st_ctimespec.tv_nsec
    }
}

// TextKit measures the attachment. A visible layer displays its original
// pixels, including at explicit HTML sizes, without a second rounded bitmap.
final class PreviewPictureView: NSView {
    private weak var picture: Illustration?

    init(_ picture: Illustration, frame: CGRect) {
        self.picture = picture
        super.init(frame: frame)
        wantsLayer = true
        setAccessibilityElement(true)
        setAccessibilityRole(.image)
        setAccessibilityLabel(picture.attachment.image?.accessibilityDescription)
    }

    required init?(coder: NSCoder) { nil }
    override var wantsUpdateLayer: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func viewWillMove(toSuperview newSuperview: NSView?) {
        if newSuperview == nil { layer?.contents = nil }
        super.viewWillMove(toSuperview: newSuperview)
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        if let picture, picture.loading || picture.failure != nil { needsDisplay = true }
    }

    override func updateLayer() {
        guard let picture, !bounds.isEmpty else { return }
        if let pixels = picture.pixels {
            layer?.contents = pixels
            layer?.masksToBounds = true
            layer?.cornerRadius = min(bounds.width, bounds.height) >= 32 ? 8 : 0
        } else {
            let image = picture.displayImage(for: bounds.size)
            layer?.contents = image?.layerContents(forContentsScale: window?.backingScaleFactor ?? 2)
        }
    }
}

extension ImageFailure {
    var message: String {
        let key: String
        switch self {
        case .disabled: key = "preview.offline"
        case .remote: key = "preview.blocked"
        case .network, .response, .tls, .timeout: key = "preview.network"
        case .unauthorized: key = "preview.denied"
        case .missing: key = "preview.missing"
        case .offline: key = "preview.download"
        case .limit: key = "preview.limit"
        case .invalid, .unsafe, .loop: key = "preview.unsafe"
        case .decode, .unsupported: key = "preview.decode"
        default: key = "preview.unreadable"
        }
        return NSLocalizedString(key, comment: "")
    }
}
