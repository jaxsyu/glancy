import AppKit
import ReaderCore

enum MarkdownStyle {
    typealias Attributes = [NSAttributedString.Key: Any]

    struct Target {
        let offset: Int
        let cell: Int?
    }

    struct Content {
        let text: NSAttributedString
        let inlineImages: [Int: Illustration]
        let targets: [String: [Target]]
    }

    static func render(_ document: ReadingDocument, file: URL, grants: [String: ImageGrant],
                       task: Operation) throws -> Content {
        var targets: [String: [Target]] = [:]
        var loaded: [String: Result<NSImage, ImageFailure>] = [:]
        lazy var directory = ImageDirectory(file)
        func image(_ source: ImageSource, at target: Target) -> Result<NSImage, ImageFailure> {
            let path: String
            switch source {
            case .remote: return .failure(.remote)
            case .unsupported: return .failure(.unsupported)
            case .invalid: return .failure(.invalid)
            case .local(let relative):
                do { path = try directory.resolve(relative) }
                catch { return .failure(error as? ImageFailure ?? .unreadable) }
            }
            let grant = grants[path]
            guard directory.contains(path) || grant != nil else {
                targets[path, default: []].append(target)
                return .failure(.unauthorized)
            }
            let result = loaded[path] ?? Result { try ImageGrant.read(path, previous: grant).1 }
                .mapError { $0 as? ImageFailure ?? .unreadable }
            loaded[path] = result
            if case .failure(.unauthorized) = result { targets[path, default: []].append(target) }
            return result
        }

        var inlineImages: [Int: Illustration] = [:]
        let output = NSMutableAttributedString()
        let body = attributes(for: .paragraph)
        for block in document.blocks {
            if task.isCancelled { throw CancellationError() }
            if block.embedded {
                var images: [Int: Illustration] = [:]
                for (range, style) in block.spans {
                    guard case let .image(source, alt) = style else { continue }
                    if task.isCancelled { throw CancellationError() }
                    let target = Target(offset: block.range.location, cell: range.location)
                    images[range.location] = Illustration(image(source, at: target), alt: alt)
                }
                output.append(NSAttributedString(attachment: BlockAttachment(block, images: images)))
                output.append(NSAttributedString(string: "\n", attributes: body))
                continue
            }
            let attrs = block.kind == .paragraph ? body : attributes(for: block.kind)
            let line = NSMutableAttributedString(string: block.text + "\n", attributes: attrs)
            for (range, style) in block.spans {
                switch style {
                case .strikethrough:
                    line.addAttribute(.strikethroughStyle, value: NSUnderlineStyle.single.rawValue, range: range)
                case .listMarker:
                    if let style = (attrs[.paragraphStyle] as? NSParagraphStyle)?.mutableCopy() as? NSMutableParagraphStyle {
                        style.headIndent += ceil(line.attributedSubstring(from: range).size().width)
                        line.addAttribute(.paragraphStyle, value: style, range: NSRange(location: 0, length: line.length))
                    }
                case .bold: line.addAttribute(.font, value: NSFont.boldSystemFont(ofSize: 16), range: range)
                case .emphasis: line.addAttribute(.obliqueness, value: 0.18, range: range)
                case .mono: line.addAttribute(.font, value: NSFont.monospacedSystemFont(ofSize: 14, weight: .regular), range: range)
                case .link: line.addAttribute(.foregroundColor, value: NSColor.linkColor, range: range)
                case let .image(source, alt):
                    if task.isCancelled { throw CancellationError() }
                    let offset = block.range.location + range.location
                    let result = image(source, at: Target(offset: offset, cell: nil))
                    let item = Illustration(result, alt: alt)
                    inlineImages[offset] = item
                    line.addAttribute(.attachment, value: item.attachment, range: range)
                    line.addAttribute(.toolTip, value: item.label, range: range)
                }
            }
            output.append(line)
        }
        return Content(text: output, inlineImages: inlineImages, targets: targets)
    }

    private static func attributes(for kind: Block.Kind) -> Attributes {
        let style = NSMutableParagraphStyle()
        style.lineSpacing = 4
        style.paragraphSpacing = 10
        var font = NSFont.systemFont(ofSize: 16)
        var color = NSColor.labelColor
        switch kind {
        case let .heading(level):
            font = .systemFont(ofSize: [28, 23, 20, 18, 17, 16][level - 1], weight: .semibold)
            style.paragraphSpacingBefore = 10
        case .quote:
            style.firstLineHeadIndent = 20
            style.headIndent = 20
            color = .secondaryLabelColor
        default: break
        }
        return [.font: font, .foregroundColor: color, .paragraphStyle: style]
    }
}

// Keep a single UTF-16 unit for every state, including errors. The full alt
// text remains available to copy and via the tooltip even on narrow lines.
final class Illustration {
    // TextKit may retain old viewport fragments until another AppKit event.
    // Keep image ownership with the displayed version, not the layout cache.
    let attachment = NSTextAttachment()
    deinit { attachment.image = nil }

    let alt: String
    let failure: ImageFailure?
    var label: String {
        let title = alt.isEmpty ? "图片" : alt
        return failure.map { "〔" + $0.rawValue + "〕 " + title } ?? title
    }

    init(_ result: Result<NSImage, ImageFailure>, alt: String) {
        self.alt = alt
        if case let .failure(reason) = result { failure = reason } else { failure = nil }
        switch result {
        case let .success(bitmap):
            attachment.image = bitmap
            attachment.bounds = NSRect(origin: .zero, size: bitmap.size)
        case .failure:
            let text = NSAttributedString(string: label, attributes: [
                .font: NSFont.systemFont(ofSize: 14), .foregroundColor: NSColor.secondaryLabelColor
            ])
            let size = NSSize(width: min(380, ceil(text.size().width)), height: 21)
            attachment.image = NSImage(size: size, flipped: false) { rect in
                text.draw(with: rect, options: [.truncatesLastVisibleLine])
                return true
            }
            attachment.bounds = NSRect(origin: .zero, size: size)
        }
    }
}
