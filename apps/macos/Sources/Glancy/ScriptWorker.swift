import Foundation

// Used only on the serial worker queue. One request at a time, one response
// line, no document data in command lines, environment, stderr or files.
final class ScriptWorker {
    private var child: Process?
    private var idle: DispatchWorkItem?
    let queue: DispatchQueue
    private let name: String

    init(_ name: String) {
        self.name = name
        queue = DispatchQueue(label: "org.glancy." + name, qos: .userInitiated)
    }

    private func stop() {
        if let input = child?.standardInput as? Pipe { try? input.fileHandleForWriting.close() }
        if let output = child?.standardOutput as? Pipe { try? output.fileHandleForReading.close() }
        child = nil
    }

    private func start() throws {
        let process = Process()
        process.executableURL = Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/\(name)")
        let input = Pipe()
        // A timeout or failed launch must never send SIGPIPE to the reader.
        guard fcntl(input.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1) == 0 else { return }
        process.standardInput = input
        process.standardOutput = Pipe()
        process.standardError = FileHandle.nullDevice
        try process.run()
        child = process
    }

    func request<T: Encodable>(_ input: T, limit: Int) throws -> Data {
        idle?.cancel()
        let cleanup = DispatchWorkItem { [weak self] in self?.stop() }
        idle = cleanup
        queue.asyncAfter(deadline: .now() + 2, execute: cleanup)
        do {
            if child == nil { try start() }
            guard let writer = (child?.standardInput as? Pipe)?.fileHandleForWriting,
                  let reader = (child?.standardOutput as? Pipe)?.fileHandleForReading else { throw CocoaError(.fileReadUnknown) }
            var message = try JSONEncoder().encode(input)
            message.append(10)
            try writer.write(contentsOf: message)
            // FileHandle.read(upToCount:) can wait for a full buffer on a
            // persistent pipe. Consume short reads up to the first newline.
            var data = Data(count: limit)
            let used = data.withUnsafeMutableBytes { (buffer: UnsafeMutableRawBufferPointer) -> Int in
                var offset = 0
                while offset < buffer.count {
                    let size = read(reader.fileDescriptor, buffer.baseAddress! + offset, buffer.count - offset)
                    if size < 0 && errno == EINTR { continue }
                    guard size > 0 else { break }
                    offset += size
                    if buffer[offset - 1] == 10 { return offset }
                }
                return 0
            }
            guard used > 0 else { throw CocoaError(.fileReadUnknown) }
            data.count = used
            return data
        } catch {
            stop()
            throw error
        }
    }
}
