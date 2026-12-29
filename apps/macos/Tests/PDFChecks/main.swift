import PDFKit

let root = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
// The original functional fixture is a blank page. Validate it here because
// the desktop ready probe deliberately requires visible document text.
let blank = try PassivePDF.open(Data(contentsOf: root.appendingPathComponent("action-empty.pdf")))
precondition(blank.pageCount == 1 && blank.page(at: 0)?.annotations.isEmpty == true)
precondition(!CGPDFDictionaryGetObject(blank.documentRef!.catalog!, "OpenAction", nil))
print("blank initial page verified")
let blocked = ["form-unsafe", "form-hidden", "form-missing", "form-appearance", "form-narrow", "form-xfa",
               "form-orphan", "form-wrong-page", "attachment", "action-wrong", "action-remote",
               "action-unsafe", "action-chain", "action-page", "action-extra", "action-files", "action-script"]
for name in ["highlight", "highlight-action", "highlight-additional", "form", "form-other", "action", "action-fit", "action-goto"] + blocked {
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
                let expected = name == "form" ? "6400" : "Value 951"
                let rect = CGRect(x: 60, y: 490, width: 200, height: 30)
                guard let hit = page.selection(for: rect) else { fatalError("Missing field") }
                precondition(hit.string == expected && rect.contains(hit.bounds(for: page)))
                precondition(document.findString(expected).count == 1)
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
        precondition(protected)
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
