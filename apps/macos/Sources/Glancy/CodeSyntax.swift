import Foundation

struct SyntaxRun {
    enum Kind: Int { case keyword = 1, function, string, number, comment }
    let range: NSRange
    let kind: Kind
}

final class SyntaxResult {
    let runs: [SyntaxRun]
    init(_ runs: [SyntaxRun]) { self.runs = runs }
}

struct SyntaxInput {
    // Canonical hook names matter for JSX, TSX, PHP and Markdown. Keep XML's
    // distinct grammar instead of treating it as HTML with inline JS and CSS.
    private static let languages: [String: String] = {
        var ids: [String: String] = [:]
        for group in [
            "swift", "objectivec objc objective-c obj-c", "c h", "cpp c++ cxx cc hpp", "csharp c# cs dotnet",
            "java", "kotlin kt kts", "go golang", "rust rs", "python py python3 py3", "ruby rb", "php", "dart",
            "javascript js mjs cjs", "typescript ts mts cts", "jsx react-jsx", "tsx react-tsx",
            "markup html htm svg mathml", "xml ssml atom rss", "css", "bash sh shell zsh", "powershell ps1 pwsh",
            "sql", "json webmanifest", "yaml yml", "toml", "ini", "docker dockerfile", "diff patch", "markdown md", "csv"
        ] {
            let names = group.components(separatedBy: " ")
            for name in names { ids[name] = names[0] }
        }
        return ids
    }()

    let language: String
    let source: String

    init?(_ label: String?, _ text: String) {
        guard let label, label.utf8.count <= 24, let id = Self.languages[label.lowercased()],
              !text.isEmpty, text.utf8.count <= 16 * 1024 else { return nil }
        var width = 0
        for byte in text.utf8 {
            width = byte == 10 || byte == 13 ? 0 : width + 1
            if width > 512 { return nil }
        }
        language = id
        source = text
    }
}

// Used only on the serial worker queue. One request at a time, one response
// line, no document data in command lines, environment, stderr or files.
private final class SyntaxWorker {
    private var child: Process?
    private var idle: DispatchWorkItem?
    let queue = DispatchQueue(label: "org.glancy.syntax", qos: .userInitiated)

    private func stop() {
        if let input = child?.standardInput as? Pipe { try? input.fileHandleForWriting.close() }
        if let output = child?.standardOutput as? Pipe { try? output.fileHandleForReading.close() }
        child = nil
    }

    private func start() throws {
        let process = Process()
        process.executableURL = Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/GlancySyntax")
        let input = Pipe()
        // A timeout or failed launch must never send SIGPIPE to the reader.
        guard fcntl(input.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1) == 0 else { return }
        process.standardInput = input
        process.standardOutput = Pipe()
        process.standardError = FileHandle.nullDevice
        try process.run()
        child = process
    }

    func tokenize(_ request: SyntaxInput) -> [SyntaxRun] {
        idle?.cancel()
        let cleanup = DispatchWorkItem { [weak self] in self?.stop() }
        idle = cleanup
        queue.asyncAfter(deadline: .now() + 2, execute: cleanup)
        do {
            if child == nil { try start() }
            guard let writer = (child?.standardInput as? Pipe)?.fileHandleForWriting,
                  let reader = (child?.standardOutput as? Pipe)?.fileHandleForReading else { return [] }
            var message = try JSONEncoder().encode([request.language, request.source])
            message.append(10)
            try writer.write(contentsOf: message)
            // FileHandle.read(upToCount:) can wait for a full buffer on a
            // persistent pipe. Consume short reads up to the first newline.
            var data = Data(count: 32768)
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
            guard used > 0 else { stop(); return [] }
            data.count = used
            let values = try JSONDecoder().decode([Int].self, from: data)
            guard values.count <= 1536 * 3, values.count % 3 == 0 else { return [] }
            let length = request.source.utf16.count
            var runs: [SyntaxRun] = []
            var previous = 0
            for i in stride(from: 0, to: values.count, by: 3) {
                let start = values[i], size = values[i + 1]
                guard start >= previous, start < length, size > 0, size <= length - start,
                      let kind = SyntaxRun.Kind(rawValue: values[i + 2]) else { return [] }
                runs.append(SyntaxRun(range: NSRange(location: start, length: size), kind: kind))
                previous = start + size
            }
            return runs
        } catch {
            stop()
            return []
        }
    }
}

// The main thread owns subscriptions and bounded, source-free results. A
// detached view cancels delivery. Only the helper's deadline stops active JS.
final class CodeSyntax {
    static let shared = CodeSyntax()
    final class Job {
        let input: SyntaxInput
        var deliver: ((SyntaxResult) -> Void)?
        init(_ input: SyntaxInput, _ completion: @escaping (SyntaxResult) -> Void) {
            self.input = input
            deliver = completion
        }
    }

    private let worker = SyntaxWorker()
    private var pending: [Job] = []
    private var running = false
    private var recent: [SyntaxResult] = []
    #if GLANCY_BENCH
    private(set) var started = 0
    var queueSize: Int { pending.count + (running ? 1 : 0) }
    var cached: Int { recent.count }
    #endif

    func submit(_ input: SyntaxInput, completion: @escaping (SyntaxResult) -> Void) -> Job? {
        pending.removeAll { $0.deliver == nil }
        guard pending.count < 24 else { return nil }
        let job = Job(input, completion)
        pending.append(job)
        advance()
        return job
    }

    private func advance() {
        guard !running else { return }
        pending.removeAll { $0.deliver == nil }
        guard !pending.isEmpty else { return }
        let job = pending.removeFirst()
        running = true
        #if GLANCY_BENCH
        started += 1
        #endif
        worker.queue.async { [self] in
            let result = SyntaxResult(worker.tokenize(job.input))
            DispatchQueue.main.async { [self] in
                if let deliver = job.deliver {
                    if recent.count == 64 { recent.removeFirst() }
                    recent.append(result)
                    deliver(result)
                }
                running = false
                advance()
            }
        }
    }
}
