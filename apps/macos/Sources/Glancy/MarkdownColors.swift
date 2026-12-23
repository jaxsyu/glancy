import AppKit

extension MarkdownStyle {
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

    static let syntaxInk: [SyntaxRun.Kind: NSColor] = [
        .keyword: color(0x953389, 0xF197DA),
        .function: color(0x2359A5, 0x93C8FF),
        .string: color(0x236B42, 0x98D9A7),
        .number: color(0x995115, 0xF1BA7C),
        .comment: color(0x636B76, 0xAAB2BC)
    ]

    static let contrastSyntaxInk: [SyntaxRun.Kind: NSColor] = [
        .keyword: color(0x74236A, 0xFFBBEB),
        .function: color(0x153F81, 0xB8DCFF),
        .string: color(0x155130, 0xB6EFC3),
        .number: color(0x733806, 0xFFD3A1),
        .comment: color(0x474F59, 0xCAD1DA)
    ]
}

extension MarkdownStyle {
    static let mark = color(0xFFF1A5, 0x61521E)

    static func htmlInk(_ value: Int) -> NSColor {
        let base = rgb(value)
        func linear(_ v: CGFloat) -> CGFloat { v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4) }
        let luma = 0.2126 * linear(base.redComponent) + 0.7152 * linear(base.greenComponent)
            + 0.0722 * linear(base.blueComponent)
        return NSColor(name: nil) { appearance in
            switch appearance.bestMatch(from: [.aqua, .darkAqua, .accessibilityHighContrastAqua,
                                               .accessibilityHighContrastDarkAqua]) ?? .aqua {
            case .accessibilityHighContrastAqua: return rgb(0x101114)
            case .accessibilityHighContrastDarkAqua: return rgb(0xF8F8FA)
            case .darkAqua: return luma > 0.36 ? base : base.blended(withFraction: 0.65, of: .white) ?? .white
            default: return luma < 0.18 ? base : base.blended(withFraction: 0.62, of: .black) ?? .black
            }
        }
    }

    static func htmlFill(_ value: Int) -> NSColor {
        rgb(value).withAlphaComponent(0.20)
    }
}
