import AppKit
import PDFKit

enum ReadError: LocalizedError {
    enum ActiveContent {
        case forms, documentActions, scriptsOrFiles, pageActions

        var title: String {
            switch self {
            case .forms: return L10n.text("pdf.content.forms")
            case .documentActions: return L10n.text("pdf.content.documentActions")
            case .scriptsOrFiles: return L10n.text("pdf.content.scriptsOrFiles")
            case .pageActions: return L10n.text("pdf.content.pageActions")
            }
        }
    }

    case invalid, empty, locked, damaged, unsupported, active(ActiveContent)

    var errorDescription: String? {
        switch self {
        case .locked: return L10n.text("pdf.error.locked")
        case .damaged: return L10n.text("pdf.error.damaged")
        case .unsupported: return L10n.text("pdf.error.unsupported")
        case .active(let reason): return L10n.format("pdf.error.active", reason.title)
        case .invalid: return L10n.text("document.error.invalid")
        case .empty: return L10n.text("document.error.empty")
        }
    }
}

/// Preflight immutable bytes before using PDFKit. Catalog actions and forms
/// can only enter the viewer via a validated static copy.
enum PassivePDF {
    static func open(_ data: Data, task: Operation? = nil) throws -> PDFDocument {
        guard let source = CGDataProvider(data: data as CFData), let pdf = CGPDFDocument(source) else {
            if data.starts(with: "%PDF-".utf8), data.range(of: Data("%%EOF".utf8), options: .backwards) == nil {
                throw ReadError.damaged
            }
            throw ReadError.unsupported
        }
        if pdf.isEncrypted && !pdf.isUnlocked { throw ReadError.locked }
        guard pdf.isUnlocked, let root = pdf.catalog, pdf.numberOfPages > 0 else { throw ReadError.unsupported }
        func contains(_ dict: CGPDFDictionaryRef, _ keys: [String]) -> Bool {
            keys.contains { CGPDFDictionaryGetObject(dict, $0, nil) }
        }
        var names: CGPDFDictionaryRef?
        if contains(root, ["AA"]) { throw ReadError.active(.documentActions) }
        if contains(root, ["AF", "JavaScript", "EmbeddedFiles"]) { throw ReadError.active(.scriptsOrFiles) }
        if CGPDFDictionaryGetDictionary(root, "Names", &names), let names,
           contains(names, ["JavaScript", "EmbeddedFiles"]) { throw ReadError.active(.scriptsOrFiles) }
        let needsCopy = contains(root, ["AcroForm", "OpenAction"])
        for n in 1...pdf.numberOfPages {
            if task?.isCancelled == true { throw CancellationError() }
            guard let dict = pdf.page(at: n)?.dictionary else { throw ReadError.damaged }
            if contains(dict, ["AA"]) { throw ReadError.active(.pageActions) }
            if contains(dict, ["AF"]) { throw ReadError.active(.scriptsOrFiles) }
            // Orphan widgets must not silently disappear when annotations
            // are removed. The static path checks every widget separately.
            var annotations: CGPDFArrayRef?
            if !needsCopy, CGPDFDictionaryGetArray(dict, "Annots", &annotations), let annotations {
                for index in 0..<CGPDFArrayGetCount(annotations) {
                    var entry: CGPDFDictionaryRef?
                    guard CGPDFArrayGetDictionary(annotations, index, &entry), let entry else { continue }
                    if contains(entry, ["AF", "FS"]) { throw ReadError.active(.scriptsOrFiles) }
                    var subtype: UnsafePointer<CChar>?
                    if CGPDFDictionaryGetName(entry, "Subtype", &subtype), let subtype,
                       String(validatingUTF8: subtype) == "Widget" { throw ReadError.active(.forms) }
                }
            }
        }
        if needsCopy {
            return try PDFStaticCopy.render(pdf, catalog: root, task: task)
        }
        guard let result = PDFDocument(data: data) else { throw ReadError.unsupported }
        if result.isLocked { throw ReadError.locked }
        guard result.pageCount > 0 else { throw ReadError.unsupported }
        for i in 0..<result.pageCount {
            if task?.isCancelled == true { throw CancellationError() }
            guard let page = result.page(at: i) else { throw ReadError.damaged }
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

// Shared by the PDF resize anchor and the toolbar fade.
extension NSClipView {
    var documentStartY: CGFloat {
        isFlipped ? documentRect.minY : documentRect.maxY - bounds.height
    }

    var atDocumentStart: Bool {
        (bounds.minY - documentStartY) * (isFlipped ? 1 : -1) <= 0.5
    }
}

final class PassiveView: PDFView, NSMenuItemValidation {
    weak var reader: PDFReader?

    override func setFrameSize(_ newSize: NSSize) {
        guard newSize != frame.size, let reader, let page = currentPage else {
            super.setFrameSize(newSize)
            return
        }
        // Capture the page before PDFKit moves the viewport midpoint.
        reader.adjustLayout(keeping: page, resizing: true) { super.setFrameSize(newSize) }
    }

    override func perform(_ action: PDFAction) {}

    func validateMenuItem(_ item: NSMenuItem) -> Bool {
        item.action != #selector(copy(_:)) || (document?.allowsCopying == true && currentSelection != nil)
    }

    override func copy(_ sender: Any?) {
        writePlainText(to: .general)
    }

    func writePlainText(to pasteboard: NSPasteboard) {
        guard let currentSelection else { return }
        writePlainText(currentSelection, to: pasteboard)
    }

    func writePlainText(_ selection: PDFSelection, to pasteboard: NSPasteboard) {
        guard let document, document.allowsCopying,
              selection.pages.first?.document === document else { return }
        guard let string = selection.string, PDFReader.TextLayer.classify(string) != .failed else {
            reader?.copyFailed?()
            return
        }
        pasteboard.clearContents()
        if !pasteboard.setString(string, forType: .string) { reader?.copyFailed?() }
    }
}

final class PDFReader {
    // Raw values are part of the v1 reading position format.
    enum ZoomMode: Int { case width = 0, page = 1, manual = 2 }

    // One-based page, unit page coordinates and an offset in viewport points.
    // No PDFKit objects survive a replacement.
    struct Anchor {
        let page: Int
        let point: CGPoint?  // Page-only fallback when the clip has no usable intersection.
        let viewportOffset: CGPoint
        let zoomMode: ZoomMode
        let manualScale: CGFloat?
    }

    enum Restoration { case exact, lastPage, approximate, invalidPage }

    enum TextLayer {
        case available, empty, failed

        static func inspect(_ page: PDFPage?) -> TextLayer {
            guard let page else { return .failed }
            guard page.numberOfCharacters > 0 else { return .empty }
            guard let text = page.string else { return .failed }
            return classify(text)
        }

        static func classify(_ text: String) -> TextLayer {
            guard !text.isEmpty else { return .failed }
            var result = TextLayer.empty
            for scalar in text.unicodeScalars where !CharacterSet.whitespacesAndNewlines.contains(scalar) {
                if scalar != "\u{FFFD}", scalar != "\u{FFFF}", !CharacterSet.controlCharacters.contains(scalar) {
                    return .available
                }
                result = .failed
            }
            return result
        }
    }

    // PDFKit supplies a selection but no request ID. Give every search its
    // own callback target, including consecutive searches for the same word.
    private final class Search: NSObject, PDFDocumentDelegate {
        weak var reader: PDFReader?
        let query: String
        weak var preferredPage: PDFPage?
        var navigateToFirst: Bool
        var running = false

        init(_ query: String, reader: PDFReader, navigateToFirst: Bool) {
            self.query = query
            self.reader = reader
            preferredPage = reader.view.currentPage
            self.navigateToFirst = navigateToFirst
        }

        func didMatchString(_ instance: PDFSelection) {
            guard running, let reader, reader.search === self,
                  let document = reader.view.document,
                  instance.pages.first?.document === document,
                  let text = instance.string, text.caseInsensitiveCompare(query) == .orderedSame,
                  TextLayer.classify(text) != .failed else { return }
            reader.textLayer = .available
            reader.hits.append(instance)
            if reader.highlights == nil { reader.highlights = PDFHighlights(in: reader.view) }
            reader.highlights?.append(instance, at: reader.hits.count - 1)
            if navigateToFirst, let page = instance.pages.first, page === preferredPage {
                reader.current = reader.hits.count - 1
                reader.navigate(to: page, selection: instance)
            }
            if reader.hits.count == 1 { reader.changed?() }
        }

        func documentDidEndDocumentFind(_ notification: Notification) {
            guard running, let reader, reader.search === self,
                  let document = notification.object as? PDFDocument,
                  reader.view.document === document, !document.isFinding else { return }
            finish(at: 0)
        }

        // Image-only pages may have no page-find notification. Check only
        // after a miss, yielding between pages and keeping no extracted text.
        private func finish(at index: Int) {
            guard running, let reader, reader.search === self, let document = reader.view.document else { return }
            if reader.textLayer == nil {
                let layer = TextLayer.inspect(document.page(at: index))
                if layer == .empty, index + 1 < document.pageCount {
                    DispatchQueue.main.async { [weak self] in self?.finish(at: index + 1) }
                    return
                }
                reader.textLayer = layer
            }
            running = false
            if navigateToFirst, let first = reader.hits.first, let page = first.pages.first {
                reader.current = 0
                reader.navigate(to: page, selection: first)
            } else if reader.current < 0, reader.hits.count == 1, let hit = reader.hits.first,
                      reader.view.currentPage === hit.pages.first, reader.explicitSelection == nil {
                // A passive replacement must not pick one of several similar results.
                reader.current = 0
                reader.selectHit(hit)
            }
            reader.changed?()
        }
    }

    let view = PassiveView()
    private(set) var zoomMode = ZoomMode.width
    private var adjusting = false
    private(set) var hits: [PDFSelection] = []
    private(set) var current = -1
    private(set) var restoration = Restoration.exact
    private var search: Search?
    private weak var automaticSelection: PDFSelection?
    private var highlights: PDFHighlights?

    var explicitSelection: PDFSelection? {
        view.currentSelection === automaticSelection ? nil : view.currentSelection
    }

    var currentHit: PDFSelection? {
        guard hits.indices.contains(current), let document = view.document, document.allowsCopying,
              hits[current].pages.first?.document === document else { return nil }
        return hits[current]
    }

    private func selectHit(_ selection: PDFSelection) {
        highlights?.needsDisplay = true
        // Preserve the native copy/keyboard anchor unless a user drag owns it.
        // Never let PDFKit extend or recolour a hit in the result list.
        guard explicitSelection == nil, let anchor = selection.copy() as? PDFSelection else { return }
        anchor.color = .clear
        view.setCurrentSelection(anchor, animate: false)
        automaticSelection = view.currentSelection
    }

    func userMoved() { search?.navigateToFirst = false }

    private(set) var textLayer: TextLayer?
    var searching: Bool { search?.running == true }
    var query: String { search?.query ?? "" }
    var changed: (() -> Void)?
    var didNavigate: ((CGFloat) -> Void)?
    var copyFailed: (() -> Void)?

    init(defaultZoom: ZoomMode = .width) {
        zoomMode = defaultZoom
        view.displayMode = .singlePageContinuous
        view.displayDirection = .vertical
        // In continuous mode PDFKit's autoScales fits the widest page.
        view.autoScales = false
        view.enableDataDetectors = false
        view.reader = self
    }

    func resume(_ anchor: Anchor) {
        // PDFKit can still report page 1 after a long clip scroll. Establish
        // the page first, even if the history lookup finished after display.
        if let pdf = view.document, pdf.pageCount > 0, anchor.page > 1,
           let page = pdf.page(at: min(anchor.page, pdf.pageCount) - 1) {
            adjusting = true
            view.go(to: page)
            adjusting = false
        }
        restoration = restoreAnchor(anchor)
    }

    func display(_ pdf: PDFDocument, initial: Anchor? = nil, linkedPage: Int? = nil) {
        let anchor = captureAnchor()
        cancelSearch()
        // PDFView can retain a user selection from the previous document,
        // including through a replacement that disallows copying.
        view.clearSelection()
        textLayer = nil
        adjusting = true
        view.document = pdf
        // Do not first scroll to a remembered page. Its zoom still applies.
        if let linkedPage, linkedPage > 0, linkedPage <= pdf.pageCount {
            if let initial { restoreZoom(initial) }
            adjusting = false
            restoration = jump(linkedPage) ? .exact : .invalidPage
            return
        }
        adjusting = false
        if let initial {
            resume(initial)
        } else if let anchor {
            restoration = restoreAnchor(anchor)
        } else {
            jump(1)
            restoration = .exact
        }
        if linkedPage != nil { restoration = .invalidPage }
    }

    var viewport: NSRect {
        guard let clip = view.documentView?.enclosingScrollView?.contentView else { return view.bounds }
        return view.convert(clip.bounds, from: clip)
    }

    func captureAnchor() -> Anchor? {
        let number = pageNumber
        guard number > 0, let page = view.currentPage else { return nil }
        let box = page.bounds(for: view.displayBox)
        let area = viewport
        let visible = area.intersection(view.convert(box, from: page))
        let scale = zoomMode == .manual ? view.scaleFactor : nil
        guard !visible.isEmpty, !box.isEmpty else {
            return Anchor(page: number, point: nil, viewportOffset: .zero, zoomMode: zoomMode, manualScale: scale)
        }
        // Use the visible part of this page even when the viewport spans several pages.
        // PDFKit inverts the page rotation here and reapplies it on restore.
        let center = CGPoint(x: visible.midX, y: visible.midY)
        let local = view.convert(center, to: page)
        let point = CGPoint(x: (local.x - box.minX) / box.width, y: (local.y - box.minY) / box.height)
        let offset = CGPoint(x: center.x - area.midX, y: area.maxY - center.y)
        return Anchor(page: number, point: point, viewportOffset: offset, zoomMode: zoomMode, manualScale: scale)
    }

    private func restoreZoom(_ anchor: Anchor) {
        zoomMode = anchor.zoomMode
        if zoomMode == .manual, let scale = anchor.manualScale, scale.isFinite, scale > 0,
           view.scaleFactor != scale { view.scaleFactor = scale }
    }

    func restoreAnchor(_ anchor: Anchor) -> Restoration {
        guard let doc = view.document, doc.pageCount > 0 else { return .approximate }
        let number = min(max(1, anchor.page), doc.pageCount)
        guard let page = doc.page(at: number - 1) else { return .approximate }
        search?.navigateToFirst = false
        adjusting = true
        defer { adjusting = false }
        restoreZoom(anchor)
        fit(page)
        if number == anchor.page, place(anchor, on: page), view.currentPage === page { return .exact }
        if view.currentPage !== page || number != anchor.page || anchor.point == nil {
            view.go(to: page)
            align(page)
        }
        return anchor.page > number ? .lastPage : .approximate
    }

    private func place(_ anchor: Anchor, on page: PDFPage) -> Bool {
        let box = page.bounds(for: view.displayBox)
        let area = viewport
        guard let unit = anchor.point, !box.isEmpty, !area.isEmpty else { return false }
        let local = CGPoint(x: box.minX + unit.x * box.width, y: box.minY + unit.y * box.height)
        let point = view.convert(local, from: page)
        let target = CGPoint(x: area.midX + anchor.viewportOffset.x, y: area.maxY - anchor.viewportOffset.y)
        scroll(dx: point.x - target.x, dy: point.y - target.y)
        let actual = view.convert(local, from: page)
        return abs(actual.x - target.x) <= 1 && abs(actual.y - target.y) <= 1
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
        scroll(dx: dx, dy: dy)
    }

    private func scroll(dx: CGFloat, dy: CGFloat) {
        guard let content = view.documentView, dx.isFinite, dy.isFinite, abs(dx) > 0.5 || abs(dy) > 0.5 else { return }
        let area = viewport
        content.scroll(content.convert(NSPoint(x: area.minX + dx, y: area.minY + dy), from: view))
    }

    // A loading or error banner changes the clip height. Keep the latest point
    // relative to its top edge, without reissuing navigation or cancelling a find.
    func preservePosition(during layout: () -> Void) {
        guard let anchor = captureAnchor(), let page = view.currentPage else { layout(); return }
        adjusting = true
        defer { adjusting = false }
        layout()
        fit(page)
        if !place(anchor, on: page) { align(page) }
    }

    // Scale and reposition as a single operation. PDFKit can synchronously
    // report intermediate page and scale changes from either step.
    fileprivate func adjustLayout(keeping page: PDFPage, resizing: Bool = false, _ change: () -> Void) {
        guard !adjusting else { change(); return }
        adjusting = true
        defer { adjusting = false }
        // Keep a visible hit in view, but never pull the reader back to an
        // off-screen result or to a selection on another page.
        // At the start, retaining the viewport midpoint crops the cover when
        // growing a narrow window. Only pin an already unscrolled first page.
        let atStart = resizing && zoomMode == .width && pageNumber == 1 &&
            view.documentView?.enclosingScrollView?.contentView.atDocumentStart == true
        let anchor = resizing && !atStart && zoomMode != .page ? captureAnchor() : nil
        var match: NSRect?
        if let selection = currentHit,
           selection.pages.contains(page) {
            let rect = selection.bounds(for: page)
            if viewport.intersects(view.convert(rect, from: page)) { match = rect }
        }
        let oldHeight = viewport.height
        change()
        fit(page)
        if atStart, let clip = view.documentView?.enclosingScrollView?.contentView {
            clip.scroll(to: NSPoint(x: clip.bounds.minX, y: clip.documentStartY))
        }
        if let anchor, let unit = anchor.point, oldHeight > 0 {
            // Keep the same page point at the same relative height across
            // single/double-row transitions, also during full-screen resize.
            let offset = CGPoint(x: anchor.viewportOffset.x, y: anchor.viewportOffset.y * viewport.height / oldHeight)
            let resized = Anchor(page: anchor.page, point: unit, viewportOffset: offset,
                                 zoomMode: anchor.zoomMode, manualScale: anchor.manualScale)
            _ = place(resized, on: page)
        }
        align(page)
        if let match { reveal(match, on: page) }
    }

    private func reveal(_ bounds: NSRect, on page: PDFPage) {
        guard let content = view.documentView else { return }
        let rect = view.convert(bounds, from: page)
        let target = rect.union(rect.offsetBy(dx: 0, dy: 18))
        if !viewport.contains(target) { content.scrollToVisible(content.convert(target, from: view)) }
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
        let anchor = captureAnchor()
        adjustLayout(keeping: page) {
            zoomMode = .manual
            if inward { view.zoomIn(nil) } else { view.zoomOut(nil) }
            if let anchor { _ = place(anchor, on: page) }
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
        let digits = input.trimmingCharacters(in: .whitespacesAndNewlines)
            .applyingTransform(.fullwidthToHalfwidth, reverse: false) ?? ""
        guard digits.allSatisfy({ $0.isASCII && $0.isNumber }), let number = Int(digits) else { return false }
        return jump(number)
    }

    // Check only the root link on first display. Let PDFKit resolve the tree
    // and its named destinations when the reader opens the sidebar.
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

    func pageNumber(for bookmark: PDFOutline) -> Int? {
        guard let doc = view.document, bookmark.document === doc,
              let page = bookmark.destination?.page, page.document === doc else { return nil }
        let index = doc.index(for: page)
        return (0..<doc.pageCount).contains(index) ? index + 1 : nil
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
            selectHit(selection)
            view.go(to: selection)
        } else if let point, zoomMode != .page {
            position(page, at: point)
        } else {
            view.go(to: page)
        }
        align(page)
        if let selection { reveal(selection.bounds(for: page), on: page) }
        // A visible match below the top edge needs no exception to the fade.
        // Page and bookmark destinations can start at the very first pixel.
        let clearance = selection.map { viewport.maxY - view.convert($0.bounds(for: page), from: page).maxY }
        didNavigate?(clearance ?? 0)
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
        highlights?.removeFromSuperview()
        highlights = nil
        hits = []
        current = -1
        if let automaticSelection, view.currentSelection === automaticSelection { view.clearSelection() }
        automaticSelection = nil
    }

    func unload() {
        view.reader = nil
        changed = nil
        didNavigate = nil
        copyFailed = nil
        cancelSearch()
        view.clearSelection()
        view.document = nil
    }

    func find(_ string: String, navigateToFirst: Bool = true) {
        cancelSearch()
        if !string.isEmpty {
            let request = Search(string, reader: self, navigateToFirst: navigateToFirst)
            search = request
            if let document = view.document, document.allowsCopying, textLayer != .empty {
                request.running = true
                document.delegate = request
                document.beginFindString(string, withOptions: .caseInsensitive)
            }
        }
        changed?()
    }

    func step(_ direction: Int) {
        guard !hits.isEmpty else { return }
        if current < 0, let document = view.document, let page = view.visiblePages.first {
            let start = document.index(for: page)
            let top = viewport.maxY
            let next = hits.firstIndex { hit in
                guard let first = hit.pages.first else { return false }
                if first !== page { return document.index(for: first) > start }
                return view.convert(hit.bounds(for: page), from: page).maxY <= top
            } ?? hits.count
            current = (next + (direction < 0 ? hits.count - 1 : 0)) % hits.count
        } else if current < 0 {
            current = direction > 0 ? 0 : hits.count - 1
        } else {
            current = (current + direction + hits.count) % hits.count
        }
        let selection = hits[current]
        guard let page = selection.pages.first else { return }
        navigate(to: page, selection: selection)
    }
}
