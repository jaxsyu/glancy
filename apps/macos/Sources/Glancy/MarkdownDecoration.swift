import AppKit
import ReaderCore

private let rail = MarkdownStyle.color(0xC8CDD4, 0x686E78)
private let taskOutline = MarkdownStyle.color(0x7B818A, 0x9199A3)

private final class ReadingLine: NSView {
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

extension ReadingText {
    // TextKit puts the extra minimum-line-height space above the baseline.
    // Align decorations to the visual line, without moving glyphs or selection.
    private var leadingInset: CGFloat {
        let font = style.bodyFont
        return max(0, style.settings.lineHeight - font.ascender + font.descender) / 2
    }

    // Reuse laid-out fragments only. Never ask for layout outside the reading viewport.
    private func visibleBlocks(_ visit: (Block, NSTextLayoutFragment, Bool) -> Void) {
        guard let blocks = model?.blocks, let layout = textLayoutManager,
              let viewport = layout.textViewportLayoutController.viewportRange,
              let manager = layout.textContentManager else { return }
        let start = manager.documentRange.location
        let end = mathMap.source(manager.offset(from: start, to: viewport.endLocation))
        guard let first = model?.index(at: mathMap.source(manager.offset(from: start, to: viewport.location))) else { return }
        for index in first..<blocks.count {
            let block = blocks[index]
            if block.range.location >= end { break }
            guard !block.embedded, block.kind == .quote || !block.spans.isEmpty,
                  let location = manager.location(start, offsetBy: mathMap.display(block.range.location)),
                  let fragment = layout.textLayoutFragment(for: location),
                  fragment.state == .layoutAvailable else { continue }
            let continues = index + 1 < blocks.count && blocks[index + 1].kind == .quote && !blocks[index + 1].isRule
            visit(block, fragment, continues)
        }
    }

    private func markerFrame(_ block: Block, _ fragment: NSTextLayoutFragment) -> NSRect? {
        guard let item = block.list, !item.continuation, let line = fragment.textLineFragments.first,
              let style = textStorage?.attribute(.paragraphStyle, at: mathMap.display(block.range.location),
                                                 effectiveRange: nil) as? NSParagraphStyle else { return nil }
        let size = self.style.settings.bodySize
        let x = textContainerOrigin.x + style.headIndent
        let y = textContainerOrigin.y + fragment.layoutFragmentFrame.minY + line.typographicBounds.minY
        if item.checked != nil {
            let unit = size / 17
            return NSRect(x: x - 1.65 * size + 3 * unit, y: y + leadingInset + 7 * unit,
                          width: 15 * unit, height: 15 * unit)
        }
        guard item.depth > 0, !item.ordered else { return nil }
        let side = size * 0.34
        return NSRect(x: x - 0.8 * size, y: y + line.glyphOrigin.y - 0.5 * size, width: side, height: side)
    }

    func drawMarkdownDecorations(in dirty: NSRect) {
        guard let layout = textLayoutManager, let manager = layout.textContentManager else { return }
        let origin = textContainerOrigin
        let width = textContainer?.containerSize.width ?? 0
        // Let Core Animation composite the narrow rules. Drawing a single rail
        // into a large NSTextView can otherwise allocate a full backing surface.
        var remaining = Set(lines.keys)
        visibleBlocks { block, fragment, continues in
            let frame = fragment.layoutFragmentFrame.offsetBy(dx: origin.x, dy: origin.y)
            if block.kind == .quote, let last = fragment.textLineFragments.last {
                let height = continues ? frame.height : last.typographicBounds.maxY
                let bar = block.isRule ? NSRect(x: origin.x, y: frame.minY, width: width, height: 1)
                    : NSRect(x: origin.x, y: frame.minY + leadingInset, width: 3, height: height)
                let key = block.range.location
                remaining.remove(key)
                let line = lines[key] ?? ReadingLine()
                if line.superview == nil {
                    line.wantsLayer = true
                    addSubview(line)
                    lines[key] = line
                }
                if line.frame != bar { line.frame = bar }
                line.layer?.backgroundColor = (block.isRule ? MarkdownStyle.divider : rail).cgColor
            }
            guard frame.minY < dirty.maxY, frame.maxY > dirty.minY else { return }
            if let marker = markerFrame(block, fragment) {
                if let checked = block.list?.checked {
                    drawTask(in: marker, checked: checked)
                } else {
                    MarkdownStyle.secondary.setStroke()
                    NSBezierPath(ovalIn: marker).stroke()
                }
            }
            for (span, style) in block.spans {
                guard case .mono = style,
                      let from = manager.location(manager.documentRange.location,
                                                  offsetBy: mathMap.display(block.range.location + span.location)),
                      let to = manager.location(from, offsetBy: span.length),
                      let range = NSTextRange(location: from, end: to) else { continue }
                layout.enumerateTextSegments(in: range, type: .standard, options: .rangeNotRequired) {
                    _, rect, baseline, _ in
                    let font = self.style.inlineFont
                    // A preceding character's kern already contributes the leading inset.
                    let left = span.location == 0 || rect.minX == 0 ? rect.minX - 5 : rect.minX
                    let tag = NSRect(x: origin.x + left,
                                     y: origin.y + rect.minY + baseline - font.ascender - 2,
                                     width: rect.width + 5, height: font.ascender - font.descender + 4)
                    MarkdownStyle.inlineCode.setFill()
                    NSBezierPath(roundedRect: tag, xRadius: 4, yRadius: 4).fill()
                    return true
                }
            }
        }
        for key in remaining { lines.removeValue(forKey: key)?.removeFromSuperview() }
    }

    private func drawTask(in frame: NSRect, checked: Bool) {
        let box = NSBezierPath(roundedRect: frame.insetBy(dx: 0.675, dy: 0.675), xRadius: 4, yRadius: 4)
        box.lineWidth = 1.35
        taskOutline.setStroke()
        box.stroke()
        guard checked else { return }
        MarkdownStyle.surface.setFill()
        box.fill()
        let mark = NSBezierPath()
        mark.move(to: NSPoint(x: frame.minX + frame.width * 0.24, y: frame.midY))
        mark.line(to: NSPoint(x: frame.minX + frame.width * 0.43, y: frame.minY + frame.height * 0.7))
        mark.line(to: NSPoint(x: frame.minX + frame.width * 0.76, y: frame.minY + frame.height * 0.3))
        mark.lineWidth = 1.5
        mark.lineCapStyle = .round
        mark.lineJoinStyle = .round
        MarkdownStyle.secondary.setStroke()
        mark.stroke()
    }

    func accessibleTaskBoxes() -> [NSAccessibilityElement] {
        guard let window else { return [] }
        var visible: [Int: NSAccessibilityElement] = [:]
        var elements: [NSAccessibilityElement] = []
        visibleBlocks { block, fragment, _ in
            guard let checked = block.list?.checked, let frame = markerFrame(block, fragment),
                  visibleRect.intersects(frame) else { return }
            let offset = block.range.location
            let element = taskElements[offset] ?? NSAccessibilityElement()
            element.setAccessibilityParent(self)
            element.setAccessibilityRole(.checkBox)
            element.setAccessibilityEnabled(false)
            element.setAccessibilityLabel(checked ? "已完成，只读" : "未完成，只读")
            element.setAccessibilityValue(NSNumber(value: checked))
            element.setAccessibilityFrame(window.convertToScreen(convert(frame, to: nil)))
            visible[offset] = element
            elements.append(element)
        }
        taskElements = visible
        return elements
    }
}
