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
}
