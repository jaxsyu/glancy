import AppKit

/// One batch per displayed revision. Only the main thread owns the pending
/// references, grants and results. Workers never retain a reader or session.
final class MarkdownImages {
    typealias Bitmap = Result<NSImage, ImageFailure>
    static let queue: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 2
        queue.qualityOfService = .userInitiated
        return queue
    }()

    private weak var reader: MarkdownReader?
    private let file: URL
    private var references: [(offset: Int, relative: String)]
    private var pending: [String: [MarkdownStyle.Target]]
    private var remote: [String: [MarkdownStyle.Target]]
    private var downloads: [String: RemoteImage] = [:]
    private var paused = true
    private var disabled = false
    private var scheduled = false
    private var cursor = 0
    private var jobs = Set<BlockOperation>()
    private var resolving = Set<String>()
    private var aliases: [String: [String]] = [:]
    private var cache: [String: Bitmap] = [:]
    private var missing: [String: [MarkdownStyle.Target]] = [:]
    private(set) var choices: [String: [MarkdownStyle.Target]] = [:]
    private(set) var grants: [String: ImageGrant]

    init(_ content: MarkdownStyle.Content, file: URL, reader: MarkdownReader, grants: [String: ImageGrant]) {
        self.reader = reader
        self.file = file
        self.grants = grants
        references = content.references
        pending = content.targets
        remote = content.remote
        if !remote.isEmpty { reader.imageBatch = self }
    }

    // A failed or cancelled refresh can restart just the unresolved references.
    func pause() {
        paused = true
        cancelDownloads()
        for job in jobs { job.cancel() }
        jobs.removeAll()
        resolving.removeAll()
        aliases.removeAll()
        cursor = 0
    }

    private func submit<T>(_ work: @escaping () -> T, then apply: @escaping (MarkdownImages, T) -> Void) {
        let job = BlockOperation()
        jobs.insert(job)
        job.addExecutionBlock { [weak self, weak job] in
            guard let job, !job.isCancelled else { return }
            let value = autoreleasepool(invoking: work)
            guard !job.isCancelled else { return }
            DispatchQueue.main.async { [weak self] in
                guard let self, self.jobs.remove(job) != nil else { return }
                apply(self, value)
                self.resume()
            }
        }
        Self.queue.addOperation(job)
    }

    // Recheck the viewport whenever a slot opens. Keep document order for
    // offscreen work and avoid enqueuing an operation for every attachment.
    private func next() -> String? {
        func available(_ key: String) -> Bool { pending[key] != nil && !resolving.contains(key) }
        while cursor < references.count && !available(references[cursor].relative) { cursor += 1 }
        guard cursor < references.count else { return nil }
        let first = references[cursor]
        guard pending.count > 1, let text = reader?.text, !text.visibleRect.isEmpty else { return first.relative }
        let clip = text.visibleRect
        let start = text.characterIndexForInsertion(at: NSPoint(x: clip.minX, y: clip.minY))
        guard first.offset < start else { return first.relative }
        let end = text.characterIndexForInsertion(at: NSPoint(x: clip.maxX, y: clip.maxY))
        var low = cursor, high = references.count
        while low < high {
            let mid = (low + high) / 2
            if references[mid].offset < start { low = mid + 1 } else { high = mid }
        }
        for item in references[low...] {
            if item.offset > end { break }
            if available(item.relative) { return item.relative }
        }
        return first.relative
    }

    private func cancelDownloads() {
        for download in downloads.values { download.cancel() }
        downloads.removeAll()
    }

    func remotePreferenceChanged() {
        guard !remote.isEmpty else { return }
        let enabled = ReadingPreferences.loadsRemoteImages
        if !enabled { cancelDownloads() }
        guard disabled == enabled else { return }
        disabled = !enabled
        let targets = remote.values.flatMap { $0 }
        reader?.displayImage(enabled ? nil : .failure(.disabled), at: targets)
        if enabled { viewportChanged() }
    }

    // Coalesce TextKit layout notifications. Never start requests for the
    // whole document, even after the visible ones have completed.
    func viewportChanged() {
        guard !paused, !disabled, !scheduled, !remote.isEmpty, downloads.count < 2 else { return }
        scheduled = true
        DispatchQueue.main.async { [weak self] in
            self?.scheduled = false
            self?.loadNearby()
        }
    }

    private func loadNearby() {
        guard !paused, !disabled, ReadingPreferences.loadsRemoteImages, let text = reader?.text,
              !text.visibleRect.isEmpty else { return }
        // A hit test beyond laid-out fragments can report the end of
        // the document. Only use actual TextKit frames near this viewport.
        guard let layout = text.textLayoutManager, let manager = layout.textContentManager,
              let viewport = layout.textViewportLayoutController.viewportRange else { return }
        let start = manager.documentRange.location
        let lower = manager.offset(from: start, to: viewport.location)
        let upper = manager.offset(from: start, to: viewport.endLocation)
        func intersects(_ target: MarkdownStyle.Target, _ region: CGRect) -> Bool {
            guard target.offset >= lower, target.offset < upper,
                  let location = manager.location(start, offsetBy: target.offset),
                  let fragment = layout.textLayoutFragment(for: location),
                  fragment.state == .layoutAvailable else { return false }
            let origin = fragment.layoutFragmentFrame.origin
            let frame = fragment.frameForTextAttachment(at: location)
                .offsetBy(dx: origin.x + text.textContainerOrigin.x, dy: origin.y + text.textContainerOrigin.y)
            return region.intersects(frame)
        }
        let clip = text.visibleRect
        for region in [clip, clip.insetBy(dx: 0, dy: -clip.height)] {
            for (name, group) in remote where downloads[name] == nil && group.contains(where: { intersects($0, region) }) {
                guard downloads.count < 2 else { return }
                let job = RemoteImage()
                downloads[name] = job
                job.start(name, width: reader?.settings.width ?? 630) { [weak self, weak job] result in
                    guard let self, let job, self.downloads[name] === job,
                          let targets = self.remote.removeValue(forKey: name) else { return }
                    self.downloads[name] = nil
                    var access: Illustration.Access?
                    if case .failure(let failure) = result, failure.canRetry {
                        self.missing[name] = targets
                        access = .retry(name)
                    }
                    self.reader?.displayImage(result, at: targets, access: access)
                    self.viewportChanged()
                }
            }
        }
    }

    func resume() {
        if paused {
            paused = false
            remotePreferenceChanged()
            viewportChanged()
        }
        if pending.isEmpty {
            cursor = 0
            references.removeAll()
            cache.removeAll()
            return
        }
        while jobs.count < Self.queue.maxConcurrentOperationCount, let relative = next() {
            resolving.insert(relative)
            submit({ [file] in
                Result { try DocumentDirectory(file).resolveImage(relative) }
            }) { batch, result in
                switch result {
                case .failure(let error):
                    batch.display(.failure(error as? ImageFailure ?? .unreadable), for: [relative])
                case let .success(path):
                    batch.read(path, relative: relative)
                }
            }
        }
    }

    private func read(_ path: String, relative: String) {
        if let result = cache[path] {
            display(result, for: [relative], path: path)
            return
        }
        let grant = grants[path]
        #if GLANCY_BENCH
        if grant == nil, Probe.shared?.deniedImage == path {
            display(.failure(.unauthorized), for: [relative], path: path)
            return
        }
        #endif
        aliases[path, default: []].append(relative)
        guard aliases[path]?.count == 1 else { return }
        submit({
            Result { try ImageGrant.read(path, previous: grant).1 }
                .mapError { $0 as? ImageFailure ?? .unreadable }
        }) { batch, result in
            batch.cache[path] = result
            let names = batch.aliases.removeValue(forKey: path) ?? []
            batch.display(result, for: names, path: path)
        }
    }

    private func display(_ result: Bitmap, for names: [String], path: String? = nil) {
        var targets: [MarkdownStyle.Target] = []
        for name in names {
            resolving.remove(name)
            let group = pending.removeValue(forKey: name) ?? []
            if case .failure(let failure) = result, failure.canRetry {
                missing[name] = group
                reader?.displayImage(result, at: group, access: .retry(name))
            } else {
                targets += group
            }
        }
        var access: Illustration.Access?
        if let path, case .failure(.unauthorized) = result {
            choices[path, default: []] += targets
            access = .denied
        }
        reader?.displayImage(result, at: targets, access: access)
    }

    // Retry the original relative reference through the normal directory and
    // identity checks. Never reuse a failed resolution or reload the document.
    func retry(_ name: String) {
        guard let targets = missing.removeValue(forKey: name), let first = targets.first else { return }
        reader?.displayImage(nil, at: targets)
        if name.hasPrefix("https://") {
            remote[name] = targets
            disabled = false
            remotePreferenceChanged()
            viewportChanged()
            return
        }
        cache = cache.filter { if case .failure = $0.value { return false }; return true }
        // A settled batch released its ordered reference list.
        if references.isEmpty || !references.contains(where: { $0.relative == name }) {
            references.append((first.offset, name))
            references.sort { $0.offset < $1.offset }
        }
        cursor = 0
        pending[name] = targets
        resume()
    }

    func selected(_ path: String, selection: ImageSelection, result: Result<(stat, NSImage), Error>) {
        guard let targets = choices[path] else { return }
        let image = result.map { $0.1 }.mapError { $0 as? ImageFailure ?? .unreadable }
        if case let .success((info, _)) = result {
            grants[path] = ImageGrant(selection, info)
            choices[path] = nil
            if !pending.isEmpty { cache[path] = image }
        }
        reader?.displayImage(image, at: targets)
    }
}
