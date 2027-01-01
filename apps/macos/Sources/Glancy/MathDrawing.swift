import AppKit

struct MathRun {
    let block: Int
    var range: NSRange
    let request: MathRequest
}

final class MathDrawing {
    private let mask: CGImage
    private let descent: CGFloat
    var bytes: Int { mask.width * mask.height }
    #if GLANCY_BENCH
    private let inkID = ScrollProbe.active?.live?.identifier() ?? 0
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
        #if GLANCY_BENCH
        let live = ScrollProbe.active?.live, began = live?.start()
        defer { live?.finish("mathDraw", began, inkID) }
        #endif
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
    var run: MathRun
    #if GLANCY_PREVIEW
    private var drawing: MathDrawing?
    func releaseDrawing() {
        image = nil
        drawing = nil
    }
    #else
    let drawing: MathDrawing
    #endif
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
        #if GLANCY_PREVIEW
        guard let drawing else { return }
        #endif
        bounds = drawing.bounds(size * 1.06)
        let picture = NSImage(size: bounds.size, flipped: false) { [weak drawing] rect in
            drawing?.draw(in: rect, flipped: false)
            return drawing != nil
        }
        picture.cacheMode = .never
        picture.accessibilityDescription = L10n.format("math.label", run.request.tex)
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

// Both a typeset expression and a collapsed body replace a logical UTF-16
// interval. All clients use the same ordered boundary map. At a zero-width
// join the next character belongs to the first visible block after the fold.
struct MathProjection {
    private struct Edit {
        let range: NSRange
        let offset: Int
        let width: Int
    }
    private(set) var items: [InlineMath] = []
    private var edits: [Edit] = []
    private(set) var hidden: [NSRange] = []
    var isEmpty: Bool { edits.isEmpty }

    private func preceding(_ offset: Int, inSource: Bool) -> Edit? {
        var lo = 0, hi = edits.count
        while lo < hi {
            let mid = (lo + hi) / 2
            let edit = edits[mid]
            if (inSource ? edit.range.location : edit.offset) <= offset { lo = mid + 1 }
            else { hi = mid }
        }
        return lo == 0 ? nil : edits[lo - 1]
    }

    func isHidden(_ offset: Int) -> Bool {
        guard !hidden.isEmpty, let edit = preceding(offset, inSource: true) else { return false }
        return edit.width == 0 && offset < NSMaxRange(edit.range)
    }

    func source(_ offset: Int) -> Int {
        guard let edit = preceding(offset, inSource: false) else { return offset }
        if offset == edit.offset && edit.width == 1 { return edit.range.location }
        return NSMaxRange(edit.range) + offset - edit.offset - edit.width
    }

    func display(_ offset: Int) -> Int {
        guard let edit = preceding(offset, inSource: true) else { return offset }
        return edit.offset + max(0, edit.width + offset - NSMaxRange(edit.range))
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
        rebuild()
    }

    mutating func fold(_ ranges: [NSRange]) {
        hidden = ranges
        rebuild()
    }

    private mutating func rebuild() {
        var delta = 0, index = 0
        edits.removeAll(keepingCapacity: true)
        var visible: [InlineMath] = []
        for item in items {
            let range = item.run.range
            while index < hidden.count && hidden[index].location <= range.location {
                let fold = hidden[index]
                edits.append(Edit(range: fold, offset: fold.location - delta, width: 0))
                delta += fold.length
                index += 1
            }
            if index > 0 && range.location < NSMaxRange(hidden[index - 1]) { continue }
            item.offset = range.location - delta
            edits.append(Edit(range: range, offset: item.offset, width: 1))
            visible.append(item)
            delta += range.length - 1
        }
        items = visible
        for fold in hidden[index...] {
            edits.append(Edit(range: fold, offset: fold.location - delta, width: 0))
            delta += fold.length
        }
    }
}
