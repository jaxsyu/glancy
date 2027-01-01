import AppKit
import QuickLookUI
import ReaderCore

@objc(GlancyPreviewController)
final class PreviewController: NSViewController, QLPreviewingController {
    private let queue: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 1
        queue.qualityOfService = .userInitiated
        return queue
    }()
    private let text = ReadingText(usingTextLayoutManager: true)
    private var lifetime: Operation?
    private var completion: ((Error?) -> Void)?
    private(set) var page: MarkdownPreview?
    private(set) var disclosures: DisclosureState?
    private var scheduled = false
    private var running = false

    override func loadView() {
        let size = NSSize(width: 780, height: 720)
        let scroll = NSScrollView(frame: NSRect(origin: .zero, size: size))
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.backgroundColor = MarkdownBase.paper
        text.reader = self
        text.drawsBackground = false
        text.isEditable = false
        text.isSelectable = true
        text.isAutomaticLinkDetectionEnabled = false
        text.isAutomaticDataDetectionEnabled = false
        text.importsGraphics = false
        text.isHorizontallyResizable = false
        text.isVerticallyResizable = true
        text.autoresizingMask = [.width]
        text.frame = NSRect(origin: .zero, size: scroll.contentSize)
        text.minSize = NSSize(width: 0, height: scroll.contentSize.height)
        text.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        text.textContainer?.widthTracksTextView = true
        text.textContainer?.lineFragmentPadding = 0
        text.textContainerInset = NSSize(width: 27, height: 24)
        scroll.documentView = text
        scroll.contentView.postsBoundsChangedNotifications = true
        NotificationCenter.default.addObserver(self, selector: #selector(schedule),
            name: NSView.boundsDidChangeNotification, object: scroll.contentView)
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(remoteChanged),
            name: ReadingPreferences.remoteChanged, object: nil)
        view = scroll
        preferredContentSize = size
    }

    override func viewDidLayout() {
        super.viewDidLayout()
        guard let scroll = view as? NSScrollView else { return }
        let width = scroll.contentSize.width
        let column = text.style.columnWidth(available: width, windowWidth: width)
        let inset = floor((width - column) / 2)
        if text.textContainerInset.width != inset { text.textContainerInset = NSSize(width: inset, height: 24) }
        if text.minSize.height != scroll.contentSize.height { text.minSize = NSSize(width: 0, height: scroll.contentSize.height) }
        schedule()
    }

    func preparePreviewOfFile(at url: URL, completionHandler: @escaping (Error?) -> Void) {
        _ = view
        cancelPreview()
        let token = Operation()
        lifetime = token
        completion = completionHandler
        queue.addOperation { [weak self] in
            guard !token.isCancelled else { return }
            let result = autoreleasepool { Result { try MarkdownPreview.read(url, task: token) } }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.lifetime === token, let callback = self.completion else { return }
                self.completion = nil
                switch result {
                case .success(let page):
                    self.page = page
                    self.disclosures = DisclosureState(page.model, content: page.source, restoring: nil, from: nil)
                    self.text.mathMap.fold(self.disclosures?.hidden ?? [])
                    let full = NSRange(location: 0, length: page.source.length)
                    self.text.textStorage?.setAttributedString(self.disclosures?.visiblePart(full, in: self.text.mathMap) ?? page.source)
                    self.text.setSelectedRange(NSRange(location: 0, length: 0))
                    // Scrolling to the first character can drop the top inset
                    // when switching away from a scrolled document.
                    if let scroll = self.text.enclosingScrollView {
                        scroll.contentView.scroll(to: .zero)
                        scroll.reflectScrolledClipView(scroll.contentView)
                    }
                    // TextKit can still report the previous file's last
                    // screen until layout runs. Never schedule from that range.
                    if let viewport = self.text.textLayoutManager?.textViewportLayoutController,
                       viewport.viewportRange != nil {
                        viewport.layoutViewport()
                    }
                    self.text.estimateHeight(in: page)
                    callback(nil)
                    self.schedule()
                case .failure:
                    callback(CocoaError(.fileReadUnknown))
                }
            }
        }
    }

    @objc private func remoteChanged() {
        // Notifications carry no setting or URL. Re-read the trusted domain.
        page?.web?.refreshPreference()
        schedule()
    }

    @objc func schedule() {
        guard page != nil, !scheduled else { return }
        scheduled = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.scheduled = false
            self.advance()
        }
    }

    // Re-evaluate the viewport after each result. Never enqueue the rest of
    // a file, including after a jump, a width change or closing a disclosure.
    private func advance() {
        guard let page, let token = lifetime else { return }
        if page.measureAhead, text.measureNext(in: page) { schedule() }
        guard let visible = text.sync() else { return }
        page.web?.advance(visible, text: text, queue: queue, images: page.resources.images) { [weak self] target, result in
            guard let self, self.lifetime === token, let page = self.page else { return }
            self.display(result, at: target.offset, cell: target.cell, page: page)
            self.schedule()
        }
        guard !running, let (job, index) = page.nextJob(in: visible, map: text.mathMap,
                                                       lookAhead: text.visibleRect.minY > 0) else { return }
        let scale = view.window?.backingScaleFactor ?? 2
        let dark = view.effectiveAppearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
        let contrast = view.effectiveAppearance.previewContrast
        running = true
        queue.addOperation { [weak self, resources = page.resources] in
            guard !token.isCancelled else { return }
            let result = autoreleasepool { resources.prepare(job, scale: scale, dark: dark, contrast: contrast) }
            guard !token.isCancelled else { return }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.lifetime === token, let page = self.page else { return }
                self.running = false
                if !self.text.mathMap.isHidden(job.offset) {
                    if let index { page.finished.insert(index) }
                    self.apply(result, job, page)
                }
                self.schedule()
            }
        }
    }

    private func display(_ result: PreviewWebLoader.Bitmap, at offset: Int, cell: Int?, page: MarkdownPreview) {
        let block = page.block(at: offset)
        guard let old = cell.flatMap({ block?.images[$0] }) ?? page.pictures[offset] else { return }
        let picture = Illustration(result, alt: old.alt, options: old.options, inTable: cell != nil, standalone: old.standalone)
        if let cell, let block {
            block.images[cell] = picture
            block.metrics = BlockLayout(block.block, size: block.metrics.bodySize)
        } else {
            page.pictures[offset] = picture
            page.source.addAttributes([.attachment: picture.attachment, .toolTip: picture.label],
                                      range: NSRange(location: offset, length: 1))
        }
        if !text.mathMap.isHidden(offset) { text.replaceBlock(offset, page: page) }
    }

    private func apply(_ result: PreviewJob.Output, _ job: PreviewJob, _ page: MarkdownPreview) {
        let offset = job.offset
        let block = page.block(at: offset)
        switch (job.kind, result) {
        case (.dimensions, .dimensions(let size)):
            guard let picture = page.pictures[offset], picture.loading else { return }
            picture.reserve(size)
        case (.dimensions, _): return
        case (.picture(_, let cell), .picture(let bitmap)):
            display(bitmap, at: offset, cell: cell, page: page)
            return
        case (.formula(let run), .formula(let drawing)) where !run.request.display:
            let item = InlineMath(run, drawing: drawing, size: page.style.settings.bodySize)
            let original = text.mathMap.display(run.range)
            text.preservingPosition(changing: offset) {
                page.formulas[offset] = item
                text.mathMap.replace([], with: [item])
                text.textStorage?.replaceCharacters(in: original, with: inline(item, page))
            }
            return
        case (.formula(let run), _) where !run.request.display:
            return // Keep the original selectable delimiters for invalid TeX.
        case (.formula, .formula(let drawing)): block?.formula = drawing
        case (.diagram, .diagram(let drawing)): block?.diagram = drawing
        case (.syntax, _):
            if case .syntax(let runs) = result { block?.syntax = runs }
            text.mounted[offset]?.refresh()
            return
        default: block?.failed = true
        }
        text.replaceBlock(offset, page: page)
    }

    private func inline(_ item: InlineMath, _ page: MarkdownPreview) -> NSAttributedString {
        var attributes = page.source.attributes(at: item.run.range.location, effectiveRange: nil)
        attributes[.attachment] = item
        attributes[.toolTip] = item.run.request.tex
        return NSAttributedString(string: "\u{fffc}", attributes: attributes)
    }

    func toggleDisclosure(_ index: Int) {
        guard let state = disclosures, let page, let group = state.groups.first(where: { $0.summary == index }) else { return }
        text.preservingPosition {
            let before = text.mathMap.display(group.range)
            state.set(index, open: !state.expanded(index), searching: false)
            var map = MathProjection()
            map.fold(state.hidden)
            let part = NSMutableAttributedString(attributedString: state.visiblePart(group.range, in: map))
            let base = map.display(group.range.location)
            let visible = page.formulas.values.filter { !map.isHidden($0.run.range.location) }
            for item in visible.sorted(by: { $0.run.range.location > $1.run.range.location })
                where NSLocationInRange(item.run.range.location, group.range) {
                var range = map.display(item.run.range)
                range.location -= base
                part.replaceCharacters(in: range, with: inline(item, page))
            }
            map.replace([], with: visible)
            text.mathMap = map
            text.textStorage?.replaceCharacters(in: before, with: part)
        }
    }

    private func cancelPreview() {
        lifetime?.cancel()
        lifetime = nil
        queue.cancelAllOperations()
        disclosures?.detach()
        disclosures = nil
        page?.web?.cancel()
        page?.releaseAttachments()
        page = nil
        running = false
        text.reset()
        let callback = completion
        completion = nil
        callback?(CocoaError(.userCancelled))
    }

    override func viewDidDisappear() {
        super.viewDidDisappear()
        cancelPreview()
    }

    deinit {
        lifetime?.cancel()
        page?.releaseAttachments()
        completion?(CocoaError(.userCancelled))
    }
}
