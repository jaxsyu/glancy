import AppKit

// NSTextView owns link handling. Only the underline needs custom metrics.
final class MarkdownLinkLines: NSObject {
    private struct Segment {
        let link: NSRange
        let frame: NSRect
        let underline: CGFloat
    }

    private weak var text: LinkedText?
    private var area: NSTrackingArea?
    private var segments: [Segment] = []
    private var hovered: NSRange?
    private var focused: NSRange?
    var pinnedColumn: (() -> (NSView, CGFloat)?)?

    init(_ text: LinkedText) { self.text = text }

    private func keyboardLink(in text: LinkedText) -> NSRange? {
        guard text.window?.firstResponder === text, text.window?.isKeyWindow == true else { return nil }
        let selection = text.selectedRange()
        return segments.first {
            selection == $0.link || (selection.length == 0 && NSLocationInRange(selection.location, $0.link))
        }?.link
    }

    private func invalidate(_ old: NSRange?, _ new: NSRange?) {
        guard old != new else { return }
        let pin = pinnedColumn?()
        for segment in segments where segment.link == old || segment.link == new {
            let dirty = segment.frame.insetBy(dx: 0, dy: -3)
            text?.setNeedsDisplay(dirty)
            if let (overlay, width) = pin, segment.frame.minX < width { overlay.setNeedsDisplay(dirty) }
        }
    }

    private func link(at point: NSPoint, in text: LinkedText) -> NSRange? {
        var local = text.convert(point, from: nil)
        guard text.visibleRect.contains(local) else { return nil }
        if let (overlay, width) = pinnedColumn?(), width > 0 {
            let pinned = overlay.convert(point, from: nil)
            if pinned.x < width { local = pinned }
        }
        return segments.first { $0.frame.contains(local) }?.link
    }

    func updateFocus() {
        guard let text, !segments.isEmpty else { return }
        let link = keyboardLink(in: text)
        invalidate(focused, link)
        focused = link
    }

    @objc(mouseEntered:) func mouseEntered(with event: NSEvent) { mouseMoved(with: event) }
    @objc(mouseExited:) func mouseExited(with event: NSEvent) {
        invalidate(hovered, nil)
        hovered = nil
    }

    @objc(mouseMoved:) func mouseMoved(with event: NSEvent) {
        guard let text else { return }
        let target = link(at: event.locationInWindow, in: text)
        invalidate(hovered, target)
        hovered = target
    }

    func draw(in dirty: NSRect, drawing: NSTextRange? = nil) {
        guard let text, let storage = text.textStorage, let layout = text.textLayoutManager,
              let content = layout.textContentManager, let viewport = drawing ?? layout.textViewportLayoutController.viewportRange
        else { return }
        let start = content.documentRange.location
        let lower = content.offset(from: start, to: viewport.location)
        let upper = content.offset(from: start, to: viewport.endLocation)
        guard lower >= 0, lower <= upper, upper <= storage.length else { return }
        let span = NSRange(location: lower, length: upper - lower)
        let origin = text.textContainerOrigin
        let visible = text.visibleRect.union(dirty)
        segments.removeAll(keepingCapacity: true)
        storage.enumerateAttribute(.link, in: span) { value, range, _ in
            guard value != nil, storage.attribute(.attachment, at: range.location, effectiveRange: nil) == nil,
                  let first = content.location(start, offsetBy: range.location),
                  let end = content.location(first, offsetBy: range.length),
                  let link = NSTextRange(location: first, end: end) else { return }
            let font = storage.attribute(.font, at: range.location, effectiveRange: nil) as? NSFont
            let offset = (font?.pointSize ?? ReadingPreferences.Layout().bodySize) * 0.19
            layout.enumerateTextSegments(in: link, type: .standard, options: .rangeNotRequired) { _, rect, baseline, _ in
                let frame = rect.offsetBy(dx: origin.x, dy: origin.y)
                if frame.maxY > visible.minY && frame.minY < visible.maxY {
                    self.segments.append(Segment(link: range, frame: frame, underline: frame.minY + baseline + offset))
                }
                return true
            }
        }

        stroke(in: dirty, text: text, storage: storage)
    }

    func drawTable(_ table: TableLayout, in dirty: CGRect) {
        guard let text, let storage = text.textStorage else { return }
        let visible = text.visibleRect.union(dirty)
        segments.removeAll(keepingCapacity: true)
        for row in table.rows[table.row(at: visible.minY)...table.row(at: visible.maxY)] {
            for cell in row {
                storage.enumerateAttribute(.link, in: cell.range) { value, range, _ in
                    guard value != nil, table.imageFrames[range.location] == nil else { return }
                    let font = storage.attribute(.font, at: range.location, effectiveRange: nil) as? NSFont
                    for line in cell.lines where NSIntersectionRange(line.range, range).length > 0 {
                        let frame = line.rect(for: range, glyphs: line.shape(in: table.text))
                        self.segments.append(Segment(link: range, frame: frame,
                            underline: line.baseline + (font?.pointSize ?? 14) * 0.19))
                    }
                }
            }
        }
        stroke(in: dirty, text: text, storage: storage)
    }

    private func stroke(in dirty: CGRect, text: LinkedText, storage: NSTextStorage) {
        // At most one tracking area, regardless of how many links the page contains.
        if segments.isEmpty {
            if let area { text.removeTrackingArea(area); self.area = nil }
            hovered = nil
            focused = nil
            return
        }
        if area == nil {
            let options: NSTrackingArea.Options = [.inVisibleRect, .activeInKeyWindow, .mouseEnteredAndExited, .mouseMoved]
            let tracker = NSTrackingArea(rect: .zero, options: options, owner: self, userInfo: nil)
            text.addTrackingArea(tracker)
            area = tracker
        }
        if let window = text.window, window.isKeyWindow {
            hovered = link(at: window.mouseLocationOutsideOfEventStream, in: text)
        } else { hovered = nil }
        focused = keyboardLink(in: text)
        for segment in segments where segment.frame.insetBy(dx: 0, dy: -3).intersects(dirty) {
            let active = segment.link == hovered || segment.link == focused
            let height: CGFloat = active ? 1.5 : 1
            let color = storage.attribute(.foregroundColor, at: segment.link.location, effectiveRange: nil) as? NSColor
            (color ?? MarkdownStyle.link).withAlphaComponent(active ? 1 : 0.58).setFill()
            NSRect(x: segment.frame.minX, y: segment.underline - height / 2,
                   width: segment.frame.width, height: height).fill(using: .sourceOver)
        }
    }
}
