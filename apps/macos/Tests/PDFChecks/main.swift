import PDFKit

let root = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
for name in ["highlight", "highlight-action", "highlight-additional", "form", "action"] {
    let data = try Data(contentsOf: root.appendingPathComponent(name + ".pdf"))
    let protected = name == "form" || name == "action"
    do {
        let document = try PassivePDF.open(data)
        precondition(!protected)
        guard let page = document.page(at: 0) else { fatalError("Missing page") }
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
