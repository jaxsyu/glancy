import Foundation

/// Presentation data only. No URLs, imported styles, selectors or CSS evaluation.
public struct HTMLStyle {
    public internal(set) var alignment: Block.Alignment?
    public private(set) var padding = 0
    public private(set) var margin = 0
    public private(set) var sideMargin = 0
    public private(set) var radius = 0
    public private(set) var border = 0
    public private(set) var borderColor: Int?
    public private(set) var background: Int?
    var styles: [Block.Style] = []

    var box: Bool { padding + margin + sideMargin + border > 0 || background != nil }

    private static func color(_ text: String) throws -> Int {
        if let color = ["blue": 0x0000ff, "red": 0xff0000, "green": 0x008000, "black": 0,
                        "white": 0xffffff, "gray": 0x808080, "yellow": 0xffff00, "orange": 0xffa500,
                        "purple": 0x800080, "teal": 0x008080][text] { return color }
        let hex = text.dropFirst()
        guard text.first == "#", hex.count == 6 || hex.count == 3,
              hex.allSatisfy({ $0.isASCII && $0.isHexDigit }),
              let rgb = Int(hex.count == 3 ? hex.map { "\($0)\($0)" }.joined() : String(hex), radix: 16)
        else { throw HTMLFailure.invalid }
        return rgb
    }

    private static func size(_ value: String, max: Int = 32) throws -> Int {
        let digits = value.hasSuffix("px") || value.hasSuffix("pt") ? value.dropLast(2) : value[...]
        guard digits.utf8.allSatisfy({ (48...57).contains($0) }), let n = Int(digits),
              (0...max).contains(n) else { throw HTMLFailure.invalid }
        return n
    }

    private static func align(_ value: String) throws -> Block.Alignment {
        switch value {
        case "left": return .left
        case "right": return .right
        case "center": return .center
        default: throw HTMLFailure.invalid
        }
    }

    init() {}

    init(_ attributes: [String: String], block: Bool) throws {
        if let align = attributes["align"] { alignment = try Self.align(align.lowercased()) }
        guard let css = attributes["style"] else { return }
        guard css.utf8.count <= 1024 else { throw HTMLFailure.invalid }
        var keys = Set<String>()
        for declaration in css.lowercased().split(separator: ";") {
            let pair = declaration.split(separator: ":", omittingEmptySubsequences: false)
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            if pair == [""] { continue }
            guard pair.count == 2, keys.insert(pair[0]).inserted else { throw HTMLFailure.invalid }
            let value = pair[1]
            let parts = value.split(whereSeparator: \.isWhitespace).map(String.init)
            switch pair[0] {
            case "color": styles.append(.color(try Self.color(value)))
            case "background-color":
                if block { background = try Self.color(value) }
                else { styles.append(.background(try Self.color(value))) }
            case "font-weight" where ["bold", "600", "700", "800", "900"].contains(value): styles.append(.bold)
            case "font-style" where value == "italic": styles.append(.emphasis)
            case "text-decoration" where value == "underline": styles.append(.underline)
            case "text-decoration" where value == "line-through": styles.append(.strikethrough)
            case "font-weight" where ["normal", "400"].contains(value), "font-style" where value == "normal",
                 "text-decoration" where value == "none": break
            case "text-align" where block: alignment = try Self.align(value)
            case "border" where block && parts.count == 3 && parts[1] == "solid":
                border = try Self.size(parts[0], max: 4)
                borderColor = try Self.color(parts[2])
            case "border-radius" where block: radius = try Self.size(value, max: 24)
            case "padding" where block: padding = try Self.size(value)
            case "margin" where block && (1...2).contains(parts.count):
                margin = try Self.size(parts[0])
                sideMargin = try Self.size(parts.last!)
            default: throw HTMLFailure.invalid
            }
        }
    }
}
