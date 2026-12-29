import AppKit
import PDFKit
import ReaderCore

private enum FileIssue: Error {
    case changed, encoding, emptyUpdate
}

private enum Snapshot {
    case markdown(ReadingDocument, MarkdownStyle.Content, languageGeneration: Int)
    case pdf(PDFDocument)

    static func read(_ url: URL, fromLink: Bool, layout: ReadingPreferences.Layout,
                     task: Operation, allowEmpty: Bool) throws -> (Snapshot, FileMonitor.Stamp) {
        #if GLANCY_BENCH
        let reading = DispatchTime.now().uptimeNanoseconds
        #endif
        if fromLink { try DocumentDirectory.checkMount(url.path) }
        let before = try FileMonitor.Stamp(at: url, noFollow: fromLink)
        let data: Data
        if fromLink {
            // Recheck every read, including after an external replacement.
            let (_, handle) = try DocumentDirectory.openFile(url.path)
            defer { try? handle.close() }
            data = try handle.readToEnd() ?? Data()
        } else {
            data = try Data(contentsOf: url)
        }
        if task.isCancelled { throw CancellationError() }
        guard data.count == before.length, try FileMonitor.Stamp(at: url, noFollow: fromLink) == before else {
            throw FileIssue.changed
        }
        let snapshot: Snapshot
        if url.pathExtension.lowercased() == "pdf" {
            guard !data.isEmpty else { throw ReadError.empty }
            snapshot = .pdf(try PassivePDF.open(data, task: task))
        } else {
            guard let source = String(data: data, encoding: .utf8) else { throw FileIssue.encoding }
            #if GLANCY_BENCH
            let parsing = DispatchTime.now().uptimeNanoseconds
            #endif
            let languageGeneration = L10n.generation
            let model = ReadingDocument(markdown: source, defaultSummary: L10n.text("html.defaultSummary"))
            #if GLANCY_BENCH
            let styling = DispatchTime.now().uptimeNanoseconds
            #endif
            if task.isCancelled { throw CancellationError() }
            guard allowEmpty || !model.blocks.isEmpty else { throw FileIssue.emptyUpdate }
            snapshot = .markdown(model, try MarkdownStyle(layout).render(model, task: task), languageGeneration: languageGeneration)
            #if GLANCY_BENCH
            if ScrollProbe.active != nil {
                let end = DispatchTime.now().uptimeNanoseconds
                DispatchQueue.main.async {
                    ScrollProbe.active?.note("read", nil, Double(parsing - reading) / 1e6)
                    ScrollProbe.active?.note("parse", nil, Double(styling - parsing) / 1e6)
                    ScrollProbe.active?.note("style", nil, Double(end - styling) / 1e6)
                }
            }
            #endif
        }
        // Parsing and styling can outlast another save.
        guard try FileMonitor.Stamp(at: url, noFollow: fromLink) == before else { throw FileIssue.changed }
        return (snapshot, before)
    }
}

/// Main-thread owner of one window's reading lifetime. Callbacks bind weakly
/// to this instance, never to a path that could be reopened by another session.
final class ReaderSession {
    enum State: Equatable {
        case loading, ready, empty, emptyUpdate, cancelled(relocating: Bool), failed(Problem)
    }

    enum Problem: Equatable {
        enum RelocationFailure { case conflict, unreadable }
        case missing, permission, encoding, locked, damaged, interactive(ReadError.ActiveContent), unknownPDF, unreadable
        case relocation(RelocationFailure)
    }

    private(set) var url: URL
    private(set) var writing = false
    private var candidate: URL?
    private var originalChanged = false
    private var candidateMonitor: FileMonitor?
    typealias OpenCompletion = (Bool) -> Void
    var beginOpen: ((URL) -> OpenCompletion?)?
    private var completeOpen: OpenCompletion?
    var canMove: ((URL) -> Bool)?
    var didMove: ((URL) -> Void)?
    lazy var history = SessionHistory(self)
    private(set) var displayedStamp: FileMonitor.Stamp?
    private var fromLink: Bool
    private var linkTask: BlockOperation?
    private(set) var linkGeneration = 0
    var linkedPage: (() -> Int?)?
    private(set) var markdown: MarkdownReader?
    private(set) var pdf: PDFReader?
    private(set) var revision = 0
    private(set) var monitor: FileMonitor?
    private(set) var state = State.loading
    private var closed = false
    private let loader = OperationQueue()
    private var load: BlockOperation?
    private var retry: DispatchWorkItem?
    private static let progressDelay = DispatchTimeInterval.milliseconds(320)
    private var progress: DispatchWorkItem?
    private var progressVisible = false
    private var writeDeadline: DispatchTime?
    private var imageTask: BlockOperation?
    private(set) var images: MarkdownImages?
    var canChooseImage: Bool { !closed && state != .loading && images?.choices.isEmpty == false }
    var didChange: ((State) -> Void)?
    #if GLANCY_BENCH
    var onInvalidation: (() -> Void)?
    var interceptLoad: ((@escaping () -> Void) -> Void)?
    var measured: ((UInt64?, UInt64, UInt64) -> Void)?
    private(set) var attempts = 0
    #endif

    init(url: URL, fromLink: Bool) {
        self.fromLink = fromLink
        self.url = url
        loader.maxConcurrentOperationCount = 1
        loader.qualityOfService = .userInitiated
    }

    private func watch(_ path: URL, noFollow: Bool) -> FileMonitor {
        FileMonitor(path, noFollow: noFollow, invalidated: { [weak self] in
            guard let self else { return }
            if self.candidate != nil, self.url == path {
                self.originalChanged = true
                return
            }
            guard (self.candidate ?? self.url) == path else { return }
            self.beginLoading()
            #if GLANCY_BENCH
            self.onInvalidation?()
            #endif
        }, changed: { [weak self] in
            guard let self, (self.candidate ?? self.url) == path, self.state == .loading else { return }
            self.reload()
        })
    }

    func start(received: UInt64?) {
        #if GLANCY_BENCH
        ScrollProbe.active?.stages?.record("monitor")
        #endif
        monitor = watch(url, noFollow: fromLink)
        // Overlap file preparation with construction of the native views.
        beginLoading()
        reload(received: received)
        if url.pathExtension.lowercased() == "pdf" {
            pdf = PDFReader(defaultZoom: ReadingPreferences.pdfFitPage ? .page : .width)
        } else {
            markdown = MarkdownReader()
        }
    }

    // Only explicit requests arm a completion. File events, image loads and
    // late history restores never create one. A repeat supersedes a pending open.
    func requestedOpen(reserved: OpenCompletion? = nil) {
        guard !closed, candidate == nil else { reserved?(false); return }
        switch state {
        case .ready, .empty:
            (reserved ?? beginOpen?(url))?(true)
        case .loading:
            completeOpen?(false)
            completeOpen = reserved ?? beginOpen?(url)
        default:
            if revision == 0 { retryRead(reserved: reserved) } else { reserved?(false) }
        }
    }

    private func cancelLoad() {
        history.cancelLookup()
        cancelLink()
        retry?.cancel()
        retry = nil
        images?.pause()
        imageTask?.cancel()
        imageTask = nil
        load?.cancel()
        load = nil
    }

    private func beginLoading() {
        guard !closed else { return }
        cancelLoad()
        state = .loading
        // Invalidate the previous read's timer too. Only actual changes spanning
        // the deadline (or an unstable snapshot) establish a continuing write.
        guard revision > 0, !progressVisible, !writing else { return }
        progress?.cancel()
        progress = nil
        let now = DispatchTime.now()
        if let writeDeadline {
            if now >= writeDeadline { scheduleProgress(at: writeDeadline, writing: true) }
        } else {
            writeDeadline = now + Self.progressDelay
        }
    }

    private func scheduleProgress(at deadline: DispatchTime, writing: Bool) {
        progress?.cancel()
        self.writing = writing
        let item = DispatchWorkItem { [weak self] in
            guard let self, !self.closed, self.state == .loading else { return }
            self.progressVisible = true
            self.didChange?(.loading)
        }
        progress = item
        DispatchQueue.main.asyncAfter(deadline: deadline, execute: item)
    }

    private func finish(_ result: State) {
        linkedPage = nil
        progress?.cancel()
        progress = nil
        progressVisible = false
        writing = false
        writeDeadline = nil
        if candidate != nil && originalChanged && monitor !== candidateMonitor { monitor?.recheck(force: true) }
        originalChanged = false
        candidateMonitor = nil
        candidate = nil
        state = result
        let completion = completeOpen
        completeOpen = nil
        didChange?(result)
        completion?(!closed && (result == .ready || result == .empty))
        images?.resume()
    }

    func cancelRefresh() {
        guard !closed, state == .loading else { return }
        cancelLoad()
        finish(.cancelled(relocating: candidate != nil))
    }

    func retryRead(reserved: OpenCompletion? = nil) {
        guard !closed else { return }
        if revision == 0, state != .loading {
            completeOpen?(false)
            completeOpen = reserved ?? beginOpen?(url)
        }
        if state == .emptyUpdate {
            // This explicit action confirms an empty version, but still read
            // the path again in case the writer has finished since the prompt.
            beginLoading()
            reload(showEmpty: true)
        } else {
            monitor?.recheck(force: true)
        }
    }

    // A user-selected replacement gets its own watch before reading. Keep the
    // original binding, grants and history until the new bytes actually display.
    func relocate(to target: URL) {
        guard !closed, revision > 0, target.isSupportedDocument,
              (target.pathExtension.lowercased() == "pdf") == (pdf != nil) else { return }
        switch state {
        case .failed(.missing), .failed(.relocation), .cancelled(true): break
        default: return
        }
        let selected = target.standardizedFileURL
        let key = selected.readerKey
        if key == url.readerKey { retryRead(); return }
        guard canMove?(key) == true else {
            finish(.failed(.relocation(.conflict)))
            return
        }
        completeOpen = beginOpen?(selected)
        candidate = selected
        candidateMonitor = watch(selected, noFollow: false)
        beginLoading()
        reload()
    }

    private func reload(received: UInt64? = nil, showEmpty: Bool = false, attempt: Int = 0) {
        guard !closed else { return }
        cancelLoad()
        let task = BlockOperation()
        load = task
        // FileMonitor's quiet period is not time spent preparing this candidate.
        // First opens, confirmed writes and retries keep their original feedback.
        if progress == nil {
            scheduleProgress(at: .now() + Self.progressDelay, writing: false)
        }
        let allowEmpty = revision == 0 || markdown?.text.model?.blocks.isEmpty == true || showEmpty
        #if GLANCY_BENCH
        attempts += 1
        let start = DispatchTime.now().uptimeNanoseconds
        #endif
        let target = candidate ?? url
        let restricted = candidate == nil && fromLink
        task.addExecutionBlock { [weak self, weak task, layout = markdown?.settings] in
            guard let task else { return }
            let result = autoreleasepool {
                Result {
                    try Snapshot.read(target, fromLink: restricted, layout: layout ?? .init(),
                                      task: task, allowEmpty: allowEmpty)
                }
            }
            guard !task.isCancelled else { return }
            #if GLANCY_BENCH
            let prepared = DispatchTime.now().uptimeNanoseconds
            #endif
            let commit = { [weak self] in
                // Operation identity is the load ID, even after preparation
                // finishes. Cancellation alone cannot retract a queued result.
                guard let self, !self.closed, self.load === task else { return }
                let snapshot: Snapshot
                let stamp: FileMonitor.Stamp
                do { (snapshot, stamp) = try result.get() }
                catch {
                    self.load = nil
                    self.failed(error, attempt: attempt)
                    return
                }
                let model: ReadingDocument?
                if case .markdown(let document, _, _) = snapshot { model = document } else { model = nil }
                self.history.prepare(model: model) { [weak self] position in
                    guard let self, !self.closed, self.load === task else { return }
                    self.load = nil
                    do {
                        let moveKey = self.candidate?.readerKey
                        if let moveKey, self.canMove?(moveKey) != true {
                            self.finish(.failed(.relocation(.conflict)))
                            return
                        }
                        try self.display(snapshot, position: position, file: target)
                        if let moveKey {
                            self.history.forget()
                            self.url = target
                            self.fromLink = false
                            self.monitor = self.candidateMonitor
                            self.didMove?(moveKey)
                        }
                        self.displayedStamp = stamp
                        self.revision += 1
                        self.history.displayed()
                        let empty = model?.blocks.isEmpty == true
                        self.finish(empty ? .empty : .ready)
                        #if GLANCY_BENCH
                        if !empty { self.measured?(received, start, prepared) }
                        #endif
                    } catch {
                        self.failed(error, attempt: attempt)
                    }
                }
            }
            DispatchQueue.main.async { [weak self] in
                #if GLANCY_BENCH
                if let intercept = self?.interceptLoad { intercept(commit); return }
                #endif
                commit()
            }
        }
        loader.addOperation(task)
    }

    private func failed(_ error: Error, attempt: Int) {
        let reason: Problem
        switch error {
        case FileIssue.changed, FileIssue.emptyUpdate, ReadError.empty:
            // Confirm an empty update before offering it. Never replace the
            // old document automatically, even after all retries expire.
            let delays = [180, 400]
            if attempt < delays.count {
                if let writeDeadline, !writing, !progressVisible {
                    scheduleProgress(at: writeDeadline, writing: true)
                }
                let item = DispatchWorkItem { [weak self] in self?.reload(attempt: attempt + 1) }
                retry = item
                DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(delays[attempt]), execute: item)
                return
            }
            if candidate == nil, case FileIssue.emptyUpdate = error { finish(.emptyUpdate); return }
            reason = pdf == nil ? .unreadable : .unknownPDF
        case ImageFailure.missing: reason = .missing
        case ImageFailure.unauthorized: reason = .permission
        case FileIssue.encoding: reason = .encoding
        case ReadError.locked: reason = .locked
        case ReadError.damaged: reason = .damaged
        case ReadError.active(let type): reason = .interactive(type)
        case let error as POSIXError where error.code == .ENOENT || error.code == .ENOTDIR:
            reason = .missing
        case let error as CocoaError where error.code == .fileReadNoSuchFile || error.code == .fileNoSuchFile:
            reason = .missing
        case let error as POSIXError where error.code == .EACCES || error.code == .EPERM:
            reason = .permission
        case let error as CocoaError where error.code == .fileReadNoPermission:
            reason = .permission
        default: reason = pdf == nil ? .unreadable : .unknownPDF
        }
        finish(.failed(candidate == nil ? reason : .relocation(.unreadable)))
    }

    func resume(_ position: ResumePosition) {
        guard !closed else { return }
        switch position {
        case let .markdown(marker, destination): markdown?.resume(marker, at: destination)
        case .pdf(let anchor): pdf?.resume(anchor)
        }
        didChange?(.ready)
    }

    private func display(_ snapshot: Snapshot, position: ResumePosition?, file: URL) throws {
        // Readers capture the latest scroll position here, not at load start.
        // Replacing the model invalidates the reader's previous search ID.
        switch snapshot {
        case let .markdown(model, content, languageGeneration):
            guard let markdown else { throw ReadError.invalid }
            try markdown.display(model, content: content, relocating: candidate != nil)
            if case let .markdown(marker, destination) = position { markdown.resume(marker, at: destination) }
            let grants = candidate == nil ? images?.grants ?? [:] : [:]
            images = content.references.isEmpty && content.remote.isEmpty && grants.isEmpty ? nil
                : MarkdownImages(content, file: file, reader: markdown, grants: grants)
            // A language change can overtake parsing on the loader queue.
            if languageGeneration != L10n.generation { markdown.refreshLanguage(images: images) }
        case let .pdf(document):
            guard let pdf else { throw ReadError.invalid }
            let query = pdf.query
            let page = linkedPage?()
            if case .pdf(let anchor) = position { pdf.display(document, initial: anchor, linkedPage: page) }
            else { pdf.display(document, linkedPage: page) }
            if page != nil, pdf.restoration == .exact { history.userAction() }
            if !query.isEmpty { pdf.find(query, navigateToFirst: false) }
        }
    }

    // Bind the panel response and the background read to the displayed version.
    // A save, another selection or closing the window invalidates both stages.
    func chooseImage(using choose: (@escaping (URL?) -> Void) -> Void, mismatch: @escaping () -> Void) {
        guard canChooseImage else { return }
        imageTask?.cancel()
        let task = BlockOperation()
        imageTask = task
        choose { [weak self] url in
            let selection = url.map(ImageSelection.init)
            guard let self, self.imageTask === task else { return }
            guard let selection else { self.imageTask = nil; return }
            guard let targets = self.images?.selectionPixels else { return }
            task.addExecutionBlock { [weak self, weak task] in
                guard let task, !task.isCancelled else { return }
                guard let path = DocumentDirectory.canonical(selection.url), let pixels = targets[path] else {
                    DispatchQueue.main.async { [weak self] in
                        guard let self, self.imageTask === task else { return }
                        self.imageTask = nil
                        mismatch()
                    }
                    return
                }
                let result = autoreleasepool { Result { try ImageGrant.read(path, pixels: pixels) } }
                guard !task.isCancelled else { return }
                let commit = { [weak self] in
                    guard let self, self.imageTask === task else { return }
                    self.imageTask = nil
                    self.images?.selected(path, selection: selection, result: result)
                }
                DispatchQueue.main.async { [weak self] in
                    #if GLANCY_BENCH
                    if let intercept = self?.interceptLoad { intercept(commit); return }
                    #endif
                    commit()
                }
            }
            MarkdownImages.queue.addOperation(task)
        }
    }

    func cancelLink() {
        linkGeneration += 1
        linkTask?.cancel()
        linkTask = nil
    }

    enum LinkTarget {
        case document(URL)
        case attachment(LocalAttachment)
    }

    func resolveLink(_ relative: String, open: [URL: FileMonitor.Stamp], selected: URL?,
                     completion: @escaping (Result<LinkTarget, Error>) -> Void) {
        guard !closed else { return }
        let task = BlockOperation()
        linkTask = task
        task.addExecutionBlock { [weak self, weak task, url, revision] in
            guard let task else { return }
            let result = Result { () throws -> LinkTarget in
                let directory = DocumentDirectory(url)
                let path = try directory.resolveDocument(relative)
                let target = URL(fileURLWithPath: path, isDirectory: false)
                let internalLink = URL.supportsDocumentExtension((relative as NSString).pathExtension)
                guard target.isSupportedDocument == internalLink else { throw ImageFailure.unsupported }
                if let selected {
                    guard selected.isFileURL, selected.standardizedFileURL.path == target.standardizedFileURL.path,
                          try FileMonitor.Stamp(at: selected, noFollow: true) == FileMonitor.Stamp(at: target, noFollow: true)
                    else { throw ImageFailure.mismatch }
                }
                if !internalLink {
                    let item = try LocalAttachment(target)
                    guard !task.isCancelled, try directory.resolveDocument(relative) == path, item.isCurrent
                    else { throw ImageFailure.unsafe }
                    return .attachment(item)
                }
                // Only compare the clicked path with already displayed versions.
                // No file access for unrelated windows or unactivated links.
                let key = target.readerKey
                if let stamp = try? FileMonitor.Stamp(at: target, noFollow: true),
                   let existing = open.first(where: { $0.value == stamp && $0.key.path.caseInsensitiveCompare(key.path) == .orderedSame }) {
                    return .document(existing.key == key ? target : existing.key)
                }
                let (_, handle) = try DocumentDirectory.openFile(path)
                try handle.close()
                return .document(target)
            }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.linkTask === task else { return }
                self.linkTask = nil
                if self.revision == revision { completion(result) }
            }
        }
        loader.addOperation(task)
    }

    func find(_ query: String) {
        guard !closed else { return }
        history.userAction()
        markdown?.find(query)
        pdf?.find(query)
    }

    func step(_ delta: Int) {
        guard !closed else { return }
        history.userAction()
        markdown?.step(delta)
        pdf?.step(delta)
    }

    func close() {
        guard !closed else { return }
        history.close()
        closed = true
        completeOpen?(false)
        completeOpen = nil
        beginOpen = nil
        cancelLoad()
        images = nil
        monitor = nil
        candidateMonitor = nil
        progress?.cancel()
        progress = nil
        didChange = nil
        #if GLANCY_BENCH
        onInvalidation = nil
        interceptLoad = nil
        measured = nil
        #endif
        markdown?.unload()
        pdf?.unload()
        markdown = nil
        pdf = nil
    }
}
