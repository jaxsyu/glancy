import AppKit
import PDFKit

enum ReadError: LocalizedError {
    case invalid, active, empty
    var errorDescription: String? {
        switch self {
        case .active: return "文档包含主动内容，已停止打开。"
        case .invalid: return "无法读取文档，请检查文件格式和权限。"
        case .empty: return "文件暂时为空，等待更新。"
        }
    }
}

/// Inspect the same immutable bytes we pass to PDFKit. Do not load form
/// scripts or open actions, and detach interactive annotations in memory.
enum PassivePDF {
    static func open(_ data: Data, task: Operation? = nil) throws -> PDFDocument {
        guard let source = CGDataProvider(data: data as CFData), let pdf = CGPDFDocument(source),
              let root = pdf.catalog, pdf.isUnlocked, pdf.numberOfPages > 0 else { throw ReadError.invalid }
        func contains(_ dict: CGPDFDictionaryRef, _ keys: [String]) -> Bool {
            keys.contains { CGPDFDictionaryGetObject(dict, $0, nil) }
        }
        var names: CGPDFDictionaryRef?
        if contains(root, ["AA", "OpenAction", "AcroForm"]) { throw ReadError.active }
        if CGPDFDictionaryGetDictionary(root, "Names", &names), let names,
           contains(names, ["JavaScript", "EmbeddedFiles"]) { throw ReadError.active }
        for n in 1...pdf.numberOfPages {
            if task?.isCancelled == true { throw CancellationError() }
            guard let dict = pdf.page(at: n)?.dictionary else { throw ReadError.invalid }
            if contains(dict, ["AA"]) { throw ReadError.active }
        }
        guard let result = PDFDocument(data: data), !result.isLocked, result.pageCount > 0 else { throw ReadError.invalid }
        for i in 0..<result.pageCount {
            if task?.isCancelled == true { throw CancellationError() }
            guard let page = result.page(at: i) else { throw ReadError.invalid }
            for annotation in page.annotations {
                let highlight = staticHighlight(annotation)
                page.removeAnnotation(annotation)
                if let highlight { page.addAnnotation(highlight) }
            }
        }
        return result
    }

    // Rebuild only the visible markup. Never reattach the source dictionary,
    // its actions, popup, appearance stream or associated files.
    private static func staticHighlight(_ source: PDFAnnotation) -> PDFAnnotation? {
        // PDFKit returns "Highlight" here and "/Highlight" for the subtype constant.
        guard source.type == "Highlight", source.shouldDisplay,
              source.value(forAnnotationKey: .action) == nil,
              source.value(forAnnotationKey: .additionalActions) == nil,
              !source.bounds.isEmpty, !source.bounds.isInfinite,
              let points = source.quadrilateralPoints, !points.isEmpty, points.count.isMultiple(of: 4),
              points.allSatisfy({ $0.pointValue.x.isFinite && $0.pointValue.y.isFinite }) else { return nil }
        let mark = PDFAnnotation(bounds: source.bounds, forType: .highlight, withProperties: nil)
        mark.quadrilateralPoints = points
        mark.color = source.color
        return mark
    }
}

final class PassiveView: PDFView {
    override func perform(_ action: PDFAction) {}

    override func copy(_ sender: Any?) {
        writePlainText(to: .general)
    }

    func writePlainText(to pasteboard: NSPasteboard) {
        guard document?.allowsCopying == true, let string = currentSelection?.string else { return }
        pasteboard.clearContents()
        pasteboard.setString(string, forType: .string)
    }
}

final class PDFReader {
    // PDFKit supplies a selection but no request ID. Give every search its
    // own callback target, including consecutive searches for the same word.
    private final class Search: NSObject, PDFDocumentDelegate {
        weak var reader: PDFReader?
        let query: String
        let navigateToFirst: Bool

        init(_ query: String, reader: PDFReader, navigateToFirst: Bool) {
            self.query = query
            self.reader = reader
            self.navigateToFirst = navigateToFirst
        }

        func didMatchString(_ instance: PDFSelection) {
            guard let reader, reader.search === self,
                  let document = reader.view.document,
                  instance.pages.first?.document === document,
                  instance.string?.caseInsensitiveCompare(query) == .orderedSame else { return }
            reader.hits.append(instance)
            if reader.hits.count == 1 {
                if navigateToFirst {
                    reader.step(1)
                } else if reader.view.currentPage === instance.pages.first, reader.view.currentSelection == nil {
                    // Restore an on-page highlight without moving the viewport.
                    reader.current = 0
                    reader.view.setCurrentSelection(instance, animate: false)
                }
            }
            reader.changed?()
        }
    }

    let view = PassiveView()
    private(set) var hits: [PDFSelection] = []
    private(set) var current = -1
    private var search: Search?
    var query: String { search?.query ?? "" }
    var changed: (() -> Void)?

    init() {
        view.displayMode = .singlePageContinuous
        view.displayDirection = .vertical
        view.autoScales = true
        view.enableDataDetectors = false
    }

    func display(_ pdf: PDFDocument) {
        let previous = pageNumber
        cancelSearch()
        view.document = pdf
        view.autoScales = true
        jump(min(max(previous, 1), pdf.pageCount))
    }

    var pageNumber: Int {
        guard let doc = view.document, let page = view.currentPage else { return 0 }
        return doc.index(for: page) + 1
    }

    func jump(_ number: Int) {
        guard let doc = view.document, number > 0, number <= doc.pageCount,
              let page = doc.page(at: number - 1) else { return }
        view.go(to: page)
    }

    private func cancelSearch() {
        search = nil
        view.document?.delegate = nil
        view.document?.cancelFindString()
        hits = []
        current = -1
        view.clearSelection()
    }

    func unload() {
        changed = nil
        cancelSearch()
        view.document = nil
    }

    func find(_ string: String, navigateToFirst: Bool = true) {
        cancelSearch()
        if !string.isEmpty {
            let request = Search(string, reader: self, navigateToFirst: navigateToFirst)
            search = request
            view.document?.delegate = request
            view.document?.beginFindString(string, withOptions: .caseInsensitive)
        }
        changed?()
    }

    func step(_ direction: Int) {
        guard !hits.isEmpty else { return }
        if current < 0 {
            current = direction > 0 ? 0 : hits.count - 1
        } else {
            current = (current + direction + hits.count) % hits.count
        }
        let selection = hits[current]
        view.setCurrentSelection(selection, animate: false)
        view.go(to: selection)
    }
}
