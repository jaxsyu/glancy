import Foundation
import ImageIO
import UniformTypeIdentifiers

enum ImageFailure: String, Error {
    case unauthorized, missing, remote, disabled, network, timeout, tls, response
    case invalid, unsafe, offline, loop, unsupported, unreadable, limit, decode, mismatch
}

/// Shared, bounded raster decoding. The caller owns all file access, image
/// sizing and memory budgets. No application preferences in Quick Look.
struct ImageThumbnail {
    let image: CGImage
    let size: CGSize
    let coveredPixels: Int

    static func dimensions(_ input: CGImageSource, sourceLimit: Int = 48_000_000) throws -> CGSize {
        guard let type = CGImageSourceGetType(input) else { throw ImageFailure.decode }
        guard [UTType.png, .jpeg, .webP, .gif].contains(where: { $0.identifier == type as String }) else {
            throw ImageFailure.unsupported
        }
        guard let properties = CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [CFString: Any],
              let w = properties[kCGImagePropertyPixelWidth] as? Int,
              let h = properties[kCGImagePropertyPixelHeight] as? Int, w > 0, h > 0 else { throw ImageFailure.decode }
        guard max(w, h) <= 32768, w * h <= sourceLimit, max(w, h) <= 100 * min(w, h) else {
            throw ImageFailure.limit
        }
        let orientation = properties[kCGImagePropertyOrientation] as? Int ?? 1
        return (5...8).contains(orientation) ? CGSize(width: h, height: w) : CGSize(width: w, height: h)
    }

    init(_ provider: CGDataProvider, pixels: Int, edgeLimit: Int = 1800, sourceLimit: Int = 48_000_000) throws {
        guard let input = CGImageSourceCreateWithDataProvider(provider, nil) else { throw ImageFailure.decode }
        let size = try Self.dimensions(input, sourceLimit: sourceLimit)
        // Convert the oriented width to ImageIO's long-edge limit.
        let intrinsic = Int(size.width), longest = Int(max(size.width, size.height))
        let limit = min(edgeLimit, longest)
        let edge = min(limit, (longest * pixels + intrinsic - 1) / intrinsic)
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        #endif
        guard let cg = CGImageSourceCreateThumbnailAtIndex(input, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceThumbnailMaxPixelSize: edge
        ] as [CFString: Any] as CFDictionary), CGImageSourceGetStatusAtIndex(input, 0) == .statusComplete else {
            throw ImageFailure.decode
        }
        #if GLANCY_BENCH
        live?.finish("thumbnail", began, Double(edge))
        #endif
        image = cg
        self.size = size
        coveredPixels = edge == limit ? .max : pixels
    }
}
