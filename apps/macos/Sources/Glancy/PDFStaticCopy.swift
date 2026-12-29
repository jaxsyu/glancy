import PDFKit
import CoreText

/// A narrow admission path for otherwise blocked PDFs. Only Core Graphics
/// sees the source. The reader receives new, in-memory vector pages, with
/// neither catalog actions nor form machinery copied into the result.
enum PDFStaticCopy {
    private typealias Dictionary = CGPDFDictionaryRef
    private static let forms = ReadError.active(.forms)
    private static let actions = ReadError.active(.documentActions)

    private static func only(_ dict: Dictionary, _ keys: [String]) -> Bool {
        CGPDFDictionaryGetCount(dict) == keys.filter { CGPDFDictionaryGetObject(dict, $0, nil) }.count
    }

    private static func name(_ dict: Dictionary, _ key: String) -> String? {
        var value: UnsafePointer<CChar>?
        guard CGPDFDictionaryGetName(dict, key, &value), let value else { return nil }
        return String(validatingUTF8: value)
    }

    private static func string(_ dict: Dictionary, _ key: String) -> String? {
        var value: CGPDFStringRef?
        guard CGPDFDictionaryGetString(dict, key, &value), let value,
              CGPDFStringGetLength(value) <= 2048 else { return nil }
        return CGPDFStringCopyTextString(value) as String?
    }

    private static func dictionary(_ dict: Dictionary, _ key: String) -> Dictionary? {
        var result: Dictionary?
        guard CGPDFDictionaryGetDictionary(dict, key, &result) else { return nil }
        return result
    }

    private static func array(_ dict: Dictionary, _ key: String) -> CGPDFArrayRef? {
        var result: CGPDFArrayRef?
        guard CGPDFDictionaryGetArray(dict, key, &result) else { return nil }
        return result
    }

    private static func integer(_ dict: Dictionary, _ key: String, fallback: Int) -> Int? {
        guard CGPDFDictionaryGetObject(dict, key, nil) else { return fallback }
        var value = 0
        return CGPDFDictionaryGetInteger(dict, key, &value) ? value : nil
    }

    private static func initialPage(_ catalog: Dictionary, in pdf: CGPDFDocument) -> Bool {
        func first(_ destination: CGPDFArrayRef?) -> Bool {
            var page: Dictionary?
            var fit: UnsafePointer<CChar>?
            guard let destination, CGPDFArrayGetCount(destination) == 2,
                  CGPDFArrayGetDictionary(destination, 0, &page), let page, page == pdf.page(at: 1)?.dictionary,
                  CGPDFArrayGetName(destination, 1, &fit), let fit else { return false }
            return String(validatingUTF8: fit) == "Fit"
        }
        if let action = dictionary(catalog, "OpenAction") {
            guard !CGPDFDictionaryGetObject(action, "Type", nil) || name(action, "Type") == "Action" else { return false }
            switch name(action, "S") {
            case "Named": return only(action, ["Type", "S", "N"]) && name(action, "N") == "FirstPage"
            case "GoTo": return only(action, ["Type", "S", "D"]) && first(array(action, "D"))
            default: return false
            }
        }
        return first(array(catalog, "OpenAction"))
    }

    private struct Field {
        let value: String
        let rect: CGRect
        let line: CTLine
        let origin: CGPoint
    }

    private static func helvetica(_ resources: Dictionary?, _ key: Substring, _ size: Substring) throws -> NSFont {
        guard key.first == "/", let size = Double(size), (4...72).contains(size),
              let resources, only(resources, ["Font"]), let fonts = dictionary(resources, "Font"),
              let font = dictionary(fonts, String(key.dropFirst())),
              only(font, ["Type", "Subtype", "BaseFont", "Encoding"]),
              !CGPDFDictionaryGetObject(font, "Type", nil) || name(font, "Type") == "Font",
              name(font, "Subtype") == "Type1", name(font, "BaseFont") == "Helvetica",
              !CGPDFDictionaryGetObject(font, "Encoding", nil) || name(font, "Encoding") == "WinAnsiEncoding",
              let face = NSFont(name: "Helvetica", size: size) else { throw forms }
        return face
    }

    private static func defaultFont(_ form: Dictionary) throws -> NSFont {
        guard let appearance = string(form, "DA") else { throw forms }
        let tokens = appearance.split(whereSeparator: { $0.isWhitespace })
        guard tokens.count == 5, tokens.suffix(3) == ["Tf", "0", "g"] else { throw forms }
        return try helvetica(dictionary(form, "DR"), tokens[0], tokens[1])
    }

    private static func numbers(_ dict: Dictionary, _ key: String, count: Int) throws -> [CGFloat] {
        guard let array = array(dict, key), CGPDFArrayGetCount(array) == count else { throw forms }
        var values = [CGFloat](repeating: 0, count: count)
        for i in values.indices {
            guard CGPDFArrayGetNumber(array, i, &values[i]), values[i].isFinite else { throw forms }
        }
        return values
    }

    // Accept only a single, literal text run. Do not replay arbitrary PDF
    // operators, substitute a default position, or ignore a stale appearance.
    private static func appearance(_ field: Dictionary, value: String, rect: CGRect) throws -> (NSFont, NSColor, CGPoint, CGRect) {
        var reference: CGPDFStreamRef?
        var format = CGPDFDataFormat.raw
        guard value.utf8.allSatisfy({ (32...126).contains($0) && ![39, 40, 41, 92, 96].contains($0) }),
              let ap = dictionary(field, "AP"), only(ap, ["N"]),
              CGPDFDictionaryGetStream(ap, "N", &reference), let reference,
              let stream = CGPDFStreamGetDictionary(reference),
              only(stream, ["Type", "Subtype", "FormType", "BBox", "Matrix", "Resources", "Length", "Filter"]),
              !CGPDFDictionaryGetObject(stream, "Type", nil) || name(stream, "Type") == "XObject",
              name(stream, "Subtype") == "Form", integer(stream, "FormType", fallback: 1) == 1,
              try numbers(stream, "BBox", count: 4) == [0, 0, rect.width, rect.height],
              try !CGPDFDictionaryGetObject(stream, "Matrix", nil) || numbers(stream, "Matrix", count: 6) == [1, 0, 0, 1, 0, 0],
              !CGPDFDictionaryGetObject(stream, "Filter", nil) || name(stream, "Filter") == "FlateDecode",
              let length = integer(stream, "Length", fallback: 0), (1...4096).contains(length),
              let data = CGPDFStreamCopyData(reference, &format) as Data?, format == .raw, data.count <= 16384,
              let body = String(data: data, encoding: .ascii), let range = body.range(of: "(" + value + ")", options: .literal)
        else { throw forms }
        var tokens = body[..<range.lowerBound].split(whereSeparator: { $0.isWhitespace })[...]
        let tail = body[range.upperBound...].split(whereSeparator: { $0.isWhitespace })
        func take(_ word: Substring) -> Bool {
            guard tokens.first == word else { return false }
            tokens.removeFirst()
            return true
        }
        func number() throws -> CGFloat {
            guard let token = tokens.popFirst(), let value = Double(token), value.isFinite,
                  token.allSatisfy({ $0.isNumber || ".+-".contains($0) }) else { throw forms }
            return value
        }
        let marked = take("/Tx")
        guard (!marked || take("BMC")), take("q"), tail == (marked ? ["Tj", "ET", "Q", "EMC"] : ["Tj", "ET", "Q"])
        else { throw forms }
        var clip = rect
        if !take("BT") {
            let x = try number(), y = try number(), w = try number(), h = try number()
            guard w > 0, h > 0, take("re"), take("W"), take("n"), take("BT") else { throw forms }
            clip = rect.intersection(CGRect(x: rect.minX + x, y: rect.minY + y, width: w, height: h))
        }
        guard let font = tokens.popFirst(), let size = tokens.popFirst(), take("Tf") else { throw forms }
        let face = try helvetica(dictionary(stream, "Resources"), font, size)
        let first = try number()
        guard (0...1).contains(first) else { throw forms }
        let color: NSColor
        if take("g") {
            color = NSColor(deviceWhite: first, alpha: 1)
        } else {
            let green = try number(), blue = try number()
            guard (0...1).contains(green), (0...1).contains(blue), take("rg") else { throw forms }
            color = NSColor(deviceRed: first, green: green, blue: blue, alpha: 1)
        }
        let matrix = tokens.last == "Tm"
        guard !matrix || (take("1") && take("0") && take("0") && take("1")) else { throw forms }
        let x = try number(), y = try number()
        guard take(matrix ? "Tm" : "Td"), tokens.isEmpty else { throw forms }
        return (face, color, CGPoint(x: rect.minX + x, y: rect.minY + y), clip)
    }

    private static func printable(_ scalar: Unicode.Scalar) -> Bool {
        switch scalar.value {
        case 32...126, 0x2013...0x2014, 0x2018...0x2019, 0x201C...0x201D, 0x2026,
             0x3000...0x303F, 0x3400...0x4DBF, 0x4E00...0x9FFF, 0xFF01...0xFF5E, 0xFFE5: return true
        default: return false
        }
    }

    private static func fields(_ form: Dictionary, task: Operation?) throws -> [Dictionary: Field] {
        var generate: CGPDFBoolean = 0
        guard only(form, ["Fields", "DR", "DA", "NeedAppearances"]),
              !CGPDFDictionaryGetObject(form, "NeedAppearances", nil)
                || CGPDFDictionaryGetBoolean(form, "NeedAppearances", &generate),
              let fields = array(form, "Fields"), (1...256).contains(CGPDFArrayGetCount(fields)) else { throw forms }
        let defaultFace = generate != 0 ? try defaultFont(form) : nil
        var allowed = ["Type", "Subtype", "FT", "T", "V", "Rect", "P", "F", "Ff"]
        // For a supplied normal appearance these editing defaults do not draw.
        if defaultFace == nil { allowed += ["AP", "DA", "DV", "MaxLen", "TU", "Q"] }
        var result: [Dictionary: Field] = [:]
        var identifiers = Set<String>()
        for i in 0..<CGPDFArrayGetCount(fields) {
            if task?.isCancelled == true { throw CancellationError() }
            var entry: Dictionary?
            guard CGPDFArrayGetDictionary(fields, i, &entry), let field = entry, result[field] == nil,
                  only(field, allowed),
                  !CGPDFDictionaryGetObject(field, "Type", nil) || name(field, "Type") == "Annot",
                  name(field, "Subtype") == "Widget", name(field, "FT") == "Tx",
                  let identifier = string(field, "T"), !identifier.isEmpty, identifiers.insert(identifier).inserted,
                  let flags = integer(field, "F", fallback: 0), flags == 0 || flags == 4,
                  let options = integer(field, "Ff", fallback: 0), options == 0 || options == 1,
                  let value = string(field, "V"), !value.isEmpty, value.unicodeScalars.allSatisfy(printable)
            else { throw forms }
            let points = try numbers(field, "Rect", count: 4)
            let rect = CGRect(x: points[0], y: points[1], width: points[2] - points[0], height: points[3] - points[1])
            guard rect.size.width > 0, rect.size.height > 0, rect.maxX <= 14400, rect.maxY <= 14400 else { throw forms }
            var color = NSColor.black, clip = rect
            var origin = CGPoint.zero
            let face: NSFont
            if let defaultFace {
                face = defaultFace
            } else {
                (face, color, origin, clip) = try appearance(field, value: value, rect: rect)
            }
            let attributes: [NSAttributedString.Key: Any] = [.font: face, .foregroundColor: color,
                                                            .ligature: 0, .kern: 0]
            let line = CTLineCreateWithAttributedString(NSAttributedString(string: value, attributes: attributes))
            guard let runs = CTLineGetGlyphRuns(line) as? [CTRun], !runs.isEmpty else { throw forms }
            for run in runs {
                var glyphs = [CGGlyph](repeating: 0, count: CTRunGetGlyphCount(run))
                CTRunGetGlyphs(run, CFRange(), &glyphs)
                guard !glyphs.isEmpty, !glyphs.contains(0) else { throw forms }
            }
            var ascent: CGFloat = 0, descent: CGFloat = 0
            let width = CTLineGetTypographicBounds(line, &ascent, &descent, nil)
            if defaultFace != nil {
                guard width + 4 <= rect.width, ascent + descent + 2 <= rect.height else { throw forms }
                origin = CGPoint(x: rect.minX + 2, y: rect.midY - (ascent - descent) / 2)
            }
            let bounds = CTLineGetBoundsWithOptions(line, .useGlyphPathBounds).offsetBy(dx: origin.x, dy: origin.y)
            guard !bounds.isEmpty, clip.contains(bounds) else { throw forms }
            result[field] = Field(value: value, rect: rect, line: line, origin: origin)
        }
        return result
    }

    static func render(_ pdf: CGPDFDocument, catalog: CGPDFDictionaryRef, task: Operation?) throws -> PDFDocument {
        let hasForm = CGPDFDictionaryGetObject(catalog, "AcroForm", nil)
        let failure = hasForm ? forms : actions
        if CGPDFDictionaryGetObject(catalog, "OpenAction", nil), !initialPage(catalog, in: pdf) { throw actions }
        guard !pdf.isEncrypted, pdf.allowsCopying, pdf.allowsPrinting, (1...256).contains(pdf.numberOfPages),
              only(catalog, ["Type", "Pages", "Version", "AcroForm", "OpenAction", "Lang", "Metadata"]) else { throw failure }
        var unmatched: [Dictionary: Field] = [:]
        if hasForm {
            guard let form = dictionary(catalog, "AcroForm") else { throw forms }
            unmatched = try fields(form, task: task)
        }

        let data = NSMutableData()
        guard let consumer = CGDataConsumer(data: data), let output = CGContext(consumer: consumer, mediaBox: nil, nil)
        else { throw failure }
        var displayed: [(Int, Field)] = []
        for n in 1...pdf.numberOfPages {
            if task?.isCancelled == true { throw CancellationError() }
            guard let page = pdf.page(at: n), let dict = page.dictionary, page.rotationAngle == 0,
                  !CGPDFDictionaryGetObject(dict, "UserUnit", nil) else { throw failure }
            var media = page.getBoxRect(.mediaBox)
            guard media.origin == .zero, media == page.getBoxRect(.cropBox),
                  (1...14400).contains(media.width), (1...14400).contains(media.height) else { throw failure }
            var widgets: [Field] = []
            if CGPDFDictionaryGetObject(dict, "Annots", nil) {
                guard let annotations = array(dict, "Annots"), CGPDFArrayGetCount(annotations) <= unmatched.count
                else { throw failure }
                for i in 0..<CGPDFArrayGetCount(annotations) {
                    var entry: Dictionary?
                    guard CGPDFArrayGetDictionary(annotations, i, &entry), let entry,
                          let field = unmatched.removeValue(forKey: entry), media.contains(field.rect),
                          !CGPDFDictionaryGetObject(entry, "P", nil) || dictionary(entry, "P") == dict,
                          !widgets.contains(where: { $0.rect.intersects(field.rect) }) else { throw forms }
                    widgets.append(field)
                }
            }
            let box = Data(bytes: &media, count: MemoryLayout<CGRect>.size)
            output.beginPDFPage([kCGPDFContextMediaBox: box] as CFDictionary)
            output.saveGState()
            output.drawPDFPage(page)
            output.restoreGState()
            for field in widgets {
                output.saveGState()
                output.clip(to: field.rect)
                output.textMatrix = .identity
                output.textPosition = field.origin
                CTLineDraw(field.line, output)
                output.restoreGState()
                displayed.append((n - 1, field))
            }
            output.endPDFPage()
            guard data.length <= 64 * 1024 * 1024 else { throw failure }
        }
        output.closePDF()
        guard unmatched.isEmpty else { throw forms }
        if task?.isCancelled == true { throw CancellationError() }
        guard data.length <= 64 * 1024 * 1024,
              let result = PDFDocument(data: data as Data), result.pageCount == pdf.numberOfPages,
              result.allowsCopying == pdf.allowsCopying else { throw failure }
        for (index, field) in displayed {
            if task?.isCancelled == true { throw CancellationError() }
            guard let page = result.page(at: index),
                  let selection = page.selection(for: field.rect), let text = selection.string,
                  text.utf16.elementsEqual(field.value.utf16),
                  field.rect.contains(selection.bounds(for: page)) else { throw forms }
        }
        return result
    }
}
