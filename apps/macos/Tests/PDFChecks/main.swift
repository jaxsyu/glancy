import PDFKit

let root = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)

// Inspect the actual vector page, independently of PDFKit's extracted text.
func checkInk(_ page: PDFPage, inside rect: CGRect, blue: Bool) {
    for scale in [1, 2] {
        let w = Int(rect.width) * scale, h = Int(rect.height) * scale
        let bitmap = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                               space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        bitmap.setFillColor(gray: 1, alpha: 1)
        bitmap.fill(CGRect(x: 0, y: 0, width: w, height: h))
        bitmap.scaleBy(x: CGFloat(scale), y: CGFloat(scale))
        bitmap.translateBy(x: -rect.minX, y: -rect.minY)
        bitmap.drawPDFPage(page.pageRef!)
        let bytes = bitmap.data!.assumingMemoryBound(to: UInt8.self)
        var ink = 0
        for i in 0..<(w * h) where bytes[i * 4] < 180 {
            precondition(i / w > 0 && i / w < h - 1 && i % w > 0 && i % w < w - 1)
            if blue { precondition(Int(bytes[i * 4 + 2]) - Int(bytes[i * 4]) > 20) }
            ink += 1
        }
        precondition(ink > 25 * scale * scale)
    }
}
// The original functional fixture is a blank page. Validate it here because
// the desktop ready probe deliberately requires visible document text.
let blank = try PassivePDF.open(Data(contentsOf: root.appendingPathComponent("action-empty.pdf")))
precondition(blank.pageCount == 1 && blank.page(at: 0)?.annotations.isEmpty == true)
precondition(!CGPDFDictionaryGetObject(blank.documentRef!.catalog!, "OpenAction", nil))
print("blank initial page verified")
let blocked = ["form-unsafe", "form-hidden", "form-missing", "form-appearance", "form-narrow", "form-xfa",
               "form-cjk-overflow", "form-cjk-control", "form-cjk-missing", "form-cjk-bidi",
               "form-static-wrong", "form-static-clip", "form-static-matrix", "form-static-action", "form-static-extra",
               "form-orphan", "form-wrong-page", "attachment", "action-wrong", "action-remote",
               "action-unsafe", "action-chain", "action-page", "action-extra", "action-files", "action-script"]
let values = ["form": "6400", "form-other": "Value 951", "form-cjk": "预算金额", "form-cjk-mixed": "研发部 Q4 预算 6400 元",
              "form-static": "6400", "form-static-left": "6400", "form-static-compressed": "6400"]
for name in ["highlight", "highlight-action", "highlight-additional", "action", "action-fit", "action-goto"]
    + values.keys.sorted() + blocked {
    let data = try Data(contentsOf: root.appendingPathComponent(name + ".pdf"))
    let protected = blocked.contains(name)
    do {
        let document = try PassivePDF.open(data)
        precondition(!protected)
        guard let page = document.page(at: 0) else { fatalError("Missing page") }
        precondition(page.string?.contains("Budget 72846") == true)
        if name == "highlight" {
            precondition(page.annotations.count == 1)
            let mark = page.annotations[0]
            precondition(mark.type == "Highlight" && mark.quadrilateralPoints?.count == 4)
            precondition(mark.action == nil && mark.value(forAnnotationKey: .additionalActions) == nil)
        } else {
            precondition(page.annotations.isEmpty, "Retained action-bearing annotation")
        }
        if name.hasPrefix("form") || name.hasPrefix("action") {
            precondition(document.allowsCopying && document.pageCount == 1)
            guard let catalog = document.documentRef?.catalog else { fatalError("Missing catalog") }
            for key in ["AcroForm", "OpenAction", "AA", "JavaScript", "EmbeddedFiles"] {
                precondition(!CGPDFDictionaryGetObject(catalog, key, nil))
            }
            if name.hasPrefix("form") {
                guard let expected = values[name] else { fatalError("Unexpected field") }
                let rect = CGRect(x: 60, y: 490, width: 200, height: 30)
                guard let hit = page.selection(for: rect) else { fatalError("Missing field") }
                precondition(hit.string == expected && rect.contains(hit.bounds(for: page)))
                precondition(document.findString(expected).count == 1)
                checkInk(page, inside: rect, blue: name == "form-static" || name == "form-static-compressed")
                if name.hasPrefix("form-static") {
                    let left: CGFloat = name == "form-static-left" ? 63 : 144
                    precondition(abs(hit.bounds(for: page).minX - left) < 1)
                }
                print(name, "readable field", expected, hit.bounds(for: page))
            }
            let cancelled = Operation()
            cancelled.cancel()
            do { _ = try PassivePDF.open(data, task: cancelled); fatalError("cancel ignored") }
            catch is CancellationError {}
        }
        let after = try Data(contentsOf: root.appendingPathComponent(name + ".pdf"))
        precondition(data == after)
        print(name, "retained highlights", page.annotations.count)
    } catch ReadError.active {
        precondition(protected, "Unexpected rejection of \(name)")
        print(name, "rejected before display")
    }
}

for name in ["scan", "scan-first", "unreadable", "restricted", "locked", "damaged", "unknown"] {
    let data = try Data(contentsOf: root.appendingPathComponent(name + ".pdf"))
    do {
        let document = try PassivePDF.open(data)
        switch name {
        case "scan", "scan-first":
            precondition(document.pageCount == 2 && PDFReader.TextLayer.inspect(document.page(at: 0)) == .empty)
            precondition(PDFReader.TextLayer.inspect(document.page(at: 1)) == (name == "scan" ? .empty : .available))
        case "unreadable":
            precondition(PDFReader.TextLayer.inspect(document.page(at: 0)) == .failed)
        case "restricted":
            precondition(!document.isLocked && !document.allowsCopying && document.pageCount == 1)
        default: fatalError("Unexpectedly opened \(name)")
        }
    } catch ReadError.locked {
        precondition(name == "locked")
    } catch ReadError.damaged {
        precondition(name == "damaged")
    } catch ReadError.unsupported {
        precondition(name == "unknown")
    }
    print(name, "verified")
}
