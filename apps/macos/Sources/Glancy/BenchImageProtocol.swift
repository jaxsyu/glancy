#if GLANCY_BENCH
import Foundation

/// Bench never resolves a real host or passes an image to a system protocol.
final class BenchImageProtocol: URLProtocol {
    private static let lock = NSLock()
    private static var queries = 0
    private static var requests = 0
    private static var cancelled = 0
    private static var unsafeHeaders = 0
    private static var signed = 0
    private static var dynamic = 0
    private static var retry = 0
    private var delayed: DispatchWorkItem?

    static func resolve(_ host: String) -> [String] {
        lock.withLock { queries += 1 }
        switch host {
        case "dummyimage.com": return ["198.18.0.42"]
        case "mapping.glancy.dev", "changed-mapping.glancy.dev": return ["198.19.1.10"]
        case "mixed-mapping.glancy.dev": return ["198.18.0.42", "10.0.0.1"]
        case "mixed.glancy.dev": return ["8.8.8.8", "fd00::1"]
        default: return ["8.8.8.8"]
        }
    }

    static func peer(_ host: String) -> (address: String?, isProxy: Bool) {
        switch host {
        case "dummyimage.com": return ("198.18.0.42", false)
        case "mapping.glancy.dev": return ("198.19.1.10", false)
        case "changed-mapping.glancy.dev": return ("198.19.1.11", false)
        case "proxy.glancy.dev": return ("127.0.0.1", true)
        case "changed.glancy.dev": return ("127.0.0.1", false)
        default: return ("8.8.8.8", false)
        }
    }

    static var stats: [String: Int] {
        lock.withLock {
            ["queries": queries, "requests": requests, "unsafe": unsafeHeaders,
             "signed": signed, "dynamic": dynamic, "cancelled": cancelled]
        }
    }

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        guard let url = request.url else { return }
        let attempt = Self.lock.withLock { () -> Int in
            Self.requests += 1
            if url.scheme != "https" || request.httpMethod != "GET" || request.httpBody != nil ||
                ["Cookie", "Referer", "Origin", "Authorization", "Proxy-Authorization"].contains(where: {
                    request.value(forHTTPHeaderField: $0) != nil
                }) { Self.unsafeHeaders += 1 }
            if url.absoluteString == "https://images.glancy.dev/a%2Fb?sig=x%2By%3D&q=1%26b" { Self.signed += 1 }
            if url.absoluteString == "https://dummyimage.com/640x240/e8eef7/294766.png&text=Yworld+Remote+Image" {
                Self.dynamic += 1
            }
            if url.path == "/retry" { Self.retry += 1 }
            return Self.retry
        }
        var headers = ["Content-Type": "image/png", "Set-Cookie": "glancy=bench"]
        var status = 200
        // Exercise the unmodified document through this protocol in all three modes.
        let mode = ProcessInfo.processInfo.environment["GLANCY_SCROLL_NETWORK"]
        let path = mode == "delay" ? "/slow" : mode == "fail" ? "/offline" : url.path
        switch path {
        case "/offline": fail(.notConnectedToInternet); return
        case "/timeout": fail(.timedOut); return
        case "/tls": fail(.serverCertificateUntrusted); return
        case "/missing": status = 404
        case "/bad": status = 503
        case "/retry" where attempt == 1: status = 404
        case "/html": headers["Content-Type"] = "text/html"
        case "/large": headers["Content-Length"] = String(ImageDecoder.maxBytes + 1)
        case "/redirect", "/private", "/loop", "/plain":
            status = 302
            headers["Location"] = ["/redirect": "/a%2Fb?sig=x%2By%3D&q=1%26b", "/private": "https://127.0.0.1/a",
                                   "/loop": "/loop", "/plain": "http://images.glancy.dev/unsafe"][url.path]
        case "/slow":
            let work = DispatchWorkItem { [weak self] in self?.sendBitmap() }
            delayed = work
            DispatchQueue.global(qos: .userInitiated).asyncAfter(deadline: .now() + 5, execute: work)
        default: break
        }
        guard let response = HTTPURLResponse(url: url, statusCode: status, httpVersion: "HTTP/1.1",
                                             headerFields: headers) else { fail(.badServerResponse); return }
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        if path == "/slow" { return }
        if url.path == "/stream" {
            let chunk = Data(repeating: 0, count: 1024 * 1024)
            for _ in 0...20 { client?.urlProtocol(self, didLoad: chunk) }
        } else if url.path == "/corrupt" {
            client?.urlProtocol(self, didLoad: Data("invalid".utf8))
        } else if status == 200 {
            sendBitmap()
            return
        }
        client?.urlProtocolDidFinishLoading(self)
    }

    private func sendBitmap() {
        guard let folder = Probe.shared?.sampleHome,
              let bitmap = try? Data(contentsOf: folder.appendingPathComponent("sample.png")) else {
            fail(.resourceUnavailable)
            return
        }
        client?.urlProtocol(self, didLoad: bitmap)
        client?.urlProtocolDidFinishLoading(self)
    }

    private func fail(_ code: URLError.Code) { client?.urlProtocol(self, didFailWithError: URLError(code)) }

    override func stopLoading() {
        if let delayed {
            delayed.cancel()
            Self.lock.withLock { Self.cancelled += 1 }
        }
    }
}
#endif
