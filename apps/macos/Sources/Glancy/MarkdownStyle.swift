import AppKit
import CoreText
import ReaderCore

struct MarkdownStyle {
    typealias Attributes = [NSAttributedString.Key: Any]

    func sideMargin(windowWidth: CGFloat) -> CGFloat { windowWidth < 460 ? 21 : 27 }

    func columnWidth(available: CGFloat, windowWidth: CGFloat) -> CGFloat {
        let margin = sideMargin(windowWidth: windowWidth)
        return min(CGFloat(settings.width), max(0, available - 2 * margin))
    }

    static func rgb(_ value: Int) -> NSColor {
        NSColor(srgbRed: CGFloat(value >> 16) / 255, green: CGFloat(value >> 8 & 255) / 255,
                blue: CGFloat(value & 255) / 255, alpha: 1)
    }

    static let paper = NSColor(name: nil) { appearance in
        rgb(appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? 0x202123 : 0xFFFFFF)
    }
    static let ink = NSColor(name: nil) { appearance in
        switch appearance.bestMatch(from: [.aqua, .darkAqua, .accessibilityHighContrastAqua,
                                           .accessibilityHighContrastDarkAqua]) ?? .aqua {
        case .accessibilityHighContrastAqua: return rgb(0x101114)
        case .accessibilityHighContrastDarkAqua: return rgb(0xF8F8FA)
        case .darkAqua: return rgb(0xE3E4E7)
        default: return rgb(0x26272A)
        }
    }

    // Let Core Text shape mixed runs without inserting spaces or splitting UTF-16 ranges.
    let settings: ReadingPreferences.Layout
    let bodyFont: NSFont
    let inlineFont: NSFont

    init(_ settings: ReadingPreferences.Layout) {
        self.settings = settings
        let size = settings.bodySize
        let system = NSFont.systemFont(ofSize: size)
        let latin = settings.font == .system ? system : NSFont(name: "Georgia", size: size) ?? system
        let song = settings.font == .song ? NSFont(name: "Songti SC", size: size)
            ?? NSFont(name: "STSongti-SC-Regular", size: size) : nil
        let chinese = song ?? NSFont(name: "PingFangSC-Regular", size: size) ?? system
        let descriptor = latin.fontDescriptor.addingAttributes([.cascadeList: [chinese.fontDescriptor]])
        bodyFont = NSFont(descriptor: descriptor, size: size) ?? latin
        inlineFont = .monospacedSystemFont(ofSize: 0.89 * size, weight: .regular)
    }

    struct Target {
        let offset: Int
        let cell: Int?
        let width: Int
    }

    struct Content {
        let settings: ReadingPreferences.Layout
        let text: NSAttributedString
        let math: [MathRun]
        let inlineImages: [Int: Illustration]
        let references: [(offset: Int, relative: String)]
        let targets: [String: [Target]]
        let remote: [String: [Target]]
        let remoteOrder: [(String, Target)]
    }

    func render(_ document: ReadingDocument, task: Operation) throws -> Content {
        var references: [(offset: Int, relative: String)] = []
        var targets: [String: [Target]] = [:]
        var remote: [String: [Target]] = [:]
        var remoteOrder: [(String, Target)] = []
        func image(_ source: ImageSource, alt: String, options: ImageOptions, at target: Target, standalone: Bool = false) -> Illustration {
            let result: Result<NSImage, ImageFailure>?
            switch source {
            case .remote(let address):
                if ImageEndpoint.validURL(address) {
                    remoteOrder.append((address, target))
                    remote[address, default: []].append(target)
                    result = nil
                } else {
                    result = .failure(.remote)
                }
            case .invalid: result = .failure(.invalid)
            case .local(let relative):
                // Even canonicalization and link resolution can block on disk.
                references.append((target.offset, relative))
                targets[relative, default: []].append(target)
                result = nil
            }
            return Illustration(result, alt: alt, options: options, inTable: target.cell != nil, standalone: standalone)
        }

        var math: [MathRun] = []
        var inlineImages: [Int: Illustration] = [:]
        let output = NSMutableAttributedString()
        // Most long documents reuse the same unstyled paragraph attributes.
        let body = attributes(for: .paragraph, gap: settings.paragraphGap)
        for (index, block) in document.blocks.enumerated() {
            if task.isCancelled { throw CancellationError() }
            let gap = index + 1 < document.blocks.count ? spacing(block, document.blocks[index + 1]) : 0
            let attrs = block.kind == .paragraph && block.html == nil && gap == settings.paragraphGap
                ? body : attributes(for: block, gap: gap)
            lazy var original = block.text as NSString
            func addMath(_ formula: Block.Formula, display: Bool) {
                guard formula.range.length <= MathRequest.maxBytes + 4 else { return }
                let tex = formula.source(in: original)
                guard tex.utf8.count <= MathRequest.maxBytes,
                      !tex.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
                let range = display ? block.range : NSRange(location: block.range.location + formula.range.location,
                                                             length: formula.range.length)
                math.append(MathRun(block: index, range: range, request: MathRequest(tex: tex, display: display)))
            }
            if let formula = block.displayMath { addMath(formula, display: true) }
            for formula in block.inlineMath { addMath(formula, display: false) }
            if block.embedded {
                var images: [Int: Illustration] = [:]
                for (range, style) in block.spans {
                    guard case let .image(source, alt, options) = style else { continue }
                    if task.isCancelled { throw CancellationError() }
                    let target = Target(offset: block.range.location, cell: range.location,
                                        width: min(options.width ?? 288, 288))
                    images[range.location] = image(source, alt: alt, options: options, at: target)
                }
                let line = NSMutableAttributedString(string: "\u{fffc}\n", attributes: attrs)
                line.addAttribute(.attachment, value: BlockAttachment(block, images: images, size: settings.bodySize),
                                  range: NSRange(location: 0, length: 1))
                output.append(line)
                continue
            }
            let line = NSMutableAttributedString(string: block.text + "\n", attributes: attrs)
            styleSpans(block, line: line, attrs: attrs)
            for (range, span) in block.spans {
                guard case let .image(source, alt, options) = span else { continue }
                if task.isCancelled { throw CancellationError() }
                let offset = block.range.location + range.location
                let target = Target(offset: offset, cell: nil, width: min(options.width ?? settings.width, settings.width))
                let item = image(source, alt: alt, options: options, at: target, standalone: block.range.length == 1)
                inlineImages[offset] = item
                line.addAttribute(.attachment, value: item.attachment, range: range)
                line.addAttribute(.toolTip, value: item.label, range: range)
            }
            output.append(line)
        }
        return Content(settings: settings, text: output, math: math, inlineImages: inlineImages,
                       references: references, targets: targets, remote: remote, remoteOrder: remoteOrder)
    }

    func styleSpans(_ block: Block, line: NSMutableAttributedString, attrs: Attributes) {
        var hasColors = block.html?.box?.background != nil || block.html?.cellBackgrounds.isEmpty == false
        for (range, style) in block.spans {
            switch style {
            case .strikethrough:
                line.addAttributes([.strikethroughStyle: NSUnderlineStyle.single.rawValue,
                                    .foregroundColor: Self.secondary], range: range)
            case .listMarker: break
            case .underline:
                line.addAttribute(.underlineStyle, value: NSUnderlineStyle.single.rawValue, range: range)
            case .color(let rgb):
                hasColors = true
                line.addAttribute(.foregroundColor, value: Self.rgb(rgb), range: range)
            case .mark, .background:
                if case .background = style { hasColors = true }
                // Body fills are drawn below native selections, outside the
                // glyph fragment reused by the highlighter.
                if block.kind == .table {
                    let fill: NSColor
                    if case .background(let rgb) = style { fill = Self.htmlFill(rgb) }
                    else { fill = Self.mark }
                    line.addAttribute(.backgroundColor, value: fill, range: range)
                }
            case .small, .subscriptText, .superscriptText:
                let shift: CGFloat
                switch style {
                case .subscriptText: shift = -0.16
                case .superscriptText: shift = 0.36
                default: shift = 0
                }
                line.enumerateAttribute(.font, in: range) { value, run, _ in
                    guard let font = value as? NSFont else { return }
                    let size = max(9, font.pointSize * (shift == 0 ? 0.84 : 0.74))
                    if let small = NSFont(descriptor: font.fontDescriptor, size: size) {
                        line.addAttribute(.font, value: small, range: run)
                    }
                    if shift != 0 { line.addAttribute(.baselineOffset, value: shift * font.pointSize, range: run) }
                }
            case .bold:
                if block.html != nil {
                    line.enumerateAttribute(.font, in: range) { value, run, _ in
                        guard let font = value as? NSFont else { return }
                        let traits = font.fontDescriptor.symbolicTraits.union(.bold)
                        let bold = NSFont(descriptor: font.fontDescriptor.withSymbolicTraits(traits), size: font.pointSize)
                            ?? NSFont.systemFont(ofSize: font.pointSize, weight: .semibold)
                        // Changing traits via NSFontDescriptor drops a fallback CJK slant.
                        var matrix = CTFontGetMatrix(font)
                        if matrix.c != 0 {
                            let slanted = CTFontCreateCopyWithAttributes(bold, font.pointSize, &matrix, nil)
                            line.addAttribute(.font, value: slanted, range: run)
                        } else {
                            line.addAttribute(.font, value: bold, range: run)
                        }
                    }
                    continue
                }
                let font = attrs[.font] as? NSFont ?? bodyFont
                let bold = font == bodyFont && settings.font != .system
                    ? NSFont(descriptor: font.fontDescriptor.withSymbolicTraits(.bold), size: font.pointSize) ?? font
                    : NSFont.systemFont(ofSize: font.pointSize, weight: .semibold)
                line.addAttributes([.font: bold,
                                    .foregroundColor: Self.heading], range: range)
            case .emphasis:
                line.enumerateAttribute(.font, in: range) { value, run, _ in
                    guard let font = value as? NSFont else { return }
                    let descriptor = font.fontDescriptor
                    let traits = descriptor.symbolicTraits.union(.italic)
                    let cjk = block.html != nil && (line.string as NSString).substring(with: run)
                        .unicodeScalars.contains { (0x3400...0x9fff).contains($0.value) }
                    if cjk {
                        // PingFang has no italic face. Shear the fallback font
                        // itself so TextKit also slants Chinese glyphs.
                        var skew = CGAffineTransform(a: 1, b: 0, c: 0.20, d: 1, tx: 0, ty: 0)
                        let sample = (line.string as NSString).substring(with: run) as NSString
                        let face = CTFontCreateForString(font, sample, CFRange(location: 0, length: sample.length))
                        let italic = CTFontCreateCopyWithAttributes(face, font.pointSize, &skew, nil)
                        line.addAttribute(.font, value: italic, range: run)
                    } else if let italic = NSFont(descriptor: descriptor.withSymbolicTraits(traits), size: font.pointSize),
                       italic.fontDescriptor.symbolicTraits.contains(.italic) {
                        line.addAttribute(.font, value: italic, range: run)
                    } else {
                        line.addAttribute(.obliqueness, value: 0.18, range: run)
                    }
                }
            case .mono, .key:
                line.addAttribute(.font, value: inlineFont, range: range)
                // Pad the run without adding characters to the reading order.
                if range.location > 0 {
                    let previous = (line.string as NSString).rangeOfComposedCharacterSequence(at: range.location - 1)
                    line.addAttribute(.kern, value: 5, range: previous)
                }
                if range.length > 0 {
                    let last = (line.string as NSString).rangeOfComposedCharacterSequence(at: NSMaxRange(range) - 1)
                    line.addAttribute(.kern, value: 5, range: last)
                }
            case let .link(target): line.addMarkdownLink(target, in: range)
            case .image: break
            }
        }
        if hasColors { adaptHTMLColors(block, line: line) }
        if let marker = block.list, case let (range, .listMarker)? = block.spans.first {
            format(marker, in: line, range: range)
        }
    }

    static let adaptiveInk = NSAttributedString.Key("GlancyHTMLInk")

    // Resolve each foreground against the actual innermost fill, independent of
    // CSS declaration order. Never put the body fill into the glyph fragment.
    private func adaptHTMLColors(_ block: Block, line: NSMutableAttributedString) {
        let backdrop = NSAttributedString.Key("GlancyHTMLBackdrop")
        let body = NSRange(location: 0, length: block.text.utf16.count)
        let base = block.html?.box?.background.map(Self.htmlFill) ?? Self.paper
        if block.kind == .table, block.hasTableHeader, block.html?.box?.background == nil {
            let header = block.tableHeaderRange
            line.addAttribute(backdrop, value: Self.surface, range: header)
        }
        if let html = block.html {
            for row in html.cellBackgrounds.values {
                for cell in row where cell.range.length > 0 {
                    line.addAttribute(backdrop, value: Self.htmlFill(cell.color), range: cell.range)
                }
            }
        }
        for (range, style) in block.spans {
            let fill: NSColor
            switch style {
            case .background(let rgb): fill = Self.htmlFill(rgb)
            case .mark: fill = Self.mark
            case .key where block.kind != .table: fill = Self.surface
            case .mono where block.kind != .table: fill = Self.inlineCode
            default: continue
            }
            line.addAttribute(backdrop, value: fill, range: range)
        }
        line.enumerateAttributes(in: body) { attributes, range, _ in
            guard let ink = attributes[.foregroundColor] as? NSColor else { return }
            let fill = attributes[backdrop] as? NSColor ?? base
            line.addAttribute(.foregroundColor, value: Self.htmlInk(ink, on: fill), range: range)
            if ink !== Self.ink { line.addAttribute(Self.adaptiveInk, value: true, range: range) }
        }
        line.removeAttribute(backdrop, range: body)
    }

    // Keep characters, attachment identity, links and image grants. Apply one edit
    // per run of ordinary paragraphs and only rebuild the exceptional spans.
    func restyle(_ document: ReadingDocument, in storage: NSTextStorage, map: MathProjection = MathProjection(),
                 indices: Range<Int>? = nil) {
        let body = attributes(for: .paragraph, gap: settings.paragraphGap)
        storage.beginEditing()
        defer { storage.endEditing() }
        if indices == nil { for item in map.items { item.rescale(settings.bodySize) } }
        let affected = indices ?? document.blocks.indices
        guard let first = affected.first else { return }
        var start = map.display(document.blocks[first].range.location)
        for index in affected {
            let block = document.blocks[index]
            if map.isHidden(block.range.location) { continue }
            let gap = index + 1 < document.blocks.count ? spacing(block, document.blocks[index + 1]) : 0
            if block.html == nil && !block.embedded && block.kind == .paragraph && block.spans.isEmpty && gap == settings.paragraphGap { continue }
            let offset = map.display(block.range.location)
            if offset > start { storage.addAttributes(body, range: NSRange(location: start, length: offset - start)) }
            start = min(storage.length, map.display(NSMaxRange(block.range)) + 1)
            let attrs = attributes(for: block, gap: gap)
            let range = NSRange(location: offset, length: start - offset)
            if block.embedded || (block.spans.isEmpty && block.html?.box?.background == nil) {
                if let item = storage.attribute(.attachment, at: offset, effectiveRange: nil) as? BlockAttachment {
                    item.rescale(to: settings.bodySize)
                }
                storage.addAttributes(attrs, range: range)
            } else {
                let line = NSMutableAttributedString(string: block.text + "\n", attributes: attrs)
                styleSpans(block, line: line, attrs: attrs)
                line.enumerateAttributes(in: NSRange(location: 0, length: line.length)) { attributes, run, _ in
                    let target = map.display(NSRange(location: block.range.location + run.location, length: run.length))
                    if target.length > 0 { storage.addAttributes(attributes, range: target) }
                }
            }
        }
    }

    private static let levels: [(scale: CGFloat, before: CGFloat, after: CGFloat)] = [
        (30, 0, 14), (24, 32, 11), (20, 24, 8), (18, 22, 7), (17, 20, 6), (16, 18, 5)
    ]

    // Charge the whole shared margin to the preceding paragraph, including attachments.
    private func spacing(_ current: Block, _ next: Block) -> CGFloat {
        let base = normalSpacing(current, next)
        let end = current.html?.last == true ? current.html?.box : nil
        let start = next.html?.first == true ? next.html?.box : nil
        return max(base, CGFloat(end?.margin ?? 0), CGFloat(start?.margin ?? 0))
            + CGFloat((end?.padding ?? 0) + (start?.padding ?? 0))
    }

    private func normalSpacing(_ current: Block, _ next: Block) -> CGFloat {
        if current.isRule || next.isRule {
            if case .heading(let level) = next.presentation { return max(24, Self.levels[level - 1].before) }
            return 24
        }
        if let old = current.list, let new = next.list {
            if new.depth > old.depth { return 4 }
            return new.depth == 0 ? 5 : 2
        }
        if current.presentation == .quote && next.presentation == .quote && !next.startsQuote { return settings.paragraphGap }
        let after: CGFloat
        switch current.presentation {
        case .heading(let level): after = Self.levels[level - 1].after
        case .table: after = 22
        case .quote: after = 18
        case .paragraph where next.presentation == .heading(1): after = settings.paragraphGap
        default: after = 0
        }
        let before: CGFloat
        switch next.presentation {
        case .heading(let level): before = Self.levels[level - 1].before
        case .quote: before = 18
        case .table: before = 15
        case .code: before = 16
        case .paragraph:
            if next.list != nil { before = 0.64 * settings.bodySize }
            else if !next.spans.isEmpty && next.text == "\u{fffc}" { before = 17 }
            else { before = after == 0 ? settings.paragraphGap : 0 }
        }
        return max(before, after)
    }

    private func attributes(for block: Block, gap: CGFloat) -> Attributes {
        var attrs = attributes(for: block.presentation, gap: gap, rule: block.isRule)
        guard let html = block.html, let p = attrs[.paragraphStyle] as? NSMutableParagraphStyle else { return attrs }
        if let align = html.alignment {
            switch align {
            case .left: p.alignment = .left
            case .center: p.alignment = .center
            case .right: p.alignment = .right
            }
        }
        if let box = html.box {
            let indent = CGFloat(box.padding + box.sideMargin)
            p.headIndent += indent
            p.firstLineHeadIndent += indent
            p.tailIndent = -indent
            if html.first && block.range.location == 0 { p.paragraphSpacingBefore = CGFloat(box.margin + box.padding) }
        }
        if html.summary {
            p.headIndent += 23
            p.firstLineHeadIndent += 23
            attrs[.font] = NSFont.systemFont(ofSize: settings.bodySize, weight: .medium)
        }
        return attrs
    }

    private func attributes(for kind: Block.Kind, gap: CGFloat, rule: Bool = false) -> Attributes {
        let style = NSMutableParagraphStyle()
        style.alignment = .left
        style.paragraphSpacing = gap
        if rule {
            style.maximumLineHeight = 1
            return [.font: NSFont.systemFont(ofSize: 1), .foregroundColor: NSColor.clear, .paragraphStyle: style]
        }
        var font = bodyFont
        var color = Self.ink
        switch kind {
        case .paragraph:
            style.minimumLineHeight = settings.lineHeight
        case let .heading(level):
            let size = settings.bodySize * Self.levels[level - 1].scale / 17
            font = .systemFont(ofSize: size, weight: level == 1 ? .bold : .semibold)
            style.minimumLineHeight = size * (level == 1 ? 1.28 : 1.38)
            color = level == 6 ? Self.secondary : Self.heading
        case .quote:
            style.minimumLineHeight = settings.lineHeight
            style.firstLineHeadIndent = 19
            style.headIndent = 19
            color = Self.secondary
        case .table, .code: font = .systemFont(ofSize: 1)
        }
        var attrs: Attributes = [.font: font, .foregroundColor: color, .paragraphStyle: style]
        if kind == .heading(1) { attrs[.kern] = -0.015 * font.pointSize }
        return attrs
    }

    private func format(_ item: Block.ListMarker, in line: NSMutableAttributedString, range: NSRange) {
        guard let original = line.attribute(.paragraphStyle, at: 0, effectiveRange: nil) as? NSParagraphStyle,
              let style = original.mutableCopy() as? NSMutableParagraphStyle else { return }
        let size = settings.bodySize
        // Keep the source prefix for copy and accessibility. Only its advance changes.
        let blank = NSFont.systemFont(ofSize: 1)
        line.addAttributes([.font: blank, .foregroundColor: NSColor.clear], range: range)
        let task = item.checked != nil
        let start = min(item.depth * 4, range.length)
        let length = range.length - start - (task ? 3 : 0)
        let indent = original.headIndent + size * 1.5 * CGFloat(item.depth)
        let taskWidth = task ? size * 1.65 : 0
        var markerWidth = task && !item.ordered ? 0 : size * 1.7
        if length > 0 && (item.ordered || (!task && item.depth == 0)) {
            let font = NSFont.monospacedDigitSystemFont(ofSize: size, weight: .regular)
            if !item.continuation {
                line.addAttributes([.font: font, .foregroundColor: Self.secondary],
                                   range: NSRange(location: start, length: length))
                if item.ordered && task {
                    // Leave room for the checkbox between the number and the text.
                    line.addAttribute(.kern, value: taskWidth, range: NSRange(location: start + length - 1, length: 1))
                }
            }
            if item.ordered {
                let number = String(repeating: "0", count: max(1, length - 2)) + ". "
                markerWidth = max(markerWidth, (number as NSString).size(withAttributes: [.font: font]).width)
            }
        }
        let prefix = CTLineCreateWithAttributedString(line.attributedSubstring(from: range))
        let width = CGFloat(CTLineGetTypographicBounds(prefix, nil, nil, nil))
        style.headIndent = indent + markerWidth + taskWidth
        style.firstLineHeadIndent = max(0, style.headIndent - width)
        line.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: line.length))
    }
}
