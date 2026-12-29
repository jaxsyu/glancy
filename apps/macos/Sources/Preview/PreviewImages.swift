import AppKit
import ReaderCore

/// Per-request, read-only thumbnails. No panel, bookmark, system handler,
/// download or scope expansion. A denied open simply leaves the description.
struct PreviewImages {
    private let folder: String
    private let task: Operation
    private lazy var mounts = LocalMounts()
    private var attempted = Set<String>()
    private var cache: [String: ImageThumbnail] = [:]
    private var bytesLeft = 12 * 1024 * 1024
    private var bitmapBytesLeft = 12 * 1024 * 1024
    private var slots = 16

    init(_ file: URL, task: Operation) {
        folder = file.deletingLastPathComponent().path
        self.task = task
    }

    private mutating func thumbnail(_ relative: String) -> ImageThumbnail? {
        let parts = relative.unicodeScalars.split(separator: "/").map(String.init)
        guard relative.unicodeScalars.first != "/", !parts.contains(".."), !parts.isEmpty,
              relative.rangeOfCharacter(from: .controlCharacters) == nil else { return nil }
        let path = folder + "/" + parts.filter { $0 != "." }.joined(separator: "/")
        if let image = cache[path] { return image }
        guard attempted.count < 8, attempted.insert(path).inserted,
              path.utf8.count < PATH_MAX, mounts?.allows(path) == true, bytesLeft > 0, bitmapBytesLeft > 0,
              let (info, handle) = try? LocalFile.readOnly(path) else { return nil }
        defer { try? handle.close() }
        let count = Int(info.st_size)
        guard (1...min(4 * 1024 * 1024, bytesLeft)).contains(count) else { return nil }
        bytesLeft -= count
        guard let bytes = try? handle.read(upToCount: count), bytes.count == count, !task.isCancelled,
              let provider = CGDataProvider(data: bytes as CFData),
              let thumbnail = try? ImageThumbnail(provider, pixels: 1200, edgeLimit: 1200, sourceLimit: 16_000_000)
        else { return nil }
        let cost = thumbnail.image.bytesPerRow * thumbnail.image.height
        guard cost > 0, cost <= bitmapBytesLeft else { return nil }
        bitmapBytesLeft -= cost
        cache[path] = thumbnail
        return thumbnail
    }

    mutating func attachment(_ source: ImageSource, alt: String, options: ImageOptions) -> NSTextAttachment? {
        guard slots > 0, !task.isCancelled, case let .local(path) = source,
              let thumbnail = thumbnail(path) else { return nil }
        slots -= 1
        let size = thumbnail.size
        let scale = min(1, CGFloat(min(options.width ?? 750, 750)) / size.width,
                        CGFloat(min(options.height ?? 320, 320)) / size.height)
        let image = NSImage(cgImage: thumbnail.image, size: NSSize(width: size.width * scale, height: size.height * scale))
        image.accessibilityDescription = alt
        let attachment = PreviewPicture()
        attachment.image = image
        return attachment
    }
}

// Let TextKit negotiate the width again after a Quick Look panel resize.
private final class PreviewPicture: NSTextAttachment {
    override func attachmentBounds(for textContainer: NSTextContainer?, proposedLineFragment line: CGRect,
                                   glyphPosition position: CGPoint, characterIndex: Int) -> CGRect {
        guard let size = image?.size, size.width > 0 else { return .zero }
        let width = min(size.width, max(1, line.width - 2 * (textContainer?.lineFragmentPadding ?? 0)))
        return CGRect(x: 0, y: 0, width: width, height: size.height * width / size.width)
    }
}
