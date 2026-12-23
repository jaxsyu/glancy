import AppKit

// Command Line Tools build of SwiftMath's MathRender target. Resolve only
// the signed resources of the enclosing app, independent of cwd and input.
extension Bundle {
    static let module = Bundle(url: Bundle.main.executableURL!
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent())!
}

// Bound work before invoking the upstream parser. It accepts incomplete
// fractions and arbitrary TeX dimensions, including outsize rules.
private let tokens = try! NSRegularExpression(pattern: #"\\(?:[a-zA-Z]+|.)|[^\s]"#)
private let excluded: Set<String> = [
    "rule", "raisebox", "kern", "mkern", "hspace", "vspace", "color", "colorbox", "textcolor",
    "enclose", "href", "url", "input", "include", "includegraphics", "def", "newcommand",
    "renewcommand", "require", "style", "class", "cssId", "font", "unicode", "char"
]

private func admitted(_ tex: String) -> Bool {
    guard tex.utf8.count <= MathRequest.maxBytes else { return false }
    let string = tex as NSString
    let parts = tokens.matches(in: tex, range: NSRange(location: 0, length: string.length))
        .map { string.substring(with: $0.range) }
    guard !parts.isEmpty else { return false }
    var stack: [Int] = [], ends: [Int: Int] = [:]
    var rows = 1, cols = 1, cells = 1, commands = 0, nesting = 0
    for (i, token) in parts.enumerated() {
        switch token {
        case "{": stack.append(i)
        case "}":
            guard let start = stack.popLast() else { return false }
            ends[start] = i
        case "&": cols += 1; cells += 1
        case #"\\"#, #"\cr"#: rows += 1; cols = 1; cells += 1
        case #"\left"#, #"\begin"#: nesting += 1
        case #"\right"#, #"\end"#: nesting -= 1
        case "$", "\\", "%": return false
        default:
            if token.first == "\\" {
                commands += 1
                if excluded.contains(String(token.dropFirst())) { return false }
            }
        }
        guard nesting >= 0, nesting + stack.count <= 24, rows <= 16, cols <= 16,
              cells <= 128, commands <= 256 else { return false }
    }
    guard nesting == 0, stack.isEmpty else { return false }
    for (i, part) in parts.enumerated() {
        let fraction = [#"\frac"#, #"\dfrac"#, #"\tfrac"#, #"\binom"#].contains(part)
        guard fraction || ["^", "_", #"\sqrt"#].contains(part) else { continue }
        var j = i + 1
        for _ in 0..<(fraction ? 2 : 1) {
            guard j < parts.count, !["}", "&", #"\\"#, "^", "_"].contains(parts[j]) else { return false }
            j = (ends[j] ?? j) + 1
        }
    }
    return true
}

private func render(_ input: MathRequest) -> MathRaster? {
    var error: NSError?
    guard admitted(input.tex),
          let list = MTMathListBuilder.build(fromString: input.tex, error: &error), error == nil,
          let font = MTFontManager.manager.latinModernFont(withSize: 18),
          let line = MTTypesetter.createLineForMathList(list, font: font, style: input.display ? .display : .text),
          line.width > 0, line.width < 4096, line.ascent >= 0, line.ascent < 1024,
          line.descent >= 0, line.descent < 1024 else { return nil }
    // Four samples per point at 18 pt still exceed 2x at the largest body size.
    let scale = MathRaster.pixelsPerEm / 18
    let width = Int(ceil(line.width * scale)) + 12
    let descent = Int(ceil(line.descent * scale)) + 4
    let height = Int(ceil(line.ascent * scale)) + 4 + descent
    guard MathRaster.fits(width, height) else { return nil }
    var pixels = Data(repeating: 255, count: width * height)
    let drawn = pixels.withUnsafeMutableBytes { (buffer: UnsafeMutableRawBufferPointer) -> Bool in
        guard let context = CGContext(data: buffer.baseAddress, width: width, height: height,
            bitsPerComponent: 8, bytesPerRow: width, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue)
        else { return false }
        // SwiftMath uses Core Text for glyphs but NSBezierPath for fraction
        // bars, radical rules and decorations. They must share this context.
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        context.scaleBy(x: scale, y: scale)
        line.position = CGPoint(x: 6 / scale, y: CGFloat(descent) / scale)
        line.textColor = .black
        line.draw(context)
        return true
    }
    guard drawn, pixels.contains(where: { $0 != 255 }) else { return nil }
    return MathRaster(width: width, height: height, descent: descent, pixels: pixels)
}

// Keep upstream diagnostics out of the reply channel and out of logs.
let output = FileHandle(fileDescriptor: dup(STDOUT_FILENO), closeOnDealloc: true)
guard freopen("/dev/null", "w", stdout) != nil else { exit(1) }
signal(SIGALRM, SIG_DFL)
var signals = sigset_t()
sigaddset(&signals, SIGALRM)
guard pthread_sigmask(SIG_UNBLOCK, &signals, nil) == 0 else { exit(1) }
while let line = readLine() {
    alarm(1)
    autoreleasepool {
        let input = try? JSONDecoder().decode(MathRequest.self, from: Data(line.utf8))
        let encoder = JSONEncoder()
        encoder.outputFormatting = .withoutEscapingSlashes
        guard var reply = try? encoder.encode(input.flatMap(render)) else { exit(1) }
        reply.append(10)
        do { try output.write(contentsOf: reply) } catch { exit(1) }
    }
    alarm(0)
}
