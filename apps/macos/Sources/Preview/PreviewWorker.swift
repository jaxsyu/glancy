import Foundation

/// Called only on the request's serial background queue. Each reply has its
/// own connection and lifetime. A crashed service can restart on the next block.
struct PreviewWorker {
    let kind: PreviewOperation
    var task: Operation?

    private final class Reply {
        let ready = DispatchSemaphore(value: 0)
        var connected = false
        var data = Data()
    }

    func request<T: Encodable>(_ input: T) throws -> Data {
        let data = try JSONEncoder().encode(input)
        let limit = DispatchTime.now() + 12
        // A new connection may race a clean idle exit. Only retry the
        // handshake, never replay document input after a watchdog timeout.
        for _ in 0..<2 {
            if task?.isCancelled == true { throw CancellationError() }
            if let value = try send(data, by: limit) { return value }
        }
        throw CocoaError(.xpcConnectionInterrupted)
    }

    private func send(_ data: Data, by limit: DispatchTime) throws -> Data? {
        let box = Reply()
        let connection = NSXPCConnection(serviceName: PreviewOperation.service)
        connection.remoteObjectInterface = NSXPCInterface(with: PreviewRendering.self)
        connection.resume()
        defer { connection.invalidate() }
        guard let engine = connection.remoteObjectProxyWithErrorHandler({ _ in
            box.ready.signal()
        }) as? PreviewRendering else { throw CocoaError(.xpcConnectionInvalid) }
        engine.ready {
            box.connected = true
            box.ready.signal()
        }
        try wait(box, by: limit)
        guard box.connected else { return nil }
        engine.render(kind.rawValue, input: data) {
            box.data = $0
            box.ready.signal()
        }
        try wait(box, by: limit)
        guard !box.data.isEmpty, box.data.count <= kind.replyLimit else { throw CocoaError(.xpcConnectionInterrupted) }
        return box.data
    }

    private func wait(_ box: Reply, by limit: DispatchTime) throws {
        // macOS may throttle a relaunch for ten seconds after the service
        // watchdog fires. Keep the next request alive through that interval,
        // but release the serial queue promptly on switch/close. The actual
        // rendering deadlines are enforced inside the isolated process.
        while box.ready.wait(timeout: .now() + .milliseconds(40)) == .timedOut {
            if task?.isCancelled == true { throw CancellationError() }
            if DispatchTime.now() >= limit { throw CocoaError(.xpcConnectionInterrupted) }
        }
        if task?.isCancelled == true { throw CancellationError() }
    }
}
