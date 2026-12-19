import PDFKit

let root = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
for name in ["highlight", "highlight-action", "highlight-additional", "form", "action"] {
    let data = try Data(contentsOf: root.appendingPathComponent(name + ".pdf"))
    let protected = name == "form" || name == "action"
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
