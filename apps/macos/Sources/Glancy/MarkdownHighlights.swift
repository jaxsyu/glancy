import AppKit
import ReaderCore

// Matches remain in reading order. Split them once per query on the search queue,
// since the body and each mounted attachment have distinct text containers.
struct MarkdownHighlights {
    var body: [NSRange] = []
    var embedded: [Int: [NSRange]] = [:]

    init(matches: [ReadingDocument.Hit] = [], in blocks: [Block] = []) {
        for hit in matches {
            let block = blocks[hit.block]
            if block.embedded {
                embedded[hit.block, default: []].append(hit.local)
            } else {
                body.append(NSRange(location: block.range.location + hit.local.location, length: hit.local.length))
            }
        }
    }
}

private let ordinary = MarkdownStyle.color(0xFFF0B0, 0x514520)
private let currentFill = MarkdownStyle.color(0xFFCA6B, 0xFFC56B)
private let ordinaryInk = MarkdownStyle.color(0x44340F, 0xFFEFB8)
private let currentInk = MarkdownStyle.color(0x3B2607, 0x302207)
private let markUnderline = MarkdownStyle.color(0x754700, 0x392200)
private let selectedUnderline = MarkdownStyle.color(0x754700, 0xFFD18A)
private let selectionFill = MarkdownStyle.color(0xB4D7FF, 0x315E8C)
private let selectionInk = MarkdownStyle.color(0x26272A, 0xF7F8FA)

// AppKit composites its inactive selection above drawBackground. Limit the
// non-interactive overlay to the visible text, including in very long documents.
final class MarkView: NSView {
    override var isFlipped: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }
    override func draw(_ dirtyRect: NSRect) {
        (superview as? LinkedText)?.drawHighlights(in: dirtyRect, includeSelection: true)
    }
}

extension LinkedText {
    func syncHighlights() {
        #if GLANCY_BENCH
        let timing = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.note("highlights", timing) }
        #endif
        if table != nil { setNeedsDisplay(visibleRect); return }
        guard !marks.isEmpty || (overlaysSelection && hasExplicitSelection) else {
            markView?.removeFromSuperview()
            markView = nil
            return
        }
        let visible = visibleRect
        guard !visible.isEmpty else { return }
        let overlay = markView ?? MarkView()
        if markView == nil {
            addSubview(overlay)
            overlay.wantsLayer = true
            overlay.layer?.zPosition = 1
            markView = overlay
        }
        if overlay.frame != visible {
            overlay.frame = visible
            overlay.bounds = visible
        }
        overlay.needsDisplay = true
    }

    func setHighlights(_ ranges: [NSRange], current: NSRange?) {
        guard !ranges.isEmpty || !marks.isEmpty else { return }
        marks = ranges
        currentMark = current
        syncHighlights()
    }

    func configureSelection() {
        selectedTextAttributes = [.backgroundColor: selectionFill, .foregroundColor: selectionInk]
    }

    // Look up the first intersecting hit without walking preceding pages or
    // requesting layout beyond the fragment/viewport being painted.
    private func forEachMark(in range: NSTextRange, _ visit: (NSTextRange, Bool) -> Void) {
        guard !marks.isEmpty, let manager = textLayoutManager?.textContentManager else { return }
        let origin = manager.documentRange.location
        let start = manager.offset(from: origin, to: range.location)
        let end = manager.offset(from: origin, to: range.endLocation)
        var low = 0, high = marks.count
        while low < high {
            let mid = (low + high) / 2
            if NSMaxRange(marks[mid]) <= start { low = mid + 1 } else { high = mid }
        }
        for mark in marks[low...] {
            if mark.location >= end { break }
            guard let a = manager.location(origin, offsetBy: max(start, mark.location)),
                  let b = manager.location(origin, offsetBy: min(end, NSMaxRange(mark))),
                  let span = NSTextRange(location: a, end: b) else { continue }
            visit(span, mark == currentMark)
        }
    }

    // An inactive NSTextView paints its own grey selection over the current
    // match when the search field owns focus. Reuse the existing glyphs in the
    // exact segment clip, leaving the native selection and text storage intact.
    func drawHighlights(in dirty: NSRect, includeSelection: Bool = false) {
        guard !marks.isEmpty || includeSelection, let layout = textLayoutManager,
              let viewport = layout.textViewportLayoutController.viewportRange,
              let context = NSGraphicsContext.current?.cgContext else { return }
        let origin = textContainerOrigin
        let contrast = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        let selection = includeSelection && hasExplicitSelection
            ? layout.textSelections.first?.textRanges.first?.intersection(viewport) : nil
        var underlines: [NSRect] = []
        var overlaps: [NSRect] = []
        func paint(_ span: NSTextRange, fill: NSColor, ink: NSColor, current: Bool = false, radius: CGFloat = 3) {
            if current && automaticSelection {
                // A native selection includes the trailing whitespace at a soft wrap.
                layout.enumerateTextSegments(in: span, type: .selection, options: .rangeNotRequired) { _, rect, _, _ in
                    let frame = rect.offsetBy(dx: origin.x, dy: origin.y)
                    self.markBackground(at: frame.midY).setFill()
                    frame.fill(using: .sourceOver)
                    return true
                }
            }
            layout.enumerateTextSegments(in: span, type: .standard, options: []) { range, rect, baseline, _ in
                var frame = rect.offsetBy(dx: origin.x, dy: origin.y)
                guard !frame.isEmpty, frame.intersects(dirty), let range,
                      let fragment = layout.textLayoutFragment(for: range.location) else { return true }
                context.saveGState()
                defer { context.restoreGState() }
                if radius > 0, let manager = layout.textContentManager, let storage = textStorage {
                    let offset = manager.offset(from: manager.documentRange.location, to: range.location)
                    if offset < storage.length, let font = storage.attribute(.font, at: offset, effectiveRange: nil) as? NSFont {
                        // TextKit puts surplus leading above the baseline. Fit the mark
                        // around the glyphs, reserving extra room below for the rule.
                        let padding = max(1.5, font.pointSize * 0.12)
                        let y = frame.minY + baseline
                        frame.origin.y = y - font.ascender - padding
                        frame.size.height = font.ascender - font.descender + 2 * padding + (current ? 1.5 : 0)
                    }
                }
                let path = NSBezierPath(roundedRect: frame, xRadius: radius, yRadius: radius)
                path.addClip()
                // The mark extends past TextKit's selection band. Cover its full
                // height, but only across the selected glyphs on this line.
                if radius > 0, let common = selection?.intersection(range), !common.isEmpty {
                    layout.enumerateTextSegments(in: common, type: .standard, options: .rangeNotRequired) { _, part, _, _ in
                        let band = NSRect(x: part.minX + origin.x, y: frame.minY,
                                          width: part.width, height: frame.height).intersection(frame)
                        if !band.isEmpty { overlaps.append(band) }
                        return true
                    }
                }
                fill.setFill()
                frame.fill(using: .sourceOver)
                context.beginTransparencyLayer(auxiliaryInfo: nil)
                // The line fragments already include the paragraph's horizontal
                // indent. Adding it twice paints neighbouring glyphs in lists.
                let point = NSPoint(x: origin.x, y: origin.y + fragment.layoutFragmentFrame.minY)
                fragment.draw(at: point, in: context)
                ink.setFill()
                frame.fill(using: .sourceIn)
                context.endTransparencyLayer()
                if current {
                    let thickness: CGFloat = contrast ? 2 : 1.5
                    underlines.append(NSRect(x: frame.minX, y: frame.maxY - thickness,
                                             width: frame.width, height: thickness))
                } else if contrast && radius > 0 {
                    ink.setStroke()
                    path.lineWidth = 2
                    path.stroke()
                }
                return true
            }
        }
        forEachMark(in: viewport) { span, current in
            paint(span, fill: current ? currentFill : ordinary, ink: current ? currentInk : ordinaryInk, current: current)
        }
        if let selection,
           let manager = layout.textContentManager, let storage = textStorage {
            selectionFill.setFill()
            for band in overlaps { band.fill(using: .sourceOver) }
            // A selection can span the whole document. Leave images, tables and
            // code attachments untouched, including the original bitmap colours.
            let start = manager.documentRange.location
            let visible = NSRange(location: manager.offset(from: start, to: selection.location),
                                  length: manager.offset(from: selection.location, to: selection.endLocation))
            storage.enumerateAttribute(.attachment, in: visible) { value, run, _ in
                guard value == nil, let a = manager.location(start, offsetBy: run.location),
                      let b = manager.location(a, offsetBy: run.length),
                      let span = NSTextRange(location: a, end: b) else { return }
                paint(span, fill: selectionFill, ink: selectionInk, radius: 0)
            }
        }
        for rect in underlines {
            markUnderline.setFill()
            rect.fill(using: .sourceOver)
            selectedUnderline.setFill()
            for part in overlaps where rect.intersects(part) {
                rect.intersection(part).fill(using: .sourceOver)
            }
        }
    }
}

extension BlockText {
    // Shape only lines in the dirty rows. Both the normal and pinned passes
    // share text, selection, link tracking and the same original UTF-16 ranges.
    func drawCells(in dirty: CGRect) {
        guard let table, let context = NSGraphicsContext.current?.cgContext else { return }
        let selected = hasExplicitSelection ? selectedRange() : NSRange(location: 0, length: 0)
        let strong = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
        let first = table.row(at: dirty.minY)
        var low = 0, high = marks.count
        while low < high {
            let mid = (low + high) / 2
            if NSMaxRange(marks[mid]) <= table.rows[first][0].range.location { low = mid + 1 } else { high = mid }
        }
        let text = table.text
        for r in first...table.row(at: dirty.maxY) {
            for cell in table.rows[r] {
                for line in cell.lines where line.range.length > 0 && line.frame.intersects(dirty) {
                    let glyphs = line.shape(in: text)
                    func draw(_ run: CTLine) {
                        context.saveGState()
                        context.translateBy(x: line.frame.minX, y: line.baseline)
                        context.scaleBy(x: 1, y: -1)
                        context.textMatrix = .identity
                        context.textPosition = .zero
                        CTLineDraw(run, context)
                        context.restoreGState()
                    }
                    text.enumerateAttributes(in: line.range) { attrs, span, _ in
                        if let color = attrs[.backgroundColor] as? NSColor {
                            color.setFill()
                            line.rect(for: span, glyphs: glyphs).fill(using: .sourceOver)
                        }
                        if attrs[.strikethroughStyle] != nil || attrs[.underlineStyle] != nil {
                            let rect = line.rect(for: span, glyphs: glyphs)
                            let y = attrs[.strikethroughStyle] != nil ? rect.midY : line.baseline + 2
                            (attrs[.foregroundColor] as? NSColor ?? MarkdownStyle.ink).setFill()
                            CGRect(x: rect.minX, y: y, width: rect.width, height: 1).fill(using: .sourceOver)
                        }
                    }
                    draw(glyphs)
                    func paint(_ rect: CGRect, fill: NSColor, ink: NSColor, radius: CGFloat) {
                        context.saveGState()
                        let path = NSBezierPath(roundedRect: rect, xRadius: radius, yRadius: radius)
                        path.addClip()
                        fill.setFill()
                        rect.fill(using: .sourceOver)
                        // Core Text also paints attributed backgrounds. Strip them
                        // on the clipped overlay, keeping colour emoji intact.
                        let marked = NSMutableAttributedString(attributedString: text.attributedSubstring(from: line.range))
                        let all = NSRange(location: 0, length: marked.length)
                        marked.removeAttribute(.backgroundColor, range: all)
                        marked.addAttribute(.foregroundColor, value: ink, range: all)
                        draw(CTLineCreateWithAttributedString(marked))
                        if strong && radius > 0 { ink.setStroke(); path.lineWidth = 2; path.stroke() }
                        context.restoreGState()
                    }
                    var underline: CGRect?
                    while low < marks.count && NSMaxRange(marks[low]) <= line.range.location { low += 1 }
                    for mark in marks[low...] {
                        if mark.location >= NSMaxRange(line.range) { break }
                        let current = mark == currentMark
                        let rect = line.rect(for: mark, glyphs: glyphs)
                        paint(rect, fill: current ? currentFill : ordinary, ink: current ? currentInk : ordinaryInk, radius: 3)
                        if current {
                            let thickness: CGFloat = strong ? 2 : 1.5
                            underline = CGRect(x: rect.minX, y: rect.maxY - thickness, width: rect.width, height: thickness)
                        }
                    }
                    let part = NSIntersectionRange(line.range, selected)
                    let selection = part.length > 0 ? line.rect(for: part, glyphs: glyphs) : CGRect.null
                    if !selection.isNull { paint(selection, fill: selectionFill, ink: selectionInk, radius: 0) }
                    if let underline {
                        markUnderline.setFill()
                        underline.fill(using: .sourceOver)
                        if underline.intersects(selection) {
                            selectedUnderline.setFill()
                            underline.intersection(selection).fill(using: .sourceOver)
                        }
                    }
                    if !table.imageFrames.isEmpty {
                        text.enumerateAttribute(.attachment, in: line.range) { item, span, _ in
                            guard let picture = item as? NSTextAttachment,
                                  let frame = table.imageFrames[span.location],
                                  let origin = self.textLayoutManager?.documentRange.location else { return }
                            let bitmap = picture.image(for: frame, attributes: [:], location: origin, textContainer: self.textContainer)
                            bitmap?.draw(in: frame, from: .zero, operation: .sourceOver, fraction: 1, respectFlipped: true, hints: nil)
                        }
                    }
                }
            }
        }
        linkLines.drawTable(table, in: dirty)
    }
}
