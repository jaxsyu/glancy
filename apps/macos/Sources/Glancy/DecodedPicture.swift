import AppKit

// Keep the source for tables, explicit HTML sizes and aliases. The ordinary
// inline case can hand TextKit a bitmap without a floating-point drawing pass.
struct DecodedPicture {
    let original: NSImage
    // At the source or safety limit no larger request can add detail.
    let coveredPixels: Int
    var rounded: CGImage?
    #if GLANCY_PREVIEW
    let pixels: CGImage
    #endif

    init(_ source: CGImage, size: CGSize, coveredPixels: Int) {
        self.coveredPixels = coveredPixels
        original = NSImage(cgImage: source, size: size)
        #if GLANCY_PREVIEW
        pixels = source
        #else
        guard min(size.width, size.height) >= 32, source.width * source.height <= 1024 * 1024,
              source.bitsPerComponent == 8, let space = source.colorSpace, space.model == .rgb else { return }
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        defer { live?.finish("convert", began) }
        #endif
        guard let context = CGContext(data: nil, width: source.width, height: source.height, bitsPerComponent: 8,
                                      bytesPerRow: 0, space: space,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return }
        let rect = CGRect(x: 0, y: 0, width: source.width, height: source.height)
        context.addPath(CGPath(roundedRect: rect, cornerWidth: 8 * rect.width / size.width,
                               cornerHeight: 8 * rect.height / size.height, transform: nil))
        context.clip()
        context.draw(source, in: rect)
        rounded = context.makeImage()
        #endif
    }
}
