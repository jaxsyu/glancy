import AppKit
import ReaderCore

/// One geometry for the outer attachment, visible glyphs and hit testing.
/// All ranges refer directly to Block.text, including tabs and explicit U+2028.
final class TableLayout {
    static func pinnedWidth(first: CGFloat, total: CGFloat, viewport: CGFloat) -> CGFloat {
        total - viewport > 1 && viewport >= 480 && first <= viewport / 3 ? first : 0
    }

    struct Line {
        let range: NSRange
        let frame: CGRect
        let baseline: CGFloat
    }

    struct Cell {
        let range: NSRange
        let alignment: Block.Alignment
        let singleWidth: CGFloat?
        var lines: [Line] = []
    }

    private struct Column {
        var ideal: CGFloat = 0
        var minimum: CGFloat = 0
        var demand: CGFloat = 0
    }

    private var columns: [Column] = []
    private let lineHeight: CGFloat
    private let font: NSFont
    private let images: [Int: Illustration]
    private let source: NSString
    // One shaper for the current text during consecutive width changes.
    // Image advances are width-dependent and must never reuse this object.
    private var typesetter: CTTypesetter?
    private(set) var rows: [[Cell]] = []
    private(set) var rowBottoms: [CGFloat] = []
    private(set) var imageRows: [Int: Int] = [:]
    private(set) var imageFrames: [Int: CGRect] = [:]
    private(set) var edges: [CGFloat] = [0]
    // One additional set of immutable line breaks for the previous column.
    // No glyphs, views or image advances are shared across widths.
    private var previous: (edges: [CGFloat], rows: [[Cell]], bottoms: [CGFloat])?
    private(set) var viewport: CGFloat = 0
    var width: CGFloat { edges.last ?? 0 }
    var firstWidth: CGFloat { edges[1] }
    let text: NSMutableAttributedString

    init(_ block: Block, images: [Int: Illustration], metrics: BlockLayout) {
        self.images = images
        source = block.text as NSString
        lineHeight = metrics.tableLine
        font = NSFont.monospacedDigitSystemFont(ofSize: metrics.tableSize, weight: .regular)
        text = NSMutableAttributedString(string: block.text, attributes: [.font: font, .foregroundColor: MarkdownStyle.ink])
        if block.hasTableHeader {
            let title = NSFont.monospacedDigitSystemFont(ofSize: metrics.tableSize, weight: .semibold)
            text.addAttributes([.font: title, .foregroundColor: MarkdownStyle.heading], range: block.tableHeaderRange)
        }
        for (offset, image) in images {
            text.addAttributes([.attachment: image.attachment, .toolTip: image.label],
                               range: NSRange(location: offset, length: 1))
            setSize(image.attachment.bounds.size, at: offset)
        }
        if !block.spans.isEmpty || block.html?.cellBackgrounds.isEmpty == false || block.html?.box?.background != nil {
            var preferences = ReadingPreferences.Layout()
            preferences.size = Int(metrics.tableSize.rounded())
            MarkdownStyle(preferences).styleSpans(block, line: text, attrs: [.font: font])
        }

        let typesetter = CTTypesetterCreateWithAttributedString(text)
        if images.isEmpty { self.typesetter = typesetter }
        var start = 0
        var row: [Cell] = []
        let alignments = block.html?.cells ?? []
        let defaults = block.alignments
        for end in 0...source.length {
            let separator = end < source.length ? source.character(at: end) : 10
            if separator == 0xfffc && images[end] != nil { imageRows[end] = rows.count }
            guard separator == 9 || separator == 10 else { continue }
            let column = row.count
            let align = alignments.indices.contains(rows.count) ? alignments[rows.count] : defaults
            let range = NSRange(location: start, length: end - start)
            if columns.count == column { columns.append(Column()) }
            let width = measure(range, column: column, using: typesetter)
            row.append(Cell(range: range, alignment: align.indices.contains(column) ? align[column] : .left,
                            singleWidth: width))
            if separator == 10 { rows.append(row); row = [] }
            start = end + 1
        }
    }

    // Reserve the actual image advance in mixed text/image cells. The delegate
    // owns just a size, never the image, view or reader.
    private static let advance = NSAttributedString.Key(kCTRunDelegateAttributeName as String)
    private func setSize(_ size: CGSize, at offset: Int) {
        let value = UnsafeMutablePointer<CGSize>.allocate(capacity: 1)
        value.initialize(to: size)
        var callbacks = CTRunDelegateCallbacks(version: kCTRunDelegateCurrentVersion,
            dealloc: { $0.assumingMemoryBound(to: CGSize.self).deallocate() },
            getAscent: { $0.load(as: CGSize.self).height }, getDescent: { _ in 0 },
            getWidth: { $0.load(as: CGSize.self).width })
        let delegate = CTRunDelegateCreate(&callbacks, value)!
        text.addAttribute(Self.advance, value: delegate, range: NSRange(location: offset, length: 1))
    }

    private func measure(_ range: NSRange, column: Int, using typesetter: CTTypesetter) -> CGFloat? {
        guard range.length > 0 else { return nil }
        var start = range.location
        let end = NSMaxRange(range)
        var hasImage = false
        for i in start...end {
            if i < end && source.character(at: i) == 0xfffc && images[i] != nil { hasImage = true }
            guard i == end || source.character(at: i) == 0x2028 else { continue }
            if i > start {
                let span = CFRange(location: start, length: i - start)
                let line = CTTypesetterCreateLine(typesetter, span)
                let advance = CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil))
                let ideal = ceil(advance)
                let em = font.pointSize
                var minimum = min(ideal, ceil(6.5 * em))
                // Protect compact numeric fields, dates, times and identifiers.
                if ideal > minimum && ideal <= 13 * em && i - start <= 32 {
                    let token = source.substring(with: NSRange(location: start, length: i - start))
                    if token.contains(where: \.isNumber) && token.allSatisfy({ $0.isNumber || ($0.isASCII && $0.isLetter)
                        || "-−+/:.,_%".contains($0) }) { minimum = ideal }
                }
                if hasImage { minimum = max(minimum, min(ideal, 170)) }
                columns[column].ideal = max(columns[column].ideal, ideal)
                columns[column].minimum = max(columns[column].minimum, minimum)
                columns[column].demand += ideal
                if !hasImage && start == range.location && i == end { return advance }
            }
            start = i + 1
            hasImage = false
        }
        return nil
    }

    private func left(_ column: Int) -> CGFloat { column == 0 ? BlockLayout.tableInset : 12 }
    private func right(_ column: Int) -> CGFloat { column + 1 == columns.count ? 19 : 12 }

    private func widths(_ viewport: CGFloat) -> [CGFloat] {
        let padding = columns.indices.map { left($0) + right($0) }
        let space = viewport - padding.reduce(0, +)
        let natural = columns.reduce(CGFloat(0)) { $0 + $1.ideal }
        if space >= natural {
            let extra = (space - natural) / CGFloat(columns.count)
            return columns.indices.map { columns[$0].ideal + extra + padding[$0] }
        }
        var result = columns.map(\.minimum)
        var spare = space - result.reduce(0, +)
        // Approximate total lines by sum(demand / width). Allocate spare
        // space by marginal benefit, capping short columns at natural width.
        let weights = columns.map { sqrt($0.demand) }
        var flexible = columns.indices.filter { result[$0] < columns[$0].ideal }
        while spare > 0.01 && !flexible.isEmpty {
            let total = flexible.reduce(CGFloat(0)) { $0 + weights[$1] }
            let available = spare
            for i in flexible {
                let gain = min(columns[i].ideal - result[i], available * weights[i] / total)
                result[i] += gain
                spare -= gain
            }
            flexible.removeAll { result[$0] >= columns[$0].ideal }
        }
        return result.indices.map { result[$0] + padding[$0] }
    }

    func releaseTypesetter() { typesetter = nil }

    func fit(_ proposed: CGFloat, mounted: Bool) {
        guard viewport != proposed else { return }
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("wrap", timing) }
        #endif
        viewport = proposed
        let widths = widths(proposed)
        var next: [CGFloat] = [0]
        for w in widths { next.append(next.last! + w) }
        if abs(next.last! - proposed) < 0.02 { next[next.count - 1] = proposed }
        guard edges != next else { return }
        if images.isEmpty, edges.count > 1, source.length <= 4096 {
            let saved = previous
            previous = (edges, rows, rowBottoms)
            if let saved, saved.edges == next {
                #if GLANCY_BENCH
                ScrollProbe.active?.note("reuseTable")
                #endif
                (edges, rows, rowBottoms) = saved
                return
            }
        }
        edges = next
        imageFrames.removeAll(keepingCapacity: true)
        var imageSizes: [Int: CGSize] = [:]
        for (offset, row) in imageRows {
            guard let column = rows[row].firstIndex(where: { NSLocationInRange(offset, $0.range) }),
                  let image = images[offset] else { continue }
            let size = image.tableSize(width: widths[column] - left(column) - right(column))
            setSize(size, at: offset)
            imageSizes[offset] = size
        }
        let setter = typesetter ?? CTTypesetterCreateWithAttributedString(text)
        typesetter = mounted && images.isEmpty ? setter : nil
        rowBottoms.removeAll(keepingCapacity: true)
        var y: CGFloat = 0
        for r in rows.indices {
            var height = lineHeight
            for c in rows[r].indices {
                let cell = rows[r][c]
                let area = CGRect(x: edges[c] + left(c), y: y + 10,
                                  width: widths[c] - left(c) - right(c), height: lineHeight)
                let lines = wrap(cell, area, using: setter, images: imageSizes)
                rows[r][c].lines = lines
                if let bottom = lines.last?.frame.maxY { height = max(height, bottom - area.minY) }
            }
            y += height + BlockLayout.rowSpace
            rowBottoms.append(y)
        }
    }

    private func breakLength(start: Int, count: Int) -> Int {
        let stop = start + count
        let cluster = source.rangeOfComposedCharacterSequence(at: stop)
        if cluster.location < stop {
            return cluster.location > start ? cluster.location - start : NSMaxRange(cluster) - start
        }
        func word(_ c: unichar) -> Bool {
            (48...57).contains(c) || (65...90).contains(c) || (97...122).contains(c)
        }
        guard word(source.character(at: stop - 1)), word(source.character(at: stop)) else { return count }
        for i in stride(from: stop - 2, through: start, by: -1) {
            let c = source.character(at: i)
            if word(c) { continue }
            // . / _ - ? & = # and backslash
            if [46, 47, 95, 45, 63, 38, 61, 35, 92].contains(c) { return i + 1 - start }
            break
        }
        return count
    }

    private func wrap(_ cell: Cell, _ area: CGRect, using setter: CTTypesetter,
                      images: [Int: CGSize]) -> [Line] {
        func origin(_ width: CGFloat) -> CGFloat {
            let spare = max(0, area.width - width)
            return area.minX + (cell.alignment == .right ? spare : cell.alignment == .center ? spare / 2 : 0)
        }
        // Short cells keep their measured advance across resizes. Only
        // re-break text that actually overflows or has explicit breaks/images.
        if let width = cell.singleWidth, width <= area.width {
            let frame = CGRect(x: origin(width), y: area.minY, width: width, height: lineHeight)
            return [Line(range: cell.range, frame: frame, baseline: frame.midY + (font.ascender + font.descender) / 2)]
        }
        var lines: [Line] = []
        var start = cell.range.location
        let end = NSMaxRange(cell.range)
        var top = area.minY
        while start < end {
            var count = min(end - start, CTTypesetterSuggestLineBreak(setter, start, area.width + 0.001))
            if count == 0 { count = source.rangeOfComposedCharacterSequence(at: start).length }
            // Core Text falls back to character wrapping for a token wider
            // than the column. Prefer a path or identifier separator there.
            if start + count < end {
                count = breakLength(start: start, count: count)
            }
            let split = start + count
            let forced = source.character(at: split - 1) == 0x2028
            if forced { count -= 1 }
            let span = NSRange(location: start, length: count)
            let line = count > 0 ? CTTypesetterCreateLine(setter, CFRange(location: start, length: count)) : nil
            let width = line.map { CGFloat(CTLineGetTypographicBounds($0, nil, nil, nil)) } ?? 0
            let x = origin(width)
            var height = lineHeight
            if !images.isEmpty, let line {
                for i in start..<NSMaxRange(span) where images[i] != nil {
                    let size = images[i]!
                    let dx = CTLineGetOffsetForStringIndex(line, i, nil)
                    imageFrames[i] = CGRect(origin: CGPoint(x: x + dx, y: top), size: size)
                    height = max(height, size.height)
                }
            }
            let frame = CGRect(x: x, y: top, width: width, height: height)
            let baseline = top + (height + font.ascender + font.descender) / 2
            lines.append(Line(range: span, frame: frame, baseline: baseline))
            top += height
            start = split
            if forced && start == end {
                lines.append(Line(range: NSRange(location: end, length: 0),
                                  frame: CGRect(x: x, y: top, width: 0, height: lineHeight), baseline: top + font.ascender))
            }
        }
        return lines
    }

    func row(at y: CGFloat) -> Int {
        var lo = 0, hi = rowBottoms.count
        while lo < hi {
            let mid = (lo + hi) / 2
            if rowBottoms[mid] <= y { lo = mid + 1 } else { hi = mid }
        }
        return min(lo, rowBottoms.count - 1)
    }

    func cellRect(column: Int, row: CGRect) -> CGRect {
        CGRect(x: edges[column], y: row.minY, width: edges[column + 1] - edges[column], height: row.height)
    }
}

extension Block {
    var tableHeaderRange: NSRange {
        let length = (text as NSString).range(of: "\n").location
        return NSRange(location: 0, length: length == NSNotFound ? text.utf16.count : length)
    }
}

extension TableLayout {
    func row(containing offset: Int) -> Int {
        var lo = 0, hi = rows.count
        while lo < hi {
            let mid = (lo + hi) / 2
            if NSMaxRange(rows[mid].last!.range) < offset { lo = mid + 1 } else { hi = mid }
        }
        return min(lo, rows.count - 1)
    }

    func line(at point: CGPoint) -> Line? {
        let row = rows[row(at: point.y)]
        let c = edges.dropFirst().firstIndex { $0 > point.x }.map { $0 - 1 } ?? row.count - 1
        let cell = row[min(c, row.count - 1)]
        return cell.lines.first(where: { $0.frame.maxY > point.y }) ?? cell.lines.last
            ?? Line(range: cell.range, frame: .zero, baseline: 0)
    }

    func index(at point: CGPoint) -> Int {
        guard let line = line(at: point) else { return 0 }
        guard line.range.length > 0 else { return line.range.location }
        let dx = point.x - line.frame.minX
        let glyphs = line.shape(in: text)
        let hit = CTLineGetStringIndexForPosition(glyphs, CGPoint(x: dx, y: 0))
        if hit == kCFNotFound { return NSMaxRange(line.range) }
        let index = line.range.location + hit
        guard index < NSMaxRange(line.range) else { return index }
        let cluster = source.rangeOfComposedCharacterSequence(at: index)
        guard cluster.location < index else { return index }
        let before = CTLineGetOffsetForStringIndex(glyphs, cluster.location - line.range.location, nil)
        let after = CTLineGetOffsetForStringIndex(glyphs, NSMaxRange(cluster) - line.range.location, nil)
        return abs(dx - before) < abs(dx - after) ? cluster.location : NSMaxRange(cluster)
    }

    func bounds(for range: NSRange, firstOnly: Bool = false) -> CGRect? {
        if range.length == 1, let frame = imageFrames[range.location] { return frame }
        var union = CGRect.null
        for row in rows[row(containing: range.location)...] {
            if row[0].range.location >= NSMaxRange(range) { break }
            for cell in row where NSIntersectionRange(cell.range, range).length > 0 {
                for line in cell.lines where NSIntersectionRange(line.range, range).length > 0 {
                    let rect = line.rect(for: range, glyphs: line.shape(in: text))
                    if firstOnly { return rect }
                    union = union.union(rect)
                }
            }
        }
        return union.isNull ? nil : union
    }
}

extension TableLayout.Line {
    func shape(in text: NSAttributedString) -> CTLine {
        CTLineCreateWithAttributedString(text.attributedSubstring(from: range))
    }

    func rect(for span: NSRange, glyphs: CTLine) -> CGRect {
        let part = NSIntersectionRange(range, span)
        let a = CTLineGetOffsetForStringIndex(glyphs, part.location - range.location, nil)
        let b = CTLineGetOffsetForStringIndex(glyphs, NSMaxRange(part) - range.location, nil)
        return CGRect(x: frame.minX + min(a, b), y: frame.minY, width: abs(b - a), height: frame.height)
    }
}

extension TableLayout {
    // Prefer an actual text line at the viewport edge over a tall picture
    // beside it. Offset zero still means the top of the outer attachment.
    func anchor(at y: CGFloat) -> (offset: Int, y: CGFloat) {
        let r = row(at: y)
        var best: Line?
        for cell in rows[r] {
            for line in cell.lines where line.frame.minY <= y && line.range.length > 0 {
                if best == nil || line.frame.minY > best!.frame.minY { best = line }
            }
        }
        if let best, best.range.location > 0 { return (best.range.location, best.frame.minY) }
        return (rows[r][0].range.location, r == 0 ? 0 : rowBottoms[r - 1] + 10)
    }

    func y(for offset: Int) -> CGFloat {
        guard offset > 0 else { return 0 }
        let r = row(containing: offset)
        for cell in rows[r] where NSLocationInRange(offset, cell.range) {
            if let line = cell.lines.first(where: { NSLocationInRange(offset, $0.range) }) { return line.frame.minY }
        }
        return (r == 0 ? 0 : rowBottoms[r - 1]) + 10
    }
}

extension TableLayout {
    func paintRows(in rect: NSRect, block: Block?) {
        guard let first = rowBottoms.first else { return }
        let rows = rowBottoms
        if let background = block?.html?.box?.background {
            MarkdownStyle.htmlFill(background).setFill()
            rect.fill(using: .sourceOver)
        } else if block?.hasTableHeader == true {
            MarkdownStyle.surface.setFill()
            NSRect(x: rect.minX, y: 0, width: rect.width, height: first).fill(using: .sourceOver)
        }
        let backgrounds = block?.html?.cellBackgrounds
        for index in row(at: rect.minY)...row(at: rect.maxY) {
            let y = rows[index]
            let top = index == 0 ? 0 : rows[index - 1]
            if top > rect.maxY { break }
            if let cells = backgrounds?[index] {
                let row = CGRect(x: 0, y: top, width: width, height: y - top)
                for cell in cells {
                    let area = cellRect(column: cell.column, row: row)
                    guard area.intersects(rect) else { continue }
                    MarkdownStyle.htmlFill(cell.color).setFill()
                    area.fill(using: .sourceOver)
                }
            }
            MarkdownStyle.divider.setFill()
            NSRect(x: rect.minX, y: y - 1, width: rect.width, height: 1).fill(using: .sourceOver)
        }
    }
}

extension TableLayout.Line {
    func draw(_ run: CTLine, context: CGContext) {
        context.saveGState()
        context.translateBy(x: frame.minX, y: baseline)
        context.scaleBy(x: 1, y: -1)
        context.textMatrix = .identity
        context.textPosition = .zero
        CTLineDraw(run, context)
        context.restoreGState()
    }

    func paint(_ glyphs: CTLine, text: NSAttributedString, context: CGContext) {
        text.enumerateAttributes(in: range) { attrs, span, _ in
            if let color = attrs[.backgroundColor] as? NSColor {
                color.setFill()
                rect(for: span, glyphs: glyphs).fill(using: .sourceOver)
            }
            if attrs[.strikethroughStyle] != nil || attrs[.underlineStyle] != nil {
                let rect = rect(for: span, glyphs: glyphs)
                let y = attrs[.strikethroughStyle] != nil ? rect.midY : baseline + 2
                (attrs[.foregroundColor] as? NSColor ?? MarkdownStyle.ink).setFill()
                CGRect(x: rect.minX, y: y, width: rect.width, height: 1).fill(using: .sourceOver)
            }
        }
        draw(glyphs, context: context)
    }
}
