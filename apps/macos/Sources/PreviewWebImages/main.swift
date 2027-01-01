import Foundation

// This service alone can connect to the network. It has no document grants.
private final class Fetch: NSObject, PreviewFetching {
    private static let transfers: OperationQueue = {
        let queue = OperationQueue()
        queue.maxConcurrentOperationCount = 2
        queue.qualityOfService = .userInitiated
        return queue
    }()
    private let request = RemoteImage()
    private let lock = NSLock()
    private var started = false

    func cancel() { request.cancel() }

    func ready(_ reply: @escaping () -> Void) {
        Service.state.async { reply() }
    }

    func fetch(_ address: String, limit: Int, reply: @escaping (Data, String) -> Void) {
        let first = lock.withLock {
            defer { started = true }
            return !started
        }
        guard first, limit > 0, limit <= PreviewWebImages.singleLimit else {
            reply(Data(), ImageFailure.limit.rawValue)
            return
        }
        Self.transfers.addOperation { [request] in
            do {
                let bytes = try request.fetch(address, byteLimit: limit)
                reply(bytes, "")
            } catch {
                reply(Data(), (error as? ImageFailure)?.rawValue ?? "network")
            }
        }
    }
}

final class Service: NSObject, NSXPCListenerDelegate {
    static let state = DispatchQueue(label: PreviewWebImages.service)
    private var clients = 0
    private var retirement: DispatchWorkItem?

    func listener(_ listener: NSXPCListener, shouldAcceptNewConnection connection: NSXPCConnection) -> Bool {
        let fetch = Fetch()
        Self.state.async { [self] in
            retirement?.cancel()
            clients += 1
        }
        connection.invalidationHandler = { [self] in
            fetch.cancel()
            Self.state.async { [self] in
                clients -= 1
                guard clients == 0 else { return }
                let finish = DispatchWorkItem { exit(EXIT_SUCCESS) }
                retirement = finish
                Self.state.asyncAfter(deadline: .now() + 12, execute: finish)
            }
        }
        connection.exportedInterface = NSXPCInterface(with: PreviewFetching.self)
        connection.exportedObject = fetch
        connection.resume()
        return true
    }
}

let delegate = Service()
let listener = NSXPCListener.service()
listener.delegate = delegate
listener.resume()
