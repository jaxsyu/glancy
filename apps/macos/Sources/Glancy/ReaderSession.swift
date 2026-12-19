import AppKit
import PDFKit
import ReaderCore

private enum Snapshot {
    case markdown(ReadingDocument, MarkdownStyle.Content)
    case pdf(PDFDocument)

    static func read(_ url: URL, grants: [String: ImageGrant], task: Operation) throws -> Snapshot {
        let data = try Data(contentsOf: url)
        if task.isCancelled { throw CancellationError() }
        guard !data.isEmpty else { throw ReadError.empty }
        if url.pathExtension.lowercased() == "pdf" { return .pdf(try PassivePDF.open(data)) }
        guard let source = String(data: data, encoding: .utf8) else { throw ReadError.invalid }
        let model = ReadingDocument(markdown: source)
        if task.isCancelled { throw CancellationError() }
        guard !model.blocks.isEmpty else { throw ReadError.empty }
        return .markdown(model, try MarkdownStyle.render(model, file: url, grants: grants, task: task))
    }
}

/// Main-thread owner of one window's reading lifetime. Callbacks bind weakly
/// to this instance, never to a path that could be reopened by another session.
final class ReaderSession {
    let url: URL
    private(set) var markdown: MarkdownReader?
    private(set) var pdf: PDFReader?
    private(set) var revision = 0
    private(set) var monitor: FileMonitor?
    private var closed = false
    private let loader = OperationQueue()
    private var load: BlockOperation?
    private var imageTask: BlockOperation?
    private var imageGrants: [String: ImageGrant] = [:]
    private var imageTargets: [String: [MarkdownStyle.Target]] = [:]
    var canChooseImage: Bool { !closed && load == nil && !imageTargets.isEmpty }
    var didLoad: ((Error?) -> Void)?
    #if GLANCY_BENCH
    var selections: [ImageSelection] { imageGrants.values.map(\.selection) }
    var onInvalidation: (() -> Void)?
    var interceptLoad: ((@escaping () -> Void) -> Void)?
    var measured: ((UInt64?, UInt64, UInt64) -> Void)?
    #endif

    init(url: URL) {
        self.url = url
        loader.maxConcurrentOperationCount = 1
        loader.qualityOfService = .userInitiated
    }

    func start(received: UInt64?) {
        monitor = FileMonitor(url, invalidated: { [weak self] in
            self?.cancelLoad()
            #if GLANCY_BENCH
            self?.onInvalidation?()
            #endif
        }, changed: { [weak self] in
            self?.reload()
        })
        // Overlap file preparation with construction of the native views.
        reload(received: received)
        if url.pathExtension.lowercased() == "pdf" {
            pdf = PDFReader()
        } else {
            markdown = MarkdownReader()
        }
    }

    private func cancelLoad() {
        imageTask?.cancel()
        imageTask = nil
        load?.cancel()
        load = nil
    }

    private func reload(received: UInt64? = nil) {
        guard !closed else { return }
        cancelLoad()
        let task = BlockOperation()
        load = task
        #if GLANCY_BENCH
        let start = DispatchTime.now().uptimeNanoseconds
        #endif
        task.addExecutionBlock { [weak self, weak task, url, imageGrants] in
            guard let task else { return }
            let result = autoreleasepool { Result { try Snapshot.read(url, grants: imageGrants, task: task) } }
            guard !task.isCancelled else { return }
            #if GLANCY_BENCH
            let prepared = DispatchTime.now().uptimeNanoseconds
            #endif
            let commit = { [weak self] in
                // Operation identity is the load ID, even after preparation
                // finishes. Cancellation alone cannot retract a queued result.
                guard let self, !self.closed, self.load === task else { return }
                self.load = nil
                do {
                    try self.display(result.get())
                    self.revision += 1
                    self.didLoad?(nil)
                    #if GLANCY_BENCH
                    self.measured?(received, start, prepared)
                    #endif
                } catch {
                    self.didLoad?(error)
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

    private func display(_ snapshot: Snapshot) throws {
        // Readers capture the latest scroll position here, not at load start.
        // Replacing the model invalidates the reader's previous search ID.
        switch snapshot {
        case let .markdown(model, content):
            guard let markdown else { throw ReadError.invalid }
            try markdown.display(model, content: content)
            imageTargets = content.targets
        case let .pdf(document):
            guard let pdf else { throw ReadError.invalid }
            let query = pdf.query
            pdf.display(document)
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
                guard let path = ImageDirectory.canonical(selection.url), let offsets = targets[path] else {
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

    func find(_ query: String) {
        guard !closed else { return }
        markdown?.find(query)
        pdf?.find(query)
    }

    func step(_ delta: Int) {
        guard !closed else { return }
        markdown?.step(delta)
        pdf?.step(delta)
    }

    func close() {
        guard !closed else { return }
        closed = true
        cancelLoad()
        imageGrants.removeAll()
        imageTargets.removeAll()
        monitor = nil
        didLoad = nil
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
