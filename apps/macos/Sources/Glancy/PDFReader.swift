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
    weak var reader: PDFReader?

    override func setFrameSize(_ newSize: NSSize) {
        guard newSize != frame.size, let reader, let page = currentPage else {
            super.setFrameSize(newSize)
            return
        }
        // Capture the page before PDFKit moves the viewport midpoint.
        reader.adjustLayout(keeping: page) { super.setFrameSize(newSize) }
    }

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
    enum ZoomMode: Int { case width, page, manual }

    // PDFKit supplies a selection but no request ID. Give every search its
    // own callback target, including consecutive searches for the same word.
    private final class Search: NSObject, PDFDocumentDelegate {
        weak var reader: PDFReader?
        let query: String
        var navigateToFirst: Bool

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
    private(set) var zoomMode = ZoomMode.width
    private var adjusting = false
    private(set) var hits: [PDFSelection] = []
    private(set) var current = -1
    private(set) var shortened = false
    private var search: Search?
    var query: String { search?.query ?? "" }
    var changed: (() -> Void)?

    init() {
        view.displayMode = .singlePageContinuous
        view.displayDirection = .vertical
        // In continuous mode PDFKit's autoScales fits the widest page.
        view.autoScales = false
        view.enableDataDetectors = false
        view.reader = self
    }

    func display(_ pdf: PDFDocument) {
        let previous = pageNumber
        let scale = view.scaleFactor
        let visible = view.currentDestination?.point
        let oldBounds = view.currentPage?.bounds(for: view.displayBox)
        let oldRotation = view.currentPage?.rotation
        shortened = previous > pdf.pageCount
        cancelSearch()
        guard let page = pdf.page(at: min(max(previous, 1), pdf.pageCount) - 1) else { return }
        adjusting = true
        view.document = pdf
        if zoomMode == .manual, view.scaleFactor != scale { view.scaleFactor = scale }
        adjusting = false
        // A bookmark may have been selected while the replacement was loading.
        // Keep the visible point only when the same page geometry is available.
        if !shortened, previous > 0, let visible, zoomMode != .page,
           let oldBounds, oldBounds == page.bounds(for: view.displayBox), oldRotation == page.rotation,
           (oldBounds.minY...oldBounds.maxY).contains(visible.y) {
            navigate(to: page, point: visible)
        } else {
            navigate(to: page)
        }
    }

    var viewport: NSRect {
        guard let clip = view.documentView?.enclosingScrollView?.contentView else { return view.bounds }
        return view.convert(clip.bounds, from: clip)
    }

    @discardableResult
    private func fit(_ page: PDFPage) -> Bool {
        guard zoomMode != .manual else { return false }
        let box = page.bounds(for: view.displayBox)
        let rotated = page.rotation % 180 != 0
        let margins = view.pageBreakMargins
        let width = (rotated ? box.height : box.width) + margins.left + margins.right
        let height = (rotated ? box.width : box.height) + margins.top + margins.bottom
        let available = viewport
        guard width > 0, height > 0, available.width > 0, available.height > 0 else { return false }
        let horizontal = available.width / width
        let target = zoomMode == .width ? horizontal : min(horizontal, available.height / height)
        guard target.isFinite, target > 0, abs(view.scaleFactor - target) > 0.00001 else { return false }
        if target < view.minScaleFactor { view.minScaleFactor = target }
        view.scaleFactor = target
        return true
    }

    // PDFKit can retain the previous horizontal offset in a mixed-size document.
    // Correct only the necessary axes without adding resize events to page history.
    private func align(_ page: PDFPage) {
        guard let content = view.documentView else { return }
        let frame = view.convert(page.bounds(for: view.displayBox), from: page)
        let area = viewport
        let center = zoomMode != .manual || frame.width <= area.width || !frame.intersects(area)
        let dx = center ? frame.midX - area.midX : 0
        var dy: CGFloat = 0
        if frame.height <= area.height {
            dy = frame.midY - area.midY
        } else if view.currentPage !== page {
            dy = frame.maxY < area.midY ? frame.maxY - area.maxY : frame.minY - area.minY
        }
        guard abs(dx) > 0.5 || abs(dy) > 0.5 else { return }
        content.scroll(content.convert(NSPoint(x: area.minX + dx, y: area.minY + dy), from: view))
    }

    // Scale and reposition as a single operation. PDFKit can synchronously
    // report intermediate page and scale changes from either step.
    fileprivate func adjustLayout(keeping page: PDFPage, _ change: () -> Void) {
        guard !adjusting else { change(); return }
        adjusting = true
        defer { adjusting = false }
        // Keep a visible hit in view, but never pull the reader back to an
        // off-screen result or to a selection on another page.
        var match: NSRect?
        if hits.indices.contains(current), let selection = view.currentSelection,
           selection.pages.contains(page) {
            let rect = selection.bounds(for: page)
            if viewport.intersects(view.convert(rect, from: page)) { match = rect }
        }
        change()
        fit(page)
        align(page)
        if let match, let content = view.documentView {
            let rect = view.convert(match, from: page)
            if !viewport.intersects(rect) { content.scrollToVisible(content.convert(rect, from: view)) }
        }
    }

    func pageDidChange() {
        guard !adjusting, zoomMode != .manual, let page = view.currentPage else { return }
        adjusting = true
        defer { adjusting = false }
        if fit(page) { align(page) }
    }

    func setZoomMode(_ mode: ZoomMode) {
        guard let page = view.currentPage else { return }
        adjustLayout(keeping: page) { zoomMode = mode }
    }

    func zoom(inward: Bool) {
        guard let page = view.currentPage else { return }
        adjustLayout(keeping: page) {
            zoomMode = .manual
            if inward { view.zoomIn(nil) } else { view.zoomOut(nil) }
        }
    }

    func scaleDidChange() -> Bool {
        // Track native pinch zoom as well as the toolbar buttons.
        guard !adjusting, view.document != nil else { return false }
        zoomMode = .manual
        return true
    }

    var pageCount: Int { view.document?.pageCount ?? 0 }

    var pageNumber: Int {
        guard let doc = view.document, let page = view.currentPage, page.document === doc else { return 0 }
        let index = doc.index(for: page)
        return (0..<pageCount).contains(index) ? index + 1 : 0
    }

    @discardableResult
    func jump(_ number: Int) -> Bool {
        guard let doc = view.document, number > 0, number <= doc.pageCount,
              let page = doc.page(at: number - 1) else { return false }
        navigate(to: page)
        return true
    }

    func jump(input: String) -> Bool {
        guard input.allSatisfy({ $0.isASCII && $0.isNumber }), let number = Int(input) else { return false }
        return jump(number)
    }

    // Check only the root link on first display. Let PDFKit resolve the tree
    // and its named destinations when the reader actually opens the menu.
    var hasBookmarks: Bool {
        var outline: CGPDFDictionaryRef?
        guard let catalog = view.document?.documentRef?.catalog,
              CGPDFDictionaryGetDictionary(catalog, "Outlines", &outline), let outline else { return false }
        return CGPDFDictionaryGetDictionary(outline, "First", nil)
    }

    func forEachBookmark(_ visit: (PDFOutline, Int) -> Void) {
        guard let root = view.document?.outlineRoot else { return }
        var stack = [(root, 0)]
        while let (parent, index) = stack.popLast() {
            guard index < parent.numberOfChildren else { continue }
            stack.append((parent, index + 1))
            if let child = parent.child(at: index) {
                visit(child, stack.count - 1)
                stack.append((child, 0))
            }
        }
    }

    func jump(bookmark: PDFOutline) -> Bool {
        // Read only local destinations. Never perform the source action or its chain.
        guard let doc = view.document, bookmark.document === doc,
              let destination = bookmark.destination, let page = destination.page,
              page.document === doc, (0..<doc.pageCount).contains(doc.index(for: page)) else { return false }
        var point = destination.point
        let bounds = page.bounds(for: view.displayBox)
        let unset = kPDFDestinationUnspecifiedValue
        if point.x == unset && point.y == unset, let fit = fitPoint(bookmark, in: doc) { point = fit }
        guard point.x == unset || (bounds.minX...bounds.maxX).contains(point.x),
              point.y == unset || (bounds.minY...bounds.maxY).contains(point.y) else { return false }
        if point.x == unset && point.y == unset {
            navigate(to: page)
        } else {
            let target = NSPoint(x: point.x == unset ? bounds.minX : point.x,
                                 y: point.y == unset ? bounds.maxY : point.y)
            navigate(to: page, point: target)
        }
        return true
    }

    private func navigate(to page: PDFPage, point: NSPoint? = nil, selection: PDFSelection? = nil) {
        // Continue collecting matches, but a pending first hit no longer owns the viewport.
        search?.navigateToFirst = false
        adjusting = true
        defer { adjusting = false }
        fit(page)
        if let selection {
            view.setCurrentSelection(selection, animate: false)
            view.go(to: selection)
        } else if let point, zoomMode != .page {
            position(page, at: point)
        } else {
            view.go(to: page)
        }
        align(page)
    }

    private func position(_ page: PDFPage, at point: NSPoint) {
        // PDFKit reports the page at the viewport midpoint. Keep that midpoint
        // on the target page even when a bookmark is near its bottom edge.
        let bounds = page.bounds(for: view.displayBox)
        let height = view.convert(view.bounds, to: page).height
        let top = min(bounds.maxY, max(point.y, bounds.minY + height / 2 + 1))
        view.go(to: PDFDestination(page: page, at: NSPoint(x: point.x, y: top)))
    }

    // PDFKit exposes the page but leaves both point components unspecified
    // for FitH/FitV. Read only the selected entry's explicit coordinates.
    private func fitPoint(_ bookmark: PDFOutline, in document: PDFDocument) -> NSPoint? {
        var path: [Int] = []
        var node = bookmark
        while let parent = node.parent {
            path.append(node.index)
            node = parent
        }
        var item: CGPDFDictionaryRef?
        guard let catalog = document.documentRef?.catalog,
              CGPDFDictionaryGetDictionary(catalog, "Outlines", &item) else { return nil }
        for index in path.reversed() {
            for sibling in 0...index {
                guard let current = item,
                      CGPDFDictionaryGetDictionary(current, sibling == 0 ? "First" : "Next", &item) else { return nil }
            }
        }
        var array: CGPDFArrayRef?
        var action: CGPDFDictionaryRef?
        guard let item else { return nil }
        if !CGPDFDictionaryGetArray(item, "Dest", &array),
           CGPDFDictionaryGetDictionary(item, "A", &action), let action {
            CGPDFDictionaryGetArray(action, "D", &array)
        }
        var name: UnsafePointer<CChar>?
        var value: CGPDFReal = 0
        guard let array, CGPDFArrayGetName(array, 1, &name), let name,
              CGPDFArrayGetNumber(array, 2, &value) else { return nil }
        switch String(cString: name) {
        case "FitH", "FitBH": return NSPoint(x: kPDFDestinationUnspecifiedValue, y: value)
        case "FitV", "FitBV": return NSPoint(x: value, y: kPDFDestinationUnspecifiedValue)
        case "FitR":
            var top: CGPDFReal = 0
            guard CGPDFArrayGetNumber(array, 5, &top) else { return nil }
            return NSPoint(x: value, y: top)
        default: return nil
        }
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
        view.reader = nil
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
        guard let page = selection.pages.first else { return }
        navigate(to: page, selection: selection)
    }
}
