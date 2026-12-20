import AppKit
import PDFKit
import ReaderCore

private enum FileIssue: Error {
    case changed, encoding, emptyUpdate
}

private enum Snapshot {
    case markdown(ReadingDocument, MarkdownStyle.Content)
    case pdf(PDFDocument)

    static func read(_ url: URL, fromLink: Bool, grants: [String: ImageGrant], layout: ReadingPreferences.Layout,
                     task: Operation, allowEmpty: Bool) throws -> Snapshot {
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
            let model = ReadingDocument(markdown: source)
            if task.isCancelled { throw CancellationError() }
            guard allowEmpty || !model.blocks.isEmpty else { throw FileIssue.emptyUpdate }
            snapshot = .markdown(model, try MarkdownStyle(layout).render(model, file: url, grants: grants, task: task))
        }
        // Parsing and image preparation can outlast another save.
        guard try FileMonitor.Stamp(at: url, noFollow: fromLink) == before else { throw FileIssue.changed }
        return snapshot
    }
}

/// Main-thread owner of one window's reading lifetime. Callbacks bind weakly
/// to this instance, never to a path that could be reopened by another session.
final class ReaderSession {
    enum State: Equatable {
        case loading, ready, empty, emptyUpdate, cancelled, failed(String)
    }

    let url: URL
    lazy var history = SessionHistory(self)
    private let fromLink: Bool
    private var linkTask: BlockOperation?
    private(set) var markdown: MarkdownReader?
    private(set) var pdf: PDFReader?
    private(set) var revision = 0
    private(set) var monitor: FileMonitor?
    private(set) var state = State.loading
    private var closed = false
    private let loader = OperationQueue()
    private var load: BlockOperation?
    private var retry: DispatchWorkItem?
    private var progress: DispatchWorkItem?
    private var imageTask: BlockOperation?
    private var imageGrants: [String: ImageGrant] = [:]
    private var imageTargets: [String: [MarkdownStyle.Target]] = [:]
    var canChooseImage: Bool { !closed && state != .loading && !imageTargets.isEmpty }
    var didChange: ((State) -> Void)?
    #if GLANCY_BENCH
    var selections: [ImageSelection] { imageGrants.values.map(\.selection) }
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

    func start(received: UInt64?) {
        monitor = FileMonitor(url, noFollow: fromLink, invalidated: { [weak self] in
            self?.beginLoading()
            #if GLANCY_BENCH
            self?.onInvalidation?()
            #endif
        }, changed: { [weak self] in
            guard let self, self.state == .loading else { return }
            self.reload()
        })
        // Overlap file preparation with construction of the native views.
        beginLoading()
        reload(received: received)
        if url.pathExtension.lowercased() == "pdf" {
            pdf = PDFReader()
        } else {
            markdown = MarkdownReader()
        }
    }

    private func cancelLoad() {
        history.cancelLookup()
        cancelLink()
        retry?.cancel()
        retry = nil
        imageTask?.cancel()
        imageTask = nil
        load?.cancel()
        load = nil
    }

    private func beginLoading() {
        guard !closed else { return }
        cancelLoad()
        state = .loading
        // Keep fast opens and saves free of intermediate UI. A continuous
        // burst shares one deadline even when individual tasks are cancelled.
        guard progress == nil else { return }
        let item = DispatchWorkItem { [weak self] in self?.didChange?(.loading) }
        progress = item
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(320), execute: item)
    }

    private func finish(_ result: State) {
        progress?.cancel()
        progress = nil
        state = result
        didChange?(result)
    }

    func cancelRefresh() {
        guard !closed, state == .loading else { return }
        cancelLoad()
        finish(.cancelled)
    }

    func retryRead() {
        guard !closed else { return }
        if state == .emptyUpdate {
            // This explicit action confirms an empty version, but still read
            // the path again in case the writer has finished since the prompt.
            beginLoading()
            reload(showEmpty: true)
        } else {
            monitor?.recheck(force: true)
        }
    }

    private func reload(received: UInt64? = nil, showEmpty: Bool = false, attempt: Int = 0) {
        guard !closed else { return }
        cancelLoad()
        let task = BlockOperation()
        load = task
        let allowEmpty = revision == 0 || markdown?.text.model?.blocks.isEmpty == true || showEmpty
        #if GLANCY_BENCH
        attempts += 1
        let start = DispatchTime.now().uptimeNanoseconds
        #endif
        task.addExecutionBlock { [weak self, weak task, url, fromLink, imageGrants, layout = markdown?.settings] in
            guard let task else { return }
            let result = autoreleasepool {
                Result {
                    try Snapshot.read(url, fromLink: fromLink, grants: imageGrants, layout: layout ?? .init(),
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
                do { snapshot = try result.get() }
                catch {
                    self.load = nil
                    self.failed(error, attempt: attempt)
                    return
                }
                let model: ReadingDocument?
                if case .markdown(let document, _) = snapshot { model = document } else { model = nil }
                self.history.prepare(model: model) { [weak self] position in
                    guard let self, !self.closed, self.load === task else { return }
                    self.load = nil
                    do {
                        try self.display(snapshot, position: position)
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
        let reason: String
        switch error {
        case FileIssue.changed, FileIssue.emptyUpdate, ReadError.empty:
            // Confirm an empty update before offering it. Never replace the
            // old document automatically, even after all retries expire.
            let delays = [180, 400]
            if attempt < delays.count {
                let item = DispatchWorkItem { [weak self] in self?.reload(attempt: attempt + 1) }
                retry = item
                DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(delays[attempt]), execute: item)
                return
            }
            if case FileIssue.emptyUpdate = error { finish(.emptyUpdate); return }
            reason = "文件尚未写入完成"
        case FileIssue.encoding:
            reason = "无法识别文本编码，仅支持 UTF-8"
        case let error as ReadError:
            reason = error.localizedDescription
        case let error as POSIXError where error.code == .ENOENT || error.code == .ENOTDIR:
            reason = revision == 0 ? "找不到文件" : "原文件已不可用"
        case let error as CocoaError where error.code == .fileReadNoSuchFile:
            reason = revision == 0 ? "找不到文件" : "原文件已不可用"
        case let error as POSIXError where error.code == .EACCES || error.code == .EPERM:
            reason = "没有读取权限"
        case let error as CocoaError where error.code == .fileReadNoPermission:
            reason = "没有读取权限"
        default:
            reason = "无法读取文件"
        }
        finish(.failed(reason))
    }

    func resume(_ position: ResumePosition) {
        guard !closed else { return }
        switch position {
        case let .markdown(marker, destination): markdown?.resume(marker, at: destination)
        case .pdf(let anchor): pdf?.resume(anchor)
        }
        didChange?(.ready)
    }

    private func display(_ snapshot: Snapshot, position: ResumePosition?) throws {
        // Readers capture the latest scroll position here, not at load start.
        // Replacing the model invalidates the reader's previous search ID.
        switch snapshot {
        case let .markdown(model, content):
            guard let markdown else { throw ReadError.invalid }
            try markdown.display(model, content: content)
            if case let .markdown(marker, destination) = position { markdown.resume(marker, at: destination) }
            imageTargets = content.targets
        case let .pdf(document):
            guard let pdf else { throw ReadError.invalid }
            let query = pdf.query
            if case .pdf(let anchor) = position { pdf.display(document, initial: anchor) }
            else { pdf.display(document) }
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
            let targets = self.imageTargets
            task.addExecutionBlock { [weak self, weak task] in
                guard let task, !task.isCancelled else { return }
                guard let path = DocumentDirectory.canonical(selection.url), let offsets = targets[path] else {
                    DispatchQueue.main.async { [weak self] in
                        guard let self, self.imageTask === task else { return }
                        self.imageTask = nil
                        mismatch()
                    }
                    return
                }
                let result = autoreleasepool { Result { try ImageGrant.read(path) } }
                guard !task.isCancelled else { return }
                let commit = { [weak self] in
                    guard let self, self.imageTask === task else { return }
                    self.imageTask = nil
                    if case let .success((info, _)) = result {
                        self.imageGrants[path] = ImageGrant(selection, info)
                        self.imageTargets[path] = nil
                    }
                    let image = result.map { $0.1 }.mapError { $0 as? ImageFailure ?? .unreadable }
                    self.markdown?.displayImage(image, at: offsets)
                }
                DispatchQueue.main.async { [weak self] in
                    #if GLANCY_BENCH
                    if let intercept = self?.interceptLoad { intercept(commit); return }
                    #endif
                    commit()
                }
            }
            self.loader.addOperation(task)
        }
    }

    func cancelLink() {
        linkTask?.cancel()
        linkTask = nil
    }

    func resolveLink(_ relative: String, completion: @escaping (Result<URL, Error>) -> Void) {
        guard !closed else { return }
        let task = BlockOperation()
        linkTask = task
        task.addExecutionBlock { [weak self, weak task, url, revision] in
            guard let task else { return }
            let result = Result { () throws -> URL in
                let directory = DocumentDirectory(url)
                let path = try directory.resolve(relative)
                guard directory.contains(path) else { throw ImageFailure.unauthorized }
                let target = URL(fileURLWithPath: path, isDirectory: false)
                guard target.isSupportedDocument else { throw ImageFailure.unsupported }
                let (_, handle) = try DocumentDirectory.openFile(path)
                try handle.close()
                return target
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
        cancelLoad()
        imageGrants.removeAll()
        imageTargets.removeAll()
        monitor = nil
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
