import AppKit
import ImageIO
import ReaderCore

enum MarkdownStyle {
    typealias Attributes = [NSAttributedString.Key: Any]

    static func render(_ document: ReadingDocument, file: URL) -> NSAttributedString {
        let output = NSMutableAttributedString()
        let body = attributes(for: .paragraph)
        for block in document.blocks {
            if block.embedded {
                output.append(NSAttributedString(attachment: BlockAttachment(block)))
                output.append(NSAttributedString(string: "\n", attributes: body))
                continue
            }
            let attrs = block.kind == .paragraph ? body : attributes(for: block.kind)
            let line = NSMutableAttributedString(string: block.text + "\n", attributes: attrs)
            for (range, style) in block.spans {
                switch style {
                case .bold: line.addAttribute(.font, value: NSFont.boldSystemFont(ofSize: 16), range: range)
                case .emphasis: line.addAttribute(.obliqueness, value: 0.18, range: range)
                case .mono: line.addAttribute(.font, value: NSFont.monospacedSystemFont(ofSize: 14, weight: .regular), range: range)
                case .link: line.addAttribute(.foregroundColor, value: NSColor.linkColor, range: range)
                case let .image(source):
                    if let image = illustration(source, file: file) {
                        line.addAttribute(.attachment, value: image, range: range)
                    } else {
                        line.replaceCharacters(in: range, with: "▧")
                    }
                }
            }
            output.append(line)
        }
        return output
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

    private static func illustration(_ source: String, file: URL) -> NSTextAttachment? {
        guard let url = localImage(source, relativeTo: file),
              let input = CGImageSourceCreateWithURL(url as CFURL, nil),
              let cg = CGImageSourceCreateThumbnailAtIndex(input, 0, [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: 960
              ] as [CFString: Any] as CFDictionary) else { return nil }
        let scale = min(1, 380 / CGFloat(cg.width), 320 / CGFloat(cg.height))
        let size = NSSize(width: CGFloat(cg.width) * scale, height: CGFloat(cg.height) * scale)
        let attachment = NSTextAttachment()
        attachment.image = NSImage(cgImage: cg, size: size)
        attachment.bounds = NSRect(origin: .zero, size: size)
        return attachment
    }
}
