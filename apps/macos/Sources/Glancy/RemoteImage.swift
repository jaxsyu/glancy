#if GLANCY_WEB_IMAGES
import Foundation

// Send only stable failure codes to the preview, never a URL or a system error.
enum ImageFailure: String, Error {
    case invalid, remote, network, timeout, limit, tls, response, missing, unsupported
}
#else
import AppKit
#endif

/// One cancellable transfer. Each hop uses a fresh session with no automatic
/// redirect following. The preview service provides its own background queue.
final class RemoteImage {
    private let lock = NSLock()
    private var stopped = false
    private var task: URLSessionDataTask?

    var cancelled: Bool { lock.withLock { stopped } }

    func cancel() {
        lock.withLock {
            stopped = true
            task?.cancel()
        }
    }

    #if !GLANCY_WEB_IMAGES
    // A reader slot covers DNS, every redirect and decoding.
    private static let workers: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 3
        queue.qualityOfService = .userInitiated
        return queue
    }()

    func start(_ source: String, width: Int, completion: @escaping (MarkdownImages.Bitmap) -> Void) {
        Self.workers.addOperation { [weak self] in
            guard let self, !self.cancelled else { return }
            let result = autoreleasepool {
                Result { try self.load(source, width: width) }.mapError { $0 as? ImageFailure ?? .network }
            }
            DispatchQueue.main.async {
                if !self.cancelled { completion(result) }
            }
        }
    }

    private func load(_ source: String, width: Int) throws -> DecodedPicture {
        let data = try fetch(source, byteLimit: ImageDecoder.maxBytes)
        guard let provider = CGDataProvider(data: data as CFData) else { throw ImageFailure.decode }
        #if GLANCY_BENCH
        let start = ScrollProbe.active?.start()
        defer { ScrollProbe.active?.stages?.record("decode", since: start) }
        #endif
        return try ImageDecoder.decode(provider, pixels: 2 * width)
    }
    #endif

    func fetch(_ source: String, byteLimit: Int) throws -> Data {
        guard byteLimit > 0 else { throw ImageFailure.limit }
        #if GLANCY_WEB_IMAGES
        guard source.utf8.count <= 8192 else { throw ImageFailure.invalid }
        let byteLimit = min(byteLimit, PreviewWebImages.singleLimit)
        #endif
        guard var url = URL(string: String(source.prefix(while: { $0 != "#" }))) else { throw ImageFailure.invalid }
        let deadline = DispatchTime.now() + .seconds(20)
        for hop in 0...4 {
            guard !cancelled else { throw CancellationError() }
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("addressStart")
            #endif
            let endpoint = try ImageEndpoint(url)
            #if GLANCY_BENCH
            ScrollProbe.active?.stages?.record("addressEnd")
            #endif
            guard DispatchTime.now() < deadline else { throw ImageFailure.timeout }
            let transfer = ImageTransfer(endpoint, owner: self, byteLimit: byteLimit)
            let config = URLSessionConfiguration.ephemeral
            config.urlCache = nil
            config.requestCachePolicy = .reloadIgnoringLocalCacheData
            config.httpCookieAcceptPolicy = .never
            config.httpShouldSetCookies = false
            config.httpCookieStorage = nil
            config.urlCredentialStorage = nil
            config.timeoutIntervalForRequest = 10
            config.timeoutIntervalForResource = 20
            config.httpMaximumConnectionsPerHost = 1
            #if GLANCY_BENCH
            config.connectionProxyDictionary = [:]
            config.protocolClasses = [BenchImageProtocol.self]
            #endif
            let session = URLSession(configuration: config, delegate: transfer, delegateQueue: nil)
            defer { session.invalidateAndCancel() }
            var request = URLRequest(url: url)
            request.httpShouldHandleCookies = false
            request.setValue("image/png,image/jpeg,image/webp,image/gif", forHTTPHeaderField: "Accept")
            request.setValue("identity", forHTTPHeaderField: "Accept-Encoding")
            let current = session.dataTask(with: request)
            try lock.withLock {
                guard !stopped else { throw CancellationError() }
                task = current
                #if GLANCY_BENCH
                ScrollProbe.active?.stages?.record("transferStart")
                #endif
                current.resume()
            }
            guard transfer.finished.wait(timeout: deadline) == .success else { throw ImageFailure.timeout }
            guard !cancelled else { throw CancellationError() }
            if let error = transfer.failure { throw error }
            guard transfer.verified else { throw ImageFailure.remote }
            if let next = transfer.redirect {
                guard hop < 4 else { throw ImageFailure.limit }
                url = next
                continue
            }
            return transfer.data
        }
        throw ImageFailure.limit
    }
}

/// Serial URLSession delegate. No content or redirect is consumed before the
/// transaction metrics have been checked. Metrics are *post*-connection evidence.
private final class ImageTransfer: NSObject, URLSessionDataDelegate {
    private let endpoint: ImageEndpoint
    private let byteLimit: Int
    private weak var owner: RemoteImage?
    let finished = DispatchSemaphore(value: 0)
    private(set) var failure: ImageFailure?
    private(set) var data = Data()
    private(set) var redirect: URL?
    private(set) var verified = false

    init(_ endpoint: ImageEndpoint, owner: RemoteImage, byteLimit: Int) {
        self.endpoint = endpoint
        self.owner = owner
        self.byteLimit = byteLimit
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didReceive challenge: URLAuthenticationChallenge,
                    completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void) {
        let space = challenge.protectionSpace
        guard space.authenticationMethod == NSURLAuthenticationMethodServerTrust,
              space.host.lowercased() == endpoint.host, owner?.cancelled == false,
              (try? ImageEndpoint.resolve(endpoint.host)) == endpoint.addresses, owner?.cancelled == false else {
            failure = .tls
            completionHandler(.cancelAuthenticationChallenge, nil)
            return
        }
        completionHandler(.performDefaultHandling, nil)
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        // Never forward URLSession's suggested headers. Keep the Location
        // even when the server sends no body or further response callback.
        if response.url == endpoint.url { redirect = destination(response) }
        if redirect == nil { failure = .response }
        completionHandler(nil)
    }

    private func destination(_ response: HTTPURLResponse) -> URL? {
        guard [301, 302, 303, 307, 308].contains(response.statusCode),
              let location = response.value(forHTTPHeaderField: "Location"), !location.isEmpty,
              let target = URL(string: location, relativeTo: endpoint.url)?.absoluteURL else { return nil }
        return URL(string: String(target.absoluteString.prefix(while: { $0 != "#" })))
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        guard let http = response as? HTTPURLResponse, response.url == endpoint.url else {
            failure = .response
            completionHandler(.cancel)
            return
        }
        if let next = destination(http) {
            redirect = next
        } else if http.statusCode != 200 {
            failure = http.statusCode == 404 || http.statusCode == 410 ? .missing : .response
        } else if response.expectedContentLength > byteLimit {
            failure = .limit
        } else if let mime = response.mimeType, !mime.hasPrefix("image/") && mime != "application/octet-stream" {
            failure = .unsupported
        }
        completionHandler(failure == nil ? .allow : .cancel)
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive bytes: Data) {
        guard failure == nil else { return }
        guard bytes.count <= byteLimit - data.count else {
            failure = .limit
            dataTask.cancel()
            return
        }
        #if GLANCY_BENCH
        if data.isEmpty { ScrollProbe.active?.stages?.record("firstBytes") }
        #endif
        data.append(bytes)
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didFinishCollecting metrics: URLSessionTaskMetrics) {
        let transactions = metrics.transactionMetrics
        verified = !transactions.isEmpty && transactions.allSatisfy {
            endpoint.acceptsPeer($0.remoteAddress, isProxy: $0.isProxyConnection)
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        defer { finished.signal() }
        guard failure == nil else { return }
        if let error = error as? URLError {
            switch error.code {
            case .timedOut: failure = .timeout
            case .secureConnectionFailed, .serverCertificateHasBadDate, .serverCertificateUntrusted,
                 .serverCertificateHasUnknownRoot, .serverCertificateNotYetValid, .appTransportSecurityRequiresSecureConnection,
                 .clientCertificateRejected, .clientCertificateRequired: failure = .tls
            default: failure = .network
            }
        } else if error != nil || (task.response == nil && redirect == nil) {
            failure = .response
        }
        #if GLANCY_BENCH
        ScrollProbe.active?.stages?.record("transferEnd")
        let peer = BenchImageProtocol.peer(endpoint.host)
        verified = endpoint.acceptsPeer(peer.address, isProxy: peer.isProxy)
        #endif
    }
}
