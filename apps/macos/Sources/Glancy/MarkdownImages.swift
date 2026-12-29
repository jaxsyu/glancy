import AppKit

/// One batch per displayed revision. Only the main thread owns the pending
/// references, grants and results. Workers never retain a reader or session.
final class MarkdownImages {
    typealias Bitmap = Result<DecodedPicture, ImageFailure>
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
    private var remoteOrder: [(String, MarkdownStyle.Target)]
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
    // Count each decoded bitmap once, regardless of the number of references.
    private var availableBytes = 96 * 1024 * 1024
    private var availableImages = 512
    private var roundedBytes = 8 * 1024 * 1024
    private var retryable: [String: [MarkdownStyle.Target]] = [:]
    private(set) var choices: [String: [MarkdownStyle.Target]] = [:]
    private(set) var grants: [String: ImageGrant]
    #if GLANCY_BENCH
    var firstRemoteOffset: Int? {
        guard let first = remoteOrder.first, first.1.cell == nil else { return nil }
        return first.1.offset
    }
    #endif

    init(_ content: MarkdownStyle.Content, file: URL, reader: MarkdownReader, grants: [String: ImageGrant]) {
        self.reader = reader
        self.file = file
        self.grants = grants
        references = content.references
        pending = content.targets
        remote = content.remote
        remoteOrder = content.remoteOrder
        if !remote.isEmpty { reader.imageBatch = self }
    }

    // A generated heading may change length while these requests are in flight.
    // Keep the same grants, transfers and cached results.
    func moveTargets(_ move: (Int) -> Int) {
        func shifted(_ target: MarkdownStyle.Target) -> MarkdownStyle.Target {
            .init(offset: move(target.offset), cell: target.cell, width: target.width)
        }
        references = references.map { (move($0.offset), $0.relative) }
        remoteOrder = remoteOrder.map { ($0.0, shifted($0.1)) }
        pending = pending.mapValues { $0.map(shifted) }
        remote = remote.mapValues { $0.map(shifted) }
        retryable = retryable.mapValues { $0.map(shifted) }
        choices = choices.mapValues { $0.map(shifted) }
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
        let start = text.mathMap.source(text.characterIndexForInsertion(at: NSPoint(x: clip.minX, y: clip.minY)))
        guard first.offset < start else { return first.relative }
        let end = text.mathMap.source(text.characterIndexForInsertion(at: NSPoint(x: clip.maxX, y: clip.maxY)))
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

    private func admitted(_ result: Bitmap) -> Bitmap {
        guard case var .success(image) = result else { return result }
        let cost = image.original.representations.reduce(0) { bytes, rep in
            bytes + rep.pixelsWide * rep.pixelsHigh * (rep.bitsPerSample > 8 ? 8 : 4)
        }
        guard cost > 0, cost <= availableBytes, availableImages > 0 else { return .failure(.limit) }
        availableImages -= 1
        availableBytes -= cost
        if let rounded = image.rounded {
            let bytes = rounded.bytesPerRow * rounded.height
            if bytes <= roundedBytes { roundedBytes -= bytes }
            else { image.rounded = nil }
        }
        return .success(image)
    }

    private func cancelDownloads() {
        for download in downloads.values { download.cancel() }
        downloads.removeAll()
    }

    func remotePreferenceChanged() {
        let enabled = ReadingPreferences.loadsRemoteImages
        if !enabled {
            cancelDownloads()
            for (name, targets) in retryable where name.hasPrefix("https://") {
                remote[name] = targets
                retryable[name] = nil
            }
        }
        let shouldDisable = !enabled
        guard !remote.isEmpty, disabled != shouldDisable else { return }
        disabled = shouldDisable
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
        let lower = text.mathMap.source(manager.offset(from: start, to: viewport.location))
        let upper = text.mathMap.source(manager.offset(from: start, to: viewport.endLocation))
        func intersects(_ target: MarkdownStyle.Target, _ region: CGRect) -> Bool {
            guard target.offset >= lower, target.offset < upper, !text.mathMap.isHidden(target.offset),
                  let location = manager.location(start, offsetBy: text.mathMap.display(target.offset)),
                  let fragment = layout.textLayoutFragment(for: location),
                  fragment.state == .layoutAvailable else { return false }
            let origin = fragment.layoutFragmentFrame.origin
            let frame = fragment.frameForTextAttachment(at: location)
                .offsetBy(dx: origin.x + text.textContainerOrigin.x, dy: origin.y + text.textContainerOrigin.y)
            guard region.intersects(frame) else { return false }
            guard let cell = target.cell, let table = text.textStorage?.attribute(.attachment, at: text.mathMap.display(target.offset),
                effectiveRange: nil) as? BlockAttachment, let row = table.metrics.imageRows[cell] else { return true }
            if let picture = table.metrics.table?.imageFrames[cell] {
                // A single wrapped row can itself be taller than a screen.
                return picture.minY + frame.minY < region.maxY && picture.maxY + frame.minY > region.minY
            }
            let bottoms = table.metrics.rowBottoms
            let y = frame.minY + (row == 0 ? 0 : bottoms[row - 1])
            return y < region.maxY && frame.minY + bottoms[row] > region.minY
        }
        var low = 0, high = remoteOrder.count
        while low < high {
            let middle = (low + high) / 2
            if remoteOrder[middle].1.offset < lower { low = middle + 1 } else { high = middle }
        }
        let clip = text.visibleRect
        for region in [clip, clip.insetBy(dx: 0, dy: -clip.height)] {
            for (name, target) in remoteOrder[low...] {
                if target.offset >= upper { break }
                guard downloads.count < 2 else { return }
                guard let group = remote[name], downloads[name] == nil, intersects(target, region) else { continue }
                startDownload(name, group: group, target: target)
            }
        }
        // The first reference is fixed for this revision. Never scan for
        // another candidate after completion, failure or a hidden first row.
        guard downloads.count < 2, let (name, first) = remoteOrder.first,
              first.cell == nil, !text.mathMap.isHidden(first.offset),
              let group = remote[name], downloads[name] == nil else { return }
        startDownload(name, group: group, target: first)
    }

    private func startDownload(_ name: String, group: [MarkdownStyle.Target], target: MarkdownStyle.Target) {
        let job = RemoteImage()
        downloads[name] = job
        #if GLANCY_BENCH
        ScrollProbe.active?.stages?.record("networkQueue", target.offset, Double(downloads.count))
        #endif
        let width = group.map(\.width).max() ?? 630
        job.start(name, width: width) { [weak self, weak job] downloaded in
            guard let self, let job, self.downloads[name] === job,
                  let targets = self.remote.removeValue(forKey: name) else { return }
            self.downloads[name] = nil
            let result = self.admitted(downloaded)
            var access: Illustration.Access?
            if case .failure(let failure) = result, failure.canRetry {
                self.retryable[name] = targets
                access = .retry(name)
            }
            self.reader?.displayImage(result, at: targets, access: access)
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("networkFill", target.offset)
            #endif
            self.viewportChanged()
        }
    }

    func resume() {
        if paused {
            paused = false
            if !remote.isEmpty { remotePreferenceChanged() }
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
                #if GLANCY_BENCH
                ScrollProbe.active?.stages?.record("localResolve")
                #endif
                return Result { try DocumentDirectory(file).resolveImage(relative) }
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

    // Targets already cap explicit sizes at the column or cell width. Resolve
    // the screen scale here on the main thread, never in an ImageIO worker.
    var selectionPixels: [String: Int] { choices.mapValues(pixels) }

    private func pixels(_ targets: [MarkdownStyle.Target]) -> Int {
        let width = targets.lazy.map(\.width).max() ?? 630
        return Int(ceil(CGFloat(width) * (reader?.view.window?.backingScaleFactor ?? 2)))
    }

    private func read(_ path: String, relative: String) {
        guard let targets = pending[relative] else { return }
        let requested = pixels(targets)
        if let result = cache[path] {
            switch result {
            case .success(let image) where image.coveredPixels < requested: break
            default:
                display(result, for: [relative], path: path)
                return
            }
        }
        #if GLANCY_BENCH
        if grants[path] == nil, Probe.shared?.deniedImage == path {
            display(.failure(.unauthorized), for: [relative], path: path)
            return
        }
        #endif
        aliases[path, default: []].append(relative)
        guard aliases[path]?.count == 1 else { return }
        decode(path, pixels: requested)
    }

    private func decode(_ path: String, pixels: Int) {
        let grant = grants[path]
        submit({
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("localOpen")
            #endif
            return Result { try ImageGrant.read(path, pixels: pixels, previous: grant).1 }
                .mapError { $0 as? ImageFailure ?? .unreadable }
        }) { batch, decoded in
            // Aliases can resolve while an earlier thumbnail is in flight.
            // Keep one job per path and admit only the finished size.
            if case let .success(picture) = decoded,
               let largest = batch.aliases[path]?.compactMap({ batch.pending[$0] }).map(batch.pixels).max(),
               largest > picture.coveredPixels {
                batch.decode(path, pixels: largest)
                return
            }
            let result = batch.admitted(decoded)
            // A failed upgrade must not evict an already usable thumbnail.
            if case .success = result { batch.cache[path] = result }
            else if batch.cache[path] == nil { batch.cache[path] = result }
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
                retryable[name] = group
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

    // Repeat all origin or file checks without reloading the document.
    func retry(_ name: String) {
        guard let targets = retryable.removeValue(forKey: name), let first = targets.first else { return }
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

    func selected(_ path: String, selection: ImageSelection, result: Result<(stat, DecodedPicture), Error>) {
        guard let targets = choices[path] else { return }
        let image = admitted(result.map { $0.1 }.mapError { $0 as? ImageFailure ?? .unreadable })
        if case let .success((info, _)) = result {
            grants[path] = ImageGrant(selection, info)
            choices[path] = nil
            if !pending.isEmpty { cache[path] = image }
        }
        reader?.displayImage(image, at: targets, access: choices[path] == nil ? nil : .denied)
    }
}
