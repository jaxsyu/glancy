import Foundation
import JavaScriptCore

// SwiftMath reads the two signed Latin Modern resources inside this service.
extension Bundle { static let module = Bundle.main }

// Only this expendable service runs JSCore and SwiftMath. Its wall-clock
// watchdog covers VM startup, parser/layout and serialization. A timeout
// interrupts this reply, never the Finder extension or another document.
private func deadline(_ milliseconds: Int32) {
    var timer = itimerval()
    timer.it_value.tv_sec = Int(milliseconds / 1000)
    timer.it_value.tv_usec = milliseconds % 1000 * 1000
    guard setitimer(ITIMER_REAL, &timer, nil) == 0 else { exit(1) }
}

final class Service: NSObject, NSXPCListenerDelegate, PreviewRendering {
    private let queue = DispatchQueue(label: PreviewOperation.service, qos: .userInitiated)
    private var diagram: JSValue?
    private var syntax: JSValue?
    private var idle: DispatchWorkItem?
    private var connections = 0
    private var retirement: DispatchWorkItem?

    func listener(_ listener: NSXPCListener, shouldAcceptNewConnection connection: NSXPCConnection) -> Bool {
        queue.async { [self] in
            retirement?.cancel()
            connections += 1
        }
        connection.invalidationHandler = { [self] in
            queue.async { [self] in
                connections -= 1
                guard connections == 0 else { return }
                // The private service can outlive the preview for minutes.
                // Retire only on the rendering queue, after the last client
                // disconnected and outside the launch throttle window.
                let finish = DispatchWorkItem { exit(EXIT_SUCCESS) }
                retirement = finish
                queue.asyncAfter(deadline: .now() + 12, execute: finish)
            }
        }
        connection.exportedInterface = NSXPCInterface(with: PreviewRendering.self)
        connection.exportedObject = self
        connection.resume()
        return true
    }

    func ready(_ reply: @escaping () -> Void) {
        queue.async { reply() }
    }

    func render(_ operation: Int, input: Data, reply: @escaping (Data) -> Void) {
        guard let job = PreviewOperation(rawValue: operation), input.count <= 100_000 else { reply(Data()); return }
        queue.async { [self] in
            idle?.cancel()
            deadline(2000)
            let value = autoreleasepool { process(job, input) }
            reply(value.count <= job.replyLimit ? value : Data())
            deadline(0)
            let release = DispatchWorkItem { [weak self] in
                self?.diagram = nil
                self?.syntax = nil
            }
            idle = release
            queue.asyncAfter(deadline: .now() + 2, execute: release)
        }
    }

    private func process(_ job: PreviewOperation, _ input: Data) -> Data {
        let decoder = JSONDecoder()
        switch job {
        case .diagram:
            guard let source = try? decoder.decode(String.self, from: input), source.utf8.count <= 16384 else { return Data() }
            if diagram == nil, let context = JSContext() {
                context.evaluateScript(mermaidSource)
                guard context.exception == nil else { return Data() }
                diagram = context.objectForKeyedSubscript("renderDiagram")
            }
            deadline(600)
            guard let result = call(diagram, [source]), result.utf8.count <= 262144 else { return Data() }
            return (try? JSONEncoder().encode(result)) ?? Data()
        case .syntax:
            guard let args = try? decoder.decode([String].self, from: input), args.count == 2,
                  args[0].utf8.count <= 24, args[1].utf8.count <= 16384 else { return Data() }
            // Avoid spending the entire process deadline on long identifier
            // runs. Some grammar expressions rescan each possible suffix.
            var run = 0, cost = 0
            for byte in args[1].utf8 {
                switch byte {
                case 48...57, 65...90, 95, 97...122, 128...255: run += 1
                default: run = 0
                }
                cost += run
                if cost > 524288 { return Data("[]".utf8) }
            }
            if syntax == nil { syntax = JSContext()?.evaluateScript(prismSource) }
            deadline(150)
            guard let result = call(syntax, args), result.utf8.count <= job.replyLimit else { return Data() }
            return Data(result.utf8)
        case .math:
            deadline(1000)
            guard let request = try? decoder.decode(MathRequest.self, from: input),
                  let result = typeset(request) else { return Data() }
            let encoder = JSONEncoder()
            encoder.outputFormatting = .withoutEscapingSlashes
            return (try? encoder.encode(result)) ?? Data()
        }
    }

    // The only evaluated programs are the two build-time literals. Document
    // input is passed as values, never interpolated into executable source.
    private func call(_ function: JSValue?, _ arguments: [String]) -> String? {
        guard let function, function.isObject, let context = function.context else { return nil }
        defer { context.exception = nil }
        guard let value = function.call(withArguments: arguments), context.exception == nil,
              value.isString else { return nil }
        return value.toString()
    }
}

guard freopen("/dev/null", "w", stdout) != nil, freopen("/dev/null", "w", stderr) != nil else { exit(1) }
signal(SIGALRM, SIG_DFL)
var signals = sigset_t()
sigaddset(&signals, SIGALRM)
guard pthread_sigmask(SIG_UNBLOCK, &signals, nil) == 0, setenv("TZ", "UTC", 1) == 0 else { exit(1) }
tzset()
let delegate = Service()
let listener = NSXPCListener.service()
listener.delegate = delegate
listener.resume()
