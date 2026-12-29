import AppKit
import ReaderCore

/// Shared by the reader and the sandboxed Finder preview. No preferences or file access.
enum MarkdownBase {
    typealias Attributes = [NSAttributedString.Key: Any]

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

    static func color(_ light: Int, _ dark: Int) -> NSColor {
        NSColor(name: nil) { appearance in
            rgb(appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? dark : light)
        }
    }

    static let heading = color(0x151619, 0xF7F8FA)
    static let secondary = color(0x50555E, 0xBDC2CA)
    static let link = color(0x0964BB, 0x72B9FF)
    static let divider = color(0xDFE1E6, 0x45474E)
    static let surface = color(0xF5F6F8, 0x2B2D31)
    static let inlineCode = color(0xEFF0F3, 0x34363B)

    static let levels: [(scale: CGFloat, before: CGFloat, after: CGFloat)] = [
        (30, 0, 14), (24, 32, 11), (20, 24, 8), (18, 22, 7), (17, 20, 6), (16, 18, 5)
    ]

    static func attributes(for kind: Block.Kind, bodyFont: NSFont, lineHeight: CGFloat,
                           gap: CGFloat, rule: Bool = false) -> Attributes {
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
            style.minimumLineHeight = lineHeight
        case let .heading(level):
            let size = bodyFont.pointSize * Self.levels[level - 1].scale / 17
            font = .systemFont(ofSize: size, weight: level == 1 ? .bold : .semibold)
            style.minimumLineHeight = size * (level == 1 ? 1.28 : 1.38)
            color = level == 6 ? Self.secondary : Self.heading
        case .quote:
            style.minimumLineHeight = lineHeight
            style.firstLineHeadIndent = 19
            style.headIndent = 19
            color = Self.secondary
        case .table, .code: font = .systemFont(ofSize: 1)
        }
        var attrs: Attributes = [.font: font, .foregroundColor: color, .paragraphStyle: style]
        if kind == .heading(1) { attrs[.kern] = -0.015 * font.pointSize }
        return attrs
    }
}
