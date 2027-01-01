import AppKit

// The controller owns this object for exactly one preview. A distant image
// must not occupy the only slot available for a newly visible one.
final class PreviewWebLoader {
    typealias Target = MarkdownStyle.Target
    typealias Bitmap = Result<DecodedPicture, ImageFailure>
    private let references: [(String, Target)]
    private var finished = IndexSet()
    private var disabled = IndexSet()
    private var cache: [String: Bitmap] = [:]
    private var active: [Int: PreviewDownload] = [:]
    private var remaining = 48 * 1024 * 1024
    private var attempts = 0
    private var enabled: Bool?

    init(_ references: [(String, Target)]) {
        self.references = references
    }

    func cancel() {
        for download in active.values { download.cancel() }
        active.removeAll()
    }

    func refreshPreference() {
        let allowed = ReadingPreferences.loadsRemoteImages
        guard allowed != enabled else { return }
        enabled = allowed
        if !allowed { cancel() }
        // Disabled cards can be resolved after enabling. Already rendered
        // images stay in this preview just like in the reading window.
        if allowed {
            finished.subtract(disabled)
            disabled.removeAll()
        }
    }

    func next(in range: Range<Int>, text: ReadingText) -> Int? {
        guard finished.count < references.count, !text.visibleRect.isEmpty else { return nil }
        func pending(_ index: Int) -> Bool {
            !finished.contains(index) && !active.keys.contains { references[$0].0 == references[index].0 }
        }
        var low = 0, high = references.count
        while low < high {
            let mid = (low + high) / 2
            if references[mid].1.offset < range.lowerBound { low = mid + 1 } else { high = mid }
        }
        var nearby: Int?
        for index in low..<references.count {
            let target = references[index].1
            if target.offset >= range.upperBound { break }
            guard pending(index) else { continue }
            if text.showsImage(target) { return index }
            if nearby == nil && text.imageNearby(target) { nearby = index }
        }
        if let nearby { return nearby }
        // Same fixed first reference as the reader. Never walk the rest of
        // the file if it is folded, belongs to a table or has completed.
        let first = references[0].1
        guard first.cell == nil, !text.mathMap.isHidden(first.offset), pending(0) else { return nil }
        return 0
    }

    func advance(_ range: Range<Int>, text: ReadingText, queue: OperationQueue, images: PreviewImages,
                 update: @escaping (Target, Bitmap) -> Void) {
        for (index, download) in active where download.reserved > 0 {
            let target = references[index].1
            if text.mathMap.isHidden(target.offset) || (target.cell != nil && !text.showsImage(target)) {
                download.cancel()
                active[index] = nil
            }
        }
        while active.count < 2, let index = next(in: range, text: text) {
            let (address, target) = references[index]
            if let result = cache[address] {
                finished.insert(index)
                update(target, result)
                return
            }
            if enabled == nil { refreshPreference() }
            guard enabled == true else {
                finished.insert(index)
                disabled.insert(index)
                update(target, .failure(.disabled))
                return
            }
            guard attempts < 64, remaining > 0 else {
                finished.insert(index)
                update(target, .failure(.limit))
                return
            }
            // Reserve each in-flight response against the shared limit.
            let available = remaining - active.values.reduce(0) { $0 + $1.reserved }
            guard available >= min(remaining, PreviewWebImages.singleLimit) else { return }
            attempts += 1
            let download = PreviewDownload()
            active[index] = download
            let scale = text.window?.backingScaleFactor ?? 2
            let finish: (Bitmap) -> Void = { [weak self, weak download] result in
                guard let self, let download, active[index] === download else { return }
                active[index] = nil
                if case .failure(.disabled) = result {
                    disabled.insert(index)
                    enabled = false
                } else {
                    cache[address] = result
                }
                finished.insert(index)
                update(target, result)
            }
            download.start(address, limit: min(remaining, PreviewWebImages.singleLimit),
                           allowed: { ReadingPreferences.loadsRemoteImages }) { [weak self, weak download] reply in
                guard let self, let download, active[index] === download else { return }
                switch reply {
                case .failure(let error): finish(.failure(error))
                case .success(let data):
                    // The bytes are already charged. Scrolling away should
                    // reuse this response on return, not spend the budget twice.
                    remaining -= data.count
                    queue.addOperation { [weak download] in
                        // Closing the page or disabling images cancels queued work.
                        guard download != nil else { return }
                        let decoded = autoreleasepool {
                            Result { try images.downloaded(data, scale: scale) }.mapError { $0 as? ImageFailure ?? .decode }
                        }
                        DispatchQueue.main.async { finish(decoded) }
                    }
                }
            }
        }
    }

    deinit { cancel() }
}

/// One connection per distinct URL. A service that retires during the
/// handshake can be reconnected without replaying a request.
final class PreviewDownload {
    typealias Reply = (Result<Data, ImageFailure>) -> Void
    private var connection: NSXPCConnection?
    private var deadline: DispatchSourceTimer?
    private(set) var reserved = 0

    func cancel() {
        reserved = 0
        deadline?.cancel()
        deadline = nil
        let old = connection
        connection = nil
        old?.invalidate()
    }

    func start(_ address: String, limit: Int, allowed: @escaping () -> Bool,
               retry: Bool = true, reply: @escaping Reply) {
        reserved = limit
        let client = NSXPCConnection(serviceName: PreviewWebImages.service)
        connection = client
        client.remoteObjectInterface = NSXPCInterface(with: PreviewFetching.self)
        client.resume()
        let finish: (Result<Data, ImageFailure>) -> Void = { [weak self, weak client] result in
            DispatchQueue.main.async {
                guard let self, let client, self.connection === client else { return }
                self.cancel()
                reply(result)
            }
        }
        // Bound even a stalled handshake or DNS lookup in the service.
        let timer = DispatchSource.makeTimerSource(queue: .main)
        timer.setEventHandler { finish(.failure(.timeout)) }
        timer.schedule(deadline: .now() + 22)
        deadline = timer
        timer.resume()
        let proxy = client.remoteObjectProxyWithErrorHandler { [weak self, weak client] _ in
            DispatchQueue.main.async {
                guard let self, let client, self.connection === client else { return }
                self.cancel()
                if retry { self.start(address, limit: limit, allowed: allowed, retry: false, reply: reply) }
                else { reply(.failure(.network)) }
            }
        }
        guard let proxy = proxy as? PreviewFetching else { finish(.failure(.network)); return }
        proxy.ready { [weak self, weak client] in
            DispatchQueue.main.async {
                guard let self, let client, self.connection === client else { return }
                guard allowed() else { finish(.failure(.disabled)); return }
                let fetcher = client.remoteObjectProxyWithErrorHandler { _ in finish(.failure(.network)) }
                guard let fetcher = fetcher as? PreviewFetching else { finish(.failure(.network)); return }
                fetcher.fetch(address, limit: limit) { bytes, error in
                    if !error.isEmpty { finish(.failure(ImageFailure(rawValue: error) ?? .network)) }
                    else if bytes.count > limit { finish(.failure(.limit)) }
                    else { finish(.success(bytes)) }
                }
            }
        }
    }

    deinit { cancel() }
}
