#if GLANCY_BENCH
import AppKit
import ReaderCore

extension MarkdownReader {
    /// Measure the mounted geometry without parsing a second copy of the sample.
    func tableInspection(_ request: String, pasteboard: NSPasteboard) -> [String: Any] {
        let parts = request.components(separatedBy: "~")
        guard parts.count > 1, let window = text.window, let model = text.model,
              let block = model.blocks.first(where: { $0.kind == .table && $0.text.contains(parts[1]) }),
              let item = attachment(block), let inner = item.content as? BlockText,
              let geometry = inner.table, let view = inner.enclosingScrollView else { return [:] }
        let source = block.text as NSString
        let first = source.range(of: parts[1])
        let last = source.range(of: parts.last!)
        let range = NSUnionRange(first, last)
        func point(_ rect: CGRect) -> CGPoint {
            let shift = rect.maxX <= item.pinnedWidth ? view.contentView.bounds.minX : 0
            return CGPoint(x: rect.midX + shift, y: rect.midY)
        }
        func event(_ kind: NSEvent.EventType, _ p: CGPoint) -> NSEvent {
            NSEvent.mouseEvent(with: kind, location: inner.convert(p, to: nil), modifierFlags: [],
                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                context: nil, eventNumber: 1, clickCount: 1, pressure: 1)!
        }
        let row = geometry.row(containing: range.location)
        let cells = geometry.rows[row]
        let lines = cells.flatMap(\.lines).filter { NSIntersectionRange($0.range, range).length > 0 }
        let frames = lines.map { $0.rect(for: range, glyphs: $0.shape(in: geometry.text)) }
        var result: [String: Any] = [
            "width": inner.frame.width, "height": view.frame.height, "edges": geometry.edges,
            "pin": item.pinnedWidth, "pan": view.contentView.bounds.minX, "clip": view.contentView.bounds.width,
            "visible": inner.visibleRect.height, "y": view.frame.minY - text.visibleRect.minY,
            "row": row, "rows": geometry.rowBottoms, "counts": cells.map { $0.lines.count },
            "lines": frames.map { [$0.minX, $0.minY, $0.width, $0.height] },
            "images": geometry.imageFrames.sorted { $0.key < $1.key }.map { [$0.value.minX, $0.value.minY, $0.value.width, $0.value.height] }
        ]
        if let rect = frames.first {
            result["screenY"] = inner.convert(rect, to: text).minY - text.visibleRect.minY
            let position = window.convertPoint(toScreen: inner.convert(point(rect), to: nil))
            result["accessible"] = inner.accessibilityFrame(for: range).contains(position)
                && inner.firstRect(forCharacterRange: range, actualRange: nil).contains(position)
                && NSLocationInRange(inner.accessibilityRange(for: position).location, range)
            let screen = inner.convert(rect, to: nil)
            result["window"] = [screen.minX, window.frame.height - screen.maxY, screen.width, screen.height]
        }
        switch parts[0] {
        case "drag":
            guard let a = frames.first, let b = frames.last else { break }
            let from = point(CGRect(x: a.minX, y: a.midY, width: 0.5, height: 0))
            let to = point(CGRect(x: b.maxX - 0.5, y: b.midY, width: 0.5, height: 0))
            NSApp.postEvent(event(.leftMouseUp, to), atStart: true)
            NSApp.postEvent(event(.leftMouseDragged, to), atStart: true)
            inner.mouseDown(with: event(.leftMouseDown, from))
        case "link", "retry", "image":
            var target = frames.first.map(point)
            if parts[0] != "link", let image = geometry.imageFrames.sorted(by: { $0.key < $1.key }).first?.value {
                target = point(image)
                if parts[0] == "retry" { target = CGPoint(x: image.minX + 95, y: image.maxY - 30) }
            }
            if let target {
                NSApp.postEvent(event(.leftMouseUp, target), atStart: true)
                inner.mouseDown(with: event(.leftMouseDown, target))
            }
        case "verify":
            var intact = inner.string.utf8.elementsEqual(block.text.utf8) && !inner.isEditable
                && abs(view.frame.height - (geometry.rowBottoms.last ?? 0)) < 0.01
            var bad: [String] = []
            for (r, row) in geometry.rows.enumerated() {
                let top: CGFloat = r == 0 ? 0 : geometry.rowBottoms[r - 1]
                var height = item.metrics.tableLine
                for (c, cell) in row.enumerated() {
                    let original = source.substring(with: cell.range).replacingOccurrences(of: "\u{2028}", with: "")
                    let joined = cell.lines.map { source.substring(with: $0.range) }.joined()
                    intact = intact && original.utf8.elementsEqual(joined.utf8)
                    let left = geometry.edges[c] + (c == 0 ? 18 : 12)
                    let right = geometry.edges[c + 1] - (c == row.count - 1 ? 19 : 12)
                    var y = top + 10
                    for line in cell.lines {
                        let rect = line.frame
                        let trailing = line.range.length > 0 ? CGFloat(CTLineGetTrailingWhitespaceWidth(line.shape(in: geometry.text))) : 0
                        let advance = right - left - rect.width
                        let shift = cell.alignment == .left ? 0 : max(0, advance) * (cell.alignment == .right ? 1 : 0.5)
                        if abs(rect.minX - left - shift) > 0.01 || rect.maxX - trailing > right + 0.5 ||
                              abs(rect.minY - y) > 0.01 || (line.range.length > 0 &&
                               source.rangeOfComposedCharacterSequences(for: line.range) != line.range) {
                            bad.append("\(r)/\(c) \(line.range) \(rect) \(left)...\(right)")
                        }
                        y = rect.maxY
                    }
                    height = max(height, y - top - 10)
                }
                intact = intact && abs(geometry.rowBottoms[r] - top - height - BlockLayout.rowSpace) < 0.01
            }
            result["intact"] = intact && bad.isEmpty
            result["bad"] = Array(bad.prefix(4))
        default: break
        }
        pasteboard.clearContents()
        inner.writeSelection(to: pasteboard)
        result["copy"] = pasteboard.string(forType: .string) ?? ""
        return result
    }
}
#endif
