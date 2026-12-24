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

    static func htmlFill(_ value: Int) -> NSColor {
        let base = rgb(value)
        return NSColor(name: nil) { appearance in
            guard appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua else { return base }
            // Preserve hue by rescaling all channels around the same HSL midpoint.
            // Limit saturation for very pale near-neutrals as well as vivid colours.
            let r = base.redComponent, g = base.greenComponent, b = base.blueComponent
            let high = max(r, g, b), low = min(r, g, b)
            let light = (high + low) / 2
            let dark = 0.16 + 0.105 * light
            let scale = 0.60 * dark / max(0.06, min(light, 1 - light))
            return NSColor(srgbRed: dark + (r - light) * scale, green: dark + (g - light) * scale,
                           blue: dark + (b - light) * scale, alpha: 1)
        }
    }

    static func htmlInk(_ foreground: NSColor, on background: NSColor) -> NSColor {
        NSColor(name: nil) { appearance in
            var result = foreground
            appearance.performAsCurrentDrawingAppearance {
                guard let ink = foreground.usingColorSpace(.sRGB), ink.alphaComponent > 0,
                      let fill = background.usingColorSpace(.sRGB) else { return }
                // AppKit may resolve a high-contrast appearance as plain Aqua.
                var high = NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast
                #if GLANCY_BENCH
                high = high || Probe.shared?.simulateContrast == true
                #endif
                result = readableInk(ink, on: fill, ratio: high || foreground === Self.ink ? 7 : 4.6)
            }
            return result
        }
    }

    // Relative luminance is linear, so mix only as far toward black or white
    // as required. At intermediate luminances choose the higher attainable ratio.
    private static func readableInk(_ ink: NSColor, on fill: NSColor, ratio: CGFloat) -> NSColor {
        func linear(_ v: CGFloat) -> CGFloat { v <= 0.04045 ? v / 12.92 : pow((v + 0.055) / 1.055, 2.4) }
        func luminance(_ c: NSColor) -> CGFloat {
            0.2126 * linear(c.redComponent) + 0.7152 * linear(c.greenComponent) + 0.0722 * linear(c.blueComponent)
        }
        let text = luminance(ink), paper = luminance(fill)
        if max(text, paper) + 0.05 >= ratio * (min(text, paper) + 0.05) { return ink }
        let lighten = 1.05 * 0.05 > (paper + 0.05) * (paper + 0.05)
        let target = lighten ? min(1, (paper + 0.05) * ratio - 0.05) : max(0, (paper + 0.05) / ratio - 0.05)
        if target == 1 || target == 0 { return target == 1 ? .white : .black }
        let fraction = (target - text) / ((lighten ? 1 : 0) - text)
        func channel(_ value: CGFloat) -> CGFloat {
            let v = linear(value) * (1 - fraction) + (lighten ? fraction : 0)
            return v <= 0.0031308 ? 12.92 * v : 1.055 * pow(v, 1 / 2.4) - 0.055
        }
        return NSColor(srgbRed: channel(ink.redComponent), green: channel(ink.greenComponent),
                       blue: channel(ink.blueComponent), alpha: 1)
    }
}
