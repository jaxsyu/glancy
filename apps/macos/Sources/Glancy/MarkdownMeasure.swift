import AppKit
import ReaderCore

// The reader and Quick Look share the first estimate and bounded layout runs.
enum MarkdownMeasure {
    static let sampleLimit = 512
    static let batchBytes = 4096

    // The reader already counted embedded blocks. A stratum's representative
    // may give them too much or too little weight. Use the two capped means
    // to correct just that difference, without another pass over the document.
    private struct SampleMix {
        var weight = 0
        var items: CGFloat = 0
        var text: CGFloat = 0

        mutating func add(_ value: CGFloat, embedded: Bool, count: Int) {
            if embedded {
                weight += count
                items += CGFloat(count) * value
            } else {
                text += CGFloat(count) * value
            }
        }

        func correction(embedded: Int, total: Int) -> CGFloat {
            guard weight > 0, weight < total else { return 0 }
            let difference = items / CGFloat(weight) - text / CGFloat(total - weight)
            return CGFloat(embedded - weight) * difference
        }
    }

    // Limit the cost of the initial estimate, not the length of the document.
    // Sample one block per stratum. Never replicate a single unusually tall
    // attachment or paragraph at every unsampled position.
    static func estimate(_ blocks: [Block], embeddedCount: Int, storage: NSAttributedString, map: MathProjection,
                         bodySize: CGFloat, images: [Int: Illustration], width: CGFloat, viewportHeight: CGFloat,
                         recordStart: ((CGFloat) -> Void)? = nil) -> CGFloat? {
        guard !blocks.isEmpty, width > 0 else { return nil }
        var height: CGFloat = 0
        var remainingBytes = 64 * 1024
        let samples = min(sampleLimit, blocks.count)
        let mixed = samples < blocks.count && embeddedCount > 0 && embeddedCount < blocks.count
        var content = SampleMix(), gaps = SampleMix()
        for i in 0..<samples {
            // A sampled stratum cannot locate an individual block.
            if samples == blocks.count { recordStart?(height) }
            let lower = i * blocks.count / samples
            let count = (i + 1) * blocks.count / samples - lower
            // A fixed cycle can miss every listing in a repeating document.
            // i + 2i(i + 1) permutes the power-of-two slots, keeping both ends.
            let slot = i * (2 * i + 3) % sampleLimit
            let position = mixed ? slot * count / samples : i % count
            let index = lower + position
            let block = blocks[index]
            let offset = block.range.location
            // MarkdownStyle charges the margin before a listing or table
            // to the preceding paragraph. Hidden samples contribute zero.
            let precedesItem = mixed && index + 1 < blocks.count && blocks[index + 1].embedded
            if map.isHidden(offset) {
                if mixed {
                    content.add(0, embedded: block.embedded, count: count)
                    gaps.add(0, embedded: precedesItem, count: count)
                }
                continue
            }
            let display = map.display(offset)
            guard display < storage.length else { return nil }
            let before = height
            let attrs = storage.attributes(at: display, effectiveRange: nil)
            guard let style = attrs[.paragraphStyle] as? NSParagraphStyle else { return nil }
            height += style.paragraphSpacing + style.paragraphSpacingBefore
            if let item = attrs[.attachment] as? BlockAttachment {
                if block.kind == .table && item.metrics.table?.viewport != width {
                    let rows = item.tableRows
                    let area = max(width / 2, width - CGFloat(block.alignments.count) * 24)
                    let lines = max(CGFloat(rows), ceil(CGFloat(block.text.utf8.count) * item.metrics.tableSize / (2 * area)))
                    height += item.metrics.tableLine * lines + CGFloat(rows) * BlockLayout.rowSpace
                } else {
                    height += item.blockHeight
                }
            } else if let picture = images[offset], block.range.length == 1 {
                // Local thumbnails start decoding with the document. Only
                // the transient estimate uses a landscape aspect if neither
                // the intrinsic nor an author-specified height is known.
                if picture.loading, block.spans.contains(where: {
                    if case .image(.local, _, _) = $0.1 { return true }
                    return false
                }) {
                    let w = min(width, CGFloat(picture.options.width ?? Int(width)))
                    height += min(width, picture.options.height.map { CGFloat($0) } ?? w / 2)
                } else {
                    height += picture.tableSize(width: width).height
                }
            } else {
                // A half em for Latin, one em for CJK. TextKit will resolve
                // run-specific advances, line breaks and actual ascenders.
                let size = (attrs[.font] as? NSFont)?.pointSize ?? bodySize
                let bytes = block.text.utf8.count
                let units = CGFloat(bytes + block.range.length) / 4
                let line = block.isRule ? 1 : max(style.minimumLineHeight, size)
                let area = max(size, width - style.headIndent + min(0, style.tailIndent))
                // Literal multiline text has full paragraph gaps and rounds
                // up at each newline. Bound the scan independently of file size.
                if bytes > 0, bytes <= remainingBytes, units * size > area {
                    remainingBytes -= bytes
                    let ratio = units * size / (area * CGFloat(bytes))
                    var length = 0
                    for byte in block.text.utf8 {
                        if byte == 10 {
                            height += line * max(1, ceil(CGFloat(length) * ratio)) + style.paragraphSpacing
                            length = 0
                        } else { length += 1 }
                    }
                    height += line * max(1, ceil(CGFloat(length) * ratio))
                } else {
                    height += line * max(1, ceil(units * size / area))
                }
            }
            let capped = min(height - before, max(bodySize, viewportHeight))
            height += CGFloat(count - 1) * capped
            if mixed {
                let gap = min(capped, style.paragraphSpacing)
                content.add(capped - gap, embedded: block.embedded, count: count)
                gaps.add(gap, embedded: precedesItem, count: count)
            }
        }
        if mixed {
            let preceded = embeddedCount - (blocks[0].embedded ? 1 : 0)
            height += content.correction(embedded: embeddedCount, total: blocks.count)
            height += gaps.correction(embedded: preceded, total: blocks.count)
        }
        return height
    }

    // Return the exclusive upper bound. An oversized block remains under
    // viewport control. The next batch can still prepare its neighbours.
    static func batchEnd(_ blocks: [Block], from first: Int, through index: Int?) -> Int {
        let block = blocks[first]
        var bytes = block.text.utf8.count
        guard bytes <= batchBytes else { return first }
        var end = first + 1
        while end < blocks.count, end - first < 8,
              index.map({ end <= $0 }) ?? (!block.embedded && !blocks[end].embedded),
              bytes + blocks[end].text.utf8.count <= batchBytes {
            bytes += blocks[end].text.utf8.count
            end += 1
        }
        return end
    }
}
