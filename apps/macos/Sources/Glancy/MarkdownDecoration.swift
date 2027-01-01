import AppKit
import ReaderCore

private let rail = MarkdownStyle.color(0xC8CDD4, 0x686E78)
private let taskOutline = MarkdownStyle.color(0x7B818A, 0x9199A3)

private final class ReadingLine: NSView {
    var fill = rail
    override var wantsUpdateLayer: Bool { true }
    override func updateLayer() { layer?.backgroundColor = fill.cgColor }
    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        needsDisplay = true
    }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
}

extension ReadingText {
    // TextKit puts the extra minimum-line-height space above the baseline.
    // Align decorations to the visual line, without moving glyphs or selection.
    private var leadingInset: CGFloat {
        let font = style.bodyFont
        return max(0, style.settings.lineHeight - font.ascender + font.descender) / 2
    }

    // AppKit can refresh the backing store beyond the viewport. A cached
    // return will reuse those pixels without invoking drawBackground again.
    // Extend only through existing layout intersecting the requested band.
    func decorationRange(in dirty: NSRect) -> NSTextRange? {
        guard let layout = textLayoutManager,
              let viewport = layout.textViewportLayoutController.viewportRange, !viewport.isEmpty else { return nil }
        let visible = visibleRect
        guard dirty.minY < visible.minY || dirty.maxY > visible.maxY else { return viewport }
        let origin = textContainerOrigin.y
        var start = viewport.location, end = viewport.endLocation
        if dirty.minY < visible.minY {
            layout.enumerateTextLayoutFragments(from: start, options: .reverse) { fragment in
                guard fragment.state == .layoutAvailable else { return false }
                start = fragment.rangeInElement.location
                return fragment.layoutFragmentFrame.minY + origin > dirty.minY
            }
        }
        if dirty.maxY > visible.maxY {
            layout.enumerateTextLayoutFragments(from: end, options: []) { fragment in
                guard fragment.state == .layoutAvailable else { return false }
                end = fragment.rangeInElement.endLocation
                return fragment.layoutFragmentFrame.maxY + origin < dirty.maxY
            }
        }
        return NSTextRange(location: start, end: end)
    }

    // Reuse laid-out fragments only. Never ask for layout outside the reading viewport.
    @discardableResult
    private func visibleBlocks(linesOnly: Bool = false, drawing: NSTextRange? = nil,
                               _ visit: (Block, NSTextLayoutFragment, Bool) -> Void) -> Range<Int>? {
        guard let model, let layout = textLayoutManager,
              let viewport = drawing ?? layout.textViewportLayoutController.viewportRange, !viewport.isEmpty,
              let manager = layout.textContentManager else { return nil }
        let start = manager.documentRange.location
        let lower = mathMap.source(manager.offset(from: start, to: viewport.location))
        let end = mathMap.source(manager.offset(from: start, to: viewport.endLocation))
        guard lower >= 0, lower < end, let first = model.index(at: lower) else { return nil }
        let blocks = model.blocks
        var index = first
        while index < blocks.count {
            let block = blocks[index]
            let offset = block.range.location
            if offset >= end { break }
            if mathMap.isHidden(offset) {
                // Jump past the whole fold, including any nested disclosures.
                index = max(index + 1, model.index(at: mathMap.source(mathMap.display(offset))) ?? blocks.count)
                continue
            }
            index += 1
            guard linesOnly ? block.kind == .quote : block.html?.box != nil || (!block.embedded && !block.spans.isEmpty),
                  let location = manager.location(start, offsetBy: mathMap.display(offset)),
                  let fragment = layout.textLayoutFragment(for: location),
                  fragment.state == .layoutAvailable else { continue }
            let continues = linesOnly && index < blocks.count && blocks[index].kind == .quote
                && !blocks[index].isRule && !blocks[index].startsQuote && !mathMap.isHidden(blocks[index].range.location)
            visit(block, fragment, continues)
        }
        return blocks[first].range.location..<end
    }

    // These narrow layers scroll independently of AppKit's cached text pixels.
    // Missing layout is not evidence that a previously mounted line went away.
    func syncLines() {
        guard hasLines, let width = textContainer?.containerSize.width, width > 0, !visibleRect.isEmpty else { return }
        let origin = textContainerOrigin
        let visible = visibleRect
        let range = visibleBlocks(linesOnly: true) { block, fragment, continues in
            guard let last = fragment.textLineFragments.last else { return }
            let frame = fragment.layoutFragmentFrame.offsetBy(dx: origin.x, dy: origin.y)
            let height = continues ? frame.height : last.typographicBounds.maxY
            let bar = block.isRule ? NSRect(x: origin.x, y: frame.minY, width: width, height: 1)
                : NSRect(x: origin.x, y: frame.minY + leadingInset, width: 3, height: height)
            let key = block.range.location
            guard bar.intersects(visible) else {
                lines.removeValue(forKey: key)?.removeFromSuperview()
                return
            }
            if let line = lines[key] {
                if line.frame != bar { line.frame = bar }
            } else {
                let line = ReadingLine(frame: bar)
                line.fill = block.isRule ? MarkdownStyle.divider : rail
                line.wantsLayer = true
                addSubview(line)
                lines[key] = line
            }
        }
        guard let range else { return }
        for (offset, line) in lines where !range.contains(offset) || mathMap.isHidden(offset) {
            line.removeFromSuperview()
            lines[offset] = nil
        }
    }

    func markerFrame(_ block: Block, _ fragment: NSTextLayoutFragment) -> NSRect? {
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

    func drawMarkdownDecorations(in dirty: NSRect, drawing: NSTextRange?) {
        guard let layout = textLayoutManager, let manager = layout.textContentManager else { return }
        let origin = textContainerOrigin
        let width = textContainer?.containerSize.width ?? 0
        visibleBlocks(drawing: drawing) { block, fragment, _ in
            let frame = fragment.layoutFragmentFrame.offsetBy(dx: origin.x, dy: origin.y)
            if let html = block.html, let box = html.box, let line = fragment.textLineFragments.last {
                let end = frame.minY + line.typographicBounds.maxY
                let p = textStorage?.attribute(.paragraphStyle, at: mathMap.display(block.range.location),
                                               effectiveRange: nil) as? NSParagraphStyle
                let top = frame.minY - (html.first ? CGFloat(box.padding) : 0)
                let bottom = end + (html.last ? CGFloat(box.padding) : p?.paragraphSpacing ?? 0)
                let rect = NSRect(x: origin.x + CGFloat(box.sideMargin), y: top,
                                  width: width - 2 * CGFloat(box.sideMargin), height: bottom - top)
                if rect.intersects(dirty) { drawBox(box, in: rect, first: html.first, last: html.last) }
            }
            guard frame.minY < dirty.maxY, frame.maxY > dirty.minY else { return }
            #if !GLANCY_PREVIEW
            if let marker = markerFrame(block, fragment) { Self.drawMarker(in: marker, checked: block.list?.checked) }
            #endif
            for (span, style) in block.spans {
                let fill: NSColor
                var key = false
                var padded = false
                switch style {
                case .key: key = true; padded = true; fill = MarkdownStyle.surface
                case .mono: padded = true; fill = MarkdownStyle.inlineCode
                case .mark: fill = MarkdownStyle.mark
                case .background(let rgb): fill = MarkdownStyle.htmlFill(rgb)
                default: continue
                }
                let display = mathMap.display(NSRange(location: block.range.location + span.location, length: span.length))
                guard display.length > 0,
                      let from = manager.location(manager.documentRange.location, offsetBy: display.location),
                      let to = manager.location(from, offsetBy: display.length),
                      let range = NSTextRange(location: from, end: to) else { continue }
                let font = textStorage?.attribute(.font, at: display.location, effectiveRange: nil) as? NSFont ?? self.style.bodyFont
                layout.enumerateTextSegments(in: range, type: .standard, options: .rangeNotRequired) {
                    _, rect, baseline, _ in
                    let pad: CGFloat = padded ? 5 : 1
                    let left = padded && (span.location == 0 || rect.minX == 0) ? rect.minX - pad : rect.minX
                    let tag = NSRect(x: origin.x + left, y: origin.y + rect.minY + baseline - font.ascender - 2,
                                     width: rect.width + pad, height: font.ascender - font.descender + 4)
                    #if GLANCY_PREVIEW
                    if tag.intersects(dirty) {
                        backgrounds?.add(tag, fill: fill, radius: 4, stroke: key ? rail : nil, width: key ? 1 : 0)
                    }
                    #else
                    let path = NSBezierPath(roundedRect: tag, xRadius: 4, yRadius: 4)
                    fill.setFill()
                    path.fill()
                    if key {
                        rail.setStroke()
                        path.lineWidth = 1
                        path.stroke()
                    }
                    #endif
                    return true
                }
            }
        }
    }

    // Join adjacent fragments with straight sides. A container need not have
    // both ends laid out, even when it spans many screens.
    private func drawBox(_ box: HTMLStyle, in rect: NSRect, first: Bool, last: Bool) {
        guard !rect.isEmpty else { return }
        #if GLANCY_PREVIEW
        backgrounds?.add(rect, fill: box.background.map(MarkdownStyle.htmlFill), radius: CGFloat(box.radius),
                         stroke: box.borderColor.map { MarkdownStyle.color($0, 0x8B909B) },
                         width: CGFloat(box.border), first: first, last: last)
        #else
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        NSBezierPath(rect: rect).addClip()
        let stroke = CGFloat(box.border)
        let r = CGFloat(box.radius)
        var area = rect.insetBy(dx: stroke / 2, dy: stroke / 2)
        if !first { area.origin.y -= r + stroke; area.size.height += r + stroke }
        if !last { area.size.height += r + stroke }
        let path = NSBezierPath(roundedRect: area, xRadius: r, yRadius: r)
        if let color = box.background {
            MarkdownStyle.htmlFill(color).setFill()
            path.fill()
        }
        if stroke > 0, let color = box.borderColor {
            MarkdownStyle.color(color, 0x8B909B).setStroke()
            path.lineWidth = stroke
            path.stroke()
        }
        #endif
    }

    static func drawMarker(in frame: NSRect, checked: Bool?) {
        guard let checked else {
            MarkdownStyle.secondary.setStroke()
            NSBezierPath(ovalIn: frame).stroke()
            return
        }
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
            element.setAccessibilityLabel(checked ? L10n.text("task.checked") : L10n.text("task.unchecked"))
            element.setAccessibilityValue(NSNumber(value: checked))
            element.setAccessibilityFrame(window.convertToScreen(convert(frame, to: nil)))
            visible[offset] = element
            elements.append(element)
        }
        taskElements = visible
        return elements
    }
}
