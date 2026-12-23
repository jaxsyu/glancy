import AppKit

final class MathDrawing {
    private let mask: CGImage
    private let descent: CGFloat
    var bytes: Int { mask.width * mask.height }
    #if GLANCY_BENCH
    private(set) var painted: UInt64 = 0
    #endif

    init?(_ raster: MathRaster) {
        guard MathRaster.fits(raster.width, raster.height),
              raster.pixels.count == raster.width * raster.height,
              (0...raster.height).contains(raster.descent),
              let provider = CGDataProvider(data: raster.pixels as CFData),
              let mask = CGImage(maskWidth: raster.width, height: raster.height,
                  bitsPerComponent: 8, bitsPerPixel: 8, bytesPerRow: raster.width,
                  provider: provider, decode: nil, shouldInterpolate: true) else { return nil }
        self.mask = mask
        descent = CGFloat(raster.descent)
    }

    func bounds(_ size: CGFloat) -> CGRect {
        let scale = size / MathRaster.pixelsPerEm
        return CGRect(x: 0, y: -descent * scale, width: CGFloat(mask.width) * scale,
                      height: CGFloat(mask.height) * scale)
    }

    func draw(in rect: CGRect, flipped: Bool, color: NSColor = MarkdownStyle.ink) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.saveGState()
        defer { context.restoreGState() }
        if flipped {
            context.translateBy(x: 0, y: rect.minY + rect.maxY)
            context.scaleBy(x: 1, y: -1)
        }
        context.interpolationQuality = .high
        context.clip(to: rect, mask: mask)
        context.setFillColor(color.cgColor)
        context.fill(rect)
        #if GLANCY_BENCH
        if painted == 0 { painted = DispatchTime.now().uptimeNanoseconds }
        #endif
    }
}

// An inline formula uses the same baseline-relative image attachment path
// as a picture. There is no child view or tracking area per formula.
final class InlineMath: NSTextAttachment {
    let run: MathRun
    let drawing: MathDrawing
    var offset = 0

    init(_ run: MathRun, drawing: MathDrawing, size: CGFloat) {
        self.run = run
        self.drawing = drawing
        super.init(data: nil, ofType: nil)
        allowsTextAttachmentView = false
        rescale(size)
    }

    required init?(coder: NSCoder) { nil }

    func rescale(_ size: CGFloat) {
        bounds = drawing.bounds(size * 1.06)
        let picture = NSImage(size: bounds.size, flipped: false) { [weak drawing] rect in
            drawing?.draw(in: rect, flipped: false)
            return drawing != nil
        }
        picture.cacheMode = .never
        picture.accessibilityDescription = "数学公式 " + run.request.tex
        image = picture
    }

    override func attachmentBounds(for attributes: [NSAttributedString.Key: Any],
                                   location: NSTextLocation, textContainer: NSTextContainer?,
                                   proposedLineFragment line: CGRect, position: CGPoint) -> CGRect {
        guard line.width > 0, bounds.width > line.width else { return bounds }
        let factor = line.width / bounds.width
        return bounds.applying(CGAffineTransform(scaleX: factor, y: factor))
    }
}

// Model ranges never move. Only successfully typeset inline expressions
// occupy a single UTF-16 unit. Map *boundaries* so selecting that unit
// includes both delimiters, even for adjacent and repeated expressions.
struct MathProjection {
    private(set) var items: [InlineMath] = []

    private func preceding(_ offset: Int, inSource: Bool) -> InlineMath? {
        var lo = 0, hi = items.count
        while lo < hi {
            let mid = (lo + hi) / 2
            let item = items[mid]
            if (inSource ? item.run.range.location : item.offset) < offset { lo = mid + 1 }
            else { hi = mid }
        }
        return lo == 0 ? nil : items[lo - 1]
    }

    func source(_ offset: Int) -> Int {
        guard let item = preceding(offset, inSource: false) else { return offset }
        return NSMaxRange(item.run.range) + offset - item.offset - 1
    }

    func display(_ offset: Int) -> Int {
        guard let item = preceding(offset, inSource: true) else { return offset }
        return item.offset + max(0, 1 + offset - NSMaxRange(item.run.range))
    }

    func source(_ range: NSRange) -> NSRange {
        let start = source(range.location)
        return NSRange(location: start, length: source(NSMaxRange(range)) - start)
    }

    func display(_ range: NSRange) -> NSRange {
        let start = display(range.location)
        return NSRange(location: start, length: display(NSMaxRange(range)) - start)
    }

    mutating func replace(_ changes: [MathRun], with additions: [InlineMath]) {
        let removed = Set(changes.map(\.range.location))
        items.removeAll { removed.contains($0.run.range.location) }
        items.append(contentsOf: additions)
        items.sort { $0.run.range.location < $1.run.range.location }
        var delta = 0
        for item in items {
            item.offset = item.run.range.location - delta
            delta += item.run.range.length - 1
        }
    }
}
