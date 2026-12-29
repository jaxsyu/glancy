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
        let baseline: CGFloat
    }

    // Do not guess appearances. Accept only flat, single-line text widgets
    // using a standard Helvetica default appearance and unambiguous values.
    private static func fields(_ form: Dictionary) throws -> [Dictionary: Field] {
        var generate: CGPDFBoolean = 0
        guard only(form, ["Fields", "DR", "DA", "NeedAppearances"]),
              CGPDFDictionaryGetBoolean(form, "NeedAppearances", &generate), generate != 0,
              let fields = array(form, "Fields"), (1...256).contains(CGPDFArrayGetCount(fields)),
              let resources = dictionary(form, "DR"), only(resources, ["Font"]),
              let fonts = dictionary(resources, "Font"), let appearance = string(form, "DA") else { throw forms }
        let tokens = appearance.split(whereSeparator: { $0.isWhitespace })
        guard tokens.count == 5, tokens[0].first == "/", tokens.suffix(3) == ["Tf", "0", "g"],
              let size = Double(tokens[1]), (4...72).contains(size),
              let font = dictionary(fonts, String(tokens[0].dropFirst())),
              only(font, ["Type", "Subtype", "BaseFont", "Encoding"]),
              name(font, "Subtype") == "Type1", name(font, "BaseFont") == "Helvetica",
              !CGPDFDictionaryGetObject(font, "Encoding", nil) || name(font, "Encoding") == "WinAnsiEncoding",
              let face = NSFont(name: "Helvetica", size: size) else { throw forms }

        var result: [Dictionary: Field] = [:]
        var identifiers = Set<String>()
        for i in 0..<CGPDFArrayGetCount(fields) {
            var entry: Dictionary?
            guard CGPDFArrayGetDictionary(fields, i, &entry), let field = entry, result[field] == nil,
                  only(field, ["Type", "Subtype", "FT", "T", "V", "Rect", "P", "F", "Ff"]),
                  !CGPDFDictionaryGetObject(field, "Type", nil) || name(field, "Type") == "Annot",
                  name(field, "Subtype") == "Widget", name(field, "FT") == "Tx",
                  let identifier = string(field, "T"), !identifier.isEmpty, identifiers.insert(identifier).inserted,
                  let flags = integer(field, "F", fallback: 0), flags == 0 || flags == 4,
                  let options = integer(field, "Ff", fallback: 0), options == 0 || options == 1,
                  let value = string(field, "V"), !value.isEmpty, value.utf8.allSatisfy({ (32...126).contains($0) }),
                  let bounds = array(field, "Rect"), CGPDFArrayGetCount(bounds) == 4 else { throw forms }
            var points = [CGFloat](repeating: 0, count: 4)
            for j in 0..<4 {
                guard CGPDFArrayGetNumber(bounds, j, &points[j]), points[j].isFinite else { throw forms }
            }
            let rect = CGRect(x: points[0], y: points[1], width: points[2] - points[0], height: points[3] - points[1])
            let line = CTLineCreateWithAttributedString(NSAttributedString(string: value, attributes: [.font: face]))
            var ascent: CGFloat = 0, descent: CGFloat = 0
            let width = CTLineGetTypographicBounds(line, &ascent, &descent, nil)
            guard width + 4 <= rect.size.width, ascent + descent + 2 <= rect.size.height else { throw forms }
            result[field] = Field(value: value, rect: rect, line: line, baseline: rect.midY - (ascent - descent) / 2)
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
            unmatched = try fields(form)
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
                output.textMatrix = .identity
                output.textPosition = CGPoint(x: field.rect.minX + 2, y: field.baseline)
                CTLineDraw(field.line, output)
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
                  let selection = page.selection(for: field.rect), selection.string == field.value,
                  field.rect.contains(selection.bounds(for: page)) else { throw forms }
        }
        return result
    }
}
