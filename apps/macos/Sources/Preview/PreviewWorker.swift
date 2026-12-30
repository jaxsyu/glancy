import Foundation

/// Called only on the request's serial background queue. Each reply has its
/// own connection and lifetime. A crashed service can restart on the next block.
struct PreviewWorker {
    let kind: PreviewOperation
    var task: Operation?

    private final class Reply {
        let ready = DispatchSemaphore(value: 0)
        var data = Data()
    }

    func request<T: Encodable>(_ input: T) throws -> Data {
        let data = try JSONEncoder().encode(input)
        let box = Reply()
        let connection = NSXPCConnection(serviceName: PreviewOperation.service)
        connection.remoteObjectInterface = NSXPCInterface(with: PreviewRendering.self)
        connection.resume()
        defer { connection.invalidate() }
        guard let engine = connection.remoteObjectProxyWithErrorHandler({ _ in
            box.ready.signal()
        }) as? PreviewRendering else { throw CocoaError(.xpcConnectionInvalid) }
        engine.render(kind.rawValue, input: data) {
            box.data = $0
            box.ready.signal()
        }
        // macOS may throttle a relaunch for ten seconds after the service
        // watchdog fires. Keep the next request alive through that interval,
        // but release the serial queue promptly on switch/close. The actual
        // rendering deadlines are enforced inside the isolated process.
        let limit = DispatchTime.now() + 12
        while box.ready.wait(timeout: .now() + .milliseconds(40)) == .timedOut {
            if task?.isCancelled == true { throw CancellationError() }
            if DispatchTime.now() >= limit { throw CocoaError(.xpcConnectionInterrupted) }
        }
        guard !box.data.isEmpty, box.data.count <= kind.replyLimit else { throw CocoaError(.xpcConnectionInterrupted) }
        return box.data
    }
}
