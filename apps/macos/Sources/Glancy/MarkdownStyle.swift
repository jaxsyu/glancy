import AppKit
import CoreText
import ReaderCore

struct MarkdownStyle {
    typealias Attributes = [NSAttributedString.Key: Any]

    func columnWidth(available: CGFloat, windowWidth: CGFloat) -> CGFloat {
        let margin: CGFloat = windowWidth < 460 ? 21 : 27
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
    }

    struct Content {
        let settings: ReadingPreferences.Layout
        let text: NSAttributedString
        let inlineImages: [Int: Illustration]
        let targets: [String: [Target]]
    }

    func render(_ document: ReadingDocument, file: URL, grants: [String: ImageGrant],
                       task: Operation) throws -> Content {
        var targets: [String: [Target]] = [:]
        var loaded: [String: Result<NSImage, ImageFailure>] = [:]
        lazy var directory = DocumentDirectory(file)
        func image(_ source: ImageSource, alt: String, at target: Target) -> Illustration {
            func item(_ result: Result<NSImage, ImageFailure>, access: Illustration.Access? = nil) -> Illustration {
                Illustration(result, alt: alt, inTable: target.cell != nil, access: access)
            }
            let path: String
            switch source {
            case .remote: return item(.failure(.remote))
            case .unsupported: return item(.failure(.unsupported))
            case .invalid: return item(.failure(.invalid))
            case .local(let relative):
                do { path = try directory.resolve(relative) }
                catch { return item(.failure(error as? ImageFailure ?? .unreadable)) }
            }
            let grant = grants[path]
            guard directory.contains(path) || grant != nil else {
                targets[path, default: []].append(target)
                return item(.failure(.unauthorized), access: .outside)
            }
            let result = loaded[path] ?? Result { try ImageGrant.read(path, previous: grant).1 }
                .mapError { $0 as? ImageFailure ?? .unreadable }
            loaded[path] = result
            if case .failure(.unauthorized) = result {
                targets[path, default: []].append(target)
                return item(result, access: directory.contains(path) ? .denied : .outside)
            }
            return item(result)
        }

        var inlineImages: [Int: Illustration] = [:]
        let output = NSMutableAttributedString()
        // Most long documents reuse the same unstyled paragraph attributes.
        let body = attributes(for: .paragraph, gap: settings.paragraphGap)
        for (index, block) in document.blocks.enumerated() {
            if task.isCancelled { throw CancellationError() }
            let gap = index + 1 < document.blocks.count ? spacing(block, document.blocks[index + 1]) : 0
            let attrs = block.kind == .paragraph && gap == settings.paragraphGap
                ? body : attributes(for: block.kind, gap: gap, rule: block.isRule)
            if block.embedded {
                var images: [Int: Illustration] = [:]
                for (range, style) in block.spans {
                    guard case let .image(source, alt) = style else { continue }
                    if task.isCancelled { throw CancellationError() }
                    let target = Target(offset: block.range.location, cell: range.location)
                    images[range.location] = image(source, alt: alt, at: target)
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
                guard case let .image(source, alt) = span else { continue }
                if task.isCancelled { throw CancellationError() }
                let offset = block.range.location + range.location
                let item = image(source, alt: alt, at: Target(offset: offset, cell: nil))
                inlineImages[offset] = item
                line.addAttribute(.attachment, value: item.attachment, range: range)
                line.addAttribute(.toolTip, value: item.label, range: range)
            }
            output.append(line)
        }
        return Content(settings: settings, text: output, inlineImages: inlineImages, targets: targets)
    }

    private func styleSpans(_ block: Block, line: NSMutableAttributedString, attrs: Attributes) {
        for (range, style) in block.spans {
            switch style {
            case .strikethrough:
                line.addAttributes([.strikethroughStyle: NSUnderlineStyle.single.rawValue,
                                    .foregroundColor: Self.secondary], range: range)
            case .listMarker: break
            case .bold:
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
                    if let italic = NSFont(descriptor: descriptor.withSymbolicTraits(traits), size: font.pointSize),
                       italic.fontDescriptor.symbolicTraits.contains(.italic) {
                        line.addAttribute(.font, value: italic, range: run)
                    } else {
                        line.addAttribute(.obliqueness, value: 0.18, range: run)
                    }
                }
            case .mono:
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
        if let marker = block.list, case let (range, .listMarker)? = block.spans.first {
            format(marker, in: line, range: range)
        }
    }

    // Keep characters, attachment identity, links and image grants. Apply one edit
    // per run of ordinary paragraphs and only rebuild the exceptional spans.
    func restyle(_ document: ReadingDocument, in storage: NSTextStorage) {
        let body = attributes(for: .paragraph, gap: settings.paragraphGap)
        storage.beginEditing()
        defer { storage.endEditing() }
        var start = 0
        for (index, block) in document.blocks.enumerated() {
            let gap = index + 1 < document.blocks.count ? spacing(block, document.blocks[index + 1]) : 0
            if block.kind == .paragraph && block.spans.isEmpty && gap == settings.paragraphGap { continue }
            let offset = block.range.location
            if offset > start { storage.addAttributes(body, range: NSRange(location: start, length: offset - start)) }
            start = min(storage.length, NSMaxRange(block.range) + 1)
            let attrs = attributes(for: block.kind, gap: gap, rule: block.isRule)
            let range = NSRange(location: offset, length: start - offset)
            if block.embedded || block.spans.isEmpty {
                if let item = storage.attribute(.attachment, at: offset, effectiveRange: nil) as? BlockAttachment {
                    item.rescale(to: settings.bodySize)
                }
                storage.addAttributes(attrs, range: range)
            } else {
                let line = NSMutableAttributedString(string: block.text + "\n", attributes: attrs)
                styleSpans(block, line: line, attrs: attrs)
                line.enumerateAttributes(in: NSRange(location: 0, length: range.length)) { attributes, run, _ in
                    storage.addAttributes(attributes, range: NSRange(location: offset + run.location, length: run.length))
                }
            }
        }
    }

    private static let levels: [(scale: CGFloat, before: CGFloat, after: CGFloat)] = [
        (30, 0, 14), (24, 32, 11), (20, 24, 8), (18, 22, 7), (17, 20, 6), (16, 18, 5)
    ]

    // Charge the whole shared margin to the preceding paragraph, including attachments.
    private func spacing(_ current: Block, _ next: Block) -> CGFloat {
        if current.isRule || next.isRule {
            if case .heading(let level) = next.kind { return max(24, Self.levels[level - 1].before) }
            return 24
        }
        if let old = current.list, let new = next.list {
            if new.depth > old.depth { return 4 }
            return new.depth == 0 ? 5 : 2
        }
        if current.kind == .quote && next.kind == .quote { return settings.paragraphGap }
        let after: CGFloat
        switch current.kind {
        case .heading(let level): after = Self.levels[level - 1].after
        case .table: after = 22
        case .quote: after = 18
        case .paragraph where next.kind == .heading(1): after = settings.paragraphGap
        default: after = 0
        }
        let before: CGFloat
        switch next.kind {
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
